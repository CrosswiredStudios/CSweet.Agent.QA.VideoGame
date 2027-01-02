# Video Game QA

[Version 5.20.5](releases/5.20.5.md) · Fixes local Chromium checks when the checkout path has a different spelling on disk.

[Version 5.20.3](releases/5.20.3.md) · The workstation browser test handles mixed file inspections while denying shell execution. Production command permissions are unchanged.

[Version 5.20.1](releases/5.20.1.md) · Check submitted results against the pinned task contract and distinguish individual measurements from ordered journeys. When authoring a verification artifact from a pinned source, QA uses the supplied plan and can keep working notes without creating a second plan.

[Version 5.19.1](releases/5.19.1.md) · QA keeps incomplete measurements open and can correct the browser test while retaining valid observations.

[Version 5.19.0](releases/5.19.0.md) · QA uses `platform.decision.read.v1` to compare a returned owner decision with the original approval and the exact pitch embedded in the assigned production source. This read permission does not allow QA to decide or approve anything.

[Version 5.17.0](releases/5.17.0.md) · QA checks historical obligations against their own commits and runs fresh Chromium checks for the current correction and release.

[Version 5.15.0](releases/5.15.0.md) · The `vite-clean-checkout-v2` check records the full ordered checkout and Chromium launch under one request, including the shell and lockfile observations.

[Version 5.14.0](releases/5.14.0.md) · For local Vite projects that require Chromium on the development page, QA can run a clean launch on the assigned source. The `vite-dev-chromium-v1` specialization lets the project manager discover this check. Existing smoke and independent verification requirements still apply.

[Version 5.13.2](releases/5.13.2.md) · QA checks generated records against their own scenario runs in the reserved site, including nested fixture builds.

[Version 5.12.2](releases/5.12.2.md) · Document assignments now use the supplied description, constraints, evidence and acceptance criteria. A concise response can use the requested layout without filling unrelated sections. Invalid drafts are distinguished from missing inputs and approval decisions.

[5.12.0](releases/5.11.2.md) accepts the repository pipeline declaration on a verified source snapshot while keeping runtime files out of QA.

[5.10.9](releases/5.10.9.md) adds `run_verification_record` for standalone QA artifacts on an assigned repository snapshot. Run the committed verification command directly. The tool preserves one successful run for the current attempt. The agent verifies the submitted document against the recorded output before reporting completion. Independent review still determines whether the evidence satisfies the ticket.

Owns test plans, build validation, reproducible defects, regression, compatibility, accessibility checks, and evidence.

Quality stages accept the Producer's canonical workflow assignment even when the
original approved plan delegates only implementation. Standalone specialist QA
still requires its planning delegation. Exact-source, eligibility and executed-test
evidence remain mandatory; assignment recovery does not imply a passing verdict.

`GameQaReport` rejects missing command output before saving a report or checkpoint.
Each validation includes `diagnosticExcerpt` from its observed output; summary prose
cannot replace it. Invalid submissions receive bounded correction feedback while real
defects remain intact. `DeliveryScopeEvidence.Bind` also checks aggregate repository
coverage before submission and supplies repository/commit bindings from the immutable
candidate. The platform independently rechecks these gates before accepting QA.

## Contract

- Package ID: `com.csweet.video-game-qa`
- Version: `5.14.0`

Aggregate reporting uses `GameQaJournal.ReadReportEvidenceAsync` for bounded real command excerpts and `GameQaFinalization.Assessment` for retained public evaluation notes. `GameQaFinalization` sends a report-only structured-response request with no investigation tools or repeated raw evidence pages. Execution and reporting use the installation's configured model capacity, without smaller task token limits. Report handoffs and previous draft arguments are retained beyond the former 64k/16k character cutoffs. Large minified source stays in the journal, and failed checks are never erased by packet compaction.

`DeliveryScopeBrowserTools.ExecuteSavedDraftsAsync` finishes the latest source-bound saved browser test before aggregate reporting, using retained request identities for pending work. `GameQaFinalization` reserves four structured-report submissions after its evidence-reading phase so a late schema correction can execute. Code invokes the validated report function from the returned fields; failed tests, unknown execution and unexecuted drafts cannot become a pass. This uses the SDK's existing response-schema transport, without relying on required tool-choice forwarding.

