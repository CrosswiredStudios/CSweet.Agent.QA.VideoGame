using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;
using CrosswiredStudios.VideoGame.AgentKit;

namespace CSweet.Agent.QA.VideoGame;

internal sealed record GameQaComment(string Body, string ShortBody)
{
    internal static GameQaComment FromReport(GameQaOutcome report, bool needsDecision)
    {
        var verdict = needsDecision ? "needs a decision" : report.Passed ? "passed" : "failed";
        var headline = $"Independent QA {verdict} for `{report.SourceCommitSha[..12]}`.";
        var detail = needsDecision ? GameQaExecution.DecisionGap(report.Criteria.First(x => x.Unverifiable))
            : report.Passed ? report.Criteria.FirstOrDefault()?.Criterion ?? ""
            : report.Findings.FirstOrDefault() ?? report.Criteria.FirstOrDefault(x => !x.Satisfied)?.Criterion ?? report.Summary;
        detail = GameQaExecution.Excerpt(detail, 220);
        var coverage = $"{report.Criteria.Count(x => x.Satisfied)}/{report.Criteria.Count} criteria met.";
        var body = $"{headline} {coverage} {detail}\nSee the QA report for validation evidence.";
        return new(body, $"QA {verdict}. See the QA report.");
    }

    internal static async Task<WorkExecutionOutcomeV1> PublishAsync(WorkExecutionAssignment assignment,
        GameQaReceipt receipt, string stateKey, AgentRuntimeContext context, CancellationToken token)
    {
        var outcome = receipt.Outcome!;
        if (receipt.PendingComment is not { } comment) return outcome;
        var request = new CommentOnWorkItemRequest(assignment.BoardId, assignment.TaskItemId, comment.Body,
            $"game-qa:{assignment.AttemptId:N}:evidence");
        var posted = await context.Platform.Work.TryCommentAsync(request, token);
        if (posted.BodyTooLong)
        {
            posted = await context.Platform.Work.TryCommentAsync(request with { Body = comment.ShortBody }, token);
            if (posted.BodyTooLong)
                outcome = outcome with { Diagnostics = [.. outcome.Diagnostics,
                    "The ticket rejected both QA comment lengths. The full verdict and evidence are in the QA report."] };
        }
        if (!posted.BodyTooLong && posted.Error is { } error) throw error;
        var saved = await new RevisionSafeProjectState(context.Platform).MergeAsync<GameQaReceipt>(stateKey,
            "video-game.qa-code-receipt.v1", 1, current => current is { PendingComment: null, Outcome: not null }
                ? current : receipt with { Outcome = outcome, PendingComment = null },
            new Dictionary<string, string>(), $"{stateKey}:discussion", token);
        return saved.Payload.Outcome!;
    }
}
