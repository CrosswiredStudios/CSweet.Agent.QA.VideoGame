using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;

namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class RetainedEvidenceTests
{
    private static readonly string PreviousCommit = new('b', 40);
    private static readonly string PreviousDigest = new('c', 64);
    private static readonly string Commit = new('d', 40);
    private static readonly string Digest = new('e', 64);

    private static WorkExecutionEvidence Previous(string fault = "") => new(
        "correction.prior-verification.v1", fault == "binding" ? Digest : PreviousDigest,
        JsonSerializer.Serialize(new {
            commit = PreviousCommit, digest = PreviousDigest,
            measurement = JsonSerializer.Serialize(new {
                RequestId = fault == "request" ? Guid.Empty : Guid.NewGuid(),
                SourceCommitSha = fault == "commit" ? Commit : PreviousCommit,
                CandidateDigest = fault == "digest" ? Digest : PreviousDigest,
                Passed = fault != "failed"
            }),
            validations = new[] { new GitValidationResult("checkout", true, 0, fault == "outputs" ? "" : "prior outputs") }
        }, JsonSerializerOptions.Web));

    [Fact]
    public void Earlier_checkout_only_supports_its_own_journey()
    {
        var earlier = Previous();
        var runs = RetainedCheckout.PriorRuns([
            "Inspect the current project.",
            $"Independent checkout of {PreviousDigest} / {PreviousCommit}.",
            $"Verify {Digest} at {Commit}. Do not substitute {PreviousCommit} / {PreviousDigest}."
        ], [earlier], Commit, Digest);
        Assert.Equal(earlier.Value, Assert.Single(runs).Value);
        Assert.Equal(1, Assert.Single(runs).Key);
    }

    [Theory]
    [InlineData("binding")]
    [InlineData("request")]
    [InlineData("commit")]
    [InlineData("digest")]
    [InlineData("outputs")]
    [InlineData("failed")]
    [InlineData("missing")]
    [InlineData("ambiguous")]
    public void Historical_requirement_cannot_fall_back_to_current_checkout(string fault)
    {
        WorkExecutionEvidence[] evidence = fault switch {
            "missing" => [],
            "ambiguous" => [Previous(), Previous()],
            _ => [Previous(fault)]
        };
        Assert.Throws<InvalidOperationException>(() => RetainedCheckout.PriorRuns(
            [$"Check {PreviousCommit} / {PreviousDigest}."], evidence, Commit, Digest));
    }
}
