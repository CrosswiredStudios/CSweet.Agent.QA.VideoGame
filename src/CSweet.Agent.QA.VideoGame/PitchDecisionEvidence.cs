using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.QA.VideoGame;

/// <summary>Read the platform's evidence independently of the submitted report.</summary>
internal static class PitchDecisionEvidence
{
    private sealed record Target(string Kind, Guid BoardId, Guid WorkItemId, Guid StageId, Guid AttemptId,
        ArtifactPackageMemberDigest Source, ArtifactPackageMemberDigest Original, Receipt? Approval);
    internal sealed record Receipt(Guid Id, Guid ArtifactRevisionId, Guid DecidedByOrganizationUserId,
        Guid? DecidedByAgentInstallationId, DateTimeOffset DecidedAt, string EmployeeType, string PermissionLevel,
        bool IsActive, string? CurrentRole);
    private sealed record Document(Guid Id, Guid? WorkstreamId, Guid? TeamId, string DocumentType, Guid? AcceptedRevisionId,
        ArtifactRevision[] Revisions, Receipt[]? AcceptedDecisions);
    private sealed record Reference(Guid DocumentId, Guid RevisionId, string Sha256, string DocumentType);
    private sealed record Header(int Version, Guid WorkstreamId, Guid TeamId, Reference Pitch, int PitchCharacters, int GddCharacters);

    internal sealed record Verification(WorkExecutionEvidence Review, WorkExecutionEvidence Receipt);

    public static async Task<Verification?> VerifyAsync(WorkExecutionAssignment assignment,
        AgentRuntimeContext context, CancellationToken token)
    {
        if (assignment.Input.Deserialize<WorkExecutionInputV1>(JsonSerializerOptions.Web) is not
                { TeamId: Guid team, Planning: { ArtifactPackageDigest: { } package } plan } ||
            package.Members.Where(m => m.TypeKey == "video-game.production-sources.v1").ToArray() is not [var source] ||
            !plan.AcceptanceCriteria.Any(c => c.Contains(source.ArtifactId.ToString("D"), StringComparison.OrdinalIgnoreCase) &&
                c.Contains(source.AcceptedRevisionId.ToString("D"), StringComparison.OrdinalIgnoreCase)) ||
            assignment.PriorOutcomes.Where(o => o.Disposition == WorkExecutionDispositions.Completed &&
                o.OutcomeCode is "completed" or "artifact-delivered").ToArray() is not [var author])
            return null;

        var project = assignment.WorkstreamId;
        var decisions = await context.Platform.ReadDecisionsAsync(new ReadDecisionRequest(WorkstreamId: project), token);
        var matches = from d in decisions
                      where d is { TypeKey: "video-game.management-direction.v1", AuthorityRuleKey: "material-strategy-change",
                          Status: DecisionStatuses.Decided, SelectedOptionId: "use-original-pitch", SupersededByDecisionId: null,
                          SupersedesDecisionId: not null } && d.WorkstreamId == project
                      let target = ReadTarget(d)
                      where target != null && target.BoardId == assignment.BoardId && target.WorkItemId == assignment.TaskItemId &&
                          target.StageId == author.StageExecutionId && target.AttemptId != Guid.Empty && target.Source == source &&
                          target.Original is { TypeKey: "video-game.vision.v1" } && target.Original.ArtifactId != source.ArtifactId &&
                          Bound(d, source) && Bound(d, target.Original)
                      select (d, target.Original, target.Approval);
        if (matches.ToArray() is not [(var decision, var pitch, var approval)]) return null;

        var bundle = await ReadAsync(source, project);
        var text = ExtractPitch(bundle.text, project, team, pitch);
        if (bundle.document.TeamId != team || bundle.document.AcceptedDecisions is not
                [{ EmployeeType: "Agent", DecidedByAgentInstallationId: not null } accepted] ||
            accepted.ArtifactRevisionId != source.AcceptedRevisionId ||
            approval is null ||
            !SameOwner(approval, pitch.AcceptedRevisionId, decision.DecidedByOrganizationUserId) ||
            text is null ||
            decision.Options.Where(o => o.Id == decision.SelectedOptionId).ToArray() is not [var choice])
            throw new InvalidOperationException("The returned decision does not match the approved pitch, owner and exact production source.");

        var record = new { project, team, source, bundleAcceptance = accepted, pitch, originalApproval = approval,
            originalPitchText = text, embeddedPitchMatchesOriginalExactly = true,
            verification = "QA extracted the length-delimited pitch from the assigned bundle. Its computed SHA-256 equals the original revision digest in the owner decision. The decision recorder matches the original approval receipt attached by the requester.",
            returnedDecision = new { decision.Id, decision.Revision, decision.Status, decision.AuthorityRuleKey,
                decision.RequestedByOrganizationUserId, decision.DecidedByOrganizationUserId, decision.UpdatedAt,
                decision.SelectedOptionId, choice.Description } };
        var evidence = new WorkExecutionEvidence("independent-pitch-decision", "QA platform records and original pitch",
            JsonSerializer.Serialize(record, JsonSerializerOptions.Web), "application/json");
        // Retain the verified bindings with QA's own verdict. Release reviewers can check the
        // independent observation without republishing the private source text in the outcome.
        var receipt = new WorkExecutionEvidence("pitch-confirmation-receipt", "QA verified owner decision and pitch digest",
            JsonSerializer.Serialize(new { source, pitch, approval.Id, approval.DecidedAt, approval.DecidedByOrganizationUserId,
                approval.EmployeeType, approval.CurrentRole, record.returnedDecision, record.verification },
                JsonSerializerOptions.Web), "application/json");
        return new(evidence, receipt);

        async Task<(Document document, string text)> ReadAsync(ArtifactPackageMemberDigest member, Guid workstream)
        {
            var document = await context.Platform.InvokeAsync<object, Document>(PlatformCapabilities.ArtifactRead,
                new { artifactId = member.ArtifactId, includeArchived = false, includeAcceptedDecisions = true }, token);
            if (document.Id != member.ArtifactId || document.WorkstreamId != workstream || document.DocumentType != member.TypeKey ||
                document.AcceptedRevisionId != member.AcceptedRevisionId ||
                document.Revisions.SingleOrDefault(r => r.Id == member.AcceptedRevisionId && r.Status == "Accepted") is not { } revision ||
                revision.ContentSha256 != member.Sha256 || Hash(revision.Content) != member.Sha256)
                throw new InvalidOperationException("The approved source changed before QA could verify the decision.");
            return (document, revision.Content);
        }
    }

