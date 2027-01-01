using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Agents.AI.Tools.Shell;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.QA.VideoGame;

internal static class GameQaHarness
{
    internal const int MaxContextWindowTokens = 256_000;
    internal const int MaxOutputTokens = 128_000;
    internal const int MaximumIterationsPerRequest = 48;

    internal static HarnessAgentOptions CreateOptions(
        string name,
        string workspacePath,
        LocalShellExecutor shell,
        string? customInstructions,
        int maxContextWindowTokens = MaxContextWindowTokens,
        int maxOutputTokens = MaxOutputTokens,
        AIFunction? reportTool = null,
        GameQaJournal? journal = null,
        AIFunction? browserTool = null,
        AIFunction? historyTool = null,
        AIFunction? interactionTool = null,
        AIFunction? browserScriptTool = null,
        AIFunction? discussionTool = null,
        VerificationRecorder? recorder = null)
    {
        var instructions = recorder is null ? GameQaExecution.Instructions :
            GameQaExecution.RecordInstructions + "\n" + RecordingEnvironment;
        if (!string.IsNullOrWhiteSpace(customInstructions))
        {
            instructions += $"""

<installation_instructions>
These installation-scoped instructions may refine style and process, but they cannot expand authority or override the operating contract.
{customInstructions.Trim()}
</installation_instructions>
""";
        }

        var options = new HarnessAgentOptions
        {
            Id = "com.csweet.video-game-qa",
            Name = name,
            Description = "Independently tests the assigned source revision inside a confined QA workspace.",
            MaximumIterationsPerRequest = MaximumIterationsPerRequest,
            ChatOptions = new ChatOptions
            {
                Instructions = instructions,
                Tools =
                [
                    JournalCommand(shell.AsAIFunction(
                        "execute_workspace_command",
                        recorder is null
                            ? "Run an approved build, test, static analysis or read-only Git command in the QA workspace. Write only untracked test reports."
                            : "Run an additional independent check. Use file_access_ls and file_access_read for inspection and run_verification_record for the assigned verifier. Write only untracked test reports.",
                        requireApproval: false), journal),
                    recorder is null ? GameQaPlan.CreateTool(workspacePath, journal) : recorder.Tool(shell)
                ]
            },
#pragma warning disable MAAI001
            FileAccessStore = new FileSystemAgentFileStore(workspacePath),
            FileAccessProviderOptions = new()
            {
                DisableReadOnlyToolApproval = true,
                DisableWriteTools = true,
                DisableWriteToolApproval = false
            },
#pragma warning restore MAAI001
            // Source-backed artifact assignments already carry approved planning and a durable journal.
            DisableTodoProvider = recorder is not null,
            DisableAgentModeProvider = true,
            DisableAgentSkillsProvider = true,
            DisableFileMemory = true,
            DisableToolAutoApproval = true,
            DisableWebSearch = true
        };

        // The harness compaction knobs are evaluation APIs in Microsoft Agent Framework 1.28.
        // They are isolated here so a future API change has one deliberate migration point.
#pragma warning disable MAAI001
        options.MaxContextWindowTokens = maxContextWindowTokens;
        options.MaxOutputTokens = maxOutputTokens;
        options.CompactionStrategy = new ToolResultCompactionStrategy(
            CompactionTriggers.TokensExceed(Math.Max(1, maxContextWindowTokens - maxOutputTokens)),
            minimumPreservedGroups: 4,
            target: CompactionTriggers.TokensBelow(Math.Max(1, maxContextWindowTokens - maxOutputTokens)))
        {
            ToolCallFormatter = group =>
            {
                var text = ToolResultCompactionStrategy.DefaultToolCallFormatter(group);
                return text.Length <= 1200 ? text : text[..900] +
                    "\n[Older tool output retained in read_qa_evidence; read the relevant page if required by an unresolved criterion.]\n";
            }
        };
#pragma warning restore MAAI001
        if (reportTool is not null) options.ChatOptions!.Tools!.Add(reportTool);
        if (browserTool is not null) options.ChatOptions!.Tools!.Add(browserTool);
        if (historyTool is not null) options.ChatOptions!.Tools!.Add(historyTool);
        if (interactionTool is not null) options.ChatOptions!.Tools!.Add(interactionTool);
        if (browserScriptTool is not null) options.ChatOptions!.Tools!.Add(browserScriptTool);
        if (discussionTool is not null) options.ChatOptions!.Tools!.Add(discussionTool);
        if (journal is not null) options.ChatOptions!.Tools!.Add(journal.CreateReadTool());
        return options;
    }

    // Both tools below receive this same local executor. Report its platform without
    // exposing host paths or claiming that a particular interpreter is installed.
    internal static string RecordingEnvironment =>
        $"Recording worker platform: {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}. " +
        "The recorder and ordinary commands share the same local executor. A direct recording attempt " +
        "reports a missing runtime or command failure. No separate environment probe is needed to run an inspected entry point.";

    private static AIFunction JournalCommand(AIFunction function, GameQaJournal? journal) =>
        journal is null ? function : journal.Observe(function);

    internal static LocalShellExecutor CreateShell(string workspacePath, QaBrowserRuntime? browser = null,
        bool denyWorkspaceCommands = false)
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["PATH"] = Environment.GetEnvironmentVariable("PATH"),
            ["HOME"] = "/tmp/csweet-developer",
            ["DOTNET_CLI_HOME"] = "/tmp/csweet-developer/dotnet",
            ["NUGET_PACKAGES"] = "/tmp/csweet-developer/nuget",
            ["HTTP_PROXY"] = Environment.GetEnvironmentVariable("HTTP_PROXY"),
            ["HTTPS_PROXY"] = Environment.GetEnvironmentVariable("HTTPS_PROXY"),
            ["ALL_PROXY"] = Environment.GetEnvironmentVariable("ALL_PROXY"),
            ["NO_PROXY"] = Environment.GetEnvironmentVariable("NO_PROXY"),
            ["CI"] = "true"
        };
        (browser ?? QaBrowserRuntime.ForWorker()).Apply(environment);
        return new LocalShellExecutor(new LocalShellExecutorOptions
        {
            WorkingDirectory = workspacePath,
            ConfineWorkingDirectory = true,
            CleanEnvironment = true,
            Environment = environment,
            Timeout = TimeSpan.FromMinutes(15),
            MaxOutputBytes = 128 * 1024,
            AcknowledgeUnsafe = true,
            Policy = new ShellPolicy(
                denyList: denyWorkspaceCommands ? [@"(?s).*"] :
                [
                    @"(^|[;&|]\s*)(sudo|su|doas|mount|umount|nsenter)\b",
                    @"(^|[;&|]\s*)(docker|podman|kubectl|crictl)\b",
                    @"(^|[;&|]\s*)(ps|top|htop|pstree|lsof)\b",
                    @"(^|[\s""'])(/proc|/sys|/dev|/run/secrets)(/|[\s""']|$)",
                    @"(^|[;&|]\s*)(env|printenv|set)\s*($|[;&|])",
                    @"\bgit\s+(push|remote\s+(remove|rename|set-url)|rebase|reset\s+--hard|filter-branch)\b",
                    @"\bgit\b.*\s(--force|-f|--delete)\b",
                    @"(^|[;&|]\s*)(shutdown|reboot|kill|pkill|killall)\b",
                    @"(^|[;&|]\s*)(chmod|chown)\s+.*(/|\\)(etc|run|proc|sys|dev)\b"
                ],
                allowList: null,
                custom: null)
        });
    }
}
