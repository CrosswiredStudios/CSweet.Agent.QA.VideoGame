using System.Text;
using CSweet.Agent.SDK;

namespace CSweet.Agent.QA.VideoGame;

internal sealed record QaScenarioAssessment(string Note, IReadOnlyList<string> Blockers)
{
    internal const string VerdictGuidance =
        "Report failed scenario checks, changed assertions, and verified build mismatches as findings. " +
        "Record timing-dependent differences between passing runs in the summary. Use evidence indexes within the trace that emitted them. " +
        "Judge whether each check measures its criterion and whether the written record contradicts the evidence.";

    internal static QaScenarioAssessment Review(ScenarioCapture run, string sourceRoot)
        => Review(run, GameQaInteractionTesting.ScenarioRecords(sourceRoot));

    internal static QaScenarioAssessment Review(ScenarioCapture run, IReadOnlyList<(string Path, ScenarioCapture Capture)> records)
    {
        var note = new StringBuilder("Shared browser scenario run on this exact build:\n")
            .Append(BrowserScenarios.Summarize(run, 3500));
        var blockers = new List<string>();
        if (!run.Valid || !run.Passed || run.Scenarios.Any(s => !s.Passed || s.Checks.Any(c => !c.Passed)))
            blockers.Add("The independent browser scenario has failed checks or invalid evidence. " + BrowserScenarios.Summarize(run, 1400));

        if (records.Count == 0)
            note.Append("\nNo observation record in this source has a generated csweet:observed section. Review any required written record against the live evidence.");
        foreach (var (path, recorded) in records)
        {
            if (IsDigest(run.Build) && IsDigest(recorded.Build) &&
                !string.Equals(run.Build, recorded.Build, StringComparison.OrdinalIgnoreCase))
                blockers.Add($"Record {path} was generated for build content SHA-256 {recorded.Build}; the independently tested contents hash to {run.Build}.");
            else if (!IsDigest(run.Build) || !IsDigest(recorded.Build))
                note.Append($"\nRecord {path}: a comparable build-content digest is unavailable.");

            // An assertion's required value, comparator, criterion, and verdict are part of its
            // contract. Observed values and event indexes belong to the particular run that produced them.
            var changed = BrowserScenarios.Compare(ContractOnly(run), ContractOnly(recorded), 6);
            foreach (var difference in changed)
                blockers.Add($"Record {path} disagrees with the independent scenario contract: {difference}");
            if (changed.Count == 0 && run.Passed && recorded.Passed &&
                BrowserScenarios.Compare(run, recorded, 1).Count > 0)
                note.Append($"\nRecord {path}: passing runs satisfy the same assertions. Observed values or event traces vary by run.");
        }
        var observation = note.Length <= 5400 ? note.ToString() : note.ToString(0, 5400);
        return new(observation, blockers);
    }

    private static bool IsDigest(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static ScenarioCapture ContractOnly(ScenarioCapture capture) => capture with
    {
        Scenarios = capture.Scenarios.Select(scenario => scenario with
        {
            Events = [], EventsTruncated = null,
            Checks = scenario.Checks.Select(check => check with
            {
                Expected = System.Text.Json.JsonSerializer.SerializeToElement(new { check.Expected, check.Comparison, check.Criterion }),
                Observed = null, Evidence = []
            }).ToArray()
        }).ToArray()
    };
}
