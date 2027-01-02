using CrosswiredStudios.VideoGame.AgentKit;
using CSweet.Agent.SDK;

namespace CSweet.Agent.QA.VideoGame;

public sealed partial class SpecialistAgent : VideoGameSpecialistAgentBase
{
    private readonly Func<LocalBrowserRun, CancellationToken, Task<LocalBrowserResult>> runLocalBrowser;
    private readonly Func<QaBrowserRuntime>? browserRuntime;
    private readonly bool denyWorkspaceCommands;
    public SpecialistAgent() : this(LocalQaBrowser.ExecuteAsync, QaBrowserRuntime.ForWorker) { }
    internal SpecialistAgent(Func<LocalBrowserRun, CancellationToken, Task<LocalBrowserResult>> runLocalBrowser,
        Func<QaBrowserRuntime>? browserRuntime = null, bool denyWorkspaceCommands = false)
    {
        this.runLocalBrowser = runLocalBrowser;
        this.browserRuntime = browserRuntime;
        this.denyWorkspaceCommands = denyWorkspaceCommands;
    }

    internal const int DefaultContextWindowTokens = 256_000;
    internal const int DefaultOutputTokens = 128_000;
    private const int MinimumOutputTokens = 1_000;
    public override string AgentId => "com.csweet.video-game-qa";
    public override string Version => "5.20.5";
    protected override AgentConfigurationBuilder Configure(AgentConfigurationBuilder builder) =>
        base.Configure(builder)
            .Number("maxContextWindowTokens", "Maximum context-window tokens", required: true,
                description: "Planning ceiling for QA model requests; set this no higher than the selected model's real context window.",
                minimum: 16_000, step: 1_000,
                defaultValue: DefaultContextWindowTokens)
            .Number("maxOutputTokens", "Maximum output tokens", required: true,
                description: "Maximum response budget including reasoning; exact-source evaluation uses at most 8192 output tokens, while compact aggregate reporting may use up to 32768 within this configured ceiling. Set this within the selected model and provider's supported limits.",
                minimum: MinimumOutputTokens, step: 1_000,
                defaultValue: DefaultOutputTokens,
                lessThanFieldKey: "maxContextWindowTokens");

    internal static int ResolveOutputTokens(AgentSettings settings)
    {
        var contextWindow = Math.Max(settings.GetInt32("maxContextWindowTokens", DefaultContextWindowTokens),
            MinimumOutputTokens + 1);
        var output = Math.Max(settings.GetInt32("maxOutputTokens", DefaultOutputTokens),
            MinimumOutputTokens);
        return Math.Min(output, contextWindow - 1);
    }

    internal static int ResolveContextWindowTokens(AgentSettings settings) =>
        Math.Max(settings.GetInt32("maxContextWindowTokens", DefaultContextWindowTokens),
            MinimumOutputTokens + 1);
    protected override string RoleKey => "game-quality-assurance";
    protected override string ArtifactTypeKey => "video-game.qa-evaluation-plan.v1";
    protected override string RolePrompt => "Own risk-based test strategy, exact build execution, reproducible defects, regression, compatibility, accessibility checks, and validation evidence. Never accept an untested or stale build. " +
        "The current run_scenario_contract tool checks the deployed root and separately runs generated observation records on their declared deployed subdirectories. " +
        "When investigating earlier evidence, distinguish what ran then from what a fresh check can verify. Advice is not a new test result.";
}
