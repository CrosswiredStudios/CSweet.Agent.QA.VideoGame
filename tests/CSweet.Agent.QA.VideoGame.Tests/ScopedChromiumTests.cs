using System.Diagnostics;
using CSweet.Agent.SDK;

namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class ScopedChromiumTests
{
    private sealed class ChromiumFactAttribute : FactAttribute
    {
        public ChromiumFactAttribute()
        {
            if (!File.Exists(Environment.GetEnvironmentVariable("CHROMIUM_PATH")) ||
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CSWEET_QA_PLAYWRIGHT")))
                Skip = "Set CHROMIUM_PATH and CSWEET_QA_PLAYWRIGHT (Playwright package path) for the real browser check.";
        }
    }

    [ChromiumFact]
    public async Task Generated_record_and_independent_browser_use_the_same_entry_and_digest()
    {
        var root = Directory.CreateTempSubdirectory("qa-browser-scopes-").FullName;
        var site = Directory.CreateDirectory(Path.Combine(root, "site")).FullName;
        static string Page(string id, int count) => $$$"""
            <!doctype html><title>{{{id}}}</title><script>
            window.csweetScenarios = { run() {
              const events = Array.from({length: {{{count}}}}, (_,i) => ({type:'tick',data:{value:i}}));
              return {contract:1,scenarios:[{id:document.title, events,
                checks:events.map((e,i) => ({name:'step '+i,criterion:0,expected:i,observed:e.data.value,evidence:[i]}))}]};
            }};
            </script>
            """;
        async Task NodeAsync(string directory, params string[] arguments)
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
        try
        {
            Directory.CreateDirectory(Path.Combine(site, ".csweet"));
            Directory.CreateDirectory(Path.Combine(site, "fixture"));
            File.WriteAllText(Path.Combine(site, "index.html"), Page("shell", 8));
            File.WriteAllText(Path.Combine(site, "fixture", "index.html"), Page("fixture-passing", 4));
            File.WriteAllText(Path.Combine(site, "observations.md"), "Generated fixture observations.");
            File.WriteAllText(Path.Combine(site, BrowserScenarios.RunnerPath), BrowserScenarios.RunnerScript);
            await NodeAsync(site, BrowserScenarios.RunnerPath, "fixture", "--record", "observations.md");
            var plan = QaScenarioPlan.Create(root, true);
            File.WriteAllText(Path.Combine(root, "test.cjs"), plan.Script);
            File.WriteAllText(Path.Combine(root, "qa-local-browser.cjs"), GameQaInteractionTesting.Resource("qa-local-browser.cjs"));
            File.WriteAllText(Path.Combine(root, "probe.cjs"), """
                const fs = require('node:fs');
                const {serverFor} = require('./qa-local-browser.cjs');
                const {chromium} = require(process.env.CSWEET_QA_PLAYWRIGHT);
                (async () => {
                  const server = serverFor(fs.realpathSync('./site'));
                  const browser = await chromium.launch({headless:true,executablePath:process.env.CHROMIUM_PATH});
                  try {
                    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
                    const origin = 'http://127.0.0.1:' + server.address().port;
                    const page = await browser.newPage();
                    const Script = Object.getPrototypeOf(async () => {}).constructor;
                    const run = new Script('page','context','origin','check','attach',fs.readFileSync('test.cjs','utf8'));
                    const check = (name, pass, why) => { if (!pass) throw Error(name + ' ' + why); };
                    await run(page,page.context(),origin,check,async (name,value) => fs.writeFileSync(name+'.json',JSON.stringify(value)));
                  } finally { server.close(); await browser.close(); }
                })().catch(err => {console.error(err); process.exitCode=1;});
                """);
            await NodeAsync(root, "probe.cjs");
            var result = plan.Review(File.ReadAllText(Path.Combine(root, "scenarios.json")));
            Assert.Empty(result.Blockers);
            Assert.Contains("shell", result.Note);
            Assert.Contains("fixture-passing", result.Note);
        }
        finally { Directory.Delete(root, true); }
    }
}
