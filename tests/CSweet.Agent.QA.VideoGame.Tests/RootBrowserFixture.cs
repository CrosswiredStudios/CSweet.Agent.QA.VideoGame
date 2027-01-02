using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace CSweet.Agent.QA.VideoGame.Tests;

// Only the fixed synthetic fixture runs locally. No model-authored code is executed on the host.
internal static class RootBrowserFixture
{
    // Captured tool selection from the synthetic site trial, with local call identifiers.
    internal static JsonElement Inspection(bool planning) => JsonSerializer.SerializeToElement(new
    {
        role = "assistant",
        contents = new object[]
        {
            new { kind = "function_call", callId = "list", name = "file_access_ls", arguments = new { } },
            planning ? new { kind = "function_call", callId = "plan", name = "todos_add",
                arguments = new { todos = new[]
                {
                    new { title = "Inspect snapshot files", description = "List root and read index.html / main.js if present" },
                    new { title = "Run web build smoke at 1280", description = "test_web_build buildDirectory '.' viewportWidths [1280] requireWebGl false" },
                    new { title = "Run live interaction for criterion 0", description = "Visible canvas, first pixel (0,128,0), no console errors, no other-origin requests" },
                    new { title = "Submit QA report", description = "Use observed evidence only" }
                } } }
            : new { kind = "function_call", callId = "inspect", name = "execute_workspace_command",
                arguments = new { command = "ls -la; echo ---; cat index.html 2>/dev/null; echo ---; ls -la *.js *.html 2>/dev/null; wc -c * 2>/dev/null | head -20" } }
        }
    });

    internal const string Criterion = "Serve index.html directly from the repository root. Chromium shows a visible canvas " +
        "with a green first pixel (0,128,0), no console errors and no requests to other origins. No build or install step.";
    internal const string Page = """
        <!doctype html><link rel="icon" href="data:,"><canvas></canvas><script type="module" src="./main.js"></script>
        """;
    internal const string Module = """
        const ctx = document.querySelector('canvas').getContext('2d');
        ctx.fillStyle = 'green';
        ctx.fillRect(0,0,10,10);
        """;
    internal const string Probe = """
        const errors = [], external = [];
        page.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });
        page.on('request', r => { if (new URL(r.url()).origin !== origin) external.push(r.url()); });
        await page.goto(origin);
        const canvas = page.locator('canvas');
        const visible = await canvas.isVisible();
        const rgb = await canvas.evaluate(c => Array.from(c.getContext('2d').getImageData(0,0,1,1).data).slice(0,3));
        check('visible green canvas', visible && rgb.join() === '0,128,0', JSON.stringify({visible,rgb}), {criterion:0});
        check('console and network', !errors.length && !external.length, JSON.stringify({errors,external}), {criterion:0});
        """;

    internal const string DelayedModule = Module + """

        document.addEventListener('keydown', event => {
          if (event.key === 'Enter' && event.isTrusted) setTimeout(() => {
            ctx.fillStyle = 'blue';
            ctx.fillRect(0,0,10,10);
          }, 28000);
        }, { once:true });
        """;
    internal const string DelayedProbe = Probe + """

        await page.keyboard.press('Enter');
        const start = Date.now();
        await page.waitForTimeout(28100);
        const after = await canvas.evaluate(c => Array.from(c.getContext('2d').getImageData(0,0,1,1).data).slice(0,3));
        const elapsedMs = Date.now() - start;
        check('delayed blue response', elapsedMs >= 28000 && after.join() === '0,0,255', JSON.stringify({after,elapsedMs}), {criterion:0});
        check('full journey console and network', !errors.length && !external.length, JSON.stringify({errors,external}), {criterion:0});
        """;

