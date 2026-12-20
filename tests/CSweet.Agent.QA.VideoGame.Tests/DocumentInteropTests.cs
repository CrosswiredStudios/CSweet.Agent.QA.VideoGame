using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using CSweet.WorkManagement.Contracts;
using Xunit;

namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class DocumentInteropTests
{
    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Independent_requester_gets_one_scoped_revision_or_an_explicit_draft_failure(bool invalid)
    {
        var author = new SpecialistAgent();
        var role = author.DeclaredRoleKey;
        var installation = Guid.NewGuid();
        var id = Guid.NewGuid();
        var revision = Guid.NewGuid();
        var manager = Guid.NewGuid();
        var package = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        const string source = "First validate feasibility, then prototype. Forecasts await feasibility and estimates.";
        const string reply = "## Orden\nPrimero se comprueba la viabilidad y después se crea el prototipo. Sin fechas ni presupuesto.";
        static string Hash(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        var member = new ArtifactPackageMemberDigest(Guid.NewGuid(), Guid.NewGuid(), "brief", Hash(source));
        var planning = new WorkItemPlanningSpecification(["Describe the sequence only."],
            ["Show feasibility before prototyping."], ["Use the requested Spanish title Orden."])
        {
            DeliveryKind = "Artifact",
            DelegationRecommendations = [new("specialist-execution", role, ["work.execution.run"], null, true, "Assigned")],
            ArtifactPackageDigest = new(package, 1, ArtifactPackageDigestCalculator.Calculate(package, 1, [member]), now, [member])
        };
        var input = new WorkExecutionInputV1(Guid.NewGuid(), Guid.NewGuid(), 1, planning)
        {
            AssignmentRequirements = new(role, [], [], ["work.execution.run"]),
            AssignmentSelection = new(installation, 1, Hash(source), [], Hash(source), now),
            AllowedOutcomeCodes = ["completed", "blocked"]
        };
        var assignment = new WorkExecutionAssignment(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            input.WorkstreamId!.Value, Guid.NewGuid(), Guid.NewGuid(), "Task", null, 1, Guid.NewGuid(), Guid.NewGuid(),
            1, "OUTSIDE-9", Guid.NewGuid(), "specialist-execution", 0, 1, now.AddMinutes(10),
            "Return just the requested section.", JsonSerializer.SerializeToElement(new { description = "No deadlines." }),
            JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web), [], []) { AgentInstallationId = installation };
        var requests = new List<string>();
        var published = new List<CreateArtifactDocument>();
        var submitted = new List<SubmitArtifactRevision>();
        var comments = new List<CommentOnWorkItemRequest>();
        var runtime = new AgentTestRuntime();
        _ = new OperatingStateFixture(runtime);
        runtime.RegisterCapability<CommentOnWorkItemRequest, WorkItemComment>(WorkItemCapabilities.Comment, (r, _) =>
        {
            comments.Add(r);
            return Task.FromResult(new WorkItemComment(Guid.NewGuid(), assignment.TaskItemId, "AgentInstallation",
                installation, "Author", r.Body, 1, now, null));
        });
        runtime.RegisterCapability<JsonElement, ArtifactDocument>(PlatformCapabilities.ArtifactRead, (r, _) =>
        {
            Assert.Equal(member.ArtifactId, r.GetProperty("artifactId").GetGuid());
            return Task.FromResult(new ArtifactDocument(member.ArtifactId, "Inputs", "brief", "Accepted",
                member.AcceptedRevisionId, member.AcceptedRevisionId, null, null, assignment.TaskItemId,
                [new(member.AcceptedRevisionId, 1, null, source, member.Sha256, "Accepted", now, null, null)]));
        });
        runtime.RegisterCapability<JsonElement, JsonElement>(PlatformCapabilities.LlmChatStream, (r, _) =>
        {
            requests.Add(r.GetRawText());
            return Task.FromResult(JsonSerializer.SerializeToElement(new { text = invalid ? "TODO: fill in" : reply, role = "assistant" }));
        });
        ArtifactDocument Document() => new(id, "Title", published.Single().DocumentType, "Submitted", revision, revision,
            null, null, assignment.TaskItemId, [new(revision, 1, null, published.Single().Content,
                Hash(published.Single().Content), "Submitted", now, now, null)]);
        runtime.RegisterCapability<CreateArtifactDocument, ArtifactDocument>(PlatformCapabilities.ArtifactCreate, (r, _) =>
        {
            published.Add(r);
            return Task.FromResult(Document());
        });
        runtime.RegisterCapability<SubmitArtifactRevision, ArtifactDocument>(PlatformCapabilities.ArtifactSubmit, (r, _) =>
        {
            submitted.Add(r);
            return Task.FromResult(Document());
        });
        async Task<JsonElement> Dispatch()
        {
            var host = new AgentTestHost(new SpecialistAgent(), runtime,
                new(Guid.NewGuid().ToString(), "Author", null, role, null, [], null, manager.ToString(), "Lead"),
                assignment.OrganizationId.ToString(), installation.ToString());
            var configuration = await host.ExecuteCapabilityAsync(AgentConfigurationCapabilities.Update,
                new UpdateAgentConfigurationRequest(new Dictionary<string, JsonElement>
                {
                    ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid()),
                    ["llmModel"] = JsonSerializer.SerializeToElement("fixture")
                }));
            Assert.True(configuration.Succeeded, configuration.Error);
            var result = await host.ExecuteCapabilityAsync("work.execution.run", assignment);
            Assert.True(result.Succeeded, result.Error);
            return result.Value!.Value;
        }
        var wire = await Dispatch();
        Assert.NotEmpty(requests);
        foreach (var requirement in new[] { assignment.Instructions, "No deadlines.", planning.Requirements[0],
                     planning.AcceptanceCriteria[0], planning.Constraints![0] })
            Assert.Contains(requirement, requests[0]);
        if (invalid)
        {
            Assert.Equal("Blocked", wire.GetProperty("disposition").GetString());
            Assert.Equal("draft-correction-required:v1", Assert.Single(wire.GetProperty("diagnostics").EnumerateArray()).GetString());
            Assert.Empty(published);
            Assert.Empty(submitted);
            Assert.InRange(requests.Count, 1, 2);
            return;
        }
        // A consumer using only public JSON can verify the exact revision, even after a fresh host replays delivery.
        foreach (var result in new[] { wire, await Dispatch() })
        {
            Assert.Equal("Completed", result.GetProperty("disposition").GetString());
            var output = result.GetProperty("output");
            Assert.Equal(id, output.GetProperty("artifactId").GetGuid());
            Assert.Equal(revision, output.GetProperty("revisionId").GetGuid());
            Assert.Equal(Hash(Assert.Single(published).Content), output.GetProperty("sha256").GetString());
        }
        Assert.StartsWith(reply, Assert.Single(published).Content);
        Assert.Equal(assignment.TaskItemId, published[0].OriginWorkItemId);
        Assert.Equal(revision, Assert.Single(submitted).RevisionId);
        Assert.Single(requests);
        Assert.Single(comments, c => c.Kind == "evidence");
    }
}
