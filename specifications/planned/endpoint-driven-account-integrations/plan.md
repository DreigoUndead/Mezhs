# Endpoint-driven account integrations

ID: endpoint-driven-account-integrations
Branch: endpoint-driven-account-integrations
Level: High-risk
Base: 07981ddadfd60da99d5b47a58466b2b9f6bfb491

## What

Refactor ChatGPT account integration toward reusable account operations implemented by base classes, driven by provider endpoint declarations, mappings and necessary overrides. Use a prospective Gemini account integration as the design counterexample and existing Grok account integration as a concrete compatibility case. Do not implement Gemini account functionality or redesign guest integrations. Preserve current behavior and security boundaries.

## Why

The previous typed HTTP refactoring generalized request transport, but the ChatGPT provider still owns substantial generic orchestration. The owner expects substantially more code removed than added, not relocation of complexity. Batman applies to each proposed abstraction.

## Acceptance criteria

- [ ] The account base owns reusable authorized operation and conversation lifecycle mechanics; provider code owns protocol meaning and real deviations.
- [ ] Existing typed endpoints are the default means of declaring ordinary HTTP operations. Endpoint configuration has one authoritative source; streaming and ordinary calls use consistent native-hook semantics.
- [ ] Extract or eliminate duplicated model normalization, session invocation, generic file metadata, polling and other demonstrated common mechanics where doing so simplifies the complete implementation.
- [ ] No ChatGPT-specific endpoints, response fields, model conventions, or obligatory preparation/polling/file protocol in shared classes. A hypothetical Gemini provider can complete a turn directly or use shared polling without changing shared code. Grok can retain its native implementation.
- [ ] Demonstrate a minimal representative second-provider implementation using test-only fixtures and existing Grok behavior, without speculative production Gemini endpoints or a new workflow engine.
- [ ] Substantial net production-code reduction across all affected provider and shared code. Target at least twice as many deleted as added production source lines in aggregate; if infeasible, report evidence and obtain owner agreement before accepting a weaker target. Report per-area and total additions, deletions and before/after physical LOC; exclude tests, generated artifacts and documentation from the ratio. Include moved code, do not game formatting or delete supported behavior.
- [ ] Preserve account identity and cache isolation, per-chat context ownership, authorization handling, admission, cancellation, safe restoration, continuation identity, served-model reporting, workspace validation, attachments, bounded transport and no replay after uncertain submission.

## How

Use the owner-approved generic HttpAccountIntegrationBase<TEndpoints> with provider BrowserEndpoints definitions. Reuse HttpEndpoint<TRequest,TResponse> and ordinary typed mappings; do not create a workflow engine or a separate class per endpoint. Endpoint properties use operation names without the Endpoint suffix. Keep one browser/session owner. Review actual callers before removing or changing hooks. Design shared operations around normalized integration inputs/results, not ChatGPT JSON. Distinguish generic sequencing from provider protocol sequencing.

Inventory to investigate: BrowserAccountIntegrationBase and BrowserIntegrationBase for authorized execution and default operations; IntegrationRuntimeModels and IntegrationHttpClient for existing contracts, redundant hooks and endpoint consistency; ChatGptIntegration and GrokIntegration for duplicate model and send wrappers; ChatGptTypedHttpEndpoints, ChatGptAccountProtocol, ChatGptConversationState and ChatGptAccountFiles for endpoint consolidation and extraction/removal of generic mechanics. Consider BrowserHttpExecutor and shared Electron modules only where demonstrated duplication can be eliminated without weakening trust boundaries. No broad changes to Core storage, public API or guest behavior.

Model discovery should allow typed endpoint mapping directly to IntegrationModel values, or a native override, with shared normalization. Preserve existing ChatGPT catalog behavior: account-marker isolation, completed catalog reuse, explicit refresh, shared in-flight loads and independent waiter cancellation. Do not impose caching on providers that do not currently require it. Prefer passing model selection with the turn rather than requiring empty SetModelAsync overrides; preserve validation for providers that do not support selection.

Conversation orchestration should own context acquisition and common preparation/restoration, but not assume all providers use remote parent IDs or follow the same submit/read sequence. Use a narrow override for genuinely different provider execution. Recreate only after explicit pre-submission evidence; never infer safe replay from generic failure. Shared polling, where useful, consumes provider-defined observations rather than interpreting provider data. Preserve exact-turn correlation.

File mechanics should reuse existing IntegrationInputFile and BrowserHttpExecutor transfer facilities where practical; avoid introducing duplicate DTOs or transfer ownership. Provider limits, registration, processing and reference mapping remain provider concerns. Shared helpers must not make ChatGPT upload or download stages mandatory. Keep credentials and necessary native hooks browser-local; no changes to provider authorization/security mechanisms for purposes of code reduction.