    internal static async Task NodeAsync(string directory, params string[] arguments)
    {
        var start = new ProcessStartInfo("node") { WorkingDirectory = directory, UseShellExecute = false,
            RedirectStandardError = true, CreateNoWindow = true };
        foreach (var value in arguments) start.ArgumentList.Add(value);
        using var node = Process.Start(start)!;
        var errors = node.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await node.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { node.Kill(true); throw; }
        Assert.True(node.ExitCode == 0, await errors);
    }

    internal static async Task VerifySiteAsync(ZipArchive zip)
    {
        var dir = Directory.CreateTempSubdirectory("qa-server-");
        try
        {
            zip.ExtractToDirectory(dir.CreateSubdirectory("build").FullName);
            const string runner = "qa-local-browser.cjs";
            File.WriteAllText(Path.Combine(dir.FullName, runner), GameQaInteractionTesting.Resource(runner));
            await NodeAsync(dir.FullName, "-e", """
                const assert = require('node:assert/strict');
                const server = require('./qa-local-browser.cjs').serverFor('./build');
                server.listen(0, '127.0.0.1', async () => {
                  try {
                    const url = 'http://127.0.0.1:' + server.address().port;
                    const response = await fetch(url);
                    assert.equal(response.status, 200);
                    assert.equal(await response.text(), require('node:fs').readFileSync('./build/index.html','utf8'));
                    assert.equal((await fetch(url + '/..%2fqa-local-browser.cjs')).status, 404);
                  } finally { server.close(); }
                });
                """);
        }
        finally { dir.Delete(true); }
    }

    internal static async Task<LocalBrowserResult> RunAsync(LocalBrowserRun run, CancellationToken ct)
    {
        if (run.Script is not null) Assert.Contains(run.Script, new[] { Probe, DelayedProbe });
        var dir = Directory.CreateTempSubdirectory("qa-root-check-");
        try
        {
            using (var zip = new ZipArchive(new MemoryStream(run.Build)))
                zip.ExtractToDirectory(dir.CreateSubdirectory("build").FullName);
            var evidence = dir.CreateSubdirectory("evidence");
            foreach (var name in new[] { "qa-local-browser.cjs", "qa-interactions.cjs", "qa-request-policy.cjs" })
                await File.WriteAllTextAsync(Path.Combine(dir.FullName, name), GameQaInteractionTesting.Resource(name), ct);
            if (run.Script != null) await File.WriteAllTextAsync(Path.Combine(dir.FullName, "test.cjs"), run.Script, ct);

            // Supply the workstation browser in place of the Office image's Playwright cache.
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "browser.cjs"), """
                const {chromium} = require('playwright');
                const launch = chromium.launch.bind(chromium);
                chromium.launch = options => launch({...options, executablePath:process.env.CHROMIUM_PATH});
                """, ct);
            var start = new ProcessStartInfo("node")
            {
                WorkingDirectory = dir.FullName, UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
            };
            start.Environment["NODE_PATH"] = Path.GetDirectoryName(Environment.GetEnvironmentVariable("CSWEET_QA_PLAYWRIGHT"));
            start.Environment["CSWEET_QA_LOCAL_BROWSER"] = "1";
            start.ArgumentList.Add("--require");
            start.ArgumentList.Add("./browser.cjs");
            start.ArgumentList.Add(run.Script is null ? "qa-local-browser.cjs" : "qa-interactions.cjs");
            start.ArgumentList.Add(JsonSerializer.Serialize(new
            {
                run.RequestId, sourceCommitSha = run.Commit, buildSha256 = run.BuildHash, viewportWidths = run.Widths,
                run.RequireWebGl, scriptSha256 = run.ScriptHash, run.CriteriaCount
            }, JsonSerializerOptions.Web));
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(LocalQaBrowser.BrowserTimeoutSeconds));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { if (!process.HasExited) process.Kill(true); throw; }
            Assert.True(process.ExitCode == 0, await errors);
            using var output = new MemoryStream();
            ZipFile.CreateFromDirectory(evidence.FullName, output);
            return new(output.ToArray());
        }
        finally { dir.Delete(true); }
    }
}