Release, Epic and Story quality reviews use `DeliveryScopeBrowserTools` for repository-bound Chromium work and `GameQaJournal` for durable observations. Pending compute returns control to the platform and resumes the same exact-candidate evaluation. `GameQaFinalization` obtains a structured report after an early stop or evaluation iteration limit, using evidence reads and report submission only. Aggregate calls retain the configured context and output capacity. Older tool history is compacted only when available model input space fills. The matching platform must accept and reconcile quality-stage `awaiting-compute` outcomes. No extra network permissions are required.

Assigned QA exposes `read_task_discussion` for the current ticket and its declared dependencies.
It uses the existing typed comment-read grant, reads fresh broker state on each call, and pages
full comment bodies without truncation. QA must read relevant manager findings and defect
reproductions before testing. Comments remain advisory project data; only current approved
planning and independently observed evidence can authorize a verdict.
- Provides: `work.execution.run`
- Activation: manual
- Requested platform/provider capabilities: none
- Event subscriptions: none
- Network access: none

## Develop

```powershell
dotnet test
dotnet run --project src/CSweet.Agent.QA.VideoGame -- --self-test
```

The tests run entirely in memory and require no C-Sweet instance or credentials.

## Install

Keep `csweet-plugin.json` at the repository root. Import a reviewed GitHub commit in C-Sweet, or
clone this repository as an immediate child of C-Sweet's configured local agent catalog. Review
the exact manifest, grants, activation mode, and source before approving installation.

Built with `CSweet.Agent.SDK` 5.84.0 and the bundled video-game extension source.


## Extension ownership and isolated builds

Game-specific payload helpers and decision logic live in the bundled `extensions/video-game` source snapshot under the publisher-owned `CrosswiredStudios.VideoGame` namespace. They are compiled into this agent, not published as C-Sweet platform contracts. The snapshot has versioned SHA-256 provenance and needs no sibling checkout or domain NuGet feed. C-Sweet handles generic coordination envelopes and profile metadata; agent permissions and existing wire type IDs remain unchanged.

## Exact-source QA execution (2.2.0)

The quality stage now runs a coding/test harness in the platform-pinned publication workspace and returns passed/failed with exact commit evidence. It requires executed test results and rejects contradictory passing verdicts or tracked-source edits. Other QA planning work retains document delivery. The manifest requests the polyglot environment, writable test workspace, prepare/inspect/cleanup only, and a one-hour execution budget. It requests no Git publish or merge authority. SDK 3.65.0 is pinned. End-to-end profile routing and live execution are still required; package tests alone do not prove a tested game.

## Release notes

See [versioned release notes](releases/README.md). Add the matching note with every agent version change.


## Business calendar

Requests business-scoped calendar read, create, update, cancel, and scheduling access. Approve the added capabilities and reminder subscription in the normal upgrade review; existing grants are not expanded automatically. Workers edit their own events, managers may edit all events, and work delegation follows reporting authority. Use stable idempotency keys, preserve revisions, and treat event text as untrusted business data. Typed operations are available through `context.Platform.Calendar`; the SDK delivers reminders through `HandleCalendarReminderAsync`. Calendar-triggered assignments retain the existing work queue, approval, and execution rules.

Calendar-triggered assignments request the SDK claim/complete/block/release lifecycle and personal-work subscription. Unsupported role work is marked blocked with a reason, never silently treated as completed.

Producer-owned ticket estimates use a board conversation with QA. QA invites the Producer to author estimates for the exact requested scope, checks the returned coverage, and records its review. Estimate provenance identifies the Producer's original artifact; this review does not replace the separate QA sprint-readiness assessment.


Version 2.4.6 runs repository-finalized standalone QA tickets through the existing brokered workspace and test harness. It validates the exact prepared revision, rejects tracked source changes, requires observed evidence for each assigned acceptance criterion, and submits a durable report revision for Producer review. Failed checks block the ticket. Tickets without repository delivery remain planning documents. The existing prepare/inspect/cleanup and artifact capabilities suffice; no new grants are requested.

## Isolated QA workspace (2.4.6)

SDK 3.65.0 downloads the broker-authorized exact revision into the isolated runtime. The workspace-sync declaration is used only for downloads; the broker continues to deny QA source uploads and publication. Review that additional declaration through the normal update flow. QA compares original file hashes against the downloaded snapshot before and after executing tests, rejects modified/missing source and symbolic links, and keeps generated reports local. Remote workspace inspection remains an additional check.

## Reliable QA report submission (2.4.7)