Before production implementation, record a concise code-level design in this plan: affected files and methods, additions/removals, proposed signatures, justification of every new abstraction, expected LOC balance, and a Gemini thought experiment showing how an implementation would consume the same methods. Compare extraction against deletion/simplification and leaving genuinely provider-specific code alone. Any consequential departure from accepted requirements requires owner approval. Do not optimize line count by compressing readable code.

## Steps

1. **Plan Review** - Independently validate scope, design direction, reduction measurement, verification and compatibility. Correct material findings and repeat independently as required.
2. **Development** - Record the code-level design before editing production code. Implement the smallest coherent refactor, tests and documentation; measure reduction against the fixed base; run developer verification and commit/push. Stop for owner decision if the reduction target or behavior preservation cannot be achieved.
3. **Code Review** - Independently verify architecture, actual net reduction, endpoint ownership, Gemini extensibility, existing provider compatibility, security, correctness and regression tests. Correct findings and repeat when required.
4. **Testing** - Independently verify the changed revision in isolated runtime, including live ChatGPT account operations and relevant existing provider regressions. Follow repository credential/isolation rules. Record unavailable tests as BLOCKED unless explicitly waived by owner.
5. **Deploy** - Present verified changes and LOC evidence; obtain explicit merge approval before modifying main.

## Verification

Release solution build; integration contracts and typed HTTP probes; ChatGPT account protocol flow; conversation restoration; account login flow; integration resources, cancellation and browser admission checks; applicable architecture and Grok checks; relevant Node tests for HTTP streaming, signed transfer, account API, conversation unavailable, runtime discovery, packaging, guest and Grok compatibility. Run existing test conventions and record exact commands and outcomes. Add focused tests for changed shared behavior and a test-only second account provider; preserve existing contract coverage rather than replacing it with shallow tests.

Live isolated ChatGPT tests: model discovery, new and continued turns, selected model/effort reporting, workspace selection, input/output attachments, overlapping chats, cancellation and restoration with known unavailable conversation where feasible. Exercise existing Grok behavior for changed shared operations, including real delivery where live access is available. Distinguish baseline provider availability failures from introduced regressions; do not waive mandatory checks without owner approval. No live Gemini account test required because it is not being implemented.

## Changes

### 2026-12-01 - Initial direction

**Authority:** Owner approved proceeding with the endpoint-driven refactor and requested Batman, substantially more deleted than added code, and maximum reusable code when considering Gemini account integration. The 2:1 reduction target is the Planner's operational interpretation, subject to evidence and owner review if infeasible. Separate task worktree selected to avoid disturbing active main checkout.

### 2026-12-01 - Independent Plan Review (Step 1, PASS)

**Review:** Inspected the fixed base, current integration specification, browser/account session ownership, typed HTTP contracts, provider implementations, Codegraph model-selection results and existing verification harnesses. No unresolved blocking plan findings. The account session already supplies context ownership and authorization; do not duplicate it. Browser HTTP already accepts provider-owned origin, path and native-hook policy. Ordinary and streaming calls currently differ in how they pass native hooks, supporting the planned consolidation. Grok and ChatGPT demonstrate duplicated model normalization and account invocation, but most ChatGPT conversation-state and file-protocol code is provider-specific.

**Clarification:** Existing account-login-flow coverage requires completed catalog reuse, explicit refresh, account switching and independent cancellation of shared-load waiters. The cache wording now explicitly preserves those existing behaviors; no requirement or verification obligation is changed. Existing tests also distinguish native model IDs with identical display names, exact outgoing turn identity, pre-submission restoration and uncertain-submission failures. Preserve these assertions when adapting tests to the new architecture. The typed HTTP probe uses the existing diagnostic refresh path; preserve its verification purpose.

**Feasibility:** The five ChatGPT C# files total 1,348 physical lines, Grok integration 60 lines, and the existing account base 30 lines at this revision. A 2:1 deletion/addition ratio has not been demonstrated; moving code alone cannot achieve it. The existing pre-implementation design and owner escalation requirements remain essential. No production changes or live tests were performed in this review.

**Authority:** Independent Plan Reviewer; clarification of existing acceptance criteria and tests only. No material correction requiring another independent Plan Review. Proceed to Step 2.

### 2026-12-01 - Step 2 pre-implementation design

**Change:** Proposed implementation inventory (production paths relative to their existing projects; no new production files).

