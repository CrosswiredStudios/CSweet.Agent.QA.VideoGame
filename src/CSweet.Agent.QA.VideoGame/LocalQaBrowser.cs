using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.QA.VideoGame;

internal sealed record LocalBrowserRun(byte[] Build, Guid RequestId, string Commit, string BuildHash,
    IReadOnlyList<int> Widths, bool RequireWebGl, string? Script = null, string? ScriptHash = null, int CriteriaCount = 0,
    string? ProbeWorkingDirectory = null, bool ViteLaunch = false, bool Scaffold = false, string? CandidateDigest = null, bool VerifySetup = false);

internal sealed record LocalBrowserResult(byte[] Evidence)
{
    internal string Hash => Convert.ToHexStringLower(SHA256.HashData(Evidence));
}

internal static class LocalQaBrowser
{
    internal const int BrowserTimeoutSeconds = 45;

    // This exact, approved planning constraint opts a test into the brokered browser workspace.
    internal const string ExternalComputeConstraint = "Browser verification requires separate compute.";
    internal const string ImageRoot = "/usr/lib/csweet/toolchains/node-typescript";
    private const string Node = "/usr/local/bin/node";
    private const int MaximumEvidenceBytes = 4 * 1024 * 1024;
    internal static bool RequiresSeparateCompute(WorkItemPlanningSpecification planning) =>
        planning.Constraints?.Contains(ExternalComputeConstraint, StringComparer.Ordinal) == true;

