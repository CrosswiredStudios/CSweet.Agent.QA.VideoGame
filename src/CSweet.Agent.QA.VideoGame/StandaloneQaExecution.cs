using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;
using CrosswiredStudios.VideoGame.AgentKit;

namespace CSweet.Agent.QA.VideoGame;

public sealed partial class SpecialistAgent
{
    internal static async Task<GameQaReceipt> SaveStandaloneQaReceiptAsync(WorkExecutionAssignment assignment,
        WorkExecutionInputV1 input, GameQaOutcome outcome, string stateKey, AgentRuntimeContext context, CancellationToken token)
    {
        GameQaExecution.ValidateOutcome(outcome, outcome.SourceCommitSha);
        GameQaExecution.ValidateCriterionCoverage(outcome, input.Planning!.AcceptanceCriteria);
        var store = new RevisionSafeProjectState(context.Platform);
        var saved = await store.MergeAsync<GameQaReceipt>(stateKey, "video-game.qa-code-receipt.v1", 1,
            current => current ?? new(null, outcome), new Dictionary<string, string>(), $"{stateKey}:executed", token);
        if (saved.Payload.Outcome is not null) return saved.Payload;
        // Persist the observed report before external artifact writes. Lost replies reuse exactly this evidence.
        var report = saved.Payload.ValidatedReport
            ?? throw new InvalidOperationException("The durable QA execution report is unavailable.");
        var final = await CompleteStandaloneQaAsync(assignment, input, report, context, token);
        var finalized = await store.MergeAsync<GameQaReceipt>(stateKey, "video-game.qa-code-receipt.v1", 1,
            current => current?.Outcome is not null ? current : new(final, report,
                GameQaComment.FromReport(report, GameQaExecution.RequiresDecision(report))),
            new Dictionary<string, string>(), $"{stateKey}:completed", token);
        return finalized.Payload;
    }
    internal static async Task<WorkExecutionOutcomeV1> CompleteStandaloneQaAsync(WorkExecutionAssignment assignment,
        WorkExecutionInputV1 input, GameQaOutcome outcome, AgentRuntimeContext context, CancellationToken token)
    {
        GameQaExecution.ValidateCriterionCoverage(outcome, input.Planning!.AcceptanceCriteria);
        var verdict = GameQaExecution.ValidateOutcome(outcome, outcome.SourceCommitSha);
        var evidence = new WorkExecutionEvidence("commit", "Independently tested source", outcome.SourceCommitSha);
        if (GameQaExecution.RequiresDecision(outcome))
            return GameQaExecution.DecisionOutcome(assignment, outcome);
        if (verdict != "passed")
        {
            var findings = outcome.Findings.Concat(outcome.Criteria.Where(x => !x.Satisfied).Select(x => x.Criterion + ": " + x.Evidence)).ToArray();
            return new(assignment.StageExecutionId, assignment.AttemptId, WorkExecutionDispositions.Blocked,
                "blocked", GameQaComment.FromReport(outcome, false).Body, JsonSerializer.SerializeToElement(outcome), [evidence], findings);
        }
        if (!input.AllowedOutcomeCodes.Contains("completed", StringComparer.Ordinal))
            throw new InvalidOperationException("The assigned standalone QA policy does not accept reviewed document completion.");
        var markdown = GameQaExecution.RenderReport(outcome);
        var artifact = await context.Platform.Artifacts.CreateAsync(new CreateArtifactDocument(
            "Independent QA execution report", markdown, "video-game.qa-evaluation-plan.v1",
            $"qa-report:{assignment.StageExecutionId:N}:{assignment.AttemptId:N}", OriginWorkItemId: assignment.TaskItemId)
            { WorkstreamId = input.WorkstreamId, TeamId = input.TeamId }, token);
        var revision = artifact.Revisions.Single(x => x.Id == artifact.LatestRevisionId);
        var expectedHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(markdown))).ToLowerInvariant();
        if (revision.Content != markdown || !string.Equals(revision.ContentSha256, expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The persisted QA report does not match the independently tested evidence.");
        await context.Platform.Artifacts.SubmitAsync(new SubmitArtifactRevision(artifact.Id, revision.Id,
            $"qa-report-submit:{assignment.StageExecutionId:N}:{revision.Id:N}"), token);
        var submitted = await context.Platform.Artifacts.GetAsync(artifact.Id, token);
        var persisted = submitted.Revisions.SingleOrDefault(r => r.Id == revision.Id);
        if (submitted.Id != artifact.Id || submitted.OriginWorkItemId != assignment.TaskItemId ||
            submitted.SubmittedRevisionId != revision.Id && submitted.AcceptedRevisionId != revision.Id ||
            persisted is null || persisted.Content != markdown || persisted.ContentSha256 != revision.ContentSha256 ||
            persisted.SubmittedAt is null)
            throw new InvalidOperationException("The submitted QA artifact does not match the exact tested record. No completion was reported.");
        var publication = $"Submitted and read back QA revision {revision.Id:D} at {persisted.SubmittedAt:O} " +
            $"for commit {outcome.SourceCommitSha}. Independent review is required.";
        return new(assignment.StageExecutionId, assignment.AttemptId, WorkExecutionDispositions.Completed, "completed",
            publication,
            new WorkArtifactDelivery(artifact.Id, revision.Id, revision.ContentSha256).ToOutput(),
            [evidence, new WorkExecutionEvidence("ArtifactRevision", artifact.Id.ToString("D"), revision.Id.ToString("D"), "text/markdown"),
                new WorkExecutionEvidence("verification-receipt", "Verified submission", JsonSerializer.Serialize(new
                {
                    artifactId = artifact.Id, revisionId = revision.Id, sha256 = revision.ContentSha256,
                    commit = outcome.SourceCommitSha, submittedAt = persisted.SubmittedAt,
                    runSha256 = outcome.Verification?.Sha256, observedAt = outcome.Verification?.ObservedAt,
                    runStart = outcome.Verification is null ? -1 : markdown.IndexOf(outcome.Verification.Stdout, StringComparison.Ordinal),
                    runLength = outcome.Verification?.Stdout.Length ?? 0
                }), "application/json")], []);
    }
}