| File | Structural changes and justification |
| --- | --- |
| BrowserAccountIntegrationBase.cs | Seal SendCoreAsync(ChatContext, PromptRequest, CancellationToken) around the existing AccountSession.UseAsync; add SendAccountTurnAsync(IChatBrowserTransport, ChatContext, PromptRequest, bool newChat, CancellationToken) returning Task of nullable PromptResult (null exclusively means explicit pre-submission continuation rejection); CanContinue(ChatContext) and RestoreHistoryForNewConversation(ChatContext) are provider overrides only where needed. Own history restoration and one safe recreation. Add GetModelsAsync and DiscoverModelsAsync(IChatBrowserTransport, string? accountMarker, CancellationToken), with optional typed ModelEndpoint and native override. |
| BrowserIntegrationBase.cs | Opt-in SupportsModelSelection property to bypass the old separate model mutation hook for per-turn model providers; retain existing validation for all other providers and leave guest behavior unchanged. |
| IntegrationContracts.cs | Put selectable-model filtering/deduplication/default insertion in IntegrationModel.Selectable(IEnumerable of IntegrationModel); preserve native IDs, order and labels. |
| IntegrationHttpClient.cs / BrowserHttpExecutor.cs | Remove parallel native hook/args parameters from CallStreamAsync; endpoint metadata owns them for either dispatch; share request validation/encoding where simpler. BrowserHttpExecutor.PollAsync consumes a typed endpoint and provider observation (result, active, progress key), preserving the existing inactivity policy without interpreting provider data. |
| ChatGptIntegration.cs | Replace GetModelsAsync, SetModelAsync and SendCoreAsync wrappers with discovery and turn overrides. Keep raw catalog cache/refresh/account-marker behavior unchanged. Simplify project lookup to retain only matching IDs. Remove output-file mapping and filename helper once files return normalized results. |
| GrokIntegration.cs | Replace model normalization and account/session wrappers with native discovery and turn overrides. Always restore history as before; keep native send and workspace validation. |
| ChatGptAccountProtocol.cs | Remove ChatGptInputFile, ChatGptSendRequest and ChatGptSendResponse wrappers; SendAsync uses ChatContext, PromptRequest, new-chat flag, resolved project ID and workspace, returns nullable PromptResult; validate project and assistant ID here. BuildPayload uses existing input contracts. Keep exact preflight rejection, native security, one submission and reconciliation. |
| ChatGptTypedHttpEndpoints.cs | Consolidate ordinary typed endpoint declarations for models, projects, preference, conversation, initialization, stream and files; keep dynamic paths provider-owned. Native JS endpoint checks remain independent allowlist safeguards rather than runtime configuration. Share selectable model normalization and model-effort ID formatting. |
| ChatGptAccountFiles.cs | UploadAsync consumes IntegrationInputFile directly; DownloadAsync produces IntegrationOutputFile directly, with existing file existence/name/content-type handling. Keep registration, image parsing, processing verification and signed-transfer rules provider-specific. |
| ChatGptConversationState.cs | WaitAsync maps provider observations into shared polling; keep exact message identity, progress and model mapping. Remove only execution metadata fields with no readers or observable effects (initialized default model, requested model experience, server TTFVT). |

**Batman:** Existing session, transport, history builder and typed HTTP contracts are reused rather than replaced. No generic cache hierarchy: only ChatGPT currently needs raw-catalog caching and diagnostics. No generic upload pipeline, model preference mutation, mandatory polling, or conversation-parent convention. A second provider declares ModelEndpoint and implements SendAccountTurnAsync returning PromptResult directly, or opts into PollAsync with its own observation mapping; a native provider overrides discovery and send like Grok. No Gemini production code or endpoints. Explicit nullable continuation rejection is confined to the new account contract; exceptions never trigger recreation.

**Verification design:** Extend the existing account-login fake-host harness with a fixture provider declaring typed model/turn endpoints, direct completion and optional polling; preserve existing ChatGPT and Grok assertions. Adapt structural checks to verify base-owned session invocation rather than requiring duplicate wrappers. Extend contract probe for endpoint-native arguments and validation. Run the full plan developer checks.

**Expected LOC balance:** Current five ChatGPT C# files 1348 lines, Grok C# 60, account base 30, browser base 275, HTTP client 239, executor 84, integration contracts 60. Estimate 150-230 deleted and 110-180 added production lines including moved endpoint declarations; 2:1 is not established by this inventory. Measure actual git numstat against fixed base and before/after physical counts after implementing the smallest coherent change. If target is not met, do not proceed to Code Review without owner decision; do not remove meaningful provider behavior or compress formatting for the metric.

