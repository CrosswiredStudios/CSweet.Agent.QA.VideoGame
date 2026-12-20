using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.Testing;
using CSweet.WorkManagement.Contracts;
using Xunit;

namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class ExternalDocumentReviewTests
{
    [Theory, Trait("Category", "AgentHarness")]
    [InlineData(false, false, "passed")]
    [InlineData(true, false, "changes_requested")]
    [InlineData(false, true, "blocked")]
    public async Task External_author_is_reviewed_against_explicit_requirements_and_exact_bytes(
        bool needsHeading, bool stale, string expected)
    {
        var installation = Guid.NewGuid();
        var artifact = Guid.NewGuid();
        var revision = Guid.NewGuid();
        const string content = "Validate feasibility before prototyping.";
        string description = needsHeading ? "Start with the exact heading ## Orden." : "Any layout is acceptable.";
        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        var item = JsonSerializer.Deserialize<WorkItem>("{}")! with {
            Id = Guid.NewGuid(), Description = description, PlanningRevision = 1,
            Planning = new(["Describe the work in order."], ["Respect the sequence and requested layout."]),
            StageAssignments = [new("quality","AgentInstallation",AgentInstallationId:installation)]
        };
        // Wire input from an independent author, without the SDK document publisher.
        var prior = JsonSerializer.SerializeToElement(new {
            stageExecutionId = Guid.NewGuid(), attemptId = Guid.NewGuid(), disposition = "Completed",
            outcomeCode = "artifact-delivered", summary = "Entregado",
            output = new { artifactId = artifact, revisionId = revision, sha256 = sha },
            evidence = Array.Empty<object>(), diagnostics = Array.Empty<string>()
        }).Deserialize<WorkExecutionOutcomeV1>(JsonSerializerOptions.Web)!;
        var assignment = JsonSerializer.Deserialize<WorkExecutionAssignment>("{}")! with {
            SprintId = Guid.NewGuid(), SprintExecutionId = Guid.NewGuid(), PolicyRevisionId = Guid.NewGuid(),
            Scope = WorkExecutionScopes.Task, AgentInstallationId = installation, AssignmentRevision = 1,
            ItemId = item.Id, BoardId = Guid.NewGuid(), StageExecutionId = Guid.NewGuid(), AttemptId = Guid.NewGuid(),
            StageKey = "quality", Item = JsonSerializer.SerializeToElement(new { deliverySpecificationJson = """{"deliveryKind":"Artifact"}""" }),
            Input = JsonSerializer.SerializeToElement(new WorkExecutionInputV1(Guid.NewGuid(),Guid.NewGuid(),1,item.Planning),JsonSerializerOptions.Web),
            PriorOutcomes = [prior], Evidence = []
        };
        int calls = 0, reads = 0;
        var platform = new AgentTestRuntime()
            .RegisterCapability<WorkItemReference,WorkItem>(WorkItemCapabilities.Read,(_,_) => Task.FromResult(item))
            .RegisterCapability<JsonElement,ArtifactDocument>(PlatformCapabilities.ArtifactRead,(q,_) => {
                Assert.Equal(artifact,q.GetProperty("artifactId").GetGuid());
                reads++;
                return Task.FromResult(new ArtifactDocument(artifact,"Plan","outside.plan","Submitted",revision,revision,null,null,item.Id,
                    [new(revision,1,null,stale ? content + " changed" : content,sha,"Submitted",DateTimeOffset.UtcNow,null,null)]));
            })
            .RegisterCapability<JsonElement,JsonElement>(PlatformCapabilities.LlmChatStream,(q,_) => {
                calls++;
                var messages = q.GetProperty("messages");
                Assert.Contains("Enforce formatting only when explicitly required",messages[0].GetProperty("text").GetString());
                Assert.Contains(description,messages[1].GetProperty("text").GetString());
                Assert.Contains(content,messages[1].GetProperty("text").GetString());
                var text = JsonSerializer.Serialize(new { summary = "Checked the submitted sequence.",
                    criteria = new[] { new { satisfied = !needsHeading, evidence = "The sequence appears in one sentence without a heading." } },
                    findings = needsHeading ? new[] { "Add the requested heading ## Orden." } : Array.Empty<string>() });
                return Task.FromResult(JsonSerializer.SerializeToElement(new { text, role = "assistant" }));
            });
        var host = new AgentTestHost(new SpecialistAgent(),platform,installationId:installation.ToString());
        var configured = await host.ExecuteCapabilityAsync(AgentConfigurationCapabilities.Update,
            new UpdateAgentConfigurationRequest(new Dictionary<string,JsonElement> {
                ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid()), ["llmModel"] = JsonSerializer.SerializeToElement("fixture")
            }));
        Assert.True(configured.Succeeded,configured.Error);
        var reply = await host.ExecuteCapabilityAsync("work.execution.run",assignment);
        Assert.True(reply.Succeeded,reply.Error);
        var result = reply.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(JsonSerializerOptions.Web)!;
        Assert.True(result.OutcomeCode == expected, result.Summary);
        Assert.Equal(stale ? 0 : 1,calls);
        Assert.Equal(stale ? 1 : 2,reads);
        if (stale) Assert.Contains("digest",result.Summary);
        else
        {
            var report = result.Output.Deserialize<WorkArtifactQualityResult>(JsonSerializerOptions.Web)!;
            Assert.Equal(revision,report.RevisionId);
            Assert.Equal(sha,report.Sha256);
            Assert.Equal(!needsHeading,report.Passed);
            if (needsHeading) Assert.Contains("## Orden",Assert.Single(report.Findings));
        }
    }
}
