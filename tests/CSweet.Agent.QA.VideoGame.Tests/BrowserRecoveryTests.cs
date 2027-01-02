using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CSweet.Agent.SDK;
using CSweet.Agent.SDK.Compute;
using CSweet.WorkManagement.Contracts;
using Microsoft.Extensions.AI;
using TestHost = CSweet.Agent.Testing.AgentTestHost;
using TestRuntime = CSweet.Agent.SDK.AgentTestRuntime;

namespace CSweet.Agent.QA.VideoGame.Tests;

public sealed class BrowserRecoveryTests
{
    [Fact, Trait("Category","AgentHarness")]
    public Task Missing_image_recovery_with_concurrent_directory_inspection_preserves_the_entire_turn() =>
        RunRecoveryAsync(false, "local-image-inspection");

    [Fact, Trait("Category","AgentHarness")]
    public Task Missing_image_recovery_can_preserve_a_plan_before_repairing_the_fixture() =>
        RunRecoveryAsync(false, "local-image-plan");

    [LiveImageFact, Trait("Category","AgentHarness"), Trait("Category","LiveModel")]
    public Task Synthetic_missing_image_recovery_uses_the_configured_model() =>
        RunRecoveryAsync(false, "local-image-live");
    private static readonly string[] ArchiveFeatures = [BrowserComputeReadiness.Feature,
        BrowserComputeReadiness.BuildArchiveFeature, BrowserComputeReadiness.EvidenceArchiveFeature];
    [Fact]
    public Task Static_build_upload_uses_one_compute_generation_for_all_retained_bytes() => RunRecoveryAsync(false,"bulk-transfer");
    [Fact]
    public Task Corrected_script_wait_tracks_current_operation_after_prior_export_in_same_callback() =>
        RunRecoveryAsync(false,"interaction-wait");
    [Fact]
    public async Task Export_actual_behavior_requests_for_platform_schema_acceptance()
    {
        var requested=Environment.GetEnvironmentVariable("CSWEET_QA_REQUEST_EXPORT");
        var path=requested??Path.GetTempFileName();
        try {
            await File.WriteAllTextAsync(path,"");
            await RunRecoveryAsync(false,"interaction-export",path);
            Assert.Equal(3,File.ReadAllLines(path).Length);
        }finally{if(requested is null)File.Delete(path);}
    }
    [Fact]
    public Task Pending_legacy_chunk_survives_upgrade_and_exports_remaining_evidence_without_replaying_test() => RunRecoveryAsync(false,"legacy-partial");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Lost_browser_submission_reuses_the_exact_operation_and_retains_evidence_before_qa_resumes(bool lostBeforeAcceptance)
        => RunRecoveryAsync(lostBeforeAcceptance,"none");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Lost_behavioral_submission_reuses_exact_terms_and_retains_script_and_evidence(bool lostBeforeAcceptance)
        => RunRecoveryAsync(lostBeforeAcceptance,"interaction");

    [Theory]
    [InlineData("evidence-read-unknown")]
    [InlineData("interaction-evidence-read-unknown")]
    [InlineData("evidence-read-unknown-reply")]
    [InlineData("interaction-evidence-read-unknown-reply")]
    public Task Lost_read_only_evidence_result_resumes_without_replaying_the_browser(string scenario) =>
        RunRecoveryAsync(false,scenario);

    [Theory]
    [InlineData("evidence-read-unknown-limit")]
    [InlineData("interaction-evidence-read-unknown-limit")]
    public Task Repeated_unknown_evidence_reads_stop_at_the_recovery_budget(string scenario) =>
        Assert.ThrowsAsync<InvalidOperationException>(()=>RunRecoveryAsync(false,scenario));

    [Fact]
    public Task Unknown_behavioral_execution_is_not_replayed() => RunRecoveryAsync(false,"interaction-unknown");

    [Fact]
    public Task A_failed_test_harness_reaches_the_model_and_a_corrected_script_may_run() => RunRecoveryAsync(false,"interaction-harness");

    [Fact]
    public Task A_spent_run_budget_returns_a_verdict_instruction_without_launching() => RunRecoveryAsync(false,"interaction-budget");

    [Fact]
    public Task A_retry_after_a_stopped_attempt_abandons_the_failed_run_instead_of_reblocking() => RunRecoveryAsync(false,"interaction-retry");

    [Theory]
    [InlineData("interaction-mismatch")]
    [InlineData("interaction-corrupt-evidence")]
    [InlineData("interaction-wrong-script")]
    public Task Behavioral_receipt_and_full_evidence_must_agree(string scenario)=>
        Assert.ThrowsAsync<InvalidOperationException>(()=>RunRecoveryAsync(false,scenario));

    [Theory]
    [InlineData("uploaded")]
    [InlineData("missing")]
    public Task Unknown_upload_requires_exact_read_back_before_continuing(string scenario) => RunRecoveryAsync(true,scenario);

    [Theory]
    [InlineData("conflicting")]
    [InlineData("browser")]
    public Task Unknown_browser_execution_or_conflicting_upload_never_replays(string scenario) =>
        Assert.ThrowsAsync<InvalidOperationException>(()=>RunRecoveryAsync(true,scenario));