**Authority:** Step 2 developer proposal under the reviewed plan; no change to acceptance criteria.

### 2026-12-01 - Step 2 owner decision required

Status: BLOCKED on reduction acceptance. Candidate implementation remains in the task worktree; not accepted or handed to Code Review.

| Changed production area | Added | Deleted | Before LOC | After LOC |
| --- | ---: | ---: | ---: | ---: |
| ChatGPT | 87 | 200 | 1348 | 1235 |
| Grok | 18 | 29 | 60 | 49 |
| Integration abstractions | 57 | 48 | 299 | 308 |
| Browser integration | 73 | 5 | 389 | 457 |
| Total | 235 | 282 | 2096 | 2049 |

Fixed-base git numstat includes moved code; physical LOC measured over changed production files. Ratio 1.20:1, net reduction 47 lines. Required 2:1 not met. At current additions, 188 further deletions would be necessary without any additional lines. The reusable session and polling abstractions incur real shared code; most remaining provider logic has distinct protocol semantics. No claim that a better architecture is impossible.

Verified: Release builds of ChatGPT and Grok projects (zero warnings/errors); account-login-flow.ps1; grok-account-login-flow.ps1; grok-architecture.ps1; chatgpt-conversation-unavailable.test.js (7/7); chatgpt-account-protocol-flow.ps1; git diff --check. PowerShell scripts used process-scoped ExecutionPolicy Bypass after signing-policy rejection.

Outstanding: full endpoint inventory consolidation, representative second-provider fixture, remaining developer verification and independent review/testing. Candidate design changes include base-owned account operations, model normalization, restoration, endpoint-owned streaming native hooks, optional polling, and direct integration file/result contracts. No full behavior-preservation or release-readiness claim. Owner decision required before proceeding with a weaker reduction target.

### 2026-12-01 - Owner-approved endpoint definition redesign

**Change:** Replace provider-owned HTTP turn orchestration with HttpAccountIntegrationBase<TEndpoints>. Keep the native BrowserAccountIntegrationBase path for Grok. Provider definitions describe typed calls and mappings; shared code executes them. Property names are Models, Send, Conversation, Prepare, Projects, Upload, Download or other operation names without Endpoint suffix. Preserve fixed baseline, 2:1 reduction target and existing behavior; no approval to remove reasoning or tool metadata.

**Authority:** Owner approved the generic design and property naming in execution exec_6f637e2b41854820a110e2a82d9ab3fe. Supersedes the earlier virtual SendAccountTurnAsync design for HTTP providers only.

**Structural inventory:**

| Production file | Changes |
| --- | --- |
| BrowserAccountIntegrationBase.cs | Remove unused ModelEndpoint default; retain native DiscoverModelsAsync and common authorized restoration lifecycle. |
| HttpAccountIntegrationBase.cs (new) | Generic HTTP account implementation with TEndpoints constraint. Shared DiscoverModelsAsync, LoadModelsAsync, SendAccountTurnAsync and turn submission/reconciliation. Connection-local optional model cache, operation-local endpoint bindings. |
| BrowserEndpoints.cs (new) | Define normalized endpoint contracts using existing HttpEndpoint and one bound call record to carry request values. Optional operations have null/default implementations; define per-turn state/mapping contract only as needed for direct and polled responses. |
| ChatGptIntegration.cs | Reduce account integration to generic base registration, required constructor and typed diagnostics adapter. Preserve guest. |
| ChatGptTypedHttpEndpoints.cs | Implement ChatGptEndpoints with Models, project pagination, provider settings and typed endpoint declarations. Retain model catalog DTOs and mapping. |
| ChatGptAccountProtocol.cs | Replace SendAsync orchestration with turn-specific endpoint bindings and request/response mappings; remove redundant endpoint and payload construction. |
| ChatGptConversationState.cs | Provide observation mapping for shared polling and preserve exact turn, served model/effort, analysis, citations and tool metadata. Consolidate duplicate traversal only where verified. |
| ChatGptAccountFiles.cs | Reuse endpoint definitions and file contracts; retain provider-specific processing and validation. |
| BrowserHttpExecutor.cs / IntegrationHttpClient.cs | Reuse existing typed ordinary/stream dispatch and polling; change only to support concrete missing common operation semantics. |

**Ownership:** Provider definition has no browser/session owner; mutable turn bindings are isolated per send. Shared base owns authorization, pre-submission stale-conversation recovery, one submission, optional polling, result retrieval and cache isolation. Provider owns protocol mappings and explicit deviations. No speculative API or Gemini production endpoints, no guest redesign.