    private static Target? ReadTarget(DecisionRecord decision)
    {
        if (decision.TypeData is not { ValueKind: JsonValueKind.Object } data ||
            !data.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String ||
            kind.GetString() != "video-game.pitch-binding-review.v1") return null;
        try { return data.Deserialize<Target>(JsonSerializerOptions.Web); }
        catch (JsonException) { return null; }
    }

    private static bool Bound(DecisionRecord decision, ArtifactPackageMemberDigest member) =>
        decision.Evidence.Any(e => e.Kind == "artifact" && e.ResourceId == member.ArtifactId &&
            e.RevisionId == member.AcceptedRevisionId && e.TypeKey == member.TypeKey && e.Status == "Accepted" && e.Digest == member.Sha256);

    internal static bool SameOwner(Receipt receipt, Guid revision, Guid? owner) =>
        receipt is { EmployeeType: "Human", PermissionLevel: "Owner", IsActive: true, CurrentRole: "CEO",
            DecidedByAgentInstallationId: null } && receipt.ArtifactRevisionId == revision && receipt.Id != Guid.Empty &&
        receipt.DecidedAt != default && receipt.DecidedByOrganizationUserId != Guid.Empty && receipt.DecidedByOrganizationUserId == owner;

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    internal static string? ExtractPitch(string content, Guid project, Guid team, ArtifactPackageMemberDigest pitch)
    {
        const string prefix = "# Exact approved production sources\n\n```json\n";
        const string start = "\n```\n\n## Accepted pitch\n";
        const string separator = "\n\n## Accepted GDD\n";
        if (!content.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var end = content.IndexOf(start, prefix.Length, StringComparison.Ordinal);
        if (end < 0) return null;
        var header = JsonSerializer.Deserialize<Header>(content[prefix.Length..end], JsonSerializerOptions.Web);
        var body = content.AsSpan(end + start.Length);
        if (header is not { Version: 1, GddCharacters: > 0 and <= 192000, PitchCharacters: > 0 and <= 192000 } ||
            header.WorkstreamId != project || header.TeamId != team ||
            header.Pitch != new Reference(pitch.ArtifactId, pitch.AcceptedRevisionId, pitch.Sha256, pitch.TypeKey) ||
            body.Length != header.PitchCharacters + separator.Length + header.GddCharacters ||
            !body[header.PitchCharacters..].StartsWith(separator, StringComparison.Ordinal)) return null;
        var text = body[..header.PitchCharacters].ToString();
        return !string.IsNullOrWhiteSpace(text) && Hash(text) == pitch.Sha256 ? text : null;
    }
}