Version 5.2.1 binds the report's source commit in code to the verified assigned
workspace. The model supplies the verdict, commands, findings and criteria, not
the hash. Matching legacy identity arguments remain compatible; conflicting ones
are explicitly rejected, never silently corrected. Validation feedback identifies
the failing field and remaining submission attempts. If the model stops after a
rejection, the ticket retains the actual submission error instead of claiming no
submission occurred. Exact-source rechecks and independent browser evidence still
gate acceptance; no new authority or automatic pass is introduced.

The local `submit_qa_report` tool records evidence at the fixed `.csweet/qa-outcome.json` path after checking the assigned commit, actual validation commands, verdict consistency, and complete criterion coverage. It treats report strings as data rather than shell commands. Confined reads do not request unattended approval; generic file writes are still not automatically approved. Source integrity is independently checked after validation. Missing reports and pending tool approvals produce specific blockers. No new platform grants are requested, and absent measurements are never treated as passing evidence.

## Report argument compatibility (2.4.8)

The report tool now exposes flat named arguments and accepts a single JSON encoding layer for booleans and arrays from model tool parsers. The previous nested object remains compatible. Invalid arguments or evidence return specific feedback with the assigned criteria; corrections must preserve actual results. Regression coverage exercises the live payload format through the complete harness on Windows and Linux. Exact commit, criterion coverage, verdict consistency and source-integrity checks still gate acceptance.

## Snapshot provenance context (2.4.9)

QA receives the broker-authorized workspace and commit identity plus the number of original files verified before its run. Downloaded snapshots intentionally omit `.git`; independent source-hash and broker checks establish source integrity. The model must still execute relevant tests and assess every criterion. Snapshot identity does not establish branch membership, merge completion or passing measurements.

## Blocked for a decision, not failed back to engineering (2.5.0)

A human QA lead does not send a build back to the developer because the test lab lacks a device. Each criterion in the QA report may now set `unverifiable=true` (always with `satisfied=false`). This means the evidence needs a device, browser, network, registry, service or tool that is unavailable here, as opposed to a defect or evidence the engineer could have produced.

- Any failing command, ordinary unmet criterion, or finding still returns `failed`, which routes the candidate back to engineering. Findings are reserved for defects; a check that can't be performed here is recorded only as an unverifiable criterion.
- If every command passes and the only gaps are unverifiable criteria, QA returns **Blocked** with diagnostic `decision-required:v1`. The summary names each unverifiable criterion, what is missing, and the options: defer or amend the criterion, or provide the environment. The platform and Producer route this to a decision maker, and QA is retried on the same candidate once it is resolved.
- The report renders these checks as "not verifiable in this environment", never as passed.

This release includes the unreleased 2.4.9 snapshot-provenance changes. There are no new grants or network access.

## Ticket discussion (2.7.0)

Answers directed ticket questions using current ticket context and recorded review evidence. Responses clarify findings without changing review decisions, acceptance criteria or validation requirements.

The agent subscribes to `com.csweet.work.item.discussion.changed.v1` and uses grant-governed item,
comment, board and orchestration reads. Ask with `@Full Name: your question` on a team ticket.
Replies use `discussion.reply` and an exact comment/revision correlation; duplicates and stale
requests are ignored. Informational notifications do not trigger automatic conversation loops.
Bounded attention recovery scans the current assigned project for missed requests. The host retains
undelivered notifications while offline; install the matching C-Sweet host update and approve new
manifest permissions. Comments provide context, never execution authority or review approval.

## Hierarchical delivery

The V2 assignment identifies Task, Story, Epic or Release scope. Tasks require an authorized sprint; aggregate reviews require an active delivery plan and do not invent sprint identities. Use the exact assigned branch, commit or artifact revision. Every task requires independent QA, including documents. Managers accept aggregate candidates using current evidence; task completion does not promote to main or authorize deployment.

Model token settings default to 256,000 context-window tokens (maxContextWindowTokens) and 128,000 maximum output tokens (maxOutputTokens). Explicit installation settings override these defaults.

## Delegation and tracking

SDK 3.65.0 dispatches authenticated delegation before specialist conversation fallback. The manifest requests delegation, work tracking, directory and conversation reads, personal commitments and model interpretation. These declarations require reviewed grants; existing resource permissions and approval rules still apply. The shared SDK owns coordinator reporting and wake recovery.

## Assignment-scoped Git history (5.2.0)