**Expected balance:** Previous candidate measured 235 added / 282 deleted. This redesign must demonstrate net simplification against the original fixed base, including all new types. No numerical savings assumed before measurement. If the target remains infeasible, report actual evidence; do not silently lower it.

**Verification:** Preserve existing behavioral tests; update architecture assertions to verify generic base ownership. Add test-only HTTP provider with typed model and direct send declarations plus optional polling. Verify overlapping turns, authorization, cache refresh, exact IDs and no replay. Independent review remains required.

### 2026-12-01 - Generic redesign development result

**Status: BLOCKED - owner decision required.** The generic implementation and second-provider fixture are working, but the agreed reduction target is not met.

Fixed-base production diff, including both new source files: 500 added, 504 deleted, 2096 before and 2092 after. Deletion/addition ratio 1.008:1 (required 2:1). Net reduction four lines. No test or documentation lines included.

Verified: ChatGPT and Grok Release project builds; chatgpt-account-protocol-flow.ps1; account-login-flow.ps1 including a second HTTP provider with direct and stream/poll completion; grok-account-login-flow.ps1; grok-architecture.ps1; agent-provider-lifetime.ps1; diagnostics-architecture.ps1; browser-provider-operations.test.js and chatgpt-conversation-unavailable.test.js (14/14 combined); architecture.ps1; git diff --check. Independent review, full developer verification and live testing remain outstanding.

The ChatGPT account integration inherits HttpAccountIntegrationBase<ChatGptEndpoints>; shared code owns HTTP dispatch, model cache and turn reconciliation. Endpoint properties use operation names without the Endpoint suffix. Provider-specific project lookup, file handling, native preparation and response interpretation remain necessary in this candidate. The example provider proves the tested reuse paths, not compatibility with live Gemini. The extra shared abstractions are not justified by immediate LOC savings alone.

No commit, push, deployment or review handoff authorized under the existing reduction gate. Retain candidate in the task worktree for owner decision. Do not weaken behavior or compress formatting to satisfy the ratio.

### 2026-12-01 - Owner-requested additional simplification pass

**Authority:** Owner requests another pass and explicitly requires retention of diagnostics (execution exec_59ba4c4a5e23489c87124fa6f9d57763). Keep the original reduction gate, generic design and all existing behavior.

**Design:** No new production abstractions, dependencies or files. ChatGptAccountFiles.ReadImageDimensions uses the existing .NET bounded stream read and span signature comparisons; preserve accepted formats, size limits and dimension checks. UploadAsync computes the image use case once. ChatGptModelCatalogProbe.ToModels reuses IntegrationModel.Normalize for existing deduplication and fallback behavior. ChatGptConversationState.Inspect reuses the current-turn assistant sequence and simplifies identical final-metadata branches. ChatGptExecution uses the same min/max calculations without repeated nullable branches. Remove the empty request marker type in favor of the already-used object request type for GET endpoints. Preserve all diagnostic strings and emission points. Add coverage of image header formats and unchanged diagnostics where applicable. Do not move provider-specific logic into a shared file merely to reduce provider LOC. No payload field removals or changes to native runtime discovery/security.

**Expected effect:** A modest real reduction; 2:1 is not predicted. Measure from both fixed base and previous candidate; report limitations and stop if gate remains unmet.

**Additional pass result:** 534 production additions, 564 deletions; net reduction 30 lines against the fixed baseline. Ratio 1.056:1. Expanded protocol, integration contracts, account login and diagnostics architecture tests passed. No diagnostic messages or native browser preparation removed. Original 2:1 gate remains unmet; no commit, push or handoff.

### 2026-12-01 - Owner stop and runtime failure investigation

Owner requested stopping LOC reduction at the current result and continuing the workflow after investigating two errors. The 2:1 target was not achieved; retain actual measurements. Both failed agent messages (20:31 and 21:33 local time) failed in the running baseline before submission with BrowserRequestNotSubmittedException: invalid conduit token. Successful turns intervened; one failure was on a fresh host and one on a warm host. No contemporary response capture was available, so the upstream cause is not established.

Design: repair the diagnostic gap only in account-transport.js nativeAccountTurnHeaders. Report fixed categories for empty response, missing field, empty value, excessive length or invalid line break. Preserve current validation, authorization, no-replay behavior and existing error message. Extend chatgpt-account-api.test.js to verify failure classification, diagnostic redaction and zero submissions. No retries, security changes or speculative provider protocol changes. Independent live testing must assess recurrence; do not represent diagnostics as a root-cause fix.

### 2026-12-01 - Step 2 developer verification and owner direction