internal static partial class GameQaExecution
{
    internal static bool HasFinalizedDelivery(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("The authoritative QA ticket is unavailable.");
        if (!item.TryGetProperty("deliverySpecificationJson", out var value) && !item.TryGetProperty("DeliverySpecificationJson", out value)) return false;
        if (value.ValueKind == JsonValueKind.Null) return false;
        if (value.ValueKind != JsonValueKind.String) throw new InvalidOperationException("The finalized QA delivery is malformed.");
        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text)) return false;
        var delivery = JsonSerializer.Deserialize<WorkItemDeliverySpecification>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (delivery is { DeliveryKind: "Artifact", DeliveryPlanId: not null, RepositoryId: var repository, BaseBranch.Length: 0 } && repository == Guid.Empty)
            return true;
        if (delivery is null || delivery.DeliveryKind != "Code" || delivery.RepositoryId == Guid.Empty || string.IsNullOrWhiteSpace(delivery.BaseBranch))
            throw new InvalidOperationException("Repository QA requires finalized repository and base-branch identity.");
        return true;
    }

    internal static void ValidateCriterionCoverage(GameQaOutcome outcome, IReadOnlyList<string> criteria)
    {
        if (criteria.Count == 0 || outcome.Criteria is null || outcome.Criteria.Any(x => x is null ||
            string.IsNullOrWhiteSpace(x.Criterion) || string.IsNullOrWhiteSpace(x.Evidence)) ||
            !criteria.Order(StringComparer.Ordinal).SequenceEqual(outcome.Criteria.Select(x => x.Criterion).Order(StringComparer.Ordinal)) ||
            outcome.Passed && outcome.Criteria.Any(x => !x.Satisfied))
            throw new InvalidOperationException("QA must report every exact acceptance criterion with observed evidence; missing or failed criteria cannot pass.");
        if (outcome.Criteria.Any(x => x.Unverifiable && x.Satisfied))
            throw new InvalidOperationException("An unverifiable criterion cannot also be satisfied; report it as satisfied=false with the missing environment.");
    }

    private static string RenderRecord(VerificationRecord? record)
    {
        if (record is null) return "";
        if (record.Sha256 != VerificationRecord.Digest(record.Stdout))
            throw new InvalidOperationException("The recorded verification output changed before submission.");
        // Preserve the runner's complete output, even if the model quoted only part of it.
        var fence = "```";
        while (record.Stdout.Contains(fence) || record.Stderr.Contains(fence)) fence += "`";
        return $"## Verification record\n\nCommand: {record.Command}\n\nObserved: {record.ObservedAt:O}\n\n" +
            $"Exit code: 0\n\nStandard output SHA-256: {record.Sha256}\n\n{fence}\n{record.Stdout}\n{fence}\n\n" +
            (record.Stderr.Length == 0 ? "" : $"Standard error\n\n{fence}\n{record.Stderr}\n{fence}\n\n");
    }

    internal static string RenderReport(GameQaOutcome outcome) =>
        "# Independent QA execution report\n\n## Build Under Test\n\nExact tested commit: `" + outcome.SourceCommitSha + "`\n\n" +
        RenderRecord(outcome.Verification) +
        "## Test Strategy\n\nIndependent execution against the assigned delivery criteria.\n\n" +
        "## Test Cases\n\n" + string.Join("\n\n", outcome.Criteria.Select(x => $"- {x.Criterion}\n  Result: {(x.Satisfied ? "passed" : x.Unverifiable ? "not verifiable in this environment" : "failed")}. Evidence: {x.Evidence}")) +
        "\n\n## Executed Commands\n\n" + JsonSerializer.Serialize(
            (outcome.Verification is { } run
                ? outcome.Validations.Where(v => v.Command != run.Command).Prepend(
                    new GitValidationResult(run.Command, true, 0, "Complete output in Verification record above."))
                : outcome.Validations), new JsonSerializerOptions { WriteIndented = true }) +
        "\n\n## Compatibility and Accessibility\n\nSee the criterion-specific observed evidence above; untested environments are not implied to pass.\n\n" +
        "## Defects\n\n" + (outcome.Findings.Count == 0 ? "No unresolved findings were reported by this execution." : string.Join("\n", outcome.Findings)) +
        "\n\n## Exit Criteria\n\nPre-submission assessment. The platform supplies publication status separately.\n\n" +
        outcome.Summary + "\n\nProducer acceptance remains required.\n";
}