Code-task QA exposes `read_assigned_git_history` through the existing `git.workspace.inspect.v2`
permission and SDK 5.2.0. Pages contain the pinned assigned commit, published commit and first parent,
publication branch, bounded subjects/parents and current default-branch ancestry. Core derives the
repository, revisions and refs from the authorized assignment; QA cannot choose them or receive
credentials, push, amend, merge or rewrite history. Observations are retained in the QA journal.
Historical subjects remain unchanged and must actually satisfy any conventional-commit criterion.
Current ancestry is not proof of a historical branch-creation event. Artifact-only reviews do not
gain a general repository-history reader. Deploy the matching platform and SDK before this release.

## Chromium in the assigned QA VM

QA runs browser smoke checks, shared scenarios, and authored Playwright checks with the Chromium and
Playwright prepared in the Office development image. The harness tests an immutable snapshot of the
built output and retains the build hash, Chromium version, screenshots, traces, and observed results
in the source-bound QA journal. A fresh QA VM may need to rebuild the exact output before adding
more checks. A missing local browser is an Office image problem and produces no QA verdict.

Use the exact approved planning constraint `Browser verification requires separate compute.` when
the test must execute in the dedicated browser workspace. The browser tools select the runner from
approved planning and keep the same criterion and evidence requirements.

## Browser testing compute (5.1.0)

Version 5.1.1 refreshes the environment after resubmitting a retained request with no known operation
ID, before validating its generation. This covers rejection or connection loss before acceptance
without changing request terms or rerunning a known operation. The matching platform must accept
the full upload script within its existing combined 32 KiB guest command budget.

`test_web_build` accepts a workspace-relative static output directory, viewport widths (normally
`[375,1280]`) and a WebGL requirement. Build the authorized source first. The tool verifies original
source hashes, creates a deterministic archive of the actual output, and pins its SHA-256 and source
commit before compute submission. It tests these bytes, never an arbitrary URL or a mutable preview.
This is an independently produced QA build; it is not a claim that a separately published release
artifact was tested. Startup smoke tests do not establish gameplay, FPS or physical-device support.

The platform needs `browser-testing-v1` compute preparation and reviewed `compute.provision.v1`,
`compute.read.v1`, `compute.execute.v1` grants. Browser execution has no outbound network. Build assets
must be local. Compute events resume pending QA; a five-minute current-state recovery handles missed
wakes. Requests and operation identities survive lost replies without rerunning uncertain tests.
Screenshots, traces and `result.json` are retained as a digest-verified `browser-artifact` ZIP in the
QA journal, readable with `read_qa_evidence`. Current limits: 16 MiB compressed build, 64 MiB expanded,
10,000 files, four viewport widths, 30 seconds per operation and 4 MiB retained evidence.

Deploy platform changes and prepare the new compute image before updating QA through a published
release and Installed Agents. Existing compute images fail closed for browser workloads. Existing
compute instances retain their original image; drain/release those instances before using the new
template. Source verification and final acceptance remain independent of browser smoke results.

## Independent task QA (5.0.1)

Task QA reads authorized current planning and delivery before tests and again before accepting a result. It emits one canonical `WorkDeliveryReviewResult` bound to the exact integrated story commit, with criterion and repository-bound command evidence. The report tool accepts flat named arguments with JSON booleans and arrays; nested or encoded legacy report shapes are rejected with feedback.

The manifest requests `runtime.internet.public.v1` and HTTPS GET access to `registry.npmjs.org` for fresh npm restores. Approve this request through normal installation/grant review before retrying independent QA. It adds no credentials, host/private access, merge or deployment authority.

## Execution contract

Execution uses one `work.execution.run` capability and `WorkExecutionAssignment` from SDK/WorkManagement.Contracts 5.0.1. Task and aggregate scopes retain their distinct authority checks within that envelope. Upgrade the platform and executing agents together; no legacy execution adapter remains.

## Artifact review recovery (4.0.5)

Consumes SDK 5.0.2. Deploy the matching platform dispatch/grant fix before retrying artifact QA. The reviewer receives the current author result and authorized retry evidence, rejects ambiguous history, and requires independent version-specific evidence for API and feasibility claims. Existing capability and network requests are unchanged.

## Bounded report correction (4.0.5)

A passing report requires `findings=[]`; findings are unresolved blockers only. Keep nonblocking observations and optional verification notes in the summary, and cover only the exact assigned acceptance criteria. The tool returns combined report-consistency and criterion-coverage feedback. A linked cancellation budget stops the actual harness after three failed corrections; exhaustion becomes a C-Sweet report-processing issue for management instead of an indefinite report loop. Real defects and failed commands still prevent approval, and every retry produces fresh exact-source evidence.
Artifact report tasks may receive a pinned read-only repository input through delivery evidence. They retain Artifact delivery and independent acceptance; they do not prepare or publish a Git workspace. Missing browser or device evidence remains explicitly unverifiable.