Owner instruction: stop the simplification pass and follow workflow (exec_66d2de4f392c4d1aa20550574e582a0d). Interpreted as acceptance of the measured reduction for this revision, not achievement of 2:1, waiver of independent verification or approval to merge. Final production diff: 542 added, 565 deleted, 23 net reduction, 1.042:1. The diagnostic addition is included. Generated artifacts, tests and documentation excluded.

Verification: Release solution build PASS (one unrelated WhatsApp CS0114 warning); integration contracts probe PASS; chatgpt-account-protocol-flow.ps1, account-login-flow.ps1, grok-account-login-flow.ps1, integration-cancellation-contract.ps1, integration-resources.ps1, browser-admission-wait.ps1, conversation-restore-prompt.ps1 all PASS; node --test tests/*.test.js 145/145 PASS; architecture.ps1, grok-architecture.ps1, agent-provider-lifetime.ps1 and diagnostics-architecture.ps1 all PASS. Evidence: executions 12569-12572. Build-generated line-ending-only change excluded.

The two observed baseline runtime failures remain an unresolved upstream-cause investigation. Safe invalid-response diagnostics added and tested; no claim that recurrence has been fixed. Independent reviewer must assess the changes and live testing must assess provider behavior. Proceed to Step 3 under the owner direction; retain explicit merge approval stop.

### 2026-12-01 - Step 3 independent Code Review (FAIL, corrected)

**Reviewed revision:** 5fbad9fea1353d4ac4b748c73cbed6939485543b against fixed base 07981ddadfd60da99d5b47a58466b2b9f6bfb491.

**Finding:** The endpoint refactor removed model-selection and continuation-preflight progress messages and the safe-restoration diagnostic log. This contradicts the explicit owner requirement to retain diagnostics. Restored all three at the corresponding provider operation boundaries without changing submission or recovery conditions. Added behavioral assertions for diagnostic counts and restoration logging to account-login-flow.ps1. Updated the current integration runtime specification to describe the actual endpoint-driven implementation and incremental streaming.

**Architecture:** Shared session ownership, optional marker-keyed catalog caching, endpoint-owned native-hook arguments, per-turn bindings, direct and stream/poll completion, exact-turn interpretation, native Grok compatibility and explicit pre-submission restoration were reviewed. The second-provider fixture demonstrates reuse for its tested paths, not live Gemini compatibility. Provider-specific project and file operations remain provider-owned. Codegraph impact analysis was bounded and incomplete; direct source and caller inspection supplemented it.

**Verification:** account-login-flow.ps1 and chatgpt-account-protocol-flow.ps1 PASS after correction; grok-account-login-flow.ps1 and diagnostics-architecture.ps1 PASS; focused Node account API and conversation recovery 18/18 PASS; all Node tests 145/145 PASS; Release solution build PASS (one existing WhatsApp CS0114 warning, zero errors); integration contracts probe and architecture.ps1 PASS; git diff --check PASS. Evidence: executions 12592, 12594, 12599 (Grok and diagnostics passed; two equivalent-predicate source assertions initially failed), 12601, 12602, 12606, 12609-12612. Original positive recovery predicate restored; assertions not weakened.

**Reduction:** 557 additions and 559 deletions across production source against fixed base; net reduction two lines, ratio 1.004:1. Tests, documentation and generated files excluded. The original 2:1 target remains unmet; owner previously directed stopping reduction and continuing workflow. No further reduction attempted at the expense of diagnostics.

**Outcome:** Material correction to an explicit requirement; fresh independent Step 3 review required before Testing. Live account behavior and recurrence of invalid conduit responses remain unverified. No root cause or release readiness claimed. No merge approval.

### 2026-12-01 - Step 3 independent repeat Code Review (PASS)

**Reviewed revision:** a1a200b8a1d6ae0c1ece073fcc3bc1c229661c13 against fixed base 07981ddadfd60da99d5b47a58466b2b9f6bfb491.

**Findings:** Independently verified restored model-selection, continuation-preflight and restoration diagnostics first. No additional blocking findings. Reviewed shared session ownership, endpoint-bound native hooks, request validation, account-marker cache, turn-local mappings, exact-turn reconciliation, single submission, explicit pre-submission restoration, project validation, file transfers and Grok compatibility. Removed internal metadata fields had no exposed consumers; reasoning detection remains. Codegraph symbol search supplemented direct source and baseline comparison. Second-provider fixture demonstrates direct and polled completion, not live Gemini compatibility.

**Verification:** account-login-flow.ps1; chatgpt-account-protocol-flow.ps1; grok-account-login-flow.ps1; diagnostics-architecture.ps1; all Node tests 145/145; integration contracts probe (Release); architecture.ps1; integration-cancellation-contract.ps1; conversation-restore-prompt.ps1; Release solution build; integration-resources.ps1; browser-admission-wait.ps1; agent-provider-lifetime.ps1; grok-architecture.ps1; fixed-base git diff --check: all PASS. Evidence executions 12626, 12632, 12634-12639. Release build reported one existing WhatsApp CS0114 warning and npm dependency audit warnings; no dependency changes in task. Build-generated line-ending-only change reverted.

**Reduction:** Independently measured 557 added / 559 deleted production lines, 2603 before / 2601 after across changed C# and JS files. Net reduction two lines, ratio 1.004:1. The original 2:1 target remains unmet; owner previously directed continuing workflow. No further production changes made in this review.

**Outcome:** PASS; proceed to independent Step 4 Testing. Live account behavior and recurrence/root cause of intermittent invalid conduit responses remain unverified. No merge approval.

### 2026-12-01 - Step 4 independent Testing (BLOCKED)

**Revision:** 2cadfba5c9d8cb5d45a18c90acf21553e80fad93, tested in a separate detached worktree. No production corrections.

**Automated verification:** dotnet build Mezhs.sln -c Release PASS (existing WhatsApp CS0114 warning); node --test tests/*.test.js 145/145 PASS; dotnet run --project tests/Mezhs.Integration.Contracts.Probe -c Release PASS. PowerShell tests account-login-flow, chatgpt-account-protocol-flow, grok-account-login-flow, integration-cancellation-contract, conversation-restore-prompt, integration-resources, browser-admission-wait, architecture, grok-architecture, agent-provider-lifetime and diagnostics-architecture all PASS. Scripts were run with process-scoped ExecutionPolicy Bypass after the initial unsigned-script launch rejection. Fixed-base git diff --check PASS. Evidence: executions 12655, 12658-12664.

**Electron verification:** npm ci --prefix electron --no-audit --no-fund; electron-provider-operations.ps1 7/7 PASS; electron-hidden-authorization.ps1 PASS using a disposable browser profile. Evidence: 12667-12668. These tests do not establish live provider delivery.

**Live authorization blocker:** The main-checkout auth export records access-token expiry 2026-08-04 and browser-session expiry 2026-10-29. No currently authorized dedicated inactive test profile was established for ChatGPT or Grok. No active owner profile was opened, copied or modified; no VSS clone was attempted without explicit authorization. No authenticated provider messages were submitted. Live models, continuation, served model/effort, workspace, input/output attachments, overlapping chats, cancellation, restoration and Grok delivery remain unverified. Recurrence and root cause of intermittent invalid conduit responses remain unknown.

**Outcome:** BLOCKED, not PASS. Obtain separate interactive authentication or an authorized inactive test profile, or explicit owner acceptance of the live-verification limitations. An owner-authorized one-use VSS clone is another documented option. No production defect established by performed tests. No Deploy handoff or merge authorization. The owner previously accepted continuing despite the original LOC target; final measured reduction remains two production lines.

### 2026-12-02 - Step 4 independent Testing continuation

**Revision:** dc08cf45aa82572c86c26f9afd637b8e283b0214; production code unchanged from the previously tested revision. Previous automated and Electron verification results remain valid.

**Isolation:** Owner-authorized disposable ChatGPT profile clone using the documented VSS procedure. Separate detached worktree, API port 5384, storage, databases and Electron processes. Both temporary snapshots removed. Initial Robocopy attempt preserved a symbolic link; corrected copy verified as a physical directory, 5066 files, SQLite integrity check PASS. No credential values exposed. Evidence 12691-12699.

**Live ChatGPT:** model discovery returned 10 models; new turn and same-chat continuation PASS; exact requested/reported Instant, Medium and High model IDs matched; simultaneous Running messages in distinct chats returned their independent markers; input file content and downloaded output file content verified exactly. Workspace Mezhs configured and successful project-validated turn completed. Evidence 12700, 12704, 12707, 12709-12710, 12718.

**Cancellation:** isolated Agent API Release build PASS, zero warnings/errors. Live cancellation during retrieving activity acknowledged CancelRequested; execution and message both reached Cancelled. Subsequent exact-marker delivery succeeded without restarting Agent API. Remote generation interruption itself was not independently established. Automated scoped Stop and cancellation contract PASS. Evidence 12721, 12780-12782.

**Restoration:** replaced only the isolated test conversation remote reference with a random nonexistent UUID, preserving four local history messages. Explicit pre-submission conversation-unavailable diagnostic observed; restored turn completed with original marker and persisted a replacement remote reference. No existing remote conversation deleted. Evidence 12784-12786.

**Grok:** automated login-flow, architecture and relevant shared contract checks PASS. Isolated live models request returned HTTP 401 with unauthenticated test profile. Live Grok delivery remains unverified; no regression established. Evidence 12713.

**Cleanup:** isolated processes stopped, junction removed before clone deletion, disposable profile and temporary worktree removed. Owner API remained healthy at each checkpoint. No invalid conduit token matches in inspected live logs; intermittent upstream cause and future recurrence remain unknown. Evidence 12789, 12791-12792.

**Outcome:** ChatGPT live verification PASS with stated cancellation limitation. Overall Step 4 remains BLOCKED pending authorized Grok live verification or explicit owner acceptance of its unavailable coverage. No production corrections required by observed results. Original LOC target remains unmet under prior owner direction to continue. No Deploy handoff or merge approval.

### 2026-12-02 - Step 4 Grok baseline investigation

Owner authorized further Grok live verification. Detached candidate worktree at 85a3936d built successfully in Release with zero warnings/errors; npm ci completed. Evidence 12798, 12801.

The running owner baseline returned three Grok models: default, fast and build. Actual fast-model delivery failed with Grok model picker was not found. Default-model delivery failed with Grok prompt editor was not found at https://grok.com/tos-gate. Evidence 12808, 12814-12815.

The candidate diff changes Grok C# orchestration but not its browser module. Evidence 12819. Live delivery failure is established on the running baseline; its presence does not establish candidate regression or candidate live compatibility. No credential clone created, no provider terms accepted, no owner process stopped.

Outcome: Grok live delivery is BLOCKED by the observed baseline failure. ChatGPT live and automated verification remain PASS with previously recorded limitations. Owner interaction with the provider gate or explicit acceptance of unavailable Grok live coverage is required before overall Step 4 PASS. No production corrections or Deploy handoff.

### 2026-12-02 - Grok verification after owner interaction

Owner opened Grok and reported resolving the provider gate. Subsequent baseline Fast delivery still failed with model picker was not found. A new Default-model test remained Running after 201 seconds, without activity or error. Evidence 12824-12829. No duplicate submission attempted.

Source inspection confirms an unbounded response-detection loop in the unchanged Grok browser module. The page-operation timeout defaults to zero and the provider-operation transport does not impose an overall generation timeout. This permits indefinite waiting when response detection fails, but the cause of the observed stalled request is not established.

Outcome: Step 4 remains BLOCKED by pre-existing Grok live behavior. Candidate live compatibility remains unverified. Recommend separate Grok repair task or explicit owner acceptance of unavailable coverage. No production corrections, owner runtime restart or Deploy handoff.


### 2026-12-02 - Step 4 Grok correction (FAIL, corrected)

**Change:** Preserve native Grok sending. Wait up to 30 seconds for the model picker, support checkbox model rows and normalized row labels, recognize the observed assistant-content selector, and bound post-submission response detection to five minutes. Timeout reports uncertain delivery and does not replay the prompt. Add DOM regression fixtures and include DOM.Iterable in the existing TypeScript configuration. No new runtime abstraction or dependency.

**Evidence:** The earlier baseline failures remain established, but their exact causes are not conclusively proven. Live isolated Fast delivery completed with exact marker MEZHS-GROK-CORRECTED-13084 in 22.35 seconds; the assistant parent message ID matched the submitted message and the integration reported fast. Candidate and isolated source hashes match, and the isolated module cache contains matching bytes. This is delivery evidence, not independent proof of the actual underlying model or of all Grok paths. Evidence 13127-13128.

**Verification:** Focused Grok tests 13/13 PASS; full Node suite 149/149 PASS; Grok Release build PASS with zero warnings/errors; normal Grok TypeScript project check PASS; grok-architecture.ps1 and grok-account-login-flow.ps1 PASS; browser session ownership and diagnostics checks PASS; git diff --check PASS. Evidence 13099, 13101, 13128-13129.

**Reduction:** Fixed-base production source diff is 565 additions and 564 deletions, net increase one line. The original 2:1 target remains unmet. The Grok correction contributes eight additions and five deletions; configuration, tests and documentation are excluded. Prior owner direction to continue despite the reduction shortfall is retained.

**Outcome:** Material provider correction requires a fresh independent Step 4 Tester. Verify the corrected revision in isolation, including live Grok delivery and relevant regression paths. Previously recorded ChatGPT results and limitations remain applicable to unchanged ChatGPT production code. Do not waive remaining verification or merge.