    internal static async Task<LocalBrowserResult> ExecuteAsync(LocalBrowserRun run, CancellationToken token)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(Node) || !Directory.Exists(Path.Combine(ImageRoot, "browsers")))
            throw new InvalidOperationException("The assigned QA VM is missing its prepared Node or Chromium runtime. Repair the Office development image and retry QA.");

        var temporary = Directory.CreateTempSubdirectory("csweet-qa-browser-");
        try
        {
            var build = temporary.CreateSubdirectory(run.ViteLaunch ? "candidate" : "build").FullName;
            var evidence = temporary.CreateSubdirectory("evidence").FullName;
            await PrepareBrowserAsync(temporary, token);
            using (var archive = new ZipArchive(new MemoryStream(run.Build, writable: false), ZipArchiveMode.Read))
                archive.ExtractToDirectory(build);
            await WriteRunnerAsync("qa-local-browser.cjs", token);
            await WriteRunnerAsync("qa-request-policy.cjs", token);
            var runner = "qa-local-browser.cjs";
            if (run.ViteLaunch)
            {
                if (run.Script is not null || run.ProbeWorkingDirectory is not null)
                    throw new InvalidOperationException("Development launch uses only the fixed QA runner.");
                runner = "qa-vite-launch.cjs";
                await WriteRunnerAsync(runner, token);
            }
            else if (run.Script is not null)
            {
                runner = "qa-interactions.cjs";
                await WriteRunnerAsync(runner, token);
                await File.WriteAllTextAsync(Path.Combine(temporary.FullName, "test.cjs"), run.Script, token);
            }

            var args = JsonSerializer.Serialize(new
            {
                run.RequestId, sourceCommitSha = run.Commit, buildSha256 = run.BuildHash,
                viewportWidths = run.Widths, run.RequireWebGl, scriptSha256 = run.ScriptHash, run.CriteriaCount, run.Scaffold, run.CandidateDigest, run.VerifySetup
            }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            await RunAsync(temporary.FullName, runner, args, run.ProbeWorkingDirectory, token);
            using var packed = new MemoryStream();
            using (var archive = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
            {
                long total = 0;
                foreach (var path in Directory.EnumerateFiles(evidence).Order(StringComparer.Ordinal))
                {
                    var file = new FileInfo(path);
                    total += file.Length;
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || total > MaximumEvidenceBytes)
                        throw new InvalidOperationException("QA browser evidence exceeded 4 MiB or contained an unsupported link. Split the browser checks.");
                    archive.CreateEntryFromFile(path, file.Name, CompressionLevel.Fastest);
                }
            }
            return new(packed.ToArray());

            Task WriteRunnerAsync(string name, CancellationToken ct) => File.WriteAllTextAsync(
                Path.Combine(temporary.FullName, name), GameQaInteractionTesting.Resource(name), ct);
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    internal static async Task<T> ReadReportAsync<T>(ZipArchive archive, CancellationToken token)
    {
        var entry = archive.Entries.SingleOrDefault(item => item.FullName == "result.json");
        if (entry is null || entry.Length is < 1 or > 131072)
            throw new InvalidOperationException("Chromium evidence must contain one bounded result.json.");
        await using var stream = entry.Open();
        return await JsonSerializer.DeserializeAsync<T>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web), token)
            ?? throw new InvalidOperationException("The Chromium result is missing.");
    }

    private static async Task PrepareBrowserAsync(DirectoryInfo temporary, CancellationToken token)
    {
        var modules = temporary.CreateSubdirectory("node_modules").FullName;
        // Use the Office image's verified cache without npm or candidate dependencies.
        await ExtractPackageAsync(modules, "playwright",
            "0M+L3LAD8/nm554LOla9Ayx0j0tmFZ0FBcoQ7F1VuVHpM/XpiC8RcDzBQB8W5+hA8L22THxELzeF+2WcUzvcLg==", token);
        await ExtractPackageAsync(modules, "playwright-core",
            "wPYSwEBJY9GHraISXqyqtx0na0LpO3XEX7jNDhntbex7tzUS7kLnZsOlFruFJB4Hi/rhDMjXGqHewDZ68nYZVw==", token);
    }

    internal static async Task<bool> CheckLoopbackAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(Node) || !Directory.Exists(Path.Combine(ImageRoot, "browsers")))
            return false;
        var work = Directory.CreateTempSubdirectory("csweet-qa-check-");
        try
        {
            await PrepareBrowserAsync(work, ct);
            foreach (var file in new[] { "qa-local-browser.cjs", "qa-loopback-check.cjs" })
                await File.WriteAllTextAsync(Path.Combine(work.FullName, file), GameQaInteractionTesting.Resource(file), ct);
            await RunAsync(work.FullName, "qa-loopback-check.cjs", "", null, ct);
            return true;
        }
        finally { work.Delete(recursive: true); }
    }

    private static async Task ExtractPackageAsync(string modules, string package, string integrity, CancellationToken token)
    {
        var hash = Convert.FromBase64String(integrity);
        var hex = Convert.ToHexStringLower(hash);
        var file = Path.Combine(ImageRoot, "npm-cache", "_cacache", "content-v2", "sha512", hex[..2], hex[2..4], hex[4..]);
        if (!File.Exists(file))
            throw new InvalidOperationException($"The assigned QA VM is missing the prepared Playwright package {package}. Repair the Office development image and retry QA.");
        var bytes = await File.ReadAllBytesAsync(file, token);
        if (!SHA512.HashData(bytes).SequenceEqual(hash))
            throw new InvalidOperationException("The assigned QA VM's prepared Playwright package failed its integrity check.");
        var target = Path.Combine(modules, package);
        Directory.CreateDirectory(target);
        using var compressed = new GZipStream(new MemoryStream(bytes, writable: false), CompressionMode.Decompress);
        using var tar = new TarReader(compressed);
        while (await tar.GetNextEntryAsync(cancellationToken: token) is { } entry)
        {
            if (!entry.Name.StartsWith("package/", StringComparison.Ordinal) || entry.EntryType is not TarEntryType.RegularFile)
                throw new InvalidOperationException("The prepared Playwright package contains an unexpected entry.");
            var path = Path.GetFullPath(Path.Combine(target, entry.Name["package/".Length..]));
            if (!path.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidOperationException("The prepared Playwright package contains an invalid path.");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await entry.ExtractToFileAsync(path, overwrite: false, cancellationToken: token);
        }
    }

    private static async Task RunAsync(string directory, string runner, string args, string? probeWorkingDirectory, CancellationToken token)
    {
        using var process = new Process { StartInfo = new ProcessStartInfo(Node)
        {
            WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardError = true, RedirectStandardOutput = true
        } };
        process.StartInfo.ArgumentList.Add(Path.Combine(directory, runner));
        process.StartInfo.ArgumentList.Add(args);
        process.StartInfo.Environment.Clear();
        if (probeWorkingDirectory is not null) process.StartInfo.Environment["CSWEET_QA_PROBE_CWD"] = probeWorkingDirectory;
        process.StartInfo.Environment["PATH"] = "/usr/local/bin:/usr/bin:/bin";
        process.StartInfo.Environment["HOME"] = directory;
        process.StartInfo.Environment["TMPDIR"] = directory;
        process.StartInfo.Environment["PLAYWRIGHT_BROWSERS_PATH"] = Path.Combine(ImageRoot, "browsers");
        process.StartInfo.Environment["CSWEET_QA_LOCAL_BROWSER"] = "1";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        var timeout = runner == "qa-vite-launch.cjs" ? 180 : BrowserTimeoutSeconds;
        if (runner == "qa-vite-launch.cjs")
            foreach (var key in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY" })
                if (Environment.GetEnvironmentVariable(key) is { } value) process.StartInfo.Environment[key] = value;
        deadline.CancelAfter(TimeSpan.FromSeconds(timeout));
        process.Start();
        var stderr = DrainAsync(process.StandardError, deadline.Token);
        var stdout = DrainAsync(process.StandardOutput, deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            await Task.WhenAll(stderr, stdout);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            await ((Task)Task.WhenAll(stderr, stdout)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException($"Chromium did not finish in the assigned QA VM within {timeout} seconds.");
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Chromium could not complete in the assigned QA VM: {await stderr}");
    }

    private static async Task<string> DrainAsync(StreamReader reader, CancellationToken token)
    {
        var buffer = new char[1024];
        var excerpt = new System.Text.StringBuilder();
        while (await reader.ReadAsync(buffer.AsMemory(), token) is var length && length > 0)
            if (excerpt.Length < 2000) excerpt.Append(buffer, 0, Math.Min(length, 2000 - excerpt.Length));
        return excerpt.ToString().Trim();
    }
}