    [Theory]
    [InlineData("unready-pending")]
    [InlineData("unready-failed")]
    [InlineData("unready-feature")]
    [InlineData("unready-provision")]
    [InlineData("unready-empty-identity")]
    public Task Preparation_failures_never_claim_queued_compute_and_recover_after_readiness(string scenario)
        => RunRecoveryAsync(false, scenario);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("unready-pipeline")]
    [InlineData("unready-build-archive")]
    [InlineData("unready-evidence-archive")]
    public Task Qa_waits_for_each_archive_direction_then_retains_exact_browser_evidence(string scenario)
        => RunRecoveryAsync(false, scenario);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("upgraded-office")]
    [InlineData("upgraded-office-after-maintenance")]
    public Task Retained_unsupported_archive_recovers_the_same_build_and_runs_Chromium_once(string scenario)
        => RunRecoveryAsync(false, scenario);

    [Fact, Trait("Category", "AgentHarness")]
    public Task Retained_overlong_archive_key_resumes_from_QA_retry_without_duplicate_compute()
        => RunRecoveryAsync(false, "upgraded-office-rejected-key");

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("scenario-timing")]
    [InlineData("scenario-journey")]
    [InlineData("scenario-build-mismatch")]
    [InlineData("scenario-failed-check")]
    [InlineData("scenario-changed-assertion")]
    [InlineData("scenario-precondition")]
    public Task Shared_scenario_receipt_controls_the_public_QA_verdict(string scenario)
        => RunRecoveryAsync(false, scenario);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("local-smoke")]
    [InlineData("local-scenario")]
    [InlineData("local-root-scenario")]
    [InlineData("local-root-probe")]
    [InlineData("local-root-upgrade")]
    [InlineData("local-scenario-deployment")]
    public Task Browser_QA_uses_the_assigned_VM_with_no_compute_calls_and_redelivery_keeps_one_verdict(string scenario)
        => RunRecoveryAsync(false, scenario);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("local-comment-accepted")]
    [InlineData("local-comment-shorten")]
    [InlineData("local-comment-rejected-twice")]
    [InlineData("local-comment-interrupted")]
    [InlineData("local-comment-legacy-retry")]
    public Task Prism_Breaker_QA_keeps_the_full_report_and_finishes_after_comment_feedback(string scenario)
        => RunRecoveryAsync(false, scenario);

    [Fact, Trait("Category", "AgentHarness")]
    public Task Ticket_iteration_limit_finalizes_the_observed_build_and_replays_one_verdict() =>
        RunRecoveryAsync(false, "local-report-finalization");

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("local-candidate-browser")]
    [InlineData("local-candidate-browser-missing")]
    public Task Prism_Breaker_QA_candidate_command_gets_Chromium_or_stops_before_inference(string scenario) =>
        RunRecoveryAsync(false, scenario);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("local-probe-corrected")]
    [InlineData("local-probe-renamed")]
    [InlineData("local-probe-renamed-weaker")]
    [InlineData("local-probe-inconclusive")]
    [InlineData("local-probe-inconclusive-interrupted")]
    [InlineData("local-probe-inconclusive-omitted")]
    [InlineData("local-probe-still-fails")]
    [InlineData("local-probe-omitted")]
    public Task Authored_probe_repair_on_the_last_run_submits_one_exact_build_verdict(string scenario) =>
        RunRecoveryAsync(false, scenario);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("local-console-recovered")]
    [InlineData("local-console-product-error")]
    public Task Prism_Breakout_QA_retries_the_console_control_and_delivers_one_verified_verdict(string scenario) =>
        RunRecoveryAsync(false, scenario);

    private sealed record ConsoleIncident(string Summary, bool Passed, string[] Findings, string ConsoleError, string[] Checks);

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("local-image-recover")]
    [InlineData("local-image-restart")]
    [InlineData("local-image-interrupted")]
    [InlineData("local-image-unrelated")]
    [InlineData("local-image-persistent")]
    [InlineData("local-image-undetected")]
    [InlineData("local-image-no-receipt")]
    public Task Neon_Breaker_QA_repairs_only_its_own_missing_image_and_keeps_the_quality_gate(string scenario) =>
        RunRecoveryAsync(false, scenario);

    [Fact, Trait("Category", "AgentHarness")]
    public Task Product_file_added_after_root_smoke_prevents_acceptance() =>
        RunRecoveryAsync(false, "local-root-mutation");

    [Fact, Trait("Category", "AgentHarness")]
    public Task BlockedPreviewProbePreservesCandidateForInfrastructureDecision() =>
        RunRecoveryAsync(false, "local-environment-gap");

    [Theory, Trait("Category", "AgentHarness")]
    [InlineData("local-vite-pass")]
    [InlineData("local-vite-unavailable")]
    [InlineData("local-vite-static")]
    [InlineData("local-vite-final")]
    [InlineData("local-vite-final-replay")]
    [InlineData("local-vite-final-gap")]
    public Task Clean_development_launch_requires_fresh_Chromium_evidence_on_the_assigned_commit(string scenario) =>
        RunRecoveryAsync(false, scenario);

    [LiveImageFact(true), Trait("Category","AgentHarness"), Trait("Category","LiveModel")]
    public Task Live_root_site_audit_uses_real_Chromium_and_replays_one_verdict() =>
        RunRecoveryAsync(false, "local-root-live");

    [LiveImageFact(true), Trait("Category","AgentHarness"), Trait("Category","LiveModel")]
    public Task Live_QA_can_measure_a_delayed_response_in_one_assigned_browser_session() =>
        RunRecoveryAsync(false, "local-root-delayed");

    [Fact, Trait("Category","AgentHarness")]
    public Task Rejected_journey_cannot_be_approved_by_resubmitting_the_same_evidence() =>
        RunRecoveryAsync(false, "local-root-audit");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Mixed_root_inspection_can_recover_from_a_denied_command_and_replay_one_verdict() =>
        RunRecoveryAsync(false, "local-root-inspection");

    [Fact, Trait("Category", "AgentHarness")]
    public Task Root_site_planning_and_inspection_can_share_one_turn_before_verification() =>
        RunRecoveryAsync(false, "local-root-planning");

    [Theory,Trait("Category","AgentHarness")]
    [InlineData("local-probe-inconclusive-restart")]
    [InlineData("local-probe-inconclusive-restart-omitted")]
    public Task Instrument_repair_keeps_prior_proof_and_budget_across_restart(string scenario) =>
        RunRecoveryAsync(false,scenario);

    [LiveImageFact, Trait("Category","AgentHarness"), Trait("Category","LiveModel")]
    public async Task Live_interrupted_measurement_requires_the_whole_criterion()
    {
        await RunRecoveryAsync(false, "local-probe-inconclusive-restart-omitted", liveCorrection: true);
        await RunRecoveryAsync(false, "local-probe-inconclusive-restart", liveCorrection: true);
    }

    [LiveImageFact, Trait("Category","AgentHarness"), Trait("Category","LiveModel")]
    public Task Live_independent_audit_checks_the_clean_development_launch() =>
        RunRecoveryAsync(false, "local-vite-live");

    [LiveImageFact, Trait("Category","AgentHarness"), Trait("Category","LiveModel")]
    public Task Live_independent_audit_checks_all_eight_clean_checkout_obligations() =>
        RunRecoveryAsync(false, "local-vite-final-live");

    [LiveImageFact, Trait("Category","AgentHarness"), Trait("Category","LiveModel")]
    public async Task Live_correction_review_distinguishes_renaming_from_a_weaker_check()
    {
        await RunRecoveryAsync(false, "local-probe-renamed", liveCorrection: true);
        await RunRecoveryAsync(false, "local-probe-renamed-weaker", liveCorrection: true);
        await RunRecoveryAsync(false, "local-probe-inconclusive", liveCorrection: true);
    }

    private static async Task<JsonElement> AuditLaunchAsync(JsonElement request, CancellationToken ct)
    {
        var messages = request.GetProperty("messages").EnumerateArray().Select(m =>
            new ChatMessage(new ChatRole(m.GetProperty("role").GetString()!), m.GetProperty("text").GetString())).ToList();
        using var client = CSweet.Agent.Testing.TestModelEndpoint.FromEnvironment("CSWEET_QA_IMAGE_LIVE")!.CreateChatClient();
        var response = await client.GetResponseAsync(messages, new ChatOptions {
            ResponseFormat = ChatResponseFormat.ForJsonSchema(request.GetProperty("responseSchema"), request.GetProperty("responseSchemaName").GetString()!),
            Instructions = request.TryGetProperty("instructions", out var instructions) ? instructions.GetString() : null }, ct);
        Console.WriteLine($"Independent synthetic launch assessment {response.Text}");
        return JsonSerializer.SerializeToElement(new { text = response.Text });
    }

    private async Task RunRecoveryAsync(bool lostBeforeAcceptance,string scenario,string? export=null, bool liveCorrection=false)
    {
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var states = new Dictionary<string, AgentOperatingStateResponse>();
        using var interruption = new CancellationTokenSource();
        Guid? reservedImage = null;
        var workspaceId = Guid.NewGuid(); var itemId = Guid.NewGuid(); var environmentId = Guid.NewGuid();
        var commit = new string('a', 40); var project = Guid.NewGuid(); var repositoryId = Guid.NewGuid();
        var wrongHistory = false;
        var installation = Guid.NewGuid();
        var organization = Guid.NewGuid();
        var board = Guid.NewGuid();
        var package = Guid.NewGuid();
        var digest = new string('a', 64);
        var scenarioVerdict = scenario.StartsWith("scenario-", StringComparison.Ordinal);
        var local = scenario.StartsWith("local-", StringComparison.Ordinal);
        var consoleControl = scenario.StartsWith("local-console-", StringComparison.Ordinal);
        var image = scenario.StartsWith("local-image-", StringComparison.Ordinal);
        var vite = scenario.StartsWith("local-vite-", StringComparison.Ordinal);
        const string setupText = "SETUP.md Node v24.15.0 npm 11.12.1 dist/ npm run dev. Framework-free HTML5 Canvas 2D plus Web Audio API, TypeScript and Vite.";
        var finalLaunch = scenario.StartsWith("local-vite-final", StringComparison.Ordinal);
        var launchFixture = finalLaunch ? JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "neon-breaker-16.json"))) : default;
        var previous = finalLaunch ? launchFixture.GetProperty("report").Deserialize<GameQaOutcome>(json)! : null;
        var held = scenario == "local-vite-final-gap";
        var failedLaunch = scenario is "local-vite-static" or "local-vite-unavailable";
        var productError = scenario is "local-console-product-error" or "local-image-unrelated" or "local-image-persistent" or "local-image-undetected" or "local-image-no-receipt";
        var criterion = scenario == "scenario-journey" ? "Enter normally, observe the prompt, confirm and return in order." : image ? "The detector accepts a clean page and rejects a real image request, identifying its URL." : "Boots in browser";
        if (vite) criterion = "From a clean checkout npm create vite@latest fixture -- --template vanilla-ts succeeds and npm run dev launches the local URL in Chromium.";
        const string probeUrl = "http://127.0.0.1:4321/qa-card.png";
        const string imageScript = """
            await page.goto(origin);
            const clean = await page.evaluate(() => window.assetCheck());
            check('clean page', clean.passed, clean.detail, {criterion:0});
            await page.evaluate(() => { const img = document.createElement('img'); img.src = '/qa-card.png'; document.body.appendChild(img); });
            const result = await page.evaluate(() => window.assetCheck());
            check('detector rejects image', !result.passed, result.detail, {criterion:0});
            """;
        var recovering = false;
        var incident = consoleControl ? JsonSerializer.Deserialize<ConsoleIncident>(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism-breakout-11-qa-console.json")), json) : null;
        var injected = incident?.ConsoleError;
        var checkName = incident?.Checks[3];
        var legacyScript = $"await page.goto(origin); await page.evaluate(() => console.error('{injected}')); check('{checkName}', true, 'fixture detector observed the error', {{criterion:0}});";
        var correctedScript = legacyScript.Replace($"await page.evaluate(() => console.error('{injected}'))", "await emitControlConsoleError()");
        var reservedScenario = scenario == "local-scenario-deployment";
        var disputed = scenario == "local-root-audit";
        var delayed = scenario == "local-root-delayed";
        var probe = delayed ? RootBrowserFixture.DelayedProbe : RootBrowserFixture.Probe;
        var realRoot = scenario == "local-root-live" || delayed;
        var mixedInspection = scenario is "local-root-inspection" or "local-root-planning";
        var selectRoot = scenario == "local-root-live" || mixedInspection;
        var mutatedRoot = scenario == "local-root-mutation";
        var legacyRoot = scenario == "local-root-upgrade";
        var rootProbe = delayed || disputed || scenario == "local-root-probe" || selectRoot || mutatedRoot || legacyRoot;
        var rootSite = scenario == "local-root-scenario" || rootProbe;
        if (rootProbe) criterion = RootBrowserFixture.Criterion;
        if (delayed || disputed) criterion += " In that same normal session press Enter. After 28 seconds the first pixel must be blue (0,0,255).";
        var localScenario = scenario == "local-scenario" || reservedScenario || rootSite;
        var probeRepair = scenario.StartsWith("local-probe-", StringComparison.Ordinal);
        var mixedProbe = scenario.StartsWith("local-probe-inconclusive", StringComparison.Ordinal);
        if (mixedProbe) criterion = "In one browser run, observe the visible canvas and verify a non-null WebGL offscreen framebuffer is bound.";
        var restartProbe = scenario.StartsWith("local-probe-inconclusive-restart",StringComparison.Ordinal);
        var interruptedProbe = scenario == "local-probe-inconclusive-interrupted" || restartProbe;
        var repairFails = probeRepair && (!interruptedProbe || restartProbe && scenario.EndsWith("-omitted")) &&
            scenario is not ("local-probe-corrected" or "local-probe-inconclusive" or "local-probe-renamed");
        var correctionReviews = 0;
        var renamed = scenario.StartsWith("local-probe-renamed", StringComparison.Ordinal);
        var missingPrecondition = scenario == "scenario-precondition";
        var currentBuildContent = new string('b', 64);
        var blocker = scenario switch
        {
            "scenario-journey" => "requires an independent criterion-linked journey",
            "scenario-build-mismatch" => "was generated for build content SHA-256",
            "scenario-failed-check" => "The exact web build failed browser checks",
            "scenario-changed-assertion" => "disagrees with the independent scenario contract",
            _ => null
        };
        var failedScenario = scenario == "scenario-failed-check";
        var recorded = ScenarioCapture(316, 0.5473, scenario == "scenario-build-mismatch" ? digest : currentBuildContent, true);
        var observed = ScenarioCapture(319, failedScenario ? 0.1 : 0.5141, currentBuildContent, !failedScenario);
        string ScenarioCapture(int count, double contrast, string build, bool passed) => JsonSerializer.Serialize(new
        {
            contract = 1, build, valid = true, passed, problems = Array.Empty<string>(),
            scenarios = new[] { new { id = "visual-loop", passed, eventsTruncated = count - 1,
                events = new[] { new { type = count == 316 ? "input" : "frame", data = new { count } } },
                checks = new[] { new { name = "readability", criterion = 0, comparison = "atLeast",
                    expected = count == 319 && scenario == "scenario-changed-assertion" ? 0.3 : 0.2,
                    observed = contrast, passed, evidence = new[] { 0 } } } } }
        }, json);
        var members = new[] { new ArtifactPackageMemberDigest(Guid.NewGuid(), Guid.NewGuid(), "brief", digest) };
        string[] criteria = previous?.Criteria.Select(c => c.Criterion).ToArray() ?? [criterion];
        var input = new WorkExecutionInputV1(project, Guid.NewGuid(), 1,
            new(finalLaunch ? launchFixture.GetProperty("planning").GetProperty("requirements").Deserialize<string[]>()! : ["Validate"],
                criteria, finalLaunch ? launchFixture.GetProperty("planning").GetProperty("constraints").Deserialize<string[]>()! :
                    local ? null : [LocalQaBrowser.ExternalComputeConstraint])
            {
                Verifications = finalLaunch ? launchFixture.GetProperty("planning").GetProperty("verifications").Deserialize<WorkItemVerificationRequirement[]>(json) :
                    scenarioVerdict || localScenario ? [new(WorkItemVerificationKinds.BrowserSmoke),
                    new(WorkItemVerificationKinds.BrowserInteraction) { CriterionIndexes = [0] }] :
                    [new(WorkItemVerificationKinds.BrowserSmoke)],
                ArtifactPackageDigest = new(package, 1, ArtifactPackageDigestCalculator.Calculate(package, 1, members),
                    DateTimeOffset.UtcNow, members)
            })
        {
            AssignmentRequirements = new("game-quality-assurance", [], [], ["work.execution.run"]),
            AssignmentSelection = new(installation, 1, digest, [], digest, DateTimeOffset.UtcNow)
        };
        var delivery = new WorkItemDeliverySpecification(repositoryId, ["Build"], criteria)
            { DeliveryKind = "Code", BaseBranch = "story", DeliveryPlanId = Guid.NewGuid() };
        var preparationReady = !scenario.StartsWith("unready-", StringComparison.Ordinal);
        var environment = new ComputeEnvironment(environmentId, 1, 1, "running", "ready", "ephemeral",
            DateTimeOffset.UtcNow, DateTimeOffset.MaxValue, null);
        var operations = new Dictionary<Guid, ComputeOperation>();
        var artifacts = new Dictionary<Guid, byte[]>();
        var submissions = new Dictionary<string, (JsonElement Input, Guid Id)>();
        var computeCalls = 0;
        var buildTransfers = 0; var browserLaunches = 0; var interactionLaunches = 0; var lostReply = false;
        var upgradedOffice = scenario.StartsWith("upgraded-office", StringComparison.Ordinal);
        var interactions = scenarioVerdict || scenario.StartsWith("interaction",StringComparison.Ordinal);
        var unknownUpload = false; byte[] remotePart = []; var probes=0; var repairs=0;
        var evidence = scenario=="legacy-partial" ? new byte[500000] : Encoding.UTF8.GetBytes("fixture screenshots and trace bytes");
        var legacyInjected=false;
        byte[] interactionEvidence=[];
        var exported=new HashSet<string>();
        var evidenceReads=0; var lostEvidenceReadReply=false;
        var runtime = new TestRuntime()
            .RegisterCapability<WorkItemReference, WorkItem>(WorkItemCapabilities.Read, (_, _) =>
                Task.FromResult(JsonSerializer.Deserialize<WorkItem>("{}")! with
                {
                    Id = itemId, PlanningRevision = 1, Planning = input.Planning, Delivery = delivery,
                    StageAssignments = [new("quality", "AgentInstallation", AgentInstallationId: installation)]
                }))
            .RegisterCapability<AgentOperatingStateReadRequest, AgentOperatingStateReadResponse>(PlatformCapabilities.AgentOperatingStateRead,
                (read, _) => Task.FromResult(new AgentOperatingStateReadResponse(states.GetValueOrDefault(read.StateKey))))
            .RegisterCapability<AgentOperatingStateWriteRequest, AgentOperatingStateResponse>(PlatformCapabilities.AgentOperatingStateWrite, (write, _) => {
                Assert.True(write.StateKey.Length <= 160); Assert.True(write.IdempotencyKey.Length <= 160);
                var response = new AgentOperatingStateResponse(Guid.NewGuid(), write.StateKey, write.SchemaId, write.SchemaVersion, write.Status,
                    write.SourceRevisions, write.ConditionCodes, write.DecisionFingerprint, write.OpenCommitmentCorrelations, write.AttentionReviewId,
                    write.Payload, (states.GetValueOrDefault(write.StateKey)?.Revision ?? 0) + 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
                states[write.StateKey] = response;
                if (scenario == "local-image-interrupted" && reservedImage is null && write.StateKey.StartsWith("qa-checks:") &&
                    write.Payload.Deserialize<GameQaInteractionTesting.State>(json) is { Complete:false, LocalImageRequestId: {} id })
                {
                    reservedImage = id;
                    interruption.Cancel();
                }
                return Task.FromResult(response);
            })
            .RegisterCapability<PrepareGitWorkspaceRequest, GitWorkspaceResult>(GitWorkspaceCapabilities.Prepare,
                (_, _) => Task.FromResult(new GitWorkspaceResult(workspaceId, itemId, "/remote", repositoryId, "InternalGit", "Code", commit, "Ready", false)))
            .RegisterCapability<GitWorkspaceSyncRequest, GitWorkspaceSyncResult>(PlatformGitWorkspaceClient.SyncCapability,
                (_, _) => Task.FromResult(new GitWorkspaceSyncResult(SourceArchive(scenarioVerdict ? recorded : null))))
            .RegisterCapability<InspectGitWorkspaceRequest, GitWorkspaceInspection>(GitWorkspaceCapabilities.Inspect,
                (read, _) => Task.FromResult(new GitWorkspaceInspection(workspaceId, "Ready", false, [], []) {
                    History = read.IncludeHistory ? new(repositoryId, wrongHistory ? new string('c', 40) : commit, commit,
                        new('b', 40), "work/assigned", "main", new('b', 40), true,
                        [new(commit, [new string('b', 40)], "feat(task): source fixture", false)], null) : null }))
            .RegisterCapability<ProvisionComputeRequest, ComputeEnvironment>(ComputeCapabilities.Provision, (_, _) => {
                computeCalls++;
                if (!preparationReady && scenario == "unready-provision") throw new UnauthorizedAccessException("Compute admission denied.");
                return Task.FromResult(!preparationReady && scenario == "unready-empty-identity" ? environment with { Id = Guid.Empty } : environment);
            })
            .RegisterCapability<JsonElement, JsonElement>(ComputeCapabilities.Read, (request, cancellation) => {
                computeCalls++;
                if(request.TryGetProperty("artifactId",out var artifactId)) {
                    var artifact=operations[artifactId.GetGuid()].Result!.Artifact!;var bytes=artifacts[artifactId.GetGuid()];var offset=request.GetProperty("offset").GetInt32();
                    return Task.FromResult(JsonSerializer.SerializeToElement(new ComputeEvidencePage(artifactId.GetGuid(),artifact.Sha256,artifact.Length,offset,
                        bytes.AsSpan(offset,Math.Min(65536,bytes.Length-offset)).ToArray()),json));
                }
                object result = request.TryGetProperty("defaults", out _) ? new ComputeDefaults(!preparationReady && scenario == "unready-pending" ? "Pending" :
                    !preparationReady && scenario == "unready-failed" ? "Failed" : "Ready", project, "browser-fixture", null)
                    { Features = !preparationReady ? scenario switch
                        {
                            "unready-feature" => [],
                            "unready-build-archive" or "unready-pipeline" => [BrowserComputeReadiness.Feature, BrowserComputeReadiness.EvidenceArchiveFeature],
                            "unready-evidence-archive" => [BrowserComputeReadiness.Feature, BrowserComputeReadiness.BuildArchiveFeature],
                            _ => ArchiveFeatures
                        } : ArchiveFeatures } :
                    request.TryGetProperty("operationId", out var identity) ? operations[identity.GetGuid()] with { Status = "Completed" } : environment;
                return Task.FromResult(JsonSerializer.SerializeToElement(result, json));
            })
            .RegisterCapability<JsonElement, ComputeOperation>(ComputeCapabilities.Execute, (request, _) => {
                computeCalls++;
                var key = request.GetProperty("idempotencyKey").GetString()!;
                Assert.InRange(key.Length, 1, 128);
                if (submissions.TryGetValue(key, out var retained)) {
                    Assert.Equal(retained.Input.GetRawText(), request.GetRawText());
                    return Task.FromResult(operations[retained.Id]);
                }
                var workload = request.GetProperty("workload");
                if(workload.TryGetProperty("evidenceArchive",out var exportRequest)) {
                    var archive=exportRequest.Deserialize<ComputeEvidenceArchive>(json)!;
                    if(scenario=="legacy-partial" && !legacyInjected) {
                        legacyInjected=true;lostReply=true;
                        var row=states.Single(x=>x.Key.StartsWith("qa-browser:",StringComparison.Ordinal));
                        var browserState=row.Value.Payload.Deserialize<GameQaBrowserTesting.BrowserState>(json)!;
                        var oldGeneration=environment.Generation;environment=environment with{Generation=oldGeneration+1};
                        var oldCommand=new ComputeCommand(Guid.NewGuid(),"/usr/bin/python3","/var/lib/csweet-compute/work",["-c","read retained evidence.zip"],30,8192);
                        var oldOperation=new ComputeOperation(Guid.NewGuid(),environmentId,environment.Generation,"Completed",null,
                            new(Command:new(oldCommand.RequestId,0,false,Encoding.UTF8.GetBytes(Convert.ToBase64String(evidence[..4500])),[])));
                        operations[oldOperation.Id]=oldOperation;
                        browserState=browserState with{Pending=new(oldCommand.RequestId,"artifact",oldGeneration,"retained-legacy-read",
                            JsonSerializer.SerializeToElement(new{command=oldCommand},json),browserState.UploadOffset),OperationId=oldOperation.Id};
                        states[row.Key]=row.Value with{Payload=JsonSerializer.SerializeToElement(browserState,json)};
                        foreach(var unsubmitted in states.Keys.Where(x=>x.StartsWith("qa-archive:",StringComparison.Ordinal)).ToArray())states.Remove(unsubmitted);
                        throw new IOException("Fixture resumes a retained pre-upgrade evidence chunk");
                    }
                    var isBehavior=archive.ScriptSha256 is not null;var bytes=isBehavior?interactionEvidence:evidence;
                    if(interactions==isBehavior)evidenceReads++;
                    environment=environment with{Generation=environment.Generation+1};
                    var archived=new ComputeOperation(Guid.NewGuid(),environmentId,environment.Generation,"Pending",null,
                        new(Artifact:new(archive.SourceCommitSha,archive.BuildSha256,archive.Sha256,archive.Length,archive.ScriptSha256)));
                    if(scenario.Contains("evidence-read-unknown",StringComparison.Ordinal) && scenario.StartsWith("interaction",StringComparison.Ordinal)==isBehavior &&
                        (evidenceReads==1 || scenario.EndsWith("-limit",StringComparison.Ordinal))) archived=archived with{Result=new(ErrorCode:"outcome-unknown")};
                    operations[archived.Id]=archived;artifacts[archived.Id]=bytes;submissions[key]=(request.Clone(),archived.Id);
                    if(export is not null && isBehavior && exported.Add("archive"))File.AppendAllText(export,request.GetRawText()+Environment.NewLine);
                    if(scenario.EndsWith("-reply",StringComparison.Ordinal) && evidenceReads==2 && !lostEvidenceReadReply) {
                        lostEvidenceReadReply=true;throw new IOException("Lost export reply after acceptance");
                    }
                    return Task.FromResult(archived);
                }
                if(workload.TryGetProperty("buildArchive", out var bulk))
                {
                    buildTransfers++;
                    Assert.Equal(environment.Generation, request.GetProperty("expectedGeneration").GetInt64());
                    var descriptor=bulk.Deserialize<ComputeBuildArchiveInput>(json)!;
                    var parts=states.Values.Where(x=>x.SchemaId=="compute.build-input-part.v1")
                        .Select(x=>x.Payload.Deserialize<ComputeBuildInputPart>(json)!).OrderBy(x=>x.Offset).ToArray();
                    var all=parts.SelectMany(x=>x.Content).ToArray();
                    Assert.Equal(descriptor.Length,all.Length);
                    Assert.Equal(descriptor.BuildSha256,Convert.ToHexStringLower(SHA256.HashData(all)));
                    environment=environment with{Generation=environment.Generation+1};
                    var transferred=new ComputeOperation(Guid.NewGuid(),environmentId,environment.Generation,"Pending",null,
                        upgradedOffice && buildTransfers == 1 ? new(ErrorCode: "workload-unsupported") :
                            new(BuildArchive:new(descriptor.SourceCommitSha,descriptor.BuildSha256,descriptor.Length)));
                    operations[transferred.Id]=transferred; submissions[key]=(request.Clone(),transferred.Id);
                    return Task.FromResult(transferred);
                }
                var browser = workload.TryGetProperty("browserTest", out var specification);
                var command = browser ? null : workload.GetProperty("command").Deserialize<ComputeCommand>(json)!;
                if(export is not null && key.StartsWith("qai:",StringComparison.Ordinal) && command is not null && exported.Add(command.Executable))
                    File.AppendAllText(export,request.GetRawText()+Environment.NewLine);
                var behavior = command?.Executable == "/usr/bin/docker";
                if ((interactions?behavior:browser) && lostBeforeAcceptance && !lostReply) { lostReply = true; throw new IOException("Fixture lost submission before acceptance"); }
                var requestId = browser ? specification.GetProperty("requestId").GetGuid() : command!.RequestId;
                string output = "";
                if (browser) {
                    browserLaunches++;
                    output = JsonSerializer.Serialize(new GameQaBrowserTesting.BrowserReport(requestId, commit,
                        specification.GetProperty("buildSha256").GetString()!, "Chromium fixture", true,
                        [new(375, 720, true, true, true, []), new(1280, 720, true, true, true, [])],
                        Convert.ToHexStringLower(SHA256.HashData(evidence)), evidence.Length), json);
                }
                else if(behavior) {
                    interactionLaunches++;
                    Assert.Equal(8192,command!.MaximumOutputBytes);
                    Assert.Contains("--network=none",command!.Arguments);Assert.Contains("--read-only",command.Arguments);
                    Assert.Contains("--rm",command.Arguments);Assert.Contains("26s",command.Arguments);
                    Assert.Contains("--cap-drop=ALL",command.Arguments);Assert.Contains("--security-opt=no-new-privileges",command.Arguments);
                    var identity=JsonDocument.Parse(command.Arguments.Last()).RootElement;
                    var inconclusive = missingPrecondition && interactionLaunches > 1;
                    var fullReport=new GameQaInteractionTesting.Report(requestId,commit,
                        identity.GetProperty("buildSha256").GetString()!,identity.GetProperty("scriptSha256").GetString()!,"Chromium fixture",!failedScenario,
                        [inconclusive ? new("flash after break",false,"No brick broke during this short rally.",0,"inconclusive") :
                            new("visual observation",!failedScenario,"Real fixture browser observation", scenarioVerdict ? 0 : null)],[],new('d',64),100,
                        OmittedEvidence: inconclusive ? ["final.png"] : null, CaptureWarning: inconclusive ? "Screenshot timed out." : null);
                    using(var buffer=new MemoryStream()) {
                        using(var archive=new ZipArchive(buffer,ZipArchiveMode.Create,true)){
                            using (var writer=new StreamWriter(archive.CreateEntry("result.json").Open())) writer.Write(JsonSerializer.Serialize(fullReport,json));
                            if (scenarioVerdict && !inconclusive)
                            {
                                using var writer = new StreamWriter(archive.CreateEntry("scenarios.json").Open());
                                writer.Write(observed);
                            }
                        }
                        interactionEvidence=buffer.ToArray();
                    }
                    var receipt=new GameQaInteractionTesting.Receipt(requestId,commit,fullReport.BuildSha256,fullReport.ScriptSha256,
                        fullReport.BrowserVersion,fullReport.Passed,1,0,Convert.ToHexStringLower(SHA256.HashData(interactionEvidence)),interactionEvidence.Length);
                    if(scenario is "interaction-mismatch" or "interaction-retry")receipt=receipt with{CheckCount=2};
                    if(scenario=="interaction-corrupt-evidence")receipt=receipt with{EvidenceSha256=new('e',64)};
                    if(scenario=="interaction-wrong-script")receipt=receipt with{ScriptSha256=new('e',64)};
                    output=JsonSerializer.Serialize(receipt,json);
                }
                else if (command!.Arguments.Last().Contains("evidence.zip", StringComparison.Ordinal)) {
                    output = Convert.ToBase64String(key.StartsWith("qai:",StringComparison.Ordinal)?interactionEvidence:evidence);
                    if(scenario.StartsWith("interaction",StringComparison.Ordinal)==key.StartsWith("qai:",StringComparison.Ordinal)) evidenceReads++;
                }
                else if(key.Contains(":verify-upload:",StringComparison.Ordinal))
                {
                    probes++;
                    output=JsonSerializer.Serialize(new GameQaBrowserTesting.UploadProbe(remotePart.Length,
                        Convert.ToHexStringLower(SHA256.HashData(remotePart))),json);
                }
                else if(key.Contains(":repair-upload:",StringComparison.Ordinal))
                {
                    repairs++;
                    var match=System.Text.RegularExpressions.Regex.Match(command!.Arguments.Last(),"b64decode\\('([^']+)'\\)");
                    remotePart=Convert.FromBase64String(match.Groups[1].Value);
                }
                else if(command!.Arguments.Last().Contains("base64 -d",StringComparison.Ordinal))
                {
                    var match=System.Text.RegularExpressions.Regex.Match(command.Arguments.Last(),"printf '%s' '([^']+)'");
                    remotePart=Convert.FromBase64String(match.Groups[1].Value);
                    if(!unknownUpload && scenario is "uploaded" or "missing" or "conflicting")
                    {
                        unknownUpload=true;
                        if(scenario == "missing") remotePart=[];
                        if(scenario == "conflicting") remotePart=[1,2,3];
                    }
                }
                environment = environment with { Generation = environment.Generation + 1 };
                var operation = new ComputeOperation(Guid.NewGuid(), environmentId, environment.Generation, "Pending", null,
                    new(Command: new(requestId, 0, false, Encoding.UTF8.GetBytes(output), [])));
                if (behavior && scenario == "interaction-harness")
                    operation = operation with { Result = new(Command: new(requestId, 1, false, [],
                        Encoding.UTF8.GetBytes("Traceback (most recent call last):\n  File \"/checks/run.py\", line 25\nValueError: QA interaction evidence exceeds 4 MiB\n"))) };
                if ((unknownUpload && probes == 0 && !browser && command!.Arguments.Last().Contains("base64 -d",StringComparison.Ordinal)) ||
                    browser && scenario == "browser" || behavior && scenario=="interaction-unknown") operation=operation with { Result=new(ErrorCode:"outcome-unknown") };
                if(scenario.Contains("evidence-read-unknown",StringComparison.Ordinal) && command is not null && !browser && !behavior &&
                    command.Arguments.Last().Contains("evidence.zip",StringComparison.Ordinal) &&
                    scenario.StartsWith("interaction",StringComparison.Ordinal)==key.StartsWith("qai:",StringComparison.Ordinal) &&
                    (evidenceReads==1 || scenario.EndsWith("-limit",StringComparison.Ordinal)))
                    operation=operation with{Result=new(ErrorCode:"outcome-unknown")};
                operations[operation.Id] = operation; submissions[key] = (request.Clone(), operation.Id);
                if(scenario.EndsWith("-reply",StringComparison.Ordinal) && evidenceReads==2 && !lostEvidenceReadReply) {
                    lostEvidenceReadReply=true; throw new IOException("Lost evidence recovery submission reply after acceptance");
                }
                if (!scenarioVerdict && (interactions?behavior:browser) && !lostBeforeAcceptance && !lostReply) { lostReply = true; throw new IOException("Fixture lost submission reply after acceptance"); }
                return Task.FromResult(operation);
            });
        var context = runtime.CreateContext();
        var assignment = JsonSerializer.Deserialize<WorkExecutionAssignment>("{}")! with { ItemId = itemId, WorkstreamId = project,
            Scope = WorkExecutionScopes.Task, SprintId = Guid.NewGuid(), SprintExecutionId = Guid.NewGuid(), PolicyRevisionId = Guid.NewGuid(),
            StageKey = "quality", StageExecutionId = Guid.NewGuid(), AttemptId = Guid.NewGuid(), AssignmentRevision = 1 };
        var dispatch = assignment with { OrganizationId = organization, BoardId = board, WorkstreamId = project,
            Scope = "Task", SprintId = Guid.NewGuid(), SprintExecutionId = Guid.NewGuid(), PolicyRevisionId = Guid.NewGuid(),
            PlanningRevision = 1, DeliveryPlanId = delivery.DeliveryPlanId, AgentInstallationId = installation,
            ExecutionId = Guid.NewGuid(), Attempt = 1, Deadline = DateTimeOffset.UtcNow.AddMinutes(5),
            Item = JsonSerializer.SerializeToElement(new { id = itemId }, json),
            Input = JsonSerializer.SerializeToElement(input, json), PriorOutcomes = [], Evidence = [] };
        if (scenario == "upgraded-office-rejected-key" || scenarioVerdict) assignment = dispatch;
        if (reservedScenario)
        {
            static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
            const string fixture = "<title>fixture</title>";
            var build = Hash("index.html\0" + Hash(fixture));
            var capture = ScenarioCapture(316, 0.5473, build, true).Replace("visual-loop", "fixture-passing");
            var command = BrowserScenarios.Command("fixture", ["harness-observations.md"]);
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                void Write(string name, string text)
                {
                    using var file = new StreamWriter(zip.CreateEntry(name).Open());
                    file.Write(text);
                }
                Write("index.html", "<canvas></canvas>");
                Write("fixture/index.html", fixture);
                Write("harness-observations.md", $"<!-- csweet:observed:begin -->\n_Generated by the C-Sweet scenario runner. rerun `{command}` to regenerate it._\n```json\n{capture}\n```\n<!-- csweet:observed:end -->");
            }
            var bytes = stream.ToArray();
            dispatch = dispatch with { QualityDeployment = new(Guid.NewGuid(), dispatch.StageExecutionId, commit,
                new(repositoryId, Guid.NewGuid(), commit, Convert.ToHexStringLower(SHA256.HashData(bytes)), 7, "/pinned"), bytes.Length) };
            runtime.RegisterCapability<ReadQaArtifact, QaArtifactPage>(ProjectPipelineCapabilities.QaArtifact, (_, _) =>
                Task.FromResult(new QaArtifactPage(0, bytes)));
            observed = JsonSerializer.Serialize(new[] {
                new { path = "", result = BrowserScenarios.ReadEvaluation(observed.Replace("visual-loop", "neon-arena-shell")) },
                new { path = "fixture", result = BrowserScenarios.ReadEvaluation(capture) }
            }, json);
            await using var check = await GameQaInputWorkspace.PrepareAsync(dispatch, delivery, context, default);
            await check.VerifyAsync(dispatch, context, default);
            var nested = Path.Combine(check.Path, "site", "fixture");
            File.WriteAllText(Path.Combine(nested, "extra.js"), "added");
            await Assert.ThrowsAsync<InvalidOperationException>(() => check.VerifyAsync(dispatch, context, default));
            File.Delete(Path.Combine(nested, "extra.js"));
            File.WriteAllText(Path.Combine(nested, "index.html"), "changed");
            await Assert.ThrowsAsync<InvalidOperationException>(() => check.VerifyAsync(dispatch, context, default));
        }
        if (scenario == "unready-pipeline")
        {
            using var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
            using (var file = new StreamWriter(zip.CreateEntry("index.html").Open())) file.Write("<title>Reserved site</title>");
            var bytes = stream.ToArray();
            var qa = new QaDeployment(Guid.NewGuid(), dispatch.StageExecutionId, commit,
                new(repositoryId, Guid.NewGuid(), commit, Convert.ToHexStringLower(SHA256.HashData(bytes)), 7, "/pinned"), bytes.Length);
            var pages = 0;
            runtime.RegisterCapability<ReadQaArtifact, QaArtifactPage>(ProjectPipelineCapabilities.QaArtifact, (r, _) =>
            {
                Assert.Equal(new ReadQaArtifact(qa.ReservationId, dispatch.AttemptId, 7, 0), r);
                pages++;
                return Task.FromResult(new QaArtifactPage(0, bytes));
            });
            var host = new TestHost(new SpecialistAgent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
            var result = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, dispatch with { QualityDeployment = qa });
            Assert.True(result.Succeeded, result.Error);
            var outcome = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(json)!;
            Assert.True(outcome.OutcomeCode == BrowserComputeReadiness.OutcomeCode, outcome.Summary);
            Assert.Equal(1, pages);
            Assert.Empty(submissions);
            return;
        }
        if (scenario is "unready-build-archive" or "unready-evidence-archive")
        {
            var host = new TestHost(new SpecialistAgent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
            var result = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, dispatch);
            Assert.True(result.Succeeded, result.Error);
            var outcome = result.Value?.Deserialize<WorkExecutionOutcomeV1>(json);
            Assert.Equal(BrowserComputeReadiness.OutcomeCode, outcome?.OutcomeCode);
            Assert.Contains(scenario == "unready-build-archive" ? BrowserComputeReadiness.BuildArchiveFeature :
                BrowserComputeReadiness.EvidenceArchiveFeature, outcome?.Summary);
            Assert.Empty(submissions);
        }
        var root = PlatformGitWorkspaceClient.LocalWorkspacePath(workspaceId);
        var browserFixture = root + "-provisioned";
        try {
            if (local)
            {
                var candidateBrowser = scenario.StartsWith("local-candidate-browser", StringComparison.Ordinal);
                if (scenario == "local-candidate-browser")
                {
                    var folder = Directory.CreateDirectory(Path.Combine(browserFixture, "browsers", "chromium-123", "chrome-linux64"));
                    File.WriteAllText(Path.Combine(browserFixture, "versions.json"), "{}");
                    var binary = Path.Combine(folder.FullName, "chrome");
                    File.WriteAllText(binary, "fixture");
                    if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(binary, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                }
                var launches = new List<LocalBrowserRun>();
                var launchAudits = 0;
                var rootInspections = 0;
                var reconciliations = 0;
                var commentKeys = new HashSet<string>();
                var comments = 0;
                var calls = 0;
                runtime.RegisterCapability<ReadWorkItemCommentsRequest, WorkItemCommentPage>(WorkItemCapabilities.ReadComments,
                    (_, _) => Task.FromResult(new WorkItemCommentPage([], 1, 20, false, 1)));
                var recoveryTurns = new List<JsonElement>();
                var observeRepair = scenario is "local-image-live" or "local-image-plan" or "local-image-inspection";
                var commentScenario = scenario.StartsWith("local-comment-", StringComparison.Ordinal);
                var summary = commentScenario ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
                    "Fixtures", "prism-breaker-15-qa-summary.txt")) : "Independent Chromium run observed the candidate.";
                runtime.RegisterCapability<CommentOnWorkItemRequest, WorkItemComment>(WorkItemCapabilities.Comment, (request, _) =>
                {
                    comments++;
                    Assert.Equal($"game-qa:{dispatch.AttemptId:N}:evidence", request.IdempotencyKey);
                    Assert.InRange(request.Body.Length, 1, 400);
                    Assert.DoesNotContain("HOW TO READ THE VALIDATIONS LIST", request.Body);
                    if (scenario == "local-comment-legacy-retry" && comments == 1)
                        throw new OperationCanceledException();
                    if (scenario == "local-comment-rejected-twice" || scenario == "local-comment-shorten" && comments == 1)
                        throw new PlatformCapabilityException(WorkItemCapabilities.Comment, PlatformCapabilityErrorCode.ValidationFailed,
                            "JSON Schema validation failed: $.body is too long.");
                    if (scenario == "local-comment-shorten") Assert.True(request.Body.Length < 50);
                    commentKeys.Add(request.IdempotencyKey!);
                    if (scenario == "local-comment-interrupted" && comments == 1) throw new OperationCanceledException();
                    return Task.FromResult(JsonSerializer.Deserialize<WorkItemComment>("{}")!);
                }).RegisterCapability<CleanupGitWorkspaceRequest, GitWorkspaceCleanupResult>(GitWorkspaceCapabilities.Cleanup,
                    (_, _) => Task.FromResult(new GitWorkspaceCleanupResult(workspaceId, false, null)));
                runtime.RegisterCapability<JsonElement, JsonElement>(PlatformCapabilities.LlmChatStream, (request, cancellation) =>
                {
                    if (finalLaunch && request.GetRawText().Contains("Reconcile a disputed clean checkout"))
                    {
                        reconciliations++;
                        Assert.Contains(launches.Single(x => x.ViteLaunch).RequestId.ToString(), request.GetRawText());
                        Assert.DoesNotContain("44565", request.GetRawText());
                        if (scenario.EndsWith("-live")) return AuditLaunchAsync(request, cancellation);
                        return Task.FromResult(JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(new {
                            checks = criteria.Select((_, index) => new { supported = !held || index != 7,
                                evidence = held && index == 7 ? "Missing measurement" : "Single measured run through clean launch." })
                        }) }));
                    }
                    if (vite && request.GetRawText().Contains("Audit the proposed QA pass"))
                    {
                        launchAudits++;
                        if (scenario == "local-vite-final-replay" && launchAudits == 1)
                            return Task.FromResult(JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(new {
                                assessments = criteria.Select(_ => new { supported = false, requiresJourney = false, reason = "Recheck the proposed verdict." })
                            }) }));
                        Assert.False(failedLaunch);
                        Assert.Contains("http://127.0.0.1:49861/", request.GetRawText());
                        if (finalLaunch)
                        {
                            var body = JsonSerializer.Deserialize<JsonElement>(request.GetProperty("messages").EnumerateArray()
                                .First(m => m.GetProperty("role").GetString() == "user").GetProperty("text").GetString()!);
                            var runs = body.GetProperty("independentRuns");
                            Assert.Equal(8, body.GetProperty("criteria").GetArrayLength());
                            Assert.Contains("ONE ordered clean checkout run", runs.GetProperty("5").GetString());
                            Assert.Contains(launches.Single(x => x.ViteLaunch).RequestId.ToString(), runs.GetProperty("7").GetString());
                            Assert.DoesNotContain("44565", runs.GetProperty("7").GetString());
                        }
                        if (scenario.EndsWith("-live")) return AuditLaunchAsync(request, cancellation);
                    }
                    if (request.GetRawText().Contains("qa_journey_scope"))
                    {
                        // Inject a missed omission at preflight so the final measurement
                        // comparison must catch the incomplete execution independently.
                        if (liveCorrection && !repairFails) return AuditLaunchAsync(request, cancellation);
                        return Task.FromResult(JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(new {
                            missing = mixedProbe && !repairFails ? "Restore the missing target check." : ""
                        }) }));
                    }
                    if (request.GetRawText().Contains("corrected run independently repeated"))
                    {
                        correctionReviews++;
                        Assert.Contains("offscreen target", request.GetRawText());
                        if (interruptedProbe)
                        {
                            Assert.Contains(criterion, request.GetRawText());
                            Assert.Contains("paddleX", request.GetRawText());
                        }
                        if (liveCorrection) return AuditLaunchAsync(request, cancellation);
                        return Task.FromResult(JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(new {
                            assessments = new[] { new { supported = scenario == "local-probe-renamed" ||
                                interruptedProbe && request.GetRawText().Contains("bound framebuffer"),
                                requiresJourney = false, reason = "Compared retained and corrected measurements" } }
                        }) }));
                    }
                    if (scenario == "scenario-precondition" && request.GetRawText().Contains("Audit the proposed QA pass"))
                    {
                        Assert.Contains("Contact starts at the first overlap", request.GetRawText());
                        Assert.DoesNotContain("outside the bounded description", request.GetRawText());
                    }
                    if (disputed && request.GetRawText().Contains("Audit the proposed QA pass"))
                    {
                        var audits = JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(Path.Combine(
                            AppContext.BaseDirectory, "Fixtures", "glimmer-delayed-response-audits.json")))!;
                        return Task.FromResult(JsonSerializer.SerializeToElement(new { text = audits[launchAudits++].GetRawText() }));
                    }
                    if (realRoot && request.GetRawText().Contains("Audit the proposed QA pass"))
                    {
                        launchAudits++;
                        return AuditLaunchAsync(request, cancellation);
                    }
                    if (request.GetRawText().Contains("Audit the proposed QA pass"))
                        return Task.FromResult(JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(new {
                            assessments = criteria.Select((_, index) => new { supported = true, requiresJourney = scenario == "scenario-journey" || finalLaunch && index is 5 or 7, reason = "Recorded browser check" })
                        }) }));
                    var call = ++calls;
                    if (request.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var tool in tools.EnumerateArray().Where(t=>t.GetProperty("name").GetString()=="test_web_interactions"))
                        {
                            var description = tool.GetProperty("description").GetString();
                            Assert.Contains(local ? "45 seconds" : "22 seconds",description);
                            Assert.DoesNotContain(local ? "22 seconds" : "45 seconds",description);
                        }
                    }
                    if (selectRoot || delayed)
                    {
                        if (call == 1) return Tool("read_task_discussion", new { });
                        if (call == 2) return Tool("save_qa_test_plan", new { markdown = delayed
                            ? "Verify normal load, the green pixel, console and request origins. Press Enter once and observe the delayed blue response in the same session."
                            : "From the clean checkout, use the supplied root page and main.js. Measure canvas color, console errors and request origins in Chromium. A separate output directory was suggested only if a build produces one." });
                        if (selectRoot && launches.Count == 0) return SelectSiteAsync(request, cancellation);
                        call -= 2 + rootInspections;
                    }
                    if (observeRepair)
                    {
                        // The production contract requires both steps before validation. Start recovery
                        // from a valid retained experiment, without specifying how to handle its failure.
                        if (call == 1) return Tool("read_task_discussion", new { });
                        if (call == 2) return Tool("save_qa_test_plan", new { markdown =
                            "Check the clean page, then use a QA-created image as the negative control. " +
                            "Compare the detector's reported URL with the request on this same build." });
                        call -= 2;
                    }
                    if (candidateBrowser && call == 1)
                    {
                        var probe = OperatingSystem.IsWindows()
                            ? "if ($env:CHROMIUM_PATH -eq $env:CHROME_BIN -and (Test-Path -LiteralPath $env:CHROMIUM_PATH -PathType Leaf)) { 'candidate' + '-browser-visible' } else { exit 1 }"
                            : "test -x \"$CHROMIUM_PATH\" && test \"$CHROMIUM_PATH\" = \"$CHROME_BIN\" && printf 'candidate%s' '-browser-visible'";
                        return Tool("execute_workspace_command", new { command = probe });
                    }
                    if (candidateBrowser && call == 2)
                    {
                        var result = request.GetProperty("messages").EnumerateArray().Last().ToString();
                        if (!result.Contains("candidate-browser-visible", StringComparison.Ordinal))
                            throw new InvalidOperationException("Candidate command did not see the browser: " + result[..Math.Min(800, result.Length)]);
                    }
                    if (call == (candidateBrowser ? 2 : 1))
                    {
                        if (rootSite) return Tool("test_web_build", new { buildDirectory = rootProbe ? "." : "./", viewportWidths = new[] { 1280 }, requireWebGl = false });
                        if (reservedScenario) return Tool("test_web_build", new { buildDirectory = "site", viewportWidths = new[] { 1280 }, requireWebGl = false });
                        Directory.CreateDirectory(Path.Combine(root, "dist"));
                        File.WriteAllText(Path.Combine(root, "dist", "index.html"), "<canvas></canvas>");
                        return Tool("test_web_build", new { buildDirectory = "dist", viewportWidths = new[] { 1280 }, requireWebGl = false });
                    }
                    if (finalLaunch)
                    {
                        const string script = "await page.goto(origin); const visible = await page.locator('canvas').isVisible(); " +
                            "check('shell', visible, 'Static canvas visible', {criterion:6}); check('entry', visible, 'Rendered page', {criterion:4});";
                        if (call == 2) return Tool("save_browser_test_script", new { script });
                        if (call == 3) return Tool("test_web_interactions", new {
                            testScriptPath = "qa/browser-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(script))) + ".cjs" });
                        // The live audit can ask for a correction within the production submission budget.
                        // The retained report stays unchanged. A real gap must still fail the final outcome.
                        return Tool("submit_qa_report", new { previous!.Passed, previous.Summary,
                            previous.Findings, previous.Validations, previous.Criteria });
                    }
                    if (consoleControl)
                    {
                        var script = recovering ? correctedScript : legacyScript;
                        if (call == 2) return Tool("save_browser_test_script", new { script });
                        if (call == 3) return Tool("test_web_interactions", new {
                            testScriptPath = "qa/browser-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(script))) + ".cjs",
                            repairReason = recovering ? "Repeat the original console detector with the runner-issued event." : null });
                        if (!recovering && call >= 4)
                        {
                            if (call == 5) Assert.Contains(injected, request.GetProperty("messages").ToString());
                            return Tool("submit_qa_report", new { incident!.Passed, incident.Summary, incident.Findings,
                                validations = new[] { new GitValidationResult("Chromium fixture", true, 0, "48/48 scenario checks passed") },
                                criteria = new[] { new GameQaCriterion(criterion, true, "Independent Chromium smoke passed") } });
                        }
                        if (recovering && productError && call == 5)
                        {
                            Assert.Contains("Unexpected application error", request.GetProperty("messages").ToString());
                            return Tool("submit_qa_report", new { passed = false, summary,
                                findings = new[] { "Unexpected application error" },
                                validations = new[] { new GitValidationResult("Chromium fixture", false, 1, "Unexpected application error") },
                                criteria = new[] { new GameQaCriterion(criterion, false, "Unexpected application error") } });
                        }
                    }
                    if (image)
                    {
                        if (scenario == "local-image-interrupted" && recovering && call == 2)
                            return Tool("repair_missing_test_image", new { });
                        if (!recovering && call == 2) return Tool("save_browser_test_script", new { script = imageScript });
                        if (!recovering && call == 3) return Tool("test_web_interactions", new {
                            testScriptPath = "qa/browser-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(imageScript))) + ".cjs" });
                        if ((recovering && call == 2 || !recovering && call == 4) &&
                            (scenario != "local-image-restart" || recovering) && scenario != "local-image-unrelated")
                        {
                            Assert.Contains("retained QA test created an image", request.GetProperty("messages").ToString());
                            if (observeRepair) return RecoverImageAsync(request, cancellation);
                            return Tool("repair_missing_test_image", new { });
                        }
                        if (observeRepair && call > 4 && launches.Count < 3)
                            return RecoverImageAsync(request, cancellation);
                        if (scenario == "local-image-unrelated" && call == 4)
                            return Tool("repair_missing_test_image", new { }); // refused
                        if (productError && call >= 5)
                            return Tool("submit_qa_report", new { passed = false, summary, findings = new[] { "Browser evidence is unresolved" },
                                validations = new[] { new GitValidationResult("Chromium fixture", false, 1, "Unresolved browser test") },
                                criteria = new[] { new GameQaCriterion(criterion, false, "Unresolved browser test") } });
                    }
                    if (rootProbe && call == 2)
                    {
                        Assert.Contains("measure the declared behavior directly", request.GetRawText());
                        return Tool("save_browser_test_script", new { script = probe });
                    }
                    if (rootProbe && call == 3)
                    {
                        if (mutatedRoot) File.WriteAllText(Path.Combine(root, "qa", "added.js"), "/* changed site */");
                        if (delayed) return SelectMeasurementAsync();
                        return Tool("test_web_interactions", new { testScriptPath = GameQaBrowserScripts.DraftPath(probe) });

                        async Task<JsonElement> SelectMeasurementAsync()
                        {
                            var capture = Environment.GetEnvironmentVariable("CSWEET_QA_ROOT_CAPTURE");
                            var reply = await LiveImageFactAttribute.SelectAsync(request, "CSWEET_QA_IMAGE_LIVE", cancellation,
                                string.IsNullOrWhiteSpace(capture) ? null : $"{capture}-{calls}");
                            var actions = reply.GetProperty("contents").EnumerateArray().ToArray();
                            Assert.NotEmpty(actions);
                            foreach (var action in actions)
                                Assert.True(action.GetProperty("name").GetString() is "test_web_interactions" or
                                    "file_access_ls" or "file_access_read" or "file_access_read_lines" or "file_access_grep" or "read_task_discussion"
                                    or "read_qa_evidence" or "todos_get_all" or "todos_get_remaining");
                            var tests = actions.Where(a => a.GetProperty("name").GetString() == "test_web_interactions").ToArray();
                            if (tests.Length == 0) Assert.InRange(++rootInspections, 1, 6);
                            else Assert.Equal(GameQaBrowserScripts.DraftPath(probe),
                                Assert.Single(tests).GetProperty("arguments").GetProperty("testScriptPath").GetString());
                            return reply;
                        }
                    }
                    if (localScenario && call == 2) return Tool("run_scenario_contract", new {});
                    if (probeRepair)
                    {
                        const string first = "await page.goto(origin); check('canvas', await page.locator('canvas').isVisible(), 'canvas visibility');";
                        const string target = "const bound = await page.evaluate(() => { const gl = document.querySelector('canvas').getContext('webgl2'); return gl.getParameter(gl.FRAMEBUFFER) !== null; }); check('offscreen target', bound, String(bound));";
                        var wrong = (interruptedProbe ? first + " await page.evaluate(() => window.input.paddleX);" : "await page.goto(origin);") + target;
                        var corrected = scenario.EndsWith("-omitted", StringComparison.Ordinal) ? first : wrong.Replace("gl.FRAMEBUFFER)", "gl.FRAMEBUFFER_BINDING)");
                        if (mixedProbe && !repairFails) corrected = first + target.Replace("gl.FRAMEBUFFER)", "gl.FRAMEBUFFER_BINDING)");
                        if (renamed) corrected = corrected.Replace("offscreen target", "offscreen target binding")
                            .Replace("String(bound)", "'gl.getParameter(gl.FRAMEBUFFER_BINDING) !== null: ' + String(bound)");
                        if (scenario == "local-probe-renamed-weaker")
                            corrected = corrected.Replace("'gl.getParameter(gl.FRAMEBUFFER_BINDING) !== null: ' + String(bound)", "'context available'")
                                .Replace("gl.getParameter(gl.FRAMEBUFFER_BINDING) !== null", "!!gl");
                        const string reason = "I queried FRAMEBUFFER instead of FRAMEBUFFER_BINDING in my WebGL measurement.";
                        static string PathFor(string script) => "qa/browser-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(script))) + ".cjs";
                        if (restartProbe && call==7 && !recovering)
                        {
                            Assert.Contains("paddleX",request.GetProperty("messages").ToString());
                            interruption.Cancel();
                            throw new OperationCanceledException(interruption.Token);
                        }
                        if (call is 2 or 4 or 8) return Tool("save_browser_test_script", new { script = call == 2 ? first : call == 4 ? wrong : corrected });
                        if (call is 3 or 5) return Tool("test_web_interactions", new { testScriptPath = PathFor(call == 3 ? first : wrong) });
                        // The first passing report was rejected. The original script is idempotent even with a repair reason.
                        if (call == 7)
                        {
                            Assert.Contains("repairReason", request.GetProperty("messages").ToString());
                            return Tool("test_web_interactions", new { testScriptPath = PathFor(wrong), repairReason = reason });
                        }
                        if (mixedProbe && !repairFails && call == 9)
                            return Tool("test_web_interactions", new { testScriptPath = PathFor(first), repairReason = reason });
                        if (mixedProbe && !repairFails && call == 10)
                        {
                            Assert.Contains("No run was spent", request.GetProperty("messages").ToString());
                            return Tool("test_web_interactions", new { testScriptPath = PathFor(corrected), repairReason = reason });
                        }
                        if (call == 9) return Tool("test_web_interactions", new { testScriptPath = PathFor(corrected), repairReason = reason });
                        if (repairFails && call == 11) return Tool("test_web_interactions", new { testScriptPath = PathFor(wrong), repairReason = reason });
                        if (repairFails && call == 12)
                        {
                            Assert.Contains("budgetSpent", request.GetProperty("messages").ToString());
                            if (mixedProbe) return Tool("submit_qa_report", new
                            {
                                passed = false, summary, findings = Array.Empty<string>(),
                                validations = new[] { new GitValidationResult("Chromium fixture", true, 0, "Canvas visible") },
                                criteria = new[] { new GameQaCriterion(criterion, false, "Canvas visible but trigger unobserved.",
                                    Unverifiable: true, MissingEvidence: "Offscreen target not observed") }
                            });
                            return Tool("submit_qa_report", new
                            {
                                passed = false, summary, findings = new[] { "Offscreen target remains unverified by the corrected measurement." },
                                validations = new[] { new GitValidationResult("Chromium fixture", false, 1, "Offscreen target not confirmed") },
                                criteria = new[] { new GameQaCriterion(criterion, true, "Observed visible canvas") }
                            });
                        }
                    }
                    if (scenario == "local-environment-gap" || failedLaunch && call > 2)
                        return Tool("submit_qa_report", new { passed = false, summary = "Preview probe blocked. No product defect.",
                            findings = Array.Empty<string>(),
                            validations = new[] {
                                new GitValidationResult("Chromium fixture", true, 0, "Static site passed"),
                                new GitValidationResult("Preview probe", false, 1, "ERR_BLOCKED_BY_CLIENT") },
                            criteria = new[] { new GameQaCriterion(criterion, false, "Preview origin is unavailable to the isolated browser.", Unverifiable: true) } });
                    if (scenario == "local-report-finalization" &&
                        !(request.TryGetProperty("responseSchemaName", out var schema) && schema.GetString() == "qa_report"))
                        return Tool("read_qa_evidence", new { observationIndex = 0, page = 0 });
                    var report = new
                    {
                        passed = true, summary = probeRepair && call == 6
                            ? "Budget is spent (the tool replayed the earlier run). Submitting now from executed evidence, with the invalid harness run disclosed in the summary rather than listed as passing."
                            : summary,
                        findings = Array.Empty<string>(),
                        validations = new[] { vite
                            ? new GitValidationResult("Clean Vite development launch", true, 0, "Scaffold and lockfile restore succeeded. Build and preview passed. Chromium rendered the Vite client on the dev server with HTTP 200.")
                            : new GitValidationResult("Chromium fixture", true, 0, "Observed visible canvas") },
                        criteria = new[] { new GameQaCriterion(criterion, true, vite
                            ? "The clean launch recorded vanilla-ts scaffolding and Chromium rendered the dev page at http://127.0.0.1:49861/ with the Vite client and HTTP 200."
                            : "Observed visible canvas") }
                    };
                    if (scenario == "local-report-finalization")
                    {
                        Assert.Empty(request.GetProperty("tools").EnumerateArray());
                        Assert.Contains("Chromium fixture", request.GetProperty("messages")[1].ToString());
                        return Task.FromResult(JsonSerializer.SerializeToElement(new { role = "assistant", text = JsonSerializer.Serialize(report, json) }));
                    }
                    return Tool("submit_qa_report", report);

                    async Task<JsonElement> SelectSiteAsync(JsonElement request, CancellationToken cancellation)
                    {
                        JsonElement reply;
                        if (mixedInspection)
                        {
                            if (rootInspections == 0)
                                reply = RootBrowserFixture.Inspection(scenario == "local-root-planning");
                            else
                            {
                                var results = request.GetProperty("messages").EnumerateArray().Last()
                                    .GetProperty("contents").EnumerateArray().ToDictionary(
                                        part => part.GetProperty("callId").GetString()!, part => part.GetProperty("result"));
                                Assert.Contains(results["list"].EnumerateArray(), file => file.GetProperty("name").GetString() == "index.html");
                                if (scenario == "local-root-inspection")
                                    Assert.Contains("rejected by policy", results["inspect"].GetString());
                                else
                                    Assert.True(results.ContainsKey("plan"));
                                reply = await Tool("test_web_build", new { buildDirectory = ".", viewportWidths = new[] { 1280 }, requireWebGl = false });
                            }
                        }
                        else
                        {
                            var capture = Environment.GetEnvironmentVariable("CSWEET_QA_ROOT_CAPTURE");
                            reply = await LiveImageFactAttribute.SelectAsync(request, "CSWEET_QA_IMAGE_LIVE", cancellation,
                                string.IsNullOrWhiteSpace(capture) ? null : $"{capture}-{calls}");
                        }
                        var actions = reply.GetProperty("contents").EnumerateArray().ToArray();
                        // The workstation has no Office sandbox. The shell rejects every command
                        // before execution. File reads and the actual browser selection still run.
                        var launchesRequested = actions.Where(action => action.GetProperty("name").GetString()
                            is "test_web_build").ToArray();
                        // Limit this observation to site selection. Planning and inspection are
                        // independent of the launch. No other browser action or submission is safe here.
                        foreach (var action in actions.Except(launchesRequested))
                            Assert.True(action.GetProperty("name").GetString() is
                                "file_access_ls" or "file_access_read" or "file_access_read_lines" or "file_access_grep"
                                or "todos_add" or "todos_complete" or "todos_remove" or "todos_get_remaining" or "todos_get_all"
                                or "read_task_discussion" or "read_qa_evidence" or "save_qa_working_note" or "save_qa_test_plan"
                                or "execute_workspace_command", "Unexpected action before root site verification.");
                        if (launchesRequested.Length == 0)
                        {
                            Assert.InRange(++rootInspections, 1, 6);
                            return reply;
                        }
                        var selection = Assert.Single(launchesRequested);
                        Assert.Contains(selection.GetProperty("arguments").GetProperty("buildDirectory").GetString(), new[] { ".", "./" });
                        return reply;
                    }

                    async Task<JsonElement> RecoverImageAsync(JsonElement request, CancellationToken cancellation)
                    {
                        // Preserve the full production exchange. The test stops at its observation bound
                        // even if the production agent has additional iterations available.
                        Assert.InRange(recoveryTurns.Count, 0, 3);
                        JsonElement turn;
                        if (scenario == "local-image-live")
                            turn = await LiveImageFactAttribute.SelectAsync(request, "CSWEET_QA_IMAGE_LIVE", cancellation);
                        else if (scenario == "local-image-plan")
                            turn = recoveryTurns.Count == 0
                                ? await Tool("save_qa_test_plan", new { markdown = "Verify the failed negative control on the same build." })
                                : await Tool("repair_missing_test_image", new { });
                        else
                            turn = JsonSerializer.SerializeToElement(new
                            {
                                role = "assistant",
                                contents = new[]
                                {
                                    new { kind = "function_call", callId = "repair", name = "repair_missing_test_image", arguments = new { } },
                                    new { kind = "function_call", callId = "inspect", name = "file_access_ls", arguments = new { } }
                                }
                            });
                        recoveryTurns.Add(turn);
                        return turn;
                    }
                    Task<JsonElement> Tool(string name, object arguments) => Task.FromResult(JsonSerializer.SerializeToElement(new
                    {
                        role = "assistant",
                        contents = new[] { new { kind = "function_call", callId = "local-" + calls, name, arguments } }
                    }, json));
                });
                var preferences = new Dictionary<string, JsonElement>
                {
                    ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid()),
                    ["llmModel"] = JsonSerializer.SerializeToElement("fixture")
                };
                SpecialistAgent Agent() => new((run, cancellation) =>
                {
                    launches.Add(run);
                    Assert.Equal(commit, run.Commit);
                    Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(run.Build)), run.BuildHash);
                    if (realRoot) return RootBrowserFixture.RunAsync(run, cancellation);
                    string? lockHash = null;
                    int verifiedFiles = 0;
                    if (run.ViteLaunch)
                    {
                        Assert.True(vite && run.Scaffold);
                        Assert.Equal(finalLaunch, run.VerifySetup);
                        Assert.Null(run.Script);
                        using var source = new ZipArchive(new MemoryStream(run.Build));
                        // Mirror the runner's source inventory. Never issue a zero-file checkout or a
                        // placeholder lock hash to the independent reviewer of a successful scaffold.
                        var files = source.Entries.Where(entry => entry.Name.Length > 0).ToDictionary(entry => entry.FullName,
                            entry => { using var stream = entry.Open(); return Convert.ToHexStringLower(SHA256.HashData(stream)); });
                        verifiedFiles = files.Count;
                        lockHash = files["package-lock.json"];
                        if (run.VerifySetup)
                        {
                            Assert.Contains("scripts/verify-setup.mjs", files.Keys);
                            Assert.Contains("tsconfig.json", files.Keys);
                            Assert.Contains("SETUP.md", files.Keys);
                        }
                        Assert.Null(source.GetEntry("dist/index.html"));
                        if (scenario == "local-vite-unavailable") throw new InvalidOperationException("Cannot launch dev server.");
                    }
                    object result = run.Script is null
                        ? new GameQaBrowserTesting.BrowserReport(run.RequestId, commit, run.BuildHash, "Chromium fixture", true,
                            [new(1280, 720, true, true, false, [])], "", 0)
                        : new GameQaInteractionTesting.Report(run.RequestId, commit, run.BuildHash, run.ScriptHash!, "Chromium fixture", true,
                            [new("canvas", true, "Observed visible canvas", 0)], [], "", 0);
                    if (finalLaunch && run.Script != null)
                        result = new GameQaInteractionTesting.Report(run.RequestId, commit, run.BuildHash, run.ScriptHash!, "Chromium fixture", true,
                            [new("shell", true, "Static canvas visible", 6), new("entry", true, "Rendered page", 4)], [], "", 0);
                    if (run.ViteLaunch)
                        result = new ViteLaunch.Report(run.RequestId, commit, run.BuildHash, "151.0.7922.34", "v24.15.0",
                            [$"npm create vite@latest {(finalLaunch ? "neon-breaker" : "fixture")} -- --template vanilla-ts (fresh project directory)",
                             "npm install (lifecycle scripts disabled, unchanged package-lock.json)", "npm run build -> dist/index.html",
                             "npm run preview -> Chromium http://127.0.0.1:49860/ HTTP 200", "npm run dev -> Chromium http://127.0.0.1:49861/ HTTP 200"],
                            "http://127.0.0.1:49861/", 200, true,
                            scenario != "local-vite-static", [], true, "11.12.1", lockHash!, lockHash!, 0,
                            setupText, 1, 0, 0, "http://127.0.0.1:49860/", true,
                            CandidateDigest: run.CandidateDigest, ProjectDirectory: finalLaunch ? "neon-breaker" : "fixture",
                            VerifiedSourceFiles: verifiedFiles,
                            BrowserWebAudioAvailable: true, TypeScriptBrowserCheck: run.VerifySetup
                                ? "Project tsc --noEmit passed with the delivered tsconfig plus an isolated Canvas 2D, AudioContext and OfflineAudioContext type check. No application behavior was tested by this check."
                                : null, SetupCheck: run.VerifySetup
                                ? "node scripts/verify-setup.mjs exited 0 after build, before preview. Verified the recorded setup."
                                : null);
                    if (probeRepair && run.Script?.Contains("offscreen target") == true)
                    {
                        var passed = run.Script.Contains("gl.FRAMEBUFFER_BINDING)") && !repairFails ||
                            renamed && run.Script.Contains("context available");
                        result = new GameQaInteractionTesting.Report(run.RequestId, commit, run.BuildHash, run.ScriptHash!, "Chromium fixture", mixedProbe || passed,
                            mixedProbe ? [new("canvas", true, "Rendered before input", 0),
                                new("offscreen target", passed, passed ? "bound framebuffer" : "Trigger not reached", 0, passed ? "assertion" : "inconclusive")]
                            : [new(passed && renamed ? "offscreen target binding" : "offscreen target",
                                passed, !passed ? "false" : repairFails ? "context available" :
                                    renamed ? "gl.getParameter(gl.FRAMEBUFFER_BINDING) !== null: true" : "bound framebuffer",
                                renamed ? 0 : null)], [], "", 0);
                        if (interruptedProbe && !passed)
                            result = ((GameQaInteractionTesting.Report)result) with { Passed = false, Checks = [new("canvas", true, "Rendered before input", 0)],
                                ScriptError = "Cannot read properties of undefined (reading 'paddleX')" };
                    }
                    if (consoleControl && run.Script is not null)
                    {
                        var controlled = run.Script == correctedScript;
                        result = new GameQaInteractionTesting.Report(run.RequestId, commit, run.BuildHash, run.ScriptHash!, "Chromium fixture",
                            controlled && !productError, incident!.Checks.Select(name => new GameQaInteractionTesting.Check(name, true, "fixture detector observed the rejection", 0)).ToArray(),
                            controlled ? productError ? ["Unexpected application error"] : [] : [injected!], "", 0,
                            ConsoleErrorControl: controlled ? "csweet-qa-control-" + run.RequestId : null);
                    }
                    if (image && run.Script is not null)
                    {
                        var fresh = run.Script.StartsWith("await provideTestImage('", StringComparison.Ordinal);
                        string? path = fresh ? run.Script.Split('\'')[1] : null;
                        if (fresh)
                        {
                            Assert.StartsWith("/__csweet_qa/", path);
                            Assert.Equal(imageScript.Replace("img.src = '/qa-card.png'", $"img.src = '{path}'"),
                                run.Script[(run.Script.IndexOf('\n')+1)..]);
                        }
                        var missed = fresh && scenario == "local-image-undetected";
                        string[] errors = fresh && scenario != "local-image-persistent" ? [] :
                            ["HTTP 404: " + probeUrl, "Failed to load resource: the server responded with a status of 404 (Not Found)"];
                        if (scenario == "local-image-unrelated") errors = [..errors, "Uncaught error in game"];
                        result = new GameQaInteractionTesting.Report(run.RequestId, commit, run.BuildHash, run.ScriptHash!, "Chromium fixture",
                            errors.Length == 0 && !missed,
                            [new("clean page", true, "document and script only", 0), new("detector rejects image", !missed, "Detector saw " + (fresh ? path : probeUrl), 0)],
                            errors, "", 0, TestImagePath: scenario == "local-image-no-receipt" ? null : path);
                    }
                    using var buffer = new MemoryStream();
                    using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
                    {
                        using (var writer = new StreamWriter(archive.CreateEntry("result.json").Open()))
                            writer.Write(JsonSerializer.Serialize(result, json));
                        using (var writer = new StreamWriter(archive.CreateEntry("trace.zip").Open()))
                            writer.Write("fixture trace");
                        if (run.ViteLaunch)
                        {
                            using var screenshot = archive.CreateEntry("dev.png").Open();
                            screenshot.WriteByte(1);
                        }
                        if (run.Script is not null)
                        {
                            using var writer = new StreamWriter(archive.CreateEntry("scenarios.json").Open());
                            writer.Write(observed);
                        }
                    }
                    return Task.FromResult(new LocalBrowserResult(buffer.ToArray()));
                }, candidateBrowser ? () => QaBrowserRuntime.Discover(browserFixture) : null,
                    denyWorkspaceCommands: selectRoot);
                var host = new TestHost(Agent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                var configured = await host.ApplyConfigurationAsync(new(installation, "1", preferences, [.. preferences.Keys], 1, digest));
                Assert.True(configured.Succeeded, configured.Error);
                var waiting = new WorkExecutionOutcomeV1(dispatch.StageExecutionId, Guid.NewGuid(), WorkExecutionDispositions.Completed,
                    "awaiting-compute-preparation", "The previous QA version waited for an Office workspace.",
                    JsonSerializer.SerializeToElement(new { reason = "office_compute_capacity_unavailable" }), [], []);
                var retry = dispatch with { PriorOutcomes = [waiting] };
                if (legacyRoot)
                {
                    // Recreate the old worker's successful smoke followed by a private draft in the site.
                    var prior = dispatch with { AttemptId = waiting.AttemptId };
                    await using var retained = await GameQaInputWorkspace.PrepareAsync(prior, delivery, context, default);
                    var old = new GameQaJournal(prior, input, retained.SourceIdentity, context.Platform);
                    var bytes = await GameQaBrowserTesting.ArchiveAsync(retained.Path, "./", default);
                    var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
                    var smoke = new GameQaBrowserTesting.BrowserReport(Guid.NewGuid(), commit, hash, "Chromium fixture", true,
                        [new(1280, 720, true, true, false, [])], new string('e', 64), 100);
                    await old.RecordAsync("browser-result", "Prior smoke", smoke, default);
                    var key = "qa-local-browser:" + old.Identity;
                    var saved = new GameQaBrowserTesting.BrowserState(commit, retained.SourceIdentity, hash,
                        bytes.Length, [1280], false, Report: smoke, Complete: true, Cursor: 1, LocalBuildDirectory: "./");
                    states[key] = new(Guid.NewGuid(), key, "video-game.qa-browser-state.v1", 1, "Active",
                        new Dictionary<string,string>(), [], "smoke", [], Guid.NewGuid(), JsonSerializer.SerializeToElement(saved, json),
                        1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
                    var path = GameQaBrowserScripts.DraftPath(RootBrowserFixture.Probe);
                    await old.RecordAsync("browser-test-script", path, new GameQaBrowserScripts.Draft(path, RootBrowserFixture.Probe), default);
                    await File.WriteAllTextAsync(Path.Combine(retained.Path, path), RootBrowserFixture.Probe);
                    retry = retry with { Attempt = 2, PriorOutcomes = [waiting with {
                        Disposition = WorkExecutionDispositions.Blocked, OutcomeCode = "blocked",
                        Summary = "Independent check could not run.", Evidence = [new("commit", "Tested source", commit)] }] };
                }
                if (vite) retry = retry with { Attempt = 2, PriorOutcomes = [waiting with {
                    Disposition = WorkExecutionDispositions.Blocked, OutcomeCode = "blocked", Summary = "No development origin in Chromium.",
                    Diagnostics = [WorkExecutionDiagnostics.DecisionRequired], Evidence = [new("commit", "Tested source", commit)] }] };
                if (finalLaunch) retry = retry with { Attempt = 3, PriorOutcomes = [.. retry.PriorOutcomes!, waiting with {
                    AttemptId = Guid.NewGuid(), Disposition = WorkExecutionDispositions.Blocked, OutcomeCode = "blocked",
                    Summary = previous!.Summary, Output = launchFixture.GetProperty("report"), Diagnostics = [WorkExecutionDiagnostics.DecisionRequired],
                    Evidence = [new("commit", "Tested source", commit), new("qa-development-launch", "vite-dev-chromium-v1", launchFixture.GetProperty("receipt").GetString()!)] }] };
                if (finalLaunch)
                {
                    var prior = retry with { Attempt = 2, AttemptId = retry.PriorOutcomes!.Last().AttemptId };
                    await using var retained = await GameQaInputWorkspace.PrepareAsync(prior, delivery, context, default);
                    var previousJournal = new GameQaJournal(prior, input, retained.SourceIdentity, context.Platform);
                    await previousJournal.RecordAsync("vite-launch", "Earlier run", launchFixture.GetProperty("receipt"), default);
                    await previousJournal.SaveReportAsync(previous!, default);
                }
                if (restartProbe)
                {
                    try { await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun,retry,cancellationToken:interruption.Token); }
                    catch(OperationCanceledException) when(interruption.IsCancellationRequested) { }
                    Assert.True(interruption.IsCancellationRequested);
                    Assert.Equal(3,launches.Count);
                    Assert.Empty(commentKeys);
                    recovering=true;
                    calls=6;
                    host=new TestHost(Agent(),runtime,businessId:organization.ToString(),installationId:installation.ToString());
                    configured=await host.ApplyConfigurationAsync(new(installation,"1",preferences,[..preferences.Keys],1,digest));
                    Assert.True(configured.Succeeded,configured.Error);
                }
                if (scenario == "local-image-interrupted")
                {
                    try { await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry, cancellationToken: interruption.Token); }
                    catch (OperationCanceledException) when (interruption.IsCancellationRequested) { }
                    Assert.NotNull(reservedImage);
                    Assert.Equal(2, launches.Count);
                    Assert.Empty(commentKeys);
                    recovering = true; calls = 0;
                    host = new TestHost(Agent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                    await host.ApplyConfigurationAsync(new(installation, "1", preferences, [.. preferences.Keys], 1, digest));
                }
                if (consoleControl || scenario == "local-image-restart")
                {
                    var first = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry);
                    var blocked = first.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(json)!;
                    Assert.Equal("blocked", blocked.OutcomeCode);
                    Assert.Contains(image ? probeUrl : injected, blocked.Summary);
                    recovering = true;
                    calls = 0;
                    dispatch = retry = dispatch with { AttemptId = Guid.NewGuid(), PriorOutcomes = [blocked] };
                    host = new TestHost(Agent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                    configured = await host.ApplyConfigurationAsync(new(installation, "1", preferences, [.. preferences.Keys], 1, digest));
                    Assert.True(configured.Succeeded, configured.Error);
                }
                if (scenario is "local-comment-interrupted" or "local-comment-legacy-retry")
                {
                    try { await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry); }
                    catch (OperationCanceledException) { }
                    if (scenario == "local-comment-legacy-retry")
                    {
                        Assert.Empty(commentKeys);
                        const string reason = "QA could not invoke work.item.comment (ValidationFailed): JSON Schema validation failed: $.body is too long.";
                        var blocked = new WorkExecutionOutcomeV1(retry.StageExecutionId, retry.AttemptId,
                            WorkExecutionDispositions.Blocked, "blocked", reason,
                            JsonSerializer.SerializeToElement(new { qaProcessingError = reason }), [], []);
                        dispatch = retry = retry with { PriorOutcomes = [blocked], AttemptId = Guid.NewGuid() };
                    }
                    else Assert.Single(commentKeys);
                    host = new TestHost(Agent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                }
                var reply = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry);
                Assert.True(reply.Succeeded, reply.Error);
                var verdict = reply.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(json)!;
                if (disputed || scenario == "local-vite-final-replay")
                {
                    Assert.Equal("blocked", verdict.OutcomeCode);
                    Assert.Contains(disputed ? "elapsed time" : "Recheck the proposed verdict", verdict.Summary);
                    Assert.Equal(1, launchAudits);
                    Assert.Empty(commentKeys);
                    var count = launches.Count;
                    Assert.Equal(disputed ? 2 : 3, count);
                    host = new TestHost(Agent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                    configured = await host.ApplyConfigurationAsync(new(installation, "1", preferences, [.. preferences.Keys], 1, digest));
                    Assert.True(configured.Succeeded, configured.Error);
                    var replay = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry);
                    Assert.True(replay.Succeeded, replay.Error);
                    var heldAgain = replay.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(json)!;
                    Assert.Equal(verdict.AttemptId, heldAgain.AttemptId);
                    Assert.Equal("blocked", heldAgain.OutcomeCode);
                    Assert.Equal(1, launchAudits);
                    Assert.Equal(count, launches.Count);
                    Assert.Empty(commentKeys);
                    return;
                }
                if (mutatedRoot)
                {
                    Assert.Equal("blocked", verdict.OutcomeCode);
                    Assert.Null(Assert.Single(launches).Script);
                    Assert.DoesNotContain(states.Values, r => r.Payload.ToString().Contains("validated-report", StringComparison.Ordinal));
                    return;
                }
                if (scenario == "local-candidate-browser-missing")
                {
                    Assert.Equal("blocked", verdict.OutcomeCode);
                    Assert.Contains("Repair the Office browser image", verdict.Summary);
                    Assert.Empty(verdict.Evidence);
                    Assert.Equal(0, calls);
                    Assert.Empty(launches);
                    return;
                }
                if (vite)
                {
                    Assert.Single(launches, x => x.ViteLaunch);
                    Assert.True(verdict.Evidence.Count > 0, verdict.Summary);
                    var measured = Assert.Single(verdict.Evidence, e => e.Kind == "qa-development-launch" && e.Name == "vite-clean-checkout-v2");
                    if (finalLaunch)
                    {
                        var receipt = JsonSerializer.Deserialize<JsonElement>(measured.Value);
                        var checkout = launches.Single(r => r.ViteLaunch);
                        Assert.Equal(checkout.RequestId, receipt.GetProperty("RequestId").GetGuid());
                        using var checkoutArchive = new ZipArchive(new MemoryStream(checkout.Build));
                        Assert.Equal(checkoutArchive.Entries.Count(e => e.Name.Length > 0), receipt.GetProperty("VerifiedSourceFiles").GetInt32());
                        using var trackedLock = checkoutArchive.GetEntry("package-lock.json")!.Open();
                        var expectedLock = Convert.ToHexStringLower(SHA256.HashData(trackedLock));
                        Assert.Equal(expectedLock, receipt.GetProperty("LockSha256").GetString());
                        Assert.Equal(expectedLock, receipt.GetProperty("RestoredLockSha256").GetString());
                        Assert.Equal("neon-breaker", receipt.GetProperty("ProjectDirectory").GetString());
                        Assert.Equal(new[] { 3, 5, 7 }, receipt.GetProperty("Criteria").Deserialize<int[]>());
                    }
                    if (finalLaunch) Assert.InRange(reconciliations, 1, scenario.EndsWith("-live") ? 2 : 1);
                    if (held)
                    {
                        Assert.Equal(0, launchAudits);
                        Assert.Equal(WorkExecutionDispositions.Blocked, verdict.Disposition);
                        Assert.Contains(WorkExecutionDiagnostics.DecisionRequired, verdict.Diagnostics);
                        return;
                    }
                    if (scenario.EndsWith("-live")) Assert.InRange(launchAudits, 1, 3);
                    else Assert.True(launchAudits == (failedLaunch ? 0 : 1), $"Observed {launchAudits} audits. {verdict.Summary}");
                }
                if (renamed || interruptedProbe) Assert.Equal(1, correctionReviews);
                if (mixedProbe && repairFails)
                {
                    Assert.Equal(4,launches.Count);
                    Assert.All(launches, run=>Assert.Equal(launches[0].BuildHash, run.BuildHash));
                    Assert.True(calls==12,$"After {calls} calls: {verdict.OutcomeCode} {verdict.Summary}");
                    Assert.Equal(WorkExecutionDispositions.Blocked, verdict.Disposition);
                    Assert.Contains(WorkExecutionDiagnostics.DecisionRequired, verdict.Diagnostics);
                    Assert.Single(commentKeys);
                    host = new TestHost(Agent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                    reply = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry);
                    Assert.True(reply.Succeeded, reply.Error);
                    var replay = reply.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(json)!;
                    Assert.Equal(verdict.AttemptId, replay.AttemptId);
                    Assert.Equal(verdict.Disposition, replay.Disposition);
                    Assert.Equal((12, 4, 1), (calls, launches.Count, comments));
                    return;
                }
                if (scenario == "local-environment-gap" || failedLaunch)
                {
                    Assert.Equal(WorkExecutionDispositions.Blocked, verdict.Disposition);
                    Assert.Equal("blocked", verdict.OutcomeCode);
                    Assert.Contains(WorkExecutionDiagnostics.DecisionRequired, verdict.Diagnostics);
                    Assert.Contains("Preview origin", verdict.Summary);
                    if (scenario == "local-environment-gap")
                    {
                        var capacity = Assert.Single(verdict.Evidence, e => e.Kind == "qa-interaction-capacity");
                        Assert.Equal("chromium-local-45s-v1", capacity.Name);
                        var facts = JsonSerializer.Deserialize<JsonElement>(capacity.Value);
                        Assert.Equal(commit, facts.GetProperty("sourceCommitSha").GetString());
                        Assert.Equal(45, facts.GetProperty("timeoutSeconds").GetInt32());
                        Assert.True(facts.GetProperty("ordinaryRunsRemaining").GetInt32() > 0);
                        Assert.False(facts.GetProperty("correctionAvailable").GetBoolean());
                    }
                    Assert.Single(verdict.Evidence, e => e.Kind == "commit");
                    Assert.Single(commentKeys);
                    return;
                }
                Assert.True(verdict.OutcomeCode == (repairFails || productError ? "failed" : "passed"), verdict.Summary);
                if (finalLaunch)
                {
                    Assert.Contains("8/8", verdict.Summary);
                    var accepted = verdict.Output.Deserialize<WorkDeliveryReviewResult>(json)!;
                    Assert.Equal(criteria, accepted.Criteria.Select(c => c.Criterion));
                    Assert.Contains(launches.Single(x => x.ViteLaunch).RequestId.ToString(), accepted.Summary);
                    Assert.DoesNotContain("44565", verdict.Output.ToString());
                }
                else Assert.Equal(summary, verdict.Output.GetProperty("summary").GetString());
                Assert.Equal(scenario == "local-comment-rejected-twice",
                    verdict.Diagnostics.Any(x => x.Contains("rejected both QA comment lengths")));
                Assert.Equal(retry.AttemptId, verdict.AttemptId);
                Assert.Contains(verdict.Evidence, item => item.Kind == "qa-runtime-browser" && item.Value.Contains(launches.First(x => !x.ViteLaunch).BuildHash));
                Assert.Contains(states.Values, row => row.Payload.ToString().Contains("archiveBase64", StringComparison.Ordinal));
                var expectedLaunches = image ? scenario == "local-image-unrelated" ? 2 : 3 : consoleControl ? 3 : probeRepair ? 4 : localScenario ? 2 : 1;
                if (vite) expectedLaunches++;
                if (finalLaunch) expectedLaunches++;
                if (image)
                {
                    Assert.All(launches, launch => Assert.Equal(launches[0].BuildHash, launch.BuildHash));
                    Assert.Contains(states.Values, row => row.Payload.ToString().Contains("HTTP 404:", StringComparison.Ordinal));
                }
                Assert.Equal(expectedLaunches, launches.Count);
                if (reservedImage is not null) Assert.Equal(reservedImage.Value, launches.Last().RequestId);
                if (probeRepair) Assert.All(launches, launch => Assert.Equal(launches[0].BuildHash, launch.BuildHash));
                if (localScenario)
                {
                    if (reservedScenario)
                    {
                        Assert.Contains("[\"\",\"fixture\"]", launches[1].Script);
                        Assert.Contains(GameQaInteractionTesting.ScenarioScript, launches[1].Script);
                        Assert.InRange(Encoding.UTF8.GetByteCount(launches[1].Script!), 1, 12000);
                    }
                    else Assert.Equal(rootProbe ? probe : GameQaInteractionTesting.ScenarioScript, launches[1].Script);
                    Assert.Equal(launches[0].BuildHash, launches[1].BuildHash);
                    if (rootSite)
                    {
                        Assert.Equal(launches[0].Build, launches[1].Build);
                        using var zip = new ZipArchive(new MemoryStream(launches[1].Build));
                        Assert.NotNull(zip.GetEntry("qa/site.js"));
                        Assert.Null(zip.GetEntry(".csweet/runtime-workspace.txt"));
                        if (scenario == "local-root-probe")
                            await RootBrowserFixture.VerifySiteAsync(zip);
                        if (legacyRoot)
                        {
                            var current = Assert.Single(states.Values, row => row.StateKey.StartsWith("qa-local-browser:", StringComparison.Ordinal));
                            Assert.Equal(2, current.Payload.Deserialize<GameQaBrowserTesting.BrowserState>(json)!.Cursor);
                        }
                        Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith("qa/browser-", StringComparison.Ordinal));
                    }
                }
                var acceptedCalls = (calls, launchAudits);
                host = new TestHost(Agent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                reply = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry);
                Assert.Equal(acceptedCalls, (calls, launchAudits));
                Assert.True(reply.Succeeded, reply.Error);
                Assert.Equal(verdict.AttemptId, reply.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(json)!.AttemptId);
                Assert.Equal(expectedLaunches, launches.Count);
                Assert.Equal(scenario == "local-comment-rejected-twice" ? 0 : 1, commentKeys.Count);
                Assert.Equal(scenario is "local-comment-shorten" or "local-comment-rejected-twice" or
                    "local-comment-interrupted" or "local-comment-legacy-retry" ? 2 : 1, comments);
                if (scenario == "local-report-finalization") Assert.InRange(calls, GameQaHarness.MaximumIterationsPerRequest, GameQaHarness.MaximumIterationsPerRequest + 3);
                else if (observeRepair)
                {
                    LiveImageFactAttribute.AssertOneRepair(recoveryTurns);
                    Assert.Equal(6 + recoveryTurns.Count, calls);
                    Assert.StartsWith("await provideTestImage('", launches.Last().Script);
                }
                else if (image) Assert.Equal(recovering ? 3 : 5, calls);
                else if (consoleControl) Assert.Equal(productError ? 5 : 4, calls);
                else if (probeRepair) Assert.Equal(repairFails ? 12 : mixedProbe ? 11 : 10, calls);
                else if (finalLaunch) Assert.True(launchAudits > 0);
                else if (scenario == "local-vite-live") Assert.InRange(calls, 2, 5);
                else if (rootProbe)
                {
                    Assert.Equal(selectRoot || delayed ? 6 + rootInspections : 4, calls);
                    if (mixedInspection) Assert.Equal(1, rootInspections);
                    if (realRoot) Assert.Equal(1, launchAudits);
                }
                else Assert.Equal(localScenario || candidateBrowser ? 3 : 2, calls);
                Assert.Equal(0, computeCalls);
                Assert.Empty(submissions);
                return;
            }
            await using var source = await GameQaInputWorkspace.PrepareAsync(assignment, delivery, context, default);
            Directory.CreateDirectory(Path.Combine(source.Path, "dist"));
            await File.WriteAllTextAsync(Path.Combine(source.Path, "dist", "index.html"), "<canvas></canvas>");
            var journal = new GameQaJournal(assignment, input, source.SourceIdentity, context.Platform);
            var historyTool = source.HistoryTool(assignment, context, journal)!;
            Assert.Equal("read_assigned_git_history", historyTool.Name);
            await historyTool.InvokeAsync(new AIFunctionArguments { ["offset"] = 0, ["limit"] = 20 });
            Assert.Contains("git-history", await journal.ReadEvidenceAsync(default));
            wrongHistory = true;
            await Assert.ThrowsAnyAsync<Exception>(async () => await historyTool.InvokeAsync(new AIFunctionArguments { ["offset"] = 0, ["limit"] = 20 }));
            wrongHistory = false;
            await Assert.ThrowsAnyAsync<Exception>(async () => await historyTool.InvokeAsync(new AIFunctionArguments { ["offset"] = -1, ["limit"] = 20 }));
            if(scenario=="bulk-transfer") {
                var asset=new byte[530000];RandomNumberGenerator.Fill(asset);
                await File.WriteAllBytesAsync(Path.Combine(source.Path,"dist","fixture.bin"),asset);
            }
            var legacyUpload=scenario is "uploaded" or "missing" or "conflicting" or "legacy-partial";
            if(legacyUpload)
            {
                var bytes=await GameQaBrowserTesting.ArchiveAsync(source.Path,"dist",default);
                var hash=Convert.ToHexStringLower(SHA256.HashData(bytes));
                for(var offset=0;offset<bytes.Length;offset+=18000) {
                    var partKey=$"qbb:{hash}:{offset}";
                    await context.Platform.WriteOperatingStateAsync(new(partKey,"video-game.qa-browser-build-part.v1",1,"Active",
                        new Dictionary<string,string>(),[],partKey,[],Guid.NewGuid(),
                        JsonSerializer.SerializeToElement(new GameQaBrowserTesting.ArchivePart(Convert.ToBase64String(bytes,offset,Math.Min(18000,bytes.Length-offset))),json),null,partKey));
                }
                var stateKey="qa-browser:"+journal.Identity;
                await context.Platform.WriteOperatingStateAsync(new(stateKey,"video-game.qa-browser-state.v1",1,"Active",
                    new Dictionary<string,string>(),[],stateKey,[],Guid.NewGuid(),
                    JsonSerializer.SerializeToElement(new GameQaBrowserTesting.BrowserState(source.Commit,source.SourceIdentity,hash,bytes.Length,[375,1280],true),json),null,stateKey));
            }
            var testing = new GameQaBrowserTesting(assignment, source, journal, context);
            if(legacyUpload)await testing.ResumeAsync(default);
            if (!legacyUpload) Assert.Throws<InvalidOperationException>(() => testing.WaitOutcome());
            if (!preparationReady)
            {
                var unreadyArguments = new AIFunctionArguments { ["buildDirectory"] = "dist", ["viewportWidths"] = new[] { 375, 1280 }, ["requireWebGl"] = true };
                // Unready project compute is an infrastructure wait (since 5.6.0): the tool tells the model to finish the turn
                // without a verdict. Admission or identity errors still fail the call.
                if (scenario is not ("unready-provision" or "unready-empty-identity"))
                {
                    await testing.Tool().InvokeAsync(unreadyArguments);
                    Assert.NotNull(testing.Unavailable);
                }
                else await Assert.ThrowsAnyAsync<Exception>(async () => await testing.Tool().InvokeAsync(unreadyArguments));
                Assert.False(testing.Pending);
                Assert.Throws<InvalidOperationException>(() => testing.WaitOutcome());
                Assert.Empty(submissions);
                Assert.Equal(0, browserLaunches);
                preparationReady = true;
                testing = new GameQaBrowserTesting(assignment with { AttemptId = Guid.NewGuid() }, source, journal, context);
                await testing.ResumeAsync(default);
                // Nothing was staged while compute was unready, so the resumed turn starts the test itself.
                if (scenario is not ("unready-provision" or "unready-empty-identity")) await testing.Tool().InvokeAsync(unreadyArguments);
            }
            else if (!legacyUpload)
            await testing.Tool().InvokeAsync(new AIFunctionArguments { ["buildDirectory"] = "dist", ["viewportWidths"] = new[] { 375, 1280 }, ["requireWebGl"] = true });
            Assert.True(testing.Pending);
            Assert.Equal("awaiting-compute", testing.WaitOutcome().OutcomeCode);
            if (scenario == "upgraded-office-after-maintenance")
                environment = environment with { Generation = environment.Generation + 2 };
            if (scenario == "upgraded-office-rejected-key")
            {
                var stateKey = "qa-browser:" + journal.Identity;
                var retained = states[stateKey];
                var payload = retained.Payload.Deserialize<GameQaBrowserTesting.BrowserState>(json)!;
                var rejectedKey = $"{stateKey}:build-archive:office-upgrade:{payload.OperationId:N}";
                Assert.True(rejectedKey.Length > 128);
                var rejected = payload.Pending! with
                {
                    RequestId = Guid.NewGuid(),
                    ExpectedGeneration = environment.Generation,
                    IdempotencyKey = rejectedKey
                };
                states[stateKey] = retained with
                {
                    Payload = JsonSerializer.SerializeToElement(payload with
                    {
                        Pending = rejected, OperationId = null, ArchiveCompatibilityRetries = 1
                    }, json)
                };
                const string error = "QA could not invoke compute.execute.v1 (ValidationFailed): JSON Schema validation failed: $.idempotencyKey is too long.";
                var retry = dispatch with
                {
                    AttemptId = Guid.NewGuid(), Attempt = 2,
                    PriorOutcomes = [new(dispatch.StageExecutionId, dispatch.AttemptId, WorkExecutionDispositions.Blocked,
                        "blocked", error, JsonSerializer.SerializeToElement(new { qaProcessingError = error }), [], [])]
                };
                var host = new TestHost(new SpecialistAgent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                var result = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry);
                Assert.True(result.Succeeded, result.Error);
                var outcome = result.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(json)!;
                Assert.True(outcome.OutcomeCode == "awaiting-compute", outcome.Summary);
                Assert.Equal(2, buildTransfers);
                Assert.Equal(2, submissions.Count);
                var submitted = states[stateKey].Payload.Deserialize<GameQaBrowserTesting.BrowserState>(json)!;
                Assert.Equal(rejected.Workload.GetRawText(), submitted.Pending!.Workload.GetRawText());
                Assert.Contains(submitted.OperationId!.Value, operations.Keys);
                // Replay the saved pending request after an accepted reply is lost.
                var saved = states[stateKey];
                states[stateKey] = saved with
                {
                    Payload = JsonSerializer.SerializeToElement(submitted with { OperationId = null }, json)
                };
                host = new TestHost(new SpecialistAgent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                result = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, retry);
                Assert.True(result.Succeeded, result.Error);
                Assert.Equal(2, buildTransfers);
                Assert.Equal(2, submissions.Count);
                Assert.Equal(submitted.OperationId, states[stateKey].Payload.Deserialize<GameQaBrowserTesting.BrowserState>(json)!.OperationId);
            }
            for (var turn = 0; turn < 18 && testing.Pending; turn++) {
                testing = new GameQaBrowserTesting(assignment with { AttemptId = Guid.NewGuid() }, source, journal, context);
                try { await testing.ResumeAsync(default); }
                catch (IOException) when (lostReply) { continue; }
            }
            Assert.False(testing.Pending);
            Assert.Equal(1, browserLaunches);
            Assert.Equal(legacyUpload ? 0 : upgradedOffice ? 2 : 1, buildTransfers);
            Assert.Equal(scenario is "uploaded" or "missing" ? 1 : 0, probes);
            Assert.Equal(scenario == "missing" ? 1 : 0,repairs);
            Assert.Contains("Observed browser compute evidence", testing.Evidence);
            Assert.Equal(3, testing.ExecutionEvidence.Count);
            Assert.Contains("browser-artifact", await journal.ReadEvidenceAsync(default));
            if (scenarioVerdict)
            {
                var behavior = new GameQaInteractionTesting(assignment, source, journal, testing, context);
                await behavior.ScenarioTool(new GameQaBrowserScripts(assignment, source, journal, context)).InvokeAsync(new());
                AssertCurrentWait(behavior);
                if (missingPrecondition)
                {
                    for (var turn = 0; turn < 8 && behavior.Pending; turn++)
                    {
                        behavior = new GameQaInteractionTesting(assignment, source, journal, testing, context);
                        await behavior.ResumeAsync(default);
                    }
                    Assert.Contains(0, behavior.SatisfiedCriteria);
                    var scripts = new GameQaBrowserScripts(assignment, source, journal, context);
                    var draft = JsonSerializer.SerializeToElement(await scripts.Tool().InvokeAsync(new()
                    {
                        ["script"] = "check('flash after break', false, 'The rally produced no trigger.', { criterion: 0, kind: 'inconclusive' });"
                    }));
                    await behavior.Tool().InvokeAsync(new() { ["testScriptPath"] = draft.GetProperty("testScriptPath").GetString()! });
                    AssertCurrentWait(behavior);
                }
                var modelCalls = 0;
                var comments = 0;
                runtime.RegisterCapability<CommentOnWorkItemRequest, WorkItemComment>(WorkItemCapabilities.Comment, (_, _) =>
                {
                    comments++;
                    return Task.FromResult(JsonSerializer.Deserialize<WorkItemComment>("{}")!);
                }).RegisterCapability<CleanupGitWorkspaceRequest, GitWorkspaceCleanupResult>(GitWorkspaceCapabilities.Cleanup,
                    (_, _) => Task.FromResult(new GitWorkspaceCleanupResult(workspaceId, false, null)));
                runtime.RegisterCapability<JsonElement, JsonElement>(PlatformCapabilities.LlmChatStream, (request, _) =>
                {
                    var prompt = request.GetRawText();
                    if (request.GetRawText().Contains("Audit the proposed QA pass"))
                        return Task.FromResult(JsonSerializer.SerializeToElement(new { text = JsonSerializer.Serialize(new {
                            assessments = new[] { new { supported = true, requiresJourney = scenario == "scenario-journey", reason = "Recorded browser check" } }
                        }) }));
                    var call = ++modelCalls;
                    if (call == 1)
                    {
                        Assert.Contains(blocker is null || scenario == "scenario-journey" ? "Observed values or event traces vary by run" :
                            failedScenario ? "The independent browser scenario has failed checks" : blocker, prompt);
                        if (missingPrecondition)
                        {
                            Assert.Contains("No brick broke during this short rally", prompt);
                            Assert.Contains("Screenshot timed out", prompt);
                        }
                    }
                    else if (call == 2)
                        Assert.Contains(blocker!, prompt);
                    var passed = call == 1;
                    return Task.FromResult(JsonSerializer.SerializeToElement(new
                    {
                        role = "assistant",
                        contents = new[] { new { kind = "function_call", callId = "verdict-" + call, name = "submit_qa_report",
                            arguments = new
                            {
                                passed, summary = blocker is null ? "The trace varies while the same threshold passes." : "Observed the scenario blocker.",
                                findings = passed ? Array.Empty<string>() : new[] { blocker! },
                                validations = new[] { new GitValidationResult("browser fixture run", !failedScenario || passed, failedScenario && !passed ? 1 : 0, "Observed fixture run") },
                                criteria = new[] { new GameQaCriterion(criterion, (!failedScenario && scenario != "scenario-journey") || passed, "Recorded browser observation") }
                            }
                        } }
                    }, json));
                });
                var preferences = new Dictionary<string, JsonElement>
                {
                    ["llmProviderId"] = JsonSerializer.SerializeToElement(Guid.NewGuid()),
                    ["llmModel"] = JsonSerializer.SerializeToElement("fixture")
                };
                WorkExecutionOutcomeV1? verdict = null;
                for (var turn = 0; turn < 8; turn++)
                {
                    var host = new TestHost(new SpecialistAgent(), runtime, businessId: organization.ToString(), installationId: installation.ToString());
                    var configured = await host.ApplyConfigurationAsync(new(installation, "1", preferences, [.. preferences.Keys], 1, digest));
                    Assert.True(configured.Succeeded, configured.Error);
                    var response = await host.ExecuteCapabilityAsync(WorkManagementCapabilityNames.ExecutionRun, assignment with { AttemptId = Guid.NewGuid() });
                    Assert.True(response.Succeeded, response.Error);
                    verdict = response.Value!.Value.Deserialize<WorkExecutionOutcomeV1>(json)!;
                    if (verdict.OutcomeCode != "awaiting-compute") break;
                }
                Assert.True(verdict?.OutcomeCode == (blocker is null ? "passed" : "failed"), verdict?.Summary);
                Assert.Equal(blocker is null ? 1 : 2, modelCalls);
                Assert.Equal(1, comments);
                Assert.Equal(missingPrecondition ? 2 : 1, interactionLaunches);
                return;
            }
            if(interactions) {
                await File.WriteAllTextAsync(Path.Combine(source.Path,"checks.cjs"),"await page.goto(origin); check('audio', true, 'fixture browser measurement');"+
                    (scenario=="interaction-export"?"\n// "+new string('x',11600):""));
                var policy=scenario=="interaction-budget"?new GameQaBehavioralPolicy(1,1,[]):null;
                var behavior=new GameQaInteractionTesting(assignment,source,journal,testing,context,policy);
                await behavior.Tool().InvokeAsync(new AIFunctionArguments{["testScriptPath"]="checks.cjs"});
                AssertCurrentWait(behavior);
                var lastAttempt=assignment.AttemptId;
                for(var turn=0;turn<10 && behavior.Pending;turn++) {
                    lastAttempt=Guid.NewGuid();
                    behavior=new GameQaInteractionTesting(assignment with{AttemptId=lastAttempt},source,journal,testing,context,policy);
                    try{await behavior.ResumeAsync(default);}
                    catch(IOException) when(lostReply){continue;}
                    catch(InvalidOperationException stopped) when(scenario=="interaction-retry") {
                        // The stage blocks with an agent-defect diagnostic. A person then retries: the new attempt must
                        // not re-read the same failure, and must not replay the run.
                        Assert.True(GameQaDefects.IsAgentDefect(stopped));
                        var blocked=new WorkExecutionOutcomeV1(assignment.StageExecutionId,lastAttempt,WorkExecutionDispositions.Blocked,"blocked",
                            stopped.Message,JsonSerializer.SerializeToElement(new{qaProcessingError=stopped.Message}),[],GameQaDefects.Diagnostics(stopped,stopped.Message));
                        behavior=new GameQaInteractionTesting(assignment with{AttemptId=Guid.NewGuid(),PriorOutcomes=[blocked]},source,journal,testing,context,policy);
                        await behavior.ResumeAsync(default);
                        Assert.False(behavior.Pending);Assert.False(behavior.Failed);Assert.Equal(1,interactionLaunches);
                        Assert.Contains("abandoned, not replayed",behavior.HarnessError);
                        return;
                    }
                    AssertCurrentWait(behavior);
                }
                if(scenario=="interaction-harness") {
                    Assert.False(behavior.Pending);Assert.False(behavior.Failed);Assert.Equal(1,interactionLaunches);
                    Assert.Contains("exit code 1",behavior.HarnessError);Assert.Contains("exceeds 4 MiB",behavior.HarnessError);
                    Assert.Contains("test-harness problem",behavior.Evidence);
                    // A corrected script is a new run, not a blind replay.
                    await File.AppendAllTextAsync(Path.Combine(source.Path,"checks.cjs"),"\n// fewer screenshots");
                    await behavior.Tool().InvokeAsync(new AIFunctionArguments{["testScriptPath"]="checks.cjs"});
                    for(var turn=0;turn<10 && behavior.Pending;turn++) {
                        behavior=new GameQaInteractionTesting(assignment with{AttemptId=Guid.NewGuid()},source,journal,testing,context,policy);
                        await behavior.ResumeAsync(default);
                    }
                    Assert.Equal(2,interactionLaunches);Assert.Equal(2,behavior.RunsUsed);
                    return;
                }
                Assert.False(behavior.Pending);Assert.False(behavior.Failed);Assert.Equal(1,interactionLaunches);
                if(scenario=="interaction-unknown") {
                    // The lost result reaches the model as a harness error; re-running the same script never replays it.
                    Assert.Contains("not replayed",behavior.HarnessError);
                    Assert.Contains("test-harness problem",behavior.Evidence);
                    await behavior.Tool().InvokeAsync(new AIFunctionArguments{["testScriptPath"]="checks.cjs"});
                    Assert.False(behavior.Pending);Assert.Equal(1,interactionLaunches);
                    return;
                }
                Assert.Contains("Observed independent Chromium behavior",behavior.Evidence);
                Assert.Contains("browser-check-artifact",await journal.ReadEvidenceAsync(default));
                if(scenario=="interaction-budget") {
                    await File.AppendAllTextAsync(Path.Combine(source.Path,"checks.cjs"),"\n// another question");
                    var spent=JsonSerializer.SerializeToElement(await behavior.Tool().InvokeAsync(new AIFunctionArguments{["testScriptPath"]="checks.cjs"}));
                    Assert.True(spent.GetProperty("budgetSpent").GetBoolean());
                    Assert.Contains("submit_qa_report",spent.GetProperty("instruction").GetString());
                    Assert.False(behavior.Pending);Assert.Equal(1,interactionLaunches);
                    return;
                }
                for(var plan=2;plan<=5;plan++) {
                    await File.AppendAllTextAsync(Path.Combine(source.Path,"checks.cjs"),"\n// A separate focused check plan "+plan);
                    await behavior.Tool().InvokeAsync(new AIFunctionArguments{["testScriptPath"]="checks.cjs"});
                    AssertCurrentWait(behavior);
                    for(var turn=0;turn<10 && behavior.Pending;turn++) {
                        behavior=new GameQaInteractionTesting(assignment with{AttemptId=Guid.NewGuid()},source,journal,testing,context);
                        await behavior.ResumeAsync(default);
                        AssertCurrentWait(behavior);
                    }
                    Assert.False(behavior.Pending);Assert.Equal(plan,interactionLaunches);
                }
                var scripts=new GameQaBrowserScripts(assignment,source,journal,context);
                var body="// A shutdown event name is script data, not a shell command.\nawait page.goto(origin);";
                var saved=await scripts.Tool().InvokeAsync(new AIFunctionArguments{["script"]=body});
                var savedPath=JsonSerializer.SerializeToElement(saved).GetProperty("testScriptPath").GetString()!;
                Assert.False(File.Exists(Path.Combine(source.Path,savedPath)));
                await journal.RecordAsync("command",JsonSerializer.Serialize(new{command="cd /old/workspace && cat > qa/legacy.mjs <<'EOF'\nawait page.goto(origin);\nEOF\necho written"}),"exit_code: 0",default);
                await scripts.RestoreAsync(default);
                Assert.Equal(body, await GameQaBrowserScripts.FindAsync(journal, savedPath, false, source, default));
                Assert.False(File.Exists(Path.Combine(source.Path, savedPath)));
                Assert.Null(await GameQaBrowserScripts.FindAsync(journal, "qa/legacy.mjs", false, source, default));
                Assert.Equal("await page.goto(origin);", await GameQaBrowserScripts.FindAsync(journal, "qa/legacy.mjs", true, source, default));
                Assert.False(File.Exists(Path.Combine(source.Path, "qa", "legacy.mjs")));
                await File.AppendAllTextAsync(Path.Combine(source.Path,"src","game.js"),"changed");
                await Assert.ThrowsAsync<InvalidOperationException>(()=>behavior.Tool().InvokeAsync(new AIFunctionArguments{["testScriptPath"]="checks.cjs"}).AsTask());
            }
            void AssertCurrentWait(GameQaInteractionTesting behavior)
            {
                if (!behavior.Pending) return;
                var wait = behavior.WaitOutcome();
                Assert.Equal(commit, wait.Output.GetProperty("sourceCommitSha").GetString());
                foreach (var operationId in wait.Output.GetProperty("operationIds").EnumerateArray())
                {
                    var operation = operations[operationId.GetGuid()];
                    Assert.Equal(environmentId, operation.EnvironmentId);
                    Assert.Equal(environment.Generation, operation.Generation);
                }
            }
            if(scenario.Contains("evidence-read-unknown",StringComparison.Ordinal)) Assert.True(evidenceReads>=2);
            Assert.DoesNotContain(states.Values, state => state.Payload.TryGetProperty("Outcome", out _));
        }
        finally {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            if (Directory.Exists(browserFixture)) Directory.Delete(browserFixture, true);
            if(scenario.EndsWith("-limit",StringComparison.Ordinal)) {
                Assert.Equal(3,evidenceReads); Assert.Equal(1,browserLaunches);
                Assert.Equal(interactions?1:0,interactionLaunches);
            }
        }

        byte[] SourceArchive(string? scenarioRecord)
        {
            using var output = new MemoryStream();
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true)) {
                if (rootSite)
                {
                    using (var page = new StreamWriter(archive.CreateEntry("index.html").Open())) page.Write(rootProbe ? RootBrowserFixture.Page : "<canvas></canvas>");
                    if (rootProbe) { using var module = new StreamWriter(archive.CreateEntry("main.js").Open()); module.Write(delayed ? RootBrowserFixture.DelayedModule : RootBrowserFixture.Module); }
                    using (var tracked = new StreamWriter(archive.CreateEntry("qa/site.js").Open())) tracked.Write("/* product */");
                }
                using (var writer = new StreamWriter(archive.CreateEntry("src/game.js").Open())) writer.Write("source fixture");
                if (vite)
                {
                    using (var writer = new StreamWriter(archive.CreateEntry("package.json").Open()))
                        writer.Write(finalLaunch
                            ? """{"name":"neon-breaker","scripts":{"dev":"vite","build":"tsc && vite build","preview":"vite preview"},"devDependencies":{"vite":"^8.4.5","typescript":"~7.1.2"}}"""
                            : """{"devDependencies":{"vite":"7.3.6"}}""");
                    using (var lockFile = new StreamWriter(archive.CreateEntry("package-lock.json").Open()))
                        lockFile.Write("""{"lockfileVersion":3,"requires":true,"packages":{}}""");
                    using (var setup = new StreamWriter(archive.CreateEntry("SETUP.md").Open())) setup.Write(setupText);
                    if (finalLaunch)
                    {
                        using (var config = new StreamWriter(archive.CreateEntry("tsconfig.json").Open()))
                            config.Write("""{"compilerOptions":{"lib":["ES2022","DOM"],"noEmit":true}}""");
                        using var check = new StreamWriter(archive.CreateEntry("scripts/verify-setup.mjs").Open());
                        check.Write("import { access } from 'node:fs/promises'; await access('SETUP.md');");
                    }
                }
                if (scenarioRecord is not null)
                {
                    using var writer = new StreamWriter(archive.CreateEntry("docs/scenario.md").Open());
                    if (scenario == "scenario-precondition")
                        writer.Write("Contact starts at the first overlap.\n" + new string('x', 2600) + "outside the bounded description\n");
                    writer.Write("<!-- csweet:observed:begin -->\n```json\n" + scenarioRecord + "\n```\n<!-- csweet:observed:end -->");
                }
            }
            return output.ToArray();
        }
    }
}