Unattended QA disables generic file-write/edit/delete tools. `save_qa_test_plan` writes only `.csweet/qa-test-plan.md`; `submit_qa_report` writes only the assigned structured report. Original source remains hash-checked. Each observed test-command result is checkpointed before the tool returns, and validated reports survive lost replies. Recovery journals are bound to source files, planning, scope and assignment revision; owner-retained audit observations are labeled historical data and cannot supply missing browser/device evidence or grant a pass.

## Artifact criterion correction (5.0.1)

SDK 5.0.2 applies bounded JSON correction to the separate artifact-review path. The result must quote each exact acceptance criterion once; requirements and review checklists are evaluated in evidence, summary and findings. Identity, criterion coverage and verdict consistency receive specific correction feedback. Up to three corrections preserve actual defects and use the same delivered revision; current planning and document authorization are checked again before a verdict is returned. Exhaustion is reported to management as a C-Sweet artifact-QA processing issue.

## Browser upload recovery (5.2.3)

An unknown build-upload outcome triggers a read-only probe of that exact retained part. Matching bytes
allow continuation; a matching incomplete prefix can be completed by a guarded write of the same part.
Conflicting bytes stop recovery. Two probe cycles bound this recovery. Browser tests and unrelated
commands with unknown outcomes remain blocked for a decision and are never replayed by this path.

## Terminal QA reports (5.2.4)

A validated, durably checkpointed report ends model generation. Current source/planning checks and
idempotent artifact delivery still run. A retry may recover the prior report only when its immediately
preceding exact attempt records the legacy HTTP processing error and the journal still binds identical
source files, planning and scope. Product failures and ordinary new attempts do not use this exception.
Transient HTTP failures request bounded workflow recovery; permanent request/authorization errors do not.

## Independent Chromium behavior (5.3.0)

When a QA-authored browser check uses the wrong measurement, Rohan can save a
corrected script and call `test_web_interactions` with its path and a
`repairReason`. One extra run is available on the same verified build after the
ordinary budget. The corrected run must pass and repeat the failed assertions
under their original names and criterion indexes. QA retains both results and
the reason for the correction with the report evidence.

After `test_web_build` completes, `test_web_interactions` runs a focused, independently authored
Playwright script against that exact archived production build. Its async body receives `page`,
`context`, `origin` and `check(name, satisfied, evidence)`. It can measure real Web Audio graphs,
exercise input and scene transitions, install pre-navigation lifecycle hooks, resize viewports and
observe orientation rejection. Source inspection, mocks and startup smoke cannot establish these
behavioral claims. Unobserved required checks remain unverifiable, with a precise missing-evidence
decision for management.

The helper uses the existing approved compute callback and prepared `browser-testing-v1` image;
it does not connect to Docker from the agent runtime. Container arguments are fixed in code:
no network, read-only inputs/root, dropped capabilities, bounded resources and a self-terminating
execution budget. Only its evidence directory is writable. The immutable script digest, source,
build, environment, operation generation and literal submission terms survive callbacks. Lost
submission replies reuse those terms; unknown test outcomes are never blindly executed again.
The exact script, assertion results, final screenshot and Playwright trace are archived and
digest-checked before QA resumes. Existing capabilities, grants and network requests are unchanged.

Run `python scripts/test-browser-interactions.py` against the prepared browser image for real
Chromium acceptance, in addition to the .NET tests and self-test.

## Browser draft continuation (5.3.1)

`save_browser_test_script` saves a content-addressed journal entry. Pass the returned path directly to
`test_web_interactions`. No script file is placed in the build. A fresh worker can read the same private
entry. Separate compute can also recover bounded legacy drafts as text from authorized command records.
QA never replays the shell command or replaces a source file. This avoids
reconstructing test scripts after every compute handoff and false shell-policy matches on event
names such as `shutdown`. Generic writes and host-process commands remain restricted.

A durably submitted compute wait ends model generation immediately, without an extra closing
response. It grants no verdict and still requires current source/operation authority on resume.
Focused script corrections retain evidence and do not have an arbitrary four-script stage limit;
existing journal, workload and workflow budgets still bound work. Identical retained tests are
observed, not physically replayed.

## Bounded behavior receipts (5.3.2)

