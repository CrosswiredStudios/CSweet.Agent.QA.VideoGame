using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.SDK.Compute;
using CSweet.WorkManagement.Contracts;
using CrosswiredStudios.VideoGame.AgentKit;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.QA.VideoGame;

internal sealed class GameQaBrowserTesting(WorkExecutionAssignment assignment, GameQaInputWorkspace source,
    GameQaJournal journal, AgentRuntimeContext context,
    Func<LocalBrowserRun, CancellationToken, Task<LocalBrowserResult>>? localRunner = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string key = (localRunner is null ? "qa-browser:" : "qa-local-browser:") + journal.Identity;
    internal bool UsesSeparateCompute => localRunner is null;
    private readonly GameQaEvidenceTransfer transfer = new(context, journal.Identity);
    private BrowserState? state;
    private int cursor;
    internal bool Pending { get; private set; }
    /// <summary>Set when browser compute cannot run now. QA must stop without a verdict and wait.</summary>
    internal string? Unavailable { get; private set; }
    internal string Evidence { get; private set; } = "";
    internal bool Failed => state?.Report is { Passed: false };
    internal Guid? OperationId => state?.Pending is not null ? state.OperationId : transfer.PendingOperationId;
    internal Guid? EnvironmentId => state?.EnvironmentId;
    internal string? BuildSha256 => state?.BuildSha256;
    internal BrowserState? CompletedBuild => state is { Complete: true } ? state : null;
    internal IReadOnlyList<WorkExecutionEvidence> ExecutionEvidence => state?.TestOperationId is { } operation
        ? [new("browser-compute-operation", "Playwright browser test operation", operation.ToString("D")),
           new("browser-build-sha256", "Exact tested static build", state.BuildSha256),
           new("browser-evidence-sha256", "Retained screenshots and traces", state.Report!.EvidenceSha256)]
        : state is { LocalBuildDirectory: not null, Report: { } report, Complete: true }
            ? [new("qa-runtime-browser", "Independent Chromium evidence from the assigned QA VM",
                JsonSerializer.Serialize(new { report.SourceCommitSha, report.BuildSha256, report.BrowserVersion,
                    report.EvidenceSha256, report.Passed, journal = journal.Key }, Json))]
            : [];

    internal async Task ResumeAsync(CancellationToken token)
    {
        state = (await context.Platform.ReadOperatingStateAsync<BrowserState>(key, token))?.Payload;
        if (state is null) return;
        cursor = state.Cursor;
        if (state.Commit != source.Commit || state.SourceIdentity != source.SourceIdentity)
            throw new InvalidOperationException("Retained browser testing belongs to different source files.");
        if (state.BuildSha256 is not { Length: 64 } || state.BuildSha256.Any(character => character is not (>= 'a' and <= 'f' or >= '0' and <= '9')) ||
            state.BuildBytes is < 1 or > 16 * 1024 * 1024 || state.UploadOffset < 0 || state.UploadOffset > state.BuildBytes ||
            state.EvidenceOffset < 0)
            throw new InvalidOperationException("Retained browser build identity or transfer bounds are invalid.");
        ValidateWidths(state.Widths);
        await AdvanceAsync(token);
    }

    // Earlier root archives included a worker-specific SDK receipt. On an authorized
    // retry without any interaction run, request fresh smoke evidence. Preserve the
    // old journal and CAS cursor until a new measurement is durably recorded.
    internal void RecheckLegacyRootOnRetry()
    {
        if (source.IsGitWorkspace && state is { Complete: true, PrivateRoot: false, Report.Passed: true,
                LocalBuildDirectory: { } directory } && IsRoot(directory) &&
            assignment.PriorOutcomes?.Any(o => o.StageExecutionId == assignment.StageExecutionId &&
                o.AttemptId != assignment.AttemptId && o.Disposition == WorkExecutionDispositions.Blocked) == true)
        {
            state = null;
            Evidence = "";
        }
    }

    private bool IsRoot(string directory) =>
        Path.GetRelativePath(source.Path, Path.Combine(source.Path, directory)) == ".";

    private async Task<byte[]> ReadBuildAsync(string directory, CancellationToken token)
    {
        if (!source.DeploymentPackage.IsEmpty) return source.DeploymentPackage.ToArray();
        if (!source.IsGitWorkspace || !IsRoot(directory)) return await ArchiveAsync(source.Path, directory, token);

        // The SDK reserves this path outside the source snapshot. Never filter an
        // entire directory. Old workers also materialized journal drafts on disk.
        var drafts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in await journal.ReadScriptDraftsAsync(token))
        {
            if (entry.Kind != "browser-test-script") continue;
            var draft = GameQaBrowserScripts.ReadDraft(entry);
            if (!source.IsOriginalFile(draft.Path)) drafts[draft.Path] = draft.Script;
        }
        return await ArchiveAsync(source.Path, directory, token, drafts);
    }

    internal AIFunction Tool(Action? onPending=null) => AIFunctionFactory.Create(async (string buildDirectory, IReadOnlyList<int> viewportWidths,
        bool requireWebGl, CancellationToken token) =>
    {
        if (assignment.QualityDeployment != null && buildDirectory != "site")
            throw new InvalidOperationException("Use the reserved site directory.");
        // Check readiness before staging a build: missing compute is a wait, never a test result.
        if (!UsesSeparateCompute)
        {
            await RunLocalAsync(buildDirectory, viewportWidths, requireWebGl, token);
            return new { pending = false, unavailable = false, evidence = (string?)Evidence,
                operationId = (Guid?)null, instruction = "Assess the observed Chromium results against the exact acceptance criteria." };
        }
        if (state is null && await BrowserComputeReadiness.UnavailableReasonAsync(assignment.WorkstreamId, context, token) is { } unavailable)
            Unavailable = unavailable;
        if (Unavailable is not null)
        {
            onPending?.Invoke();
            return new { pending = false, unavailable = true, evidence = (string?)null, operationId = (Guid?)null,
                instruction = Unavailable + " Finish this turn now without submit_qa_report or any verdict. Do not report criteria as failed or unverifiable because of this." };
        }
        if (state is null)
        {
            ValidateWidths(viewportWidths);
            await source.VerifyAsync(assignment, context, token);
            var bytes = await ReadBuildAsync(buildDirectory, token);
            await source.VerifyAsync(assignment, context, token);
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var input = await context.Platform.Compute.StageBuildAsync(source.Commit, bytes, token);
            state = new(source.Commit, source.SourceIdentity, hash, bytes.Length, viewportWidths.ToArray(), requireWebGl, BuildInput: input);
            await SaveAsync(token);
            await journal.RecordAsync("browser-build", buildDirectory,
                new { source.Commit, source.SourceIdentity, BuildSha256 = hash, BuildBytes = bytes.Length }, token);
        }
        else if (!state.Widths.SequenceEqual(viewportWidths) || state.RequireWebGl != requireWebGl)
            throw new InvalidOperationException("Resume the retained browser test with its original viewport and WebGL settings.");
        await AdvanceAsync(token);
        if(Pending || Unavailable is not null)onPending?.Invoke();
        if (Unavailable is not null)
            return new { pending = false, unavailable = true, evidence = (string?)null, operationId = (Guid?)null,
                instruction = Unavailable + " Finish this turn now without submit_qa_report or any verdict." };
        return new { pending = Pending, unavailable = false, evidence = (string?)Evidence, operationId = OperationId,
            instruction = Pending ? "Compute is running. Finish this turn; the platform resumes QA automatically. Do not poll or claim a browser pass." : "Assess the observed browser results against the exact acceptance criteria." };
    }, "test_web_build", "Test the actual static web build from this assigned source with Playwright and Chromium in the assigned QA VM, unless approved planning explicitly requires separate compute. For an assigned deployment use site directly. Otherwise follow the approved launch method. Supply buildDirectory '.' for a directly served root, or the actual workspace-relative output directory for a compiled site. Use accepted viewportWidths (desktop-only normally [1280]) and requireWebGl only if that renderer is required. Source and build hashes are bound by code. Returns pending while transferring/testing; finish the turn without a verdict and QA resumes automatically. Screenshots and traces are retained in the QA evidence journal. This smoke test does not establish gameplay, FPS or device compatibility.");

    private async Task RunLocalAsync(string directory, IReadOnlyList<int> widths, bool requireWebGl, CancellationToken token)
    {
        ValidateWidths(widths);
        var bytes = await ReadLocalBuildAsync(directory, token);
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (state is { } retained)
        {
            if (retained.BuildSha256 != hash || !retained.Widths.SequenceEqual(widths) || retained.RequireWebGl != requireWebGl)
                throw new InvalidOperationException("The completed Chromium check already binds this ticket to an exact build and browser settings.");
            return;
        }
        var expected = new BrowserState(source.Commit, source.SourceIdentity, hash, bytes.Length, widths.ToArray(), requireWebGl,
            LocalBuildDirectory: directory, PrivateRoot: source.IsGitWorkspace && IsRoot(directory));
        var requestId = Guid.NewGuid();
        var result = await localRunner!(new(bytes, requestId, source.Commit, hash, widths, requireWebGl), token);
        await source.VerifyAsync(assignment, context, token);
        using var evidence = new ZipArchive(new MemoryStream(result.Evidence, writable: false), ZipArchiveMode.Read);
        var report = await LocalQaBrowser.ReadReportAsync<BrowserReport>(evidence, token);
        report = report with { EvidenceSha256 = result.Hash, EvidenceBytes = result.Evidence.Length };
        ValidateReport(report, expected, requestId);
        await journal.RecordAsync("browser-result", "Chromium smoke in the assigned QA VM", report, token);
        await journal.RecordAsync("browser-artifact", "evidence.zip (assigned QA VM; screenshots, traces and result)",
            new { report.EvidenceSha256, report.EvidenceBytes, archiveBase64 = Convert.ToBase64String(result.Evidence) }, token);
        state = expected with { Report = report, Complete = true };
        await SaveAsync(token);
        await AdvanceAsync(token);
    }

    internal bool LocalBuildPresent => state?.LocalBuildDirectory is not { } relative ||
        Directory.Exists(Path.Combine(source.Path, relative));

    private async Task<byte[]> ReadLocalBuildAsync(string directory, CancellationToken token)
    {
        await source.VerifyAsync(assignment, context, token);
        var bytes = await ReadBuildAsync(directory, token);
        await source.VerifyAsync(assignment, context, token);
        return bytes;
    }

    internal async Task<LocalBrowserResult> RunLocalInteractionAsync(Guid requestId, string script, string scriptHash,
        int criteriaCount, CancellationToken token, bool useSourceWorkingDirectory = false)
    {
        var build = CompletedBuild ?? throw new InvalidOperationException("Run the Chromium smoke test first.");
        if (!LocalBuildPresent)
            throw new InvalidOperationException("Rebuild the exact pinned output in this QA VM before running Chromium interactions.");
        var bytes = await ReadLocalBuildAsync(build.LocalBuildDirectory!, token);
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != build.BuildSha256)
            throw new InvalidOperationException("The local build changed after the Chromium smoke check. Restore the exact tested build.");
        var result = await localRunner!(new(bytes, requestId, source.Commit, build.BuildSha256, build.Widths, build.RequireWebGl,
            script, scriptHash, criteriaCount, useSourceWorkingDirectory ? source.Path : null), token);
        await source.VerifyAsync(assignment, context, token);
        return result;
    }

    internal WorkExecutionOutcomeV1 WaitOutcome()
    {
        if (!Pending || state?.EnvironmentId is not { } environment || environment == Guid.Empty)
            throw new InvalidOperationException("No admitted browser compute environment is pending. Resolve compute preparation before retrying QA.");
        return new(assignment.StageExecutionId, assignment.AttemptId,
        WorkExecutionDispositions.Completed, "awaiting-compute", "Independent QA is transferring or testing its exact web build in browser compute.",
        JsonSerializer.SerializeToElement(new { sourceCommitSha = source.Commit, buildSha256 = state!.BuildSha256,
            environmentId = state.EnvironmentId, operationIds = OperationId is { } operation ? new[] { operation } : [],
            retryAt = DateTimeOffset.UtcNow.AddMinutes(5) }, Json), [], []);
    }

    private async Task SaveAsync(CancellationToken token)
    {
        var desired = state! with { Cursor = checked(cursor + 1) };
        var saved = await new RevisionSafeProjectState(context.Platform).MergeAsync<BrowserState>(key,
            "video-game.qa-browser-state.v1", 1, current => (current?.Cursor ?? 0) == cursor ? desired :
                JsonSerializer.Serialize(current, Json) == JsonSerializer.Serialize(desired, Json) ? current! :
                throw new InvalidOperationException("Browser testing advanced in another callback; resume its current state."),
            new Dictionary<string, string>(), $"{key}:state:{desired.Cursor}", token);
        state = saved.Payload; cursor = state.Cursor;
    }

    private async Task AdvanceAsync(CancellationToken token)
    {
        Pending = false;
        if (state!.Complete)
        {
            Evidence = (UsesSeparateCompute ? "Observed browser compute evidence" : "Observed Chromium evidence from the assigned QA VM") +
                " for this exact source and build:\n" + JsonSerializer.Serialize(state.Report, Json)
                + "\nScreenshots and traces are retained as browser-artifact observations in read_qa_evidence.";
            Pending = false;
            return;
        }
        var options = await context.Platform.Compute.GetProjectDefaultsAsync(assignment.WorkstreamId, token);
        if (BrowserComputeReadiness.Reason(options, assignment.WorkstreamId) is { } unavailable)
        {
            // Retained browser state survives; the platform resumes this same evaluation once compute is ready.
            Unavailable = unavailable;
            return;
        }
        if (state.EnvironmentId is null)
        {
            var desired = "qa-browser:" + assignment.WorkstreamId.ToString("N");
            var environment = await context.Platform.Compute.ProvisionAsync(new(assignment.WorkstreamId, desired, desired,
                new("linux", "x64", options!.TemplateId!, new(2, 2048, 20480), options.MaximumLifetimeSeconds)), token);
            if (environment.Id == Guid.Empty) throw new InvalidOperationException("Browser compute admission returned no environment identity.");
            state = state with { EnvironmentId = environment.Id };
            await SaveAsync(token);
        }
        var current = await context.Platform.Compute.ReadAsync(state.EnvironmentId.Value, token);
        if (current.DesiredState != "running" || current.State is "failed" or "destroyed" or "stopped")
            // A failed environment is not re-provisioned by waiting, so it stays a blocker for a person to recover.
            throw new InvalidOperationException("QA browser compute needs recovery: " + (current.FailureCode ?? current.State));
        // A retained build alone is not queued compute. Only wait after the platform
        // has admitted an environment and its current identity has been checked.
        Pending = true;
        if (state.Pending is { } request)
        {
            var operation = state.OperationId is { } operationId
                ? await context.Platform.Compute.ReadOperationAsync(operationId, token)
                : await SubmitAsync(request, token);
            if (state.OperationId is null)
            {
                state = state with { OperationId = operation.Id };
                await SaveAsync(token);
                current = await context.Platform.Compute.ReadAsync(state.EnvironmentId.Value, token);
            }
            var retryUnsupportedImport = request.Kind == "build-archive" && operation.Status == "Completed" &&
                operation.Result?.ErrorCode == "workload-unsupported" && state.BuildInput is not null &&
                state.ArchiveCompatibilityRetries == 0 && current.Generation >= operation.Generation && current.State == "ready";
            if (operation.Id != state.OperationId || operation.EnvironmentId != current.Id ||
                operation.Generation != request.ExpectedGeneration + 1 ||
                current.Generation != operation.Generation && !retryUnsupportedImport)
                throw new InvalidOperationException("Browser compute returned a different operation identity.");
            if (operation.Status is "Pending" or "Dispatching" or "Reconciling") return;
            if (request.Kind == "build-archive")
            {
                var receipt = operation.Result?.BuildArchive;
                if (retryUnsupportedImport)
                {
                    // Office rejected the import before copying bytes. A maintenance stop and start can
                    // advance the generation, so submit the same pinned build at the current fence.
                    var replacement = request with { RequestId = Guid.NewGuid(), ExpectedGeneration = current.Generation,
                        IdempotencyKey = $"{key}:build-archive:office-upgrade:{operation.Id:N}" };
                    state = state with { Pending = replacement, OperationId = null, ArchiveCompatibilityRetries = 1 };
                    await SaveAsync(token);
                    await AdvanceAsync(token);
                    return;
                }
                if (operation.Status != "Completed" || operation.Result?.ErrorCode is not null || receipt is null ||
                    receipt.SourceCommitSha != state.Commit || receipt.BuildSha256 != state.BuildSha256 || receipt.Length != state.BuildBytes)
                    throw new InvalidOperationException("The exact build transfer has no valid completion receipt; no browser test was run.");
                state = state with { Step = state.Step + 1, UploadOffset = state.BuildBytes, Pending = null, OperationId = null };
                await SaveAsync(token); await AdvanceAsync(token); return;
            }
            if (operation.Status == "Completed" && operation.Result?.ErrorCode == "outcome-unknown" && request.Kind == "artifact")
            {
                if (state.EvidenceReadRecoveries >= 2)
                    throw new InvalidOperationException("Browser evidence read recovery exceeded its bounded budget.");
                var identity = Guid.NewGuid();
                var command = request.Workload.GetProperty("command").Deserialize<ComputeCommand>(Json)!
                    with { RequestId = identity };
                var replacement = request with { RequestId = identity, ExpectedGeneration = current.Generation,
                    IdempotencyKey = $"{key}:evidence-recovery:{operation.Id:N}",
                    Workload = JsonSerializer.SerializeToElement(new { command }, Json) };
                state = state with { Pending = replacement, OperationId = null,
                    EvidenceReadRecoveries = state.EvidenceReadRecoveries + 1 };
                await SaveAsync(token);
                var recoveredRead = await SubmitAsync(replacement, token);
                state = state with { OperationId = recoveredRead.Id }; await SaveAsync(token);
                return;
            }
            if (operation.Status == "Completed" && operation.Result?.ErrorCode == "outcome-unknown" &&
                request.Kind is "upload" or "repair-upload")
            {
                if (state.UploadRecoveries >= 2) throw new InvalidOperationException("Browser upload recovery exceeded its bounded verification budget.");
                var bytes = await UploadPartAsync(token);
                var rootPath = "/var/lib/csweet-compute/work/browser-" + state.BuildSha256 + "/build.zip";
                var script = "python3 -c \"import hashlib,json; f=open('" + rootPath + "','rb'); f.seek(" + state.UploadOffset +
                    "); b=f.read(" + bytes.Length + "); print(json.dumps(dict(length=len(b),sha256=hashlib.sha256(b).hexdigest())))\"";
                await RecoverUploadAsync("verify-upload", script, request.NextOffset, current.Generation,
                    $"{key}:verify-upload:{operation.Id:N}", token);
                return;
            }
            if (operation.Status != "Completed" || operation.Result is not
                { ErrorCode: null, Command: { ExitCode: 0, TimedOut: false, Truncated: false, ErrorCode: null } output } ||
                output.RequestId != request.RequestId)
                throw new InvalidOperationException("Browser testing could not complete; no pass was recorded: " +
                    (operation.Result?.Command?.StandardErrorText ?? operation.Result?.ErrorCode ?? operation.FailureCode));
            if (request.Kind == "verify-upload")
            {
                var bytes = await UploadPartAsync(token);
                var proof = JsonSerializer.Deserialize<UploadProbe>(output.StandardOutputText, Json);
                if (proof is null || proof.Length < 0 || proof.Length > bytes.Length ||
                    proof.Sha256 != Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0,proof.Length))))
                    throw new InvalidOperationException("The uncertain browser upload differs from the pinned build; no bytes were overwritten.");
                if (proof.Length < bytes.Length)
                {
                    var rootPath = "/var/lib/csweet-compute/work/browser-" + state.BuildSha256 + "/build.zip";
                    // Recheck the observed prefix inside the repair operation before writing the exact
                    // retained part. A browser test is never replayed through this upload-only path.
                    var script = "python3 -c \"import base64,hashlib; b=base64.b64decode('" + Convert.ToBase64String(bytes) +
                        "'); f=open('" + rootPath + "','r+b'); f.seek(" + state.UploadOffset + "); p=f.read(len(b)); " +
                        "assert len(p) <= len(b) and p == b[:len(p)], 'upload prefix changed'; f.seek(" + state.UploadOffset + "); f.write(b); f.flush()\"";
                    await RecoverUploadAsync("repair-upload",script,request.NextOffset,current.Generation,
                        $"{key}:repair-upload:{operation.Id:N}",token);
                    return;
                }
            }
            if (request.Kind == "test")
            {
                var report = JsonSerializer.Deserialize<BrowserReport>(output.StandardOutputText, Json) ?? throw new InvalidOperationException("Missing browser result.");
                ValidateReport(report, state, request.RequestId);
                await journal.RecordAsync("browser-result", "Playwright/Chromium exact-build smoke test", new { operation.Id, report }, token);
                state = state with { Report = report, TestOperationId = operation.Id };
            }
            if (request.Kind == "artifact")
            {
                var bytes = Convert.FromBase64String(output.StandardOutputText.Trim());
                var expected = Math.Min(4500, state.Report!.EvidenceBytes - state.EvidenceOffset);
                if (bytes.Length != expected) throw new InvalidOperationException("Browser evidence transfer was truncated.");
                var partKey = $"{key}:evidence:{state.EvidenceOffset}";
                await new RevisionSafeProjectState(context.Platform).MergeAsync<ArchivePart>(partKey,
                    "video-game.qa-browser-evidence-part.v1", 1, _ => new(Convert.ToBase64String(bytes)),
                    new Dictionary<string, string>(), partKey, token);
                state = state with { EvidenceOffset = state.EvidenceOffset + bytes.Length, EvidenceReadRecoveries = 0 };
            }
            state = state with { Step = state.Step + 1, UploadOffset = request.NextOffset,
                Pending = null, OperationId = null };
            await SaveAsync(token);
            current = await context.Platform.Compute.ReadAsync(current.Id, token);
        }
        if (current.State != "ready" && state.Report is null) return;
        var root = "/var/lib/csweet-compute/work/browser-" + state.BuildSha256;
        BrowserRequest next;
        if (state.BuildInput is { } input && state.UploadOffset < state.BuildBytes)
            next = new(Guid.NewGuid(), "build-archive", current.Generation, $"{key}:build-archive",
                JsonSerializer.SerializeToElement(new { buildArchive = input }, Json), state.BuildBytes);
        else if (state.Step == 0)
            next = Command("prepare", $"mkdir -p {root}/evidence\n: > {root}/build.zip", state.UploadOffset);
        else if (state.UploadOffset < state.BuildBytes)
        {
            var part = await context.Platform.ReadOperatingStateAsync<ArchivePart>($"qbb:{state.BuildSha256}:{state.UploadOffset}", token)
                ?? throw new InvalidOperationException("The pinned browser build part is missing.");
            var count = Convert.FromBase64String(part.Payload.Base64).Length;
            next = Command("upload", $"printf '%s' '{part.Payload.Base64}' | base64 -d | dd of={root}/build.zip bs=1 seek={state.UploadOffset} conv=notrunc status=none",
                state.UploadOffset + count);
        }
        else if (state.Report is null)
        {
            var requestId = Guid.NewGuid();
            next = new(requestId, "test", current.Generation, $"{key}:test", JsonSerializer.SerializeToElement(new {
                browserTest = new { requestId, sourceCommitSha = state.Commit, buildSha256 = state.BuildSha256,
                    viewportWidths = state.Widths, requireWebGl = state.RequireWebGl } }, Json), state.UploadOffset);
        }
        else
        {
            var evidence = await transfer.ReadAsync(current, new(state.Commit, state.BuildSha256, state.Report.EvidenceSha256, state.Report.EvidenceBytes), token);
            if (evidence is null) return;
            await journal.RecordAsync("browser-artifact", "evidence.zip (retained artifact; screenshots, traces and result.json)",
                new { ArtifactId = transfer.OperationId, state.Report.EvidenceSha256, state.Report.EvidenceBytes }, token);
            state = state with { Complete = true }; await SaveAsync(token);
            await AdvanceAsync(token);
            return;
        }
        state = state with { Pending = next }; await SaveAsync(token);
        var submitted = await SubmitAsync(next, token);
        state = state with { OperationId = submitted.Id }; await SaveAsync(token);

        BrowserRequest Command(string kind, string script, int offset)
        {
            var requestId = Guid.NewGuid();
            return new(requestId, kind, current.Generation, $"{key}:step:{state.Step}", JsonSerializer.SerializeToElement(new {
                command = new ComputeCommand(requestId, "/bin/sh", "/var/lib/csweet-compute/work", ["-c", "set -eu\n" + script], 30, 8192) }, Json), offset);
        }
    }

    private async Task<byte[]> UploadPartAsync(CancellationToken token)
    {
        var part = await context.Platform.ReadOperatingStateAsync<ArchivePart>($"qbb:{state!.BuildSha256}:{state.UploadOffset}", token)
            ?? throw new InvalidOperationException("The pinned browser build part is missing.");
        return Convert.FromBase64String(part.Payload.Base64);
    }

    private async Task RecoverUploadAsync(string kind, string script, int nextOffset, long generation, string idempotencyKey, CancellationToken token)
    {
        var requestId = Guid.NewGuid();
        var next = new BrowserRequest(requestId,kind,generation,idempotencyKey,JsonSerializer.SerializeToElement(new {
            command = new ComputeCommand(requestId,"/bin/sh","/var/lib/csweet-compute/work",["-c","set -eu\n"+script],30,8192)
        },Json),nextOffset);
        state = state! with { Pending=next, OperationId=null, UploadRecoveries=state.UploadRecoveries+(kind == "verify-upload" ? 1 : 0) };
        await SaveAsync(token);
        var operation = await SubmitAsync(next,token);
        state = state with { OperationId=operation.Id }; await SaveAsync(token);
    }

    private Task<ComputeOperation> SubmitAsync(BrowserRequest request, CancellationToken token)
    {
        // Existing valid keys must still deduplicate. Overlong keys could never have been accepted.
        var idempotencyKey = request.IdempotencyKey.Length <= 128 ? request.IdempotencyKey :
            "qa-browser:sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(request.IdempotencyKey)));
        return context.Platform.InvokeAsync<object, ComputeOperation>(ComputeCapabilities.Execute,
            new { environmentId = state!.EnvironmentId, request.ExpectedGeneration, idempotencyKey, workload = request.Workload }, token);
    }

    internal static void ValidateWidths(IReadOnlyList<int> widths)
    {
        if (widths is not { Count: >= 1 and <= 4 } || widths.Any(width => width is < 240 or > 3840) || widths.Distinct().Count() != widths.Count)
            throw new ArgumentException("Use one to four distinct viewport widths between 240 and 3840.");
    }

    internal static async Task<byte[]> ArchiveAsync(string workspace, string relative, CancellationToken token,
        IReadOnlyDictionary<string, string>? gitRootDrafts = null)
    {
        if (string.IsNullOrWhiteSpace(relative) || System.IO.Path.IsPathRooted(relative)) throw new ArgumentException("Use a workspace-relative build directory.");
        var root = System.IO.Path.GetFullPath(workspace);
        var directory = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relative));
        if ((relative != "." && !directory.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal)) || !Directory.Exists(directory))
            throw new ArgumentException("The build directory must be inside this QA workspace.");
        for (var ancestor = directory; ancestor is not null; ancestor = System.IO.Path.GetDirectoryName(ancestor))
            if ((File.GetAttributes(ancestor) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Build paths cannot be links.");
        var files = new List<string>();
        var pending = new Stack<string>(); pending.Push(directory);
        while (pending.TryPop(out var next))
            foreach (var entry in Directory.EnumerateFileSystemEntries(next))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Build entries cannot be links.");
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry); else files.Add(entry);
                if (files.Count + pending.Count > 10000) throw new InvalidOperationException("Build entry limit exceeded.");
            }
        if (!File.Exists(System.IO.Path.Combine(directory, "index.html"))) throw new InvalidOperationException("Build output needs index.html.");
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            long total = 0;
            foreach (var file in files.Order(StringComparer.Ordinal))
            {
                var name = Path.GetRelativePath(directory, file).Replace('\\', '/');
                if (gitRootDrafts is not null && name == ".csweet/runtime-workspace.txt") continue;
                if (gitRootDrafts is not null && gitRootDrafts.TryGetValue(name, out var draft))
                {
                    var expected = System.Text.Encoding.UTF8.GetBytes(draft);
                    if (new FileInfo(file).Length != expected.Length ||
                        !(await File.ReadAllBytesAsync(file, token)).SequenceEqual(expected))
                        throw new InvalidOperationException("An earlier QA draft changed in this checkout. Use a fresh checkout of the same revision.");
                    continue;
                }
                total += new FileInfo(file).Length;
                if (total > 64 * 1024 * 1024) throw new InvalidOperationException("Expanded build exceeds 64 MiB.");
                var entry = archive.CreateEntry(name, CompressionLevel.Fastest);
                entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                await using var stream = entry.Open();
                await using var input = File.OpenRead(file); await input.CopyToAsync(stream, token);
            }
        }
        if (output.Length > 16 * 1024 * 1024) throw new InvalidOperationException("Compressed build exceeds 16 MiB.");
        return output.ToArray();
    }

    internal static void ValidateReport(BrowserReport report, BrowserState expected, Guid requestId)
    {
        if (report.RequestId != requestId || report.SourceCommitSha != expected.Commit || report.BuildSha256 != expected.BuildSha256 ||
            string.IsNullOrWhiteSpace(report.BrowserVersion) || report.Viewports is null ||
            !report.Viewports.Select(viewport => viewport.Width).SequenceEqual(expected.Widths) ||
            report.Viewports.Any(viewport => viewport.Height != 720 || viewport.Errors is null ||
                viewport.Passed != (viewport.Errors.Count == 0 && (!expected.RequireWebGl || viewport.Canvas && viewport.WebGl))) ||
            report.Passed != report.Viewports.All(viewport => viewport.Passed) || report.EvidenceBytes < 1 ||
            report.EvidenceSha256 is not { Length: 64 } || report.EvidenceSha256.Any(character => !Uri.IsHexDigit(character)))
            throw new InvalidOperationException("Browser results do not bind the exact build, viewports and executed checks.");
    }

    internal sealed record UploadProbe(int Length, string Sha256);
    internal sealed record ArchivePart(string Base64);
    internal sealed record BrowserState(string Commit, string SourceIdentity, string BuildSha256, int BuildBytes,
        IReadOnlyList<int> Widths, bool RequireWebGl, Guid? EnvironmentId = null, int Step = 0, int UploadOffset = 0,
        BrowserRequest? Pending = null, Guid? OperationId = null, BrowserReport? Report = null, int EvidenceOffset = 0, bool Complete = false,
        Guid? TestOperationId = null, int Cursor = 0, int UploadRecoveries = 0, int EvidenceReadRecoveries = 0, ComputeBuildArchiveInput? BuildInput = null,
        int ArchiveCompatibilityRetries = 0, string? LocalBuildDirectory = null, bool PrivateRoot = false);
    internal sealed record BrowserRequest(Guid RequestId, string Kind, long ExpectedGeneration, string IdempotencyKey, JsonElement Workload, int NextOffset);
    internal sealed record BrowserReport(Guid RequestId, string SourceCommitSha, string BuildSha256, string BrowserVersion,
        bool Passed, IReadOnlyList<ViewportResult> Viewports, string EvidenceSha256, int EvidenceBytes);
    internal sealed record ViewportResult(int Width, int Height, bool Passed, bool Canvas, bool WebGl, IReadOnlyList<string> Errors);
}
