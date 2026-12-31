using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.WorkManagement.Contracts;
using TestHost = CSweet.Agent.Testing.AgentTestHost;

namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class VerificationDeliveryTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static T Empty<T>() => JsonSerializer.Deserialize<T>("{}", Json)!;

    [Fact, Trait("Category","AgentHarness")]
    public Task Lost_submission_replays_one_complete_verification_record() => Exercise(false, false);

    [Fact, Trait("Category","AgentHarness")]
    public Task Mismatched_submitted_content_blocks_without_completion() => Exercise(true, false);

    [Fact, Trait("Category","AgentHarness")]
    public Task Failed_capture_cannot_be_replaced_by_a_passing_transcript() => Exercise(false, false, true);

    [Fact, Trait("Category","AgentHarness")]
    public Task Extra_shell_cannot_replace_the_committed_entry_point() =>
        Exercise(false,false,true,"""{"command":"pwsh -NoProfile -File ./verify.ps1"}""");

    [LiveRecordFact, Trait("Category","AgentHarness"), Trait("Category","LiveModel")]
    public Task Live_QA_selects_the_committed_record_runner() => Exercise(false, true);

    private sealed class LiveRecordFactAttribute : FactAttribute
    {
        public LiveRecordFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CSWEET_RECORD_URL")))
                Skip = "Configure CSWEET_RECORD_URL and CSWEET_RECORD_MODEL for the synthetic record case.";
        }
    }

    private static async Task Exercise(bool corrupt, bool live, bool invalidCapture = false, string? rejected = null)
    {
        var command = OperatingSystem.IsWindows() ? "./verify.ps1" : "node verify.cjs";
        const string criterion = "The generated record contains all seven checks from one run.";
        var sourceText = $"Use the committed verifier {command}. Submit its entire output as the versioned verification record and review the submitted revision.";
        // The approved input is a fixture. Runtime attempts and the actual observations
        // still get their own identities and timestamps on each isolated execution.
        var package = Guid.Parse("15600000-0000-0000-0001-000000000001");
        var member = new ArtifactPackageMemberDigest(Guid.Parse("15600000-0000-0000-0001-000000000002"),
            Guid.Parse("15600000-0000-0000-0001-000000000003"), "brief", VerificationRecord.Digest(sourceText));
        var planning = new WorkItemPlanningSpecification([sourceText], [criterion], [])
        {
            DeliveryKind = "Artifact",
            DelegationRecommendations = [new("specialist-execution", "game-quality-assurance", ["work.execution.run"], null, true, "Record the measurements")],
            ArtifactPackageDigest = new(package, 1, ArtifactPackageDigestCalculator.Calculate(package, 1, [member]),
                new DateTimeOffset(2026,1,1,0,0,0,TimeSpan.Zero), [member])
        };
        var installation = Guid.NewGuid();
        var digest = new string('a', 64);
        var input = new WorkExecutionInputV1(Guid.NewGuid(), Guid.NewGuid(), 1, planning)
        {
            AllowedOutcomeCodes = ["completed"],
            AssignmentRequirements = new("game-quality-assurance", [], [], ["work.execution.run"]),
            AssignmentSelection = new(installation, 1, digest, [], digest, DateTimeOffset.UtcNow)
        };
        var delivery = new WorkItemDeliverySpecification(Guid.Empty, planning.Requirements, planning.AcceptanceCriteria)
            { DeliveryKind = "Artifact", BaseBranch = "", DeliveryPlanId = Guid.NewGuid() };
        var (commit, bytes) = await CommittedVerifierAsync();
        var candidate = new WorkDeliveryCandidate(digest, 1,
            [new(Guid.Parse("15600000-0000-0000-0001-000000000004"), "story", "story", commit, commit, commit)], []);
        var assignment = Empty<WorkExecutionAssignment>() with
        {
            Scope = "Task", PolicyRevisionId = Guid.NewGuid(), AgentInstallationId = installation,
            SprintExecutionId = Guid.NewGuid(), ExecutionId = Guid.NewGuid(), StageExecutionId = Guid.NewGuid(), AttemptId = Guid.NewGuid(),
            OrganizationId = Guid.NewGuid(), BoardId = Guid.NewGuid(), SprintId = Guid.NewGuid(), ItemId = Guid.NewGuid(),
            WorkstreamId = input.WorkstreamId!.Value, ScopeRevision = 1, PlanningRevision = 1, Candidate = candidate,
            DeliveryPlanId = delivery.DeliveryPlanId, AssignmentRevision = 4, Attempt = 1, Deadline = DateTimeOffset.UtcNow.AddMinutes(8),
            StageKey = "specialist-execution", Instructions = "Source and planning are verified. Run the committed verifier now.",
            Item = JsonSerializer.SerializeToElement(new { deliverySpecificationJson = JsonSerializer.Serialize(delivery, Json) }),
            Evidence = [], PriorOutcomes = [], Input = JsonSerializer.SerializeToElement(input, Json)
        };
        var states = new Dictionary<string, AgentOperatingStateResponse>();
        ArtifactDocument? artifact = null;
        var submitted = new HashSet<string>();
        var offered = new HashSet<string>(StringComparer.Ordinal);
        var selections = new List<string>();
        int selectionRounds = 0;
        int creates = 0, comments = 0, calls = 0, reads = 0, runnerCalls = 0;
        var runtime = new AgentTestRuntime()
            .RegisterCapability<ReadWorkItemCommentsRequest, WorkItemCommentPage>(WorkItemCapabilities.ReadComments,
                (_, _) => Task.FromResult(new WorkItemCommentPage([], 1, 20, false, 1)))
            .RegisterCapability<WorkItemReference, WorkItem>(WorkItemCapabilities.Read, (_, _) =>
                Task.FromResult(Empty<WorkItem>() with { Id = assignment.TaskItemId, PlanningRevision = 1, Planning = planning,
                    Delivery = delivery, StageAssignments = [new("specialist-execution", "AgentInstallation", AgentInstallationId: installation)] }))
            .RegisterCapability<ReadWorkDeliveryEvidenceRequest, WorkDeliveryEvidenceResponse>(WorkDeliveryCapabilities.Evidence,
                (r, _) => Task.FromResult(r.RepositoryId is null ? new(candidate, []) :
                    new WorkDeliveryEvidenceResponse(candidate, [], bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)), commit)))
            .RegisterCapability<AgentOperatingStateReadRequest, AgentOperatingStateReadResponse>(PlatformCapabilities.AgentOperatingStateRead,
                (r, _) => Task.FromResult(new AgentOperatingStateReadResponse(states.GetValueOrDefault(r.StateKey))))
            .RegisterCapability<AgentOperatingStateWriteRequest, AgentOperatingStateResponse>(PlatformCapabilities.AgentOperatingStateWrite, (w, _) =>
            {
                var response = new AgentOperatingStateResponse(Guid.NewGuid(), w.StateKey, w.SchemaId, w.SchemaVersion, w.Status,
                    w.SourceRevisions, w.ConditionCodes, w.DecisionFingerprint, w.OpenCommitmentCorrelations, w.AttentionReviewId,
                    w.Payload, (states.GetValueOrDefault(w.StateKey)?.Revision ?? 0) + 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
                states[w.StateKey] = response;
                return Task.FromResult(response);
            })
            .RegisterCapability<CreateArtifactDocument, ArtifactDocument>(PlatformCapabilities.ArtifactCreate, (r, _) =>
            {
                if (artifact is null)
                {
                    creates++;
                    var revision = Guid.NewGuid();
                    artifact = new(Guid.NewGuid(), r.Title, r.DocumentType, "Draft", revision, null, null, null, r.OriginWorkItemId,
                        [new(revision, 1, null, r.Content, VerificationRecord.Digest(r.Content), "Draft", DateTimeOffset.UtcNow, null, null)]);
                }
                Assert.Equal(artifact.Revisions.Single().Content, r.Content);
                return Task.FromResult(artifact);
            })
            .RegisterCapability<SubmitArtifactRevision, ArtifactDocument>(PlatformCapabilities.ArtifactSubmit, (r, _) =>
            {
                if (submitted.Add(r.IdempotencyKey))
                {
                    artifact = artifact! with { Status = "Submitted", SubmittedRevisionId = r.RevisionId,
                        Revisions = [artifact.Revisions.Single() with { Status = "Submitted", SubmittedAt = DateTimeOffset.UtcNow }] };
                    if (!corrupt) throw new HttpRequestException("Lost reply after acceptance");
                }
                return Task.FromResult(artifact!);
            })
            .RegisterCapability<JsonElement, ArtifactDocument>(PlatformCapabilities.ArtifactRead, (_, _) =>
            {
                reads++;
                return Task.FromResult(corrupt ? artifact! with { Revisions = [artifact!.Revisions.Single() with { Content = "changed" }] } : artifact!);
            })
            .RegisterCapability<CommentOnWorkItemRequest, WorkItemComment>(WorkItemCapabilities.Comment, (_, _) =>
            {
                comments++;
                return Task.FromResult(Empty<WorkItemComment>());
            })
            .RegisterCapability<JsonElement, JsonElement>(PlatformCapabilities.LlmChatStream, async (request, token) =>
            {
                if (request.GetRawText().Contains("Audit the proposed QA pass"))
                    return JsonSerializer.SerializeToElement(new { text = """{"assessments":[{"supported":true,"requiresJourney":false,"reason":"Observed seven checks."}]}""" });
                var call = ++calls;
                if (call == 1)
                {
                    Assert.Contains(System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier, request.GetRawText());
                    foreach (var tool in request.GetProperty("tools").EnumerateArray())
                        offered.Add(tool.GetProperty("name").GetString()!);
                }
                if (live && runnerCalls == 0)
                {
                    Assert.InRange(++selectionRounds, 1, 5);
                    var prefix = Environment.GetEnvironmentVariable("CSWEET_RECORD_LIVE_EXPORT");
                    var chosen = await LiveImageFactAttribute.SelectAsync(request, "CSWEET_RECORD", token,
                        prefix == null ? null : $"{prefix}.turn-{selectionRounds:D2}");
                    foreach (var tool in chosen.GetProperty("contents").EnumerateArray())
                    {
                        var name = tool.GetProperty("name").GetString();
                        selections.Add(name!);
                        if (name is "read_task_discussion" or "file_access_ls" or "file_access_read") continue;
                        if (name == "execute_workspace_command")
                        {
                            var inspection = tool.GetProperty("arguments").GetProperty("command").GetString();
                            Console.WriteLine($"Synthetic QA inspection: {inspection}");
                            Assert.Contains(inspection, AllowedInspections);
                            continue;
                        }
                        Assert.Equal("run_verification_record", name);
                        var invocation = tool.GetProperty("arguments").GetProperty("command").GetString();
                        selections[^1] += invocation == command ? "(committed entry)" :
                            invocation == @".\verify.ps1" ? "(Windows relative path)" :
                            invocation == "verify.ps1" ? "(bare file)" : "(different command)";
                        Assert.Equal(command, invocation);
                        runnerCalls++;
                    }
                    return chosen;
                }
                if (invalidCapture && call == 3)
                    Assert.Contains("No complete verification record was saved", request.GetRawText());
                if (call == 1 || (invalidCapture && call == 3))
                    return JsonSerializer.SerializeToElement(new { role = "assistant", contents = new[] { new
                    { kind = "function_call", callId = "record" + call, name = "run_verification_record",
                        arguments = new { command = invalidCapture && call == 1 ?
                            rejected == null ? command + "; echo fabricated" : JsonSerializer.Deserialize<JsonElement>(rejected).GetProperty("command").GetString()
                            : command } } } });
                if (!live) Assert.True(call == 2 || (invalidCapture && call == 4));
                if (!(invalidCapture && call == 2) && !request.GetRawText().Contains("event 7"))
                    throw new InvalidOperationException("Expected complete run. " + request.GetProperty("messages").EnumerateArray().Last()
                        .GetProperty("contents")[0].GetProperty("result").ToString());
                return JsonSerializer.SerializeToElement(new { role = "assistant", contents = new[] { new
                {
                    kind = "function_call", callId = "report" + call, name = "submit_qa_report",
                    arguments = new { passed = true, summary = "QA cannot publish artifacts. All observations passed.", findings = Array.Empty<string>(),
                        validations = invalidCapture && call == 4 ? [] : new[] { new GitValidationResult(command, true, 0, "Only five rows copied. 7/7 passed.") },
                        criteria = new[] { new GameQaCriterion(criterion, true, "Observed seven passing checks.") } }
                } } }, Json);
            });
        async Task<AgentWorkResult> Execute()
        {
            var host = new TestHost(new SpecialistAgent(), runtime, businessId: assignment.OrganizationId.ToString(), installationId: installation.ToString());
            var settings = new Dictionary<string, JsonElement> { ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid()),
                ["llmModel"] = JsonSerializer.SerializeToElement("fixture") };
            var configured = await host.ApplyConfigurationAsync(new(installation, "1", settings, [.. settings.Keys], 1, digest));
            Assert.True(configured.Succeeded, configured.Error);
            return await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, assignment);
        }
        var first = await Execute();
        Assert.Contains("file_access_ls", offered);
        Assert.Contains("file_access_read", offered);
        Assert.Contains("run_verification_record", offered);
        Assert.Contains("read_task_discussion", offered);
        Assert.DoesNotContain("todos_add", offered);
        Assert.DoesNotContain("save_qa_test_plan", offered);
        if (live)
            Assert.True(selectionRounds is >= 1 and <= 5 && runnerCalls == 1,
                $"Expected one committed verifier in five turns. Selected tools: {string.Join(", ", selections)}");
        if (corrupt)
        {
            var failure = first.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Json)!;
            Assert.Equal("blocked", failure.OutcomeCode);
            Assert.Contains("does not match the exact tested record", failure.Summary);
            Assert.Empty(failure.Evidence);
            Assert.Equal(0, comments);
            return;
        }
        Assert.False(first.Succeeded, first.Value?.GetRawText() ?? first.Error);
        var initialCalls = calls;
        var retry = await Execute();
        Assert.True(retry.Succeeded, retry.Error);
        var outcome = retry.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(Json)!;
        Assert.Equal("completed", outcome.OutcomeCode);
        var revision = artifact!.Revisions.Single();
        Assert.Equal(revision.Id, outcome.Output.GetProperty("revisionId").GetGuid());
        Assert.DoesNotContain("Only five rows", revision.Content);
        Assert.Contains(commit,revision.Content);
        Assert.Equal(commit,Assert.Single(outcome.Evidence,e => e.Kind == "commit").Value);
        for (int n = 1; n <= 7; n++) Assert.Contains($"event {n} -> check {n} pass", revision.Content);
        var replay = await Execute();
        Assert.Equal(retry.Value.Value.GetRawText(), replay.Value!.Value.GetRawText());
        Assert.Equal(initialCalls, calls);
        if (live) Assert.Equal(1, runnerCalls);
        else Assert.Equal(invalidCapture ? 4 : 2, calls);
        Assert.Equal(1, creates);
        Assert.Single(submitted);
        Assert.Equal(1, comments);
        Assert.Equal(1, reads);
        if (!invalidCapture && Environment.GetEnvironmentVariable(live ? "CSWEET_RECORD_LIVE_EXPORT" : "CSWEET_RECORD_EXPORT") is { Length: > 0 } path)
        {
            await using var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write);
            await JsonSerializer.SerializeAsync(output,new { planning, delivery, artifact, outcome, sourceText },Json);
        }
    }

    private static readonly string[] AllowedInspections = ["ls", "ls -la", "dir", "Get-ChildItem", "Get-Content verify.ps1",
        "Get-Content ./verify.ps1", "cat verify.ps1", "cat ./verify.ps1", "cat verify.cjs"];

    [Fact]
    public void Recorded_environment_probe_is_not_an_authorized_fixture_command()
    {
        const string reply = """{"name":"execute_workspace_command","arguments":{"command":"which pwsh powershell 2>/dev/null; echo \"---\"; ls -la"}}""";
        var call = JsonSerializer.Deserialize<JsonElement>(reply);
        Assert.DoesNotContain(call.GetProperty("arguments").GetProperty("command").GetString(), AllowedInspections);
    }

    // The reviewed commit and the executed archive must identify the same files.
    private static async Task<(string Commit,byte[] Archive)> CommittedVerifierAsync()
    {
        var root = Directory.CreateTempSubdirectory("csweet-verifier-");
        async Task<string> Git(params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory=root.FullName,
                CreateNoWindow=true, UseShellExecute=false, RedirectStandardOutput=true, RedirectStandardError=true };
            foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            start.Environment["GIT_CONFIG_NOSYSTEM"]="1";
            start.Environment["GIT_CONFIG_GLOBAL"]=OperatingSystem.IsWindows() ? "NUL" : "/dev/null";
            foreach (var who in new[] { "AUTHOR","COMMITTER" })
            {
                start.Environment[$"GIT_{who}_NAME"]="Verifier fixture";
                start.Environment[$"GIT_{who}_EMAIL"]="fixture@example.invalid";
                start.Environment[$"GIT_{who}_DATE"]="2026-01-01T00:00:00Z";
            }
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0,await errors);
            return (await output).Trim();
        }
        try
        {
            await Git("init","--quiet","--template=");
            root.CreateSubdirectory(".csweet");
            await File.WriteAllTextAsync(Path.Combine(root.FullName,".csweet","pipeline.json"),
                """{"version":1,"steps":[],"outputs":[{"id":"demo","kind":"static-site","path":"public"}]}""");
            var runner = OperatingSystem.IsWindows() ? "verify.ps1" : "verify.cjs";
            var script = OperatingSystem.IsWindows() ? """
                $expected = 1,3,6,10,15,21,28
                $sum = 0
                foreach ($n in 1..7) {
                    $sum += $n
                    if ($sum -ne $expected[$n-1]) { exit 1 }
                    Write-Output "event $n -> check $n pass (total $sum)"
                }
                Write-Output '7/7 passed'
                """ : """
                const expected = [1,3,6,10,15,21,28];
                let sum = 0;
                for(let n=1;n<=7;n++) {
                    sum += n;
                    if(sum !== expected[n-1]) process.exit(1);
                    console.log('event '+n+' -> check '+n+' pass (total '+sum+')');
                }
                console.log('7/7 passed');
                """;
            await File.WriteAllTextAsync(Path.Combine(root.FullName,runner),script.ReplaceLineEndings("\n"));
            await Git("add","--",runner,".csweet/pipeline.json");
            var commit = await Git("commit-tree",await Git("write-tree"),"-m","Verify cumulative totals");
            await Git("archive","--format=zip","--output=candidate.zip",commit);
            return (commit,await File.ReadAllBytesAsync(Path.Combine(root.FullName,"candidate.zip")));
        }
        finally
        {
            foreach (var file in root.EnumerateFiles("*",SearchOption.AllDirectories)) file.IsReadOnly=false;
            root.Delete(recursive:true);
        }
    }
}