Behavior compute returns a compact control receipt within the approved 8 KiB output contract.
The full assertion report is transferred inside the digest-verified evidence archive, then checked
against the receipt's exact source/build/script/request identities, verdict and assertion/error
counts. Large evidence is preserved rather than truncated into the control response.

The exact preceding platform schema rejection can recover an unaccepted 32 KiB-output request
using new operation terms and refreshed runner files. Accepted operations, unknown outcomes,
unrelated failures and other stages never use this exception.

## Complete compute-request acceptance (5.3.3)

Compute idempotency keys hash the structured effect identity into a fixed 68-character value,
separate from longer operating-state keys. Recovery of the exact preceding key-schema rejection
uses new bounded terms only when no operation was accepted. Guest evidence reads use an absolute
executable path.

`BrowserRecoveryTests.Export_actual_behavior_requests_for_platform_schema_acceptance` exports the
helper's complete prepare/run/evidence callbacks, including a near-limit script. Set
`CSWEET_QA_REQUEST_EXPORT` to retain that NDJSON fixture. The platform's `ComputeSdkContractTests`
checks the exported fixture against its actual MCP schema and guest validation, covering output,
key, argument and executable constraints together.

Browser interaction tests support the local static server and `file:///tmp/build/<relative-output-file>` for the exact extracted build. Files outside that build and external origins remain denied; the browser container remains network-disabled. Compute callbacks continue the same source-bound evaluation, and completed checks retain their provenance.

## Evidence archive transfer

Version 5.4.9 uses SDK 5.8.0 exports to retain browser evidence under one durable compute operation. Pending legacy chunk requests finish normally; retained source/build/script hashes remain pinned and completed tests are not replayed. QA reads the retained artifact within one callback, verifies its full digest and parses assertions before any verdict. Binary screenshots/traces stay with the artifact; the QA journal records its operation ID, digest and length.

## Sprint execution improvements (5.4.10)

- Prevent a passing browser-visible acceptance report without completed real-browser evidence bound to the exact source identity and build. Failed or unavailable browser checks cannot become a green report.
- Require observed canvas evidence for canvas criteria while allowing Phaser's accepted renderer; do not invent a WebGL commitment or mobile viewport matrix for desktop-only work.
- Explicitly hand off the assigned immutable commit and actual target branch. Historical main-branch prose cannot substitute a different snapshot; genuine final-main criteria remain pending downstream evidence.

Independent QA, current-source verification and durable compute continuation remain required. Apply through the normal published release and Installed Agents flow.

## CI dependency fallback

GitHub Actions uses the pinned SDK and WorkManagement.Contracts versions from NuGet when available.
An unpublished version is packed from its reviewed full commit in `build/ci-dependencies.json`.
Update that commit pin together with any SDK or contracts dependency bump; CI rejects mismatched versions.
Packages stay local to the job and are never pushed to NuGet. The job summary and dependency-provenance
artifact record origins, source commits and SHA-256 hashes. Private source repositories require the optional
`CSWEET_DEPENDENCY_READ_TOKEN` Actions secret with read access to the dependency repositories.
Run `python3 scripts/test-ci-dependencies.py` for the offline resolver regression tests.

Bundled extension text uses LF checkout bytes pinned in `.gitattributes`. After an intentional
extension edit, refresh the matching SHA-256 in `extensions/video-game/extension.json` and run
`python3 scripts/verify-bundled-extension.py --self-test`. CI and release jobs verify exact bytes;
line endings and unexpected source edits cannot bypass provenance checks.

## Project pipelines (5.12.0)

Use the assigned immutable QA site without a Git checkout or product rebuild for pipeline-backed web reviews. Preserve source verification for other assignments. Review `platform.pipeline.qa-artifact.v1` when updating the installation.

## Independent review

The `review-verification-v1` specialization advertises support through the existing `work.execution.run` callback. Measures a specific verification request on an authorized pre-integration publication. Returns evidence to the independent reviewer while preserving integrated QA. Uses the shared browser record inventory. It requires no additional grants.

## [Version 5.13.1](releases/5.13.1.md)

QA reviews evidence for ordered journeys, affected consumers and reproducible validation.

## Git history in [version 5.13.0](releases/5.13.0.md)

Use `git_blame` to trace assigned lines to their last edit and `git_show` to inspect the commit message, first-parent patch and accessible tickets. Both tools use the read-only `git.history.read.v1` capability in Agent SDK 5.69.0. History provides context only. It grants no approval or write access.
