using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.QA.VideoGame;

// A fixed launch measurement supplies evidence for the development URL only. The regular
// smoke, scenario, independent audit and source checks still decide the complete verdict.
internal sealed record ViteLaunch(int[] Criteria, bool Passed, string Observation)
{
    internal static readonly ViteLaunch NotRequired = new([], false, "");
    internal sealed record Report(Guid RequestId, string SourceCommitSha, string SourceSha256, string BrowserVersion,
        string Node, string[] Steps, string Url, int Status, bool Rendered, bool ViteClient, string[] Errors, bool Passed);

    internal static int[] LaunchCriteria(IReadOnlyList<string> criteria) => Enumerable.Range(0, criteria.Count)
        .Where(i => criteria[i].Contains("npm run dev", StringComparison.OrdinalIgnoreCase) &&
            criteria[i].Contains("Chromium", StringComparison.OrdinalIgnoreCase)).ToArray();

    internal static async Task<ViteLaunch> ObserveAsync(WorkExecutionAssignment assignment, WorkItemPlanningSpecification planning,
        GameQaInputWorkspace source, GameQaJournal journal, AgentRuntimeContext context,
        Func<LocalBrowserRun, CancellationToken, Task<LocalBrowserResult>> runner, CancellationToken ct)
    {
        var indexes = LaunchCriteria(planning.AcceptanceCriteria);
        if (indexes.Length == 0 || assignment.QualityDeployment is not null || LocalQaBrowser.RequiresSeparateCompute(planning) ||
            !source.IsOriginalFile("package.json") || !source.IsOriginalFile("package-lock.json")) return NotRequired;
        try
        {
            using var package = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(source.Path, "package.json"), ct));
            if (package.RootElement.ValueKind != JsonValueKind.Object || !package.RootElement.TryGetProperty("devDependencies", out var deps) ||
                deps.ValueKind != JsonValueKind.Object || !deps.TryGetProperty("vite", out _)) return NotRequired;
        }
        catch (JsonException) { return NotRequired; } // Ordinary QA diagnoses malformed candidate manifests.

        var scaffold = planning.AcceptanceCriteria.Any(c => c.Contains("npm create vite", StringComparison.OrdinalIgnoreCase) &&
            c.Contains("vanilla-ts", StringComparison.OrdinalIgnoreCase));
        var key = AgentOperatingStateKey.Create("qa-vite-launch", new { journal.Identity, assignment.StageExecutionId, assignment.AttemptId });
        return await DurableWorkHandoff.GetOrCreateAsync(key, "qa.vite-launch.v1", async () =>
        {
            await source.VerifyAsync(assignment, context, ct);
            var zip = await source.ArchiveSourceAsync(ct);
            var hash = Convert.ToHexStringLower(SHA256.HashData(zip));
            var request = new LocalBrowserRun(zip, Guid.NewGuid(), source.Commit, hash, [1280], false,
                ViteLaunch: true, Scaffold: scaffold);
            LocalBrowserResult result;
            try { result = await runner(request, ct); }
            catch (InvalidOperationException ex)
            {
                var unavailable = "Development launch could not be observed. Keep it unverified. " + ex.Message;
                await journal.RecordAsync("vite-launch-unavailable", "npm run dev", unavailable, ct);
                return new ViteLaunch(indexes, false, unavailable);
            }
            await source.VerifyAsync(assignment, context, ct);
            using var evidence = new ZipArchive(new MemoryStream(result.Evidence, false), ZipArchiveMode.Read);
            var report = await LocalQaBrowser.ReadReportAsync<Report>(evidence, ct);
            if (report.RequestId != request.RequestId || report.SourceCommitSha != source.Commit ||
                report.SourceSha256 != hash || string.IsNullOrWhiteSpace(report.BrowserVersion) ||
                evidence.GetEntry("dev.png") is not { Length: > 0 } || !ValidSteps(report, scaffold))
                throw GameQaDefects.Agent("The development launch evidence does not match this source and invocation.");
            var passed = report is { Passed: true, Rendered: true, ViteClient: true, Status: 200, Errors.Length: 0 } &&
                Uri.TryCreate(report.Url, UriKind.Absolute, out var address) && address is
                    { Scheme: "http", Host: "127.0.0.1", IsDefaultPort: false, UserInfo: "", PathAndQuery: "/", Fragment: "" };
            await journal.RecordAsync("vite-launch", "Clean source through Chromium development launch", report, ct);
            await journal.RecordAsync("browser-artifact", "Development URL screenshot and launch report",
                new { result.Hash, archiveBase64 = Convert.ToBase64String(result.Evidence) }, ct);
            return new ViteLaunch(indexes, passed, "Independent Vite launch in this QA attempt. " +
                "One continuous run on the clean candidate, scaffolding (if required) in separate scratch space. " +
                "Use these observations for the development URL. Assess the remaining obligations independently. " +
                JsonSerializer.Serialize(report));
        }, context, ct);
    }

    internal IReadOnlyDictionary<int, string> Include(IReadOnlyDictionary<int, string> runs)
    {
        var combined = new Dictionary<int, string>(runs);
        if (Passed) foreach (var index in Criteria)
            combined[index] = runs.TryGetValue(index, out var prior) ? prior + "\nSeparate launch observation. " + Observation : Observation;
        return combined;
    }

    private static bool ValidSteps(Report report, bool scaffold) =>
        !string.IsNullOrWhiteSpace(report.Node) && report.Steps is { } steps && steps.Length == (scaffold ? 5 : 4) &&
        (!scaffold || steps[0].StartsWith("npm create vite@latest ", StringComparison.Ordinal)) &&
        steps[^4] == "npm install --ignore-scripts (clean source, unchanged package-lock.json)" &&
        steps[^3] == "npm run build -> dist/index.html" &&
        steps[^2].StartsWith("npm run preview http://127.0.0.1:", StringComparison.Ordinal) &&
        steps[^2].EndsWith("/ HTTP 200", StringComparison.Ordinal) &&
        steps[^1] == $"npm run dev -> Chromium {report.Url} HTTP {report.Status}";

    internal void Validate(GameQaOutcome report, IReadOnlyList<string> criteria)
    {
        if (!Passed && Criteria.Length > 0 && (report.Passed ||
            Criteria.Any(i => report.Criteria.Any(c => c.Criterion == criteria[i] && c.Satisfied))))
            throw new InvalidOperationException("A production page cannot establish the missing Chromium development launch. " + Observation);
    }
}
