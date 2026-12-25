using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class PitchDecisionEvidenceTests
{
    [Fact]
    public void Recorder_must_match_an_active_human_owner_of_this_revision()
    {
        var owner = Guid.NewGuid();
        var revision = Guid.NewGuid();
        var approval = new PitchDecisionEvidence.Receipt(Guid.NewGuid(), revision, owner,
            null, DateTimeOffset.UtcNow, "Human", "Owner", true, "CEO");
        Assert.True(PitchDecisionEvidence.SameOwner(approval, revision, owner));
        Assert.False(PitchDecisionEvidence.SameOwner(approval, revision, Guid.NewGuid()));
        Assert.False(PitchDecisionEvidence.SameOwner(approval, Guid.NewGuid(), owner));
        Assert.False(PitchDecisionEvidence.SameOwner(approval with { IsActive = false }, revision, owner));
        Assert.False(PitchDecisionEvidence.SameOwner(approval with { DecidedByAgentInstallationId = Guid.NewGuid() }, revision, owner));
    }

    [Fact]
    public void Empty_header_content_requires_matching_length_delimited_text_and_digest()
    {
        var project = Guid.NewGuid();
        var team = Guid.NewGuid();
        const string text = "Original\n\n## Accepted GDD\ninside the pitch";
        var pitch = new ArtifactPackageMemberDigest(Guid.NewGuid(), Guid.NewGuid(), "video-game.vision.v1",
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
        var header = JsonSerializer.Serialize(new { version = 1, workstreamId = project, teamId = team,
            pitch = new { documentId = pitch.ArtifactId, revisionId = pitch.AcceptedRevisionId,
                sha256 = pitch.Sha256, documentType = pitch.TypeKey, content = "" },
            pitchCharacters = text.Length, gddCharacters = 3 });
        var bundle = $"# Exact approved production sources\n\n```json\n{header}\n```\n\n## Accepted pitch\n{text}\n\n## Accepted GDD\nGDD";
        Assert.Equal(text, PitchDecisionEvidence.ExtractPitch(bundle, project, team, pitch));
        Assert.Null(PitchDecisionEvidence.ExtractPitch(bundle.Replace("Original", "Modified"), project, team, pitch));
        Assert.Null(PitchDecisionEvidence.ExtractPitch(bundle[..^1], project, team, pitch));
        Assert.Null(PitchDecisionEvidence.ExtractPitch(bundle, project, Guid.NewGuid(), pitch));
        Assert.Null(PitchDecisionEvidence.ExtractPitch(bundle, project, team, pitch with { AcceptedRevisionId = Guid.NewGuid() }));
    }
}
