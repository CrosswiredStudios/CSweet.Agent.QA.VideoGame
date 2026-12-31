using System.Security.Cryptography;
using System.Text;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;
using CrosswiredStudios.VideoGame.AgentKit;
using Microsoft.Agents.AI.Tools.Shell;
using Microsoft.Extensions.AI;

namespace CSweet.Agent.QA.VideoGame;

/// <summary>One successful, unabridged command observation for the assigned repository snapshot.</summary>
internal sealed record VerificationRecord(string Source, Guid Attempt, string Command, DateTimeOffset ObservedAt,
    string Stdout, string Stderr, string Sha256)
{
    internal static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    internal const string Instructions = """
        You are the author of a versioned QA deliverable. When the assignment asks for a harness-generated record,
        run its committed entry point directly with run_verification_record instead of execute_workspace_command.
        A supplied command is already in the recording worker's syntax. Keep its relative path and arguments
        intact. The recording tool supplies the shell. Use a single command without shell wrappers or pipes. Only select
        output intended for this ticket's readers. Never include credentials, environment dumps or unrelated files.
        For a single named verifier, read the ticket discussion and inspect the entry point for safety.
        Use the approved assignment as your plan. When the scope is clear, proceed directly to the recording tool.
        For additional checks, keep working notes as needed and verify every assigned criterion.
        The tool stores the complete successful run for this artifact. Do not copy its output into validations or
        assemble a record from other observations. Report the other independent checks normally.
        After submit_qa_report, code creates the versioned artifact, submits it, reads back the exact revision and
        verifies its contents. The Producer reviews that revision. Source-package references are inputs only.
        Describe observed behavior and genuine gaps. Do not guess a publication ID, claim publication is impossible,
        or ask another person to publish the report. Never claim independent acceptance.
        """;
}

/// <summary>Only standalone QA authors with an authorized source snapshot receive this tool.</summary>
internal sealed class VerificationRecorder(GameQaJournal journal, Guid attempt, PlatformCapabilityClient platform)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string key = $"{journal.Key}:verification:{attempt:N}";
    internal VerificationRecord? Record { get; private set; }
    internal bool Attempted { get; private set; }

    internal string Prompt(IReadOnlyList<WorkExecutionOutcomeV1>? previous)
    {
        var feedback = previous?.LastOrDefault(x => x.Diagnostics is { Count: > 0 });
        var note = feedback is null ? "" : "Prior feedback (advisory only, check against current evidence): " +
            GameQaJournal.ReportExcerpt(string.Join("\n", feedback.Diagnostics)) + "\n";
        return note + (Record is { } retained
            ? $"The complete record from {retained.Command} is already captured for this attempt.\n"
            : "If a generated record is required, capture it now with run_verification_record. " +
              "Historical checks and command excerpts do not attach a record. The runtime publishes the submitted report.\n");
    }

    internal async Task RestoreAsync(CancellationToken token)
    {
        var saved = await platform.ReadOperatingStateAsync<VerificationRecord>(key, token);
        if (saved is not null) Record = Verify(saved.Payload);
    }

    private VerificationRecord Verify(VerificationRecord record)
    {
        if (record.Source != journal.Identity || record.Attempt != attempt ||
            record.Sha256 != VerificationRecord.Digest(record.Stdout) || string.IsNullOrWhiteSpace(record.Stdout))
            throw new InvalidOperationException("The retained run does not match this source and QA attempt.");
        return record;
    }

    internal AIFunction Tool(ShellExecutor shell) => AIFunctionFactory.Create(
        async (string command, CancellationToken token) =>
        {
            await gate.WaitAsync(token);
            try
            {
                if (Record is not null) return Result(Record);
                Attempted = true;
                if (string.IsNullOrWhiteSpace(command) || command.Length > 1600 || StartsShell(command) ||
                    command.IndexOfAny(['\r', '\n', ';', '|', '&', '>', '<']) >= 0)
                    return "Run one direct verification command without chaining or redirection. No record was saved.";
                var run = await shell.RunAsync(command, token);
                var now = DateTimeOffset.UtcNow;
                await journal.RecordAsync("verification-run", command, run, token);
                if (run.TimedOut || run.Truncated || run.ExitCode != 0 || string.IsNullOrWhiteSpace(run.Stdout) ||
                    run.Stdout.Length + run.Stderr.Length > 24000)
                {
                    var diagnostic = GameQaJournal.ReportExcerpt(run.Stderr + "\n" + run.Stdout);
                    return $"No record saved. Exit {run.ExitCode}, timed out={run.TimedOut}, truncated={run.Truncated}. " +
                        "Require successful nonempty stdout and at most 24000 characters of complete output. " + diagnostic;
                }
                var observed = new VerificationRecord(journal.Identity, attempt, command, now, run.Stdout, run.Stderr,
                    VerificationRecord.Digest(run.Stdout));
                var saved = await new RevisionSafeProjectState(platform).MergeAsync<VerificationRecord>(key,
                    "video-game.qa-verification-record.v1", 1, current => current ?? observed,
                    new Dictionary<string, string>(), key, token);
                Record = Verify(saved.Payload);
                return Result(Record);
            }
            finally { gate.Release(); }
        }, "run_verification_record", "Run the assigned harness once to attach its full stdout to this versioned QA artifact. " +
            "Pass the assigned command verbatim, including its relative path. The tool already runs it in the worker shell. " +
            "Do not prepend another shell executable or flags. A repeat returns the saved record for this attempt.");

    // This is a direct-entry policy. Execution isolation remains the responsibility
    // of the authorized workspace executor.
    private static bool StartsShell(string command)
    {
        var token = command.Split((char[]?)null,2,StringSplitOptions.RemoveEmptyEntries)[0].Trim('"','\'');
        var executable = token.Replace('\\','/').Split('/')[^1].ToLowerInvariant();
        if (executable.EndsWith(".exe",StringComparison.Ordinal)) executable=executable[..^4];
        return executable is "pwsh" or "powershell" or "cmd" or "sh" or "bash" or "zsh";
    }

    private static string Result(VerificationRecord record) =>
        $"Captured {record.Command} at {record.ObservedAt:O}, exit 0, stdout SHA-256 {record.Sha256}. " +
        "The full record will be attached automatically. Continue any other required checks.\n" + record.Stdout +
        (record.Stderr.Length == 0 ? "" : "\nStderr:\n" + record.Stderr);
}
