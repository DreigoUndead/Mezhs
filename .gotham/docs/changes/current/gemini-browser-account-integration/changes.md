# Changes

### 2026-12-13 — 3 — PlanReview

Execution: exec_bc1eaaf3013f4fcbbccf404289131ac6

Result: Findings require design corrections before Development. Independently reviewed design commit 4c372028 against existing source.

- High: Account ownership is not enforced on all history restoration paths. BrowserAccountIntegrationBase.cs:24-35 constructs a restored prompt before SendAccountTurnAsync when a new chat is required. MessageService.cs:239-272 suppresses the previous remote identity when local history diverges, while setting RestoreConversation=true. IntegrationRuntimeModels.cs:45-47 also clears remote identity for recovery. The proposed continuation-only ownership checks cannot establish whether restored history belongs to the currently authorized account. Explicitly define safe restoration for these paths: disable implicit history restoration when ownership cannot be proven, reject ambiguous continuation rather than silently treating it as new, and require account-bound evidence before transmitting history. Test account switches with missing or invalid continuation state, divergent history, and recovery. No new generic identity framework is justified.

- Medium: The proposed native account class omits the model-selection framework hook. BrowserIntegrationBase.cs:147-159 defaults SupportsModelSelection to false and calls SetModelAsync before SendCoreAsync; IntegrationRuntimeModels.cs defines SetModelAsync to reject non-default models. Grok and HttpAccountIntegrationBase explicitly enable SupportsModelSelection. The design must include that override if using native account operations with verified selectable models, and test that selection reaches the provider operation and unsupported models fail before submission.

- High: Authenticated discovery is an implementation prerequisite, but the blocked path lacks an explicit decision gate. Credentials.md requires separate interactive authorization when no approved reusable source exists. Design must explicitly stop provider-specific implementation at the discovery gate and obtain authorized isolated access or an owner decision to defer the task. A disabled or guest-derived scaffold cannot satisfy the authenticated integration objective. Record sanitized observations of authorization, account ownership, exact-turn completion and continuation before choosing transport and provider contracts.

Verified strengths: BrowserAccountSession.cs:193-201 provides account authorization and chat-scoped transport; existing account base supports shared lifecycle; IntegrationRuntimeModels.cs:113-139 permits automatic restoration only for ConversationContinuationRejectedException with existing ProviderId; guest implementation uses response-count and text-stability observations that are correctly excluded as authenticated completion evidence. The minimal-code direction, separate registration, conservative completion and no speculative dual transport are sound. Retain all these requirements.

No live provider operations or builds were performed during this design review. No authenticated Gemini behavior is established.

#### Findings evaluation

1. Confirmed - account ownership and history restoration. The existing base already provides RestoreHistoryForNewConversation, so the narrow correction is a Gemini override disabling implicit restoration where account ownership cannot be established. CanContinue must not silently convert invalid existing continuation into a new conversation. For a genuinely new chat, permit the current prompt without restored history. If existing history requires restoration and account ownership is unavailable, fail explicitly rather than silently dropping history or sending it to the current account. Use the existing recovery exception only when both non-submission and safe restoration are established; otherwise propagate the failure. No shared framework change is required for this conservative path. If authenticated discovery establishes a durable account identity, reassess whether existing persisted provider state can support safe restoration.

2. Confirmed - model selection. For the native BrowserAccountIntegrationBase path, enable SupportsModelSelection only with verified model-selection support; HttpAccountIntegrationBase already supplies this override if the HTTP path is selected. This is a one-property correction, not a framework extension. Validate selected models inside the authorized operation before submission. Preserve default-model behavior when explicit selection is unavailable.

3. Confirmed as a gate clarification rather than an architectural defect. The design already requires authenticated discovery and explicitly prohibits unverified behavior. Retain those decisions. Make the blocked outcome operationally explicit: obtain isolated owner-authorized authentication before implementing provider-specific contracts, or defer the task with the blocker recorded. Do not treat unavailable authentication as grounds for inventing a protocol or claiming acceptance. Optional features may remain disabled; essential authenticated send and continuation cannot be claimed verified without evidence.

These corrections preserve existing guest behavior, shared account lifecycle, exact-turn completion, bounded cancellation, and the prohibition against automatic replay after uncertain submission. They require no speculative transport, persistence, or identity abstraction. The review does not establish that Gemini exposes a suitable durable account identifier or completion signal.

#### Architecture review (Batman)

- Confirmed additional compatibility requirement: native account sends must reuse the existing page.invoke(sendPrompt) mechanism and verified route declarations for renderer request attribution. electron/main.js:374-379 binds authenticated renderer traffic to the existing message ID specifically for this page operation; the existing Gemini guest executeJavaScript implementation instead receives attribution through its ephemeral context. Simply copying the guest implementation into an authenticated context would lose this turn attribution. Grok demonstrates the existing page-operation mechanism. IntegrationRuntime.md, Provider request history, requires sanitized, verified attribution. If authenticated discovery favors native operations, use that existing boundary rather than adding provider-specific logging or a second dispatch mechanism. Test message attribution and scoped cancellation; declare only verified provider routes. If typed HTTP is selected, retain its existing attribution mechanism.

- Existing BrowserAccountSession owns the persistent profile, authentication, context lifecycle and scoped stop. BrowserIntegrationBase owns admission and limits. BrowserEndpoints and HttpAccountIntegrationBase already provide typed endpoint mapping and response reconciliation when compatible. The design correctly avoids a second owner, duplicate polling framework or speculative transport abstraction. No further shared abstraction is supported by current evidence.

- Keep guest behavior independent. Electron uses separate ephemeral guest sessions and persistent authenticated profiles. Reuse Gemini helpers only where their semantics genuinely match; do not share the guest text-stability completion heuristic with account turns.

#### Corrections applied

Updated design.md to address all four findings without changing the specification. Retained the authenticated discovery prerequisite, conservative account ownership and restoration policy, existing model-selection and request-attribution mechanisms, and expanded regression requirements. No production code was changed.

### 2026-12-13 - 4 - PlanReview

Execution: exec_2312f6defd1e41c2abf44632af18d571

Result: PASS - no outstanding design correction identified. Independently reviewed corrected design at 44d779fca10b763bf3f6d32517006f13904eac32 against the specification and source. Approval covers the conditional design, not authenticated provider behavior.

- Account ownership and restoration: BrowserAccountIntegrationBase.cs:21-35 exposes CanContinue and RestoreHistoryForNewConversation before the provider send. MessageService.cs:239-272 suppresses remote identity on divergent history; IntegrationRuntimeModels.cs:45-47 clears identity on recovery. MessageService.cs:440-460 supplies prior completed history independently of the current request. The corrected design explicitly disables unsafe implicit restoration, distinguishes genuinely new chats from missing continuation state with prior history, and rejects unverifiable ownership before submission. The conservative path needs no shared framework change. Durable account binding remains a discovery prerequisite.
- Model selection: BrowserIntegrationBase.cs:147-159 routes explicit selection through SetModelAsync unless SupportsModelSelection is enabled. GrokIntegration.cs:21 and HttpAccountIntegrationBase.cs:14 demonstrate the existing hook. The corrected native design enables it only for verified support and validates the requested model inside the authorized operation. If typed HTTP is chosen, use BrowserEndpoints.CreateTurnAsync and the inherited sealed send implementation rather than duplicating it.
- Authenticated discovery: the revised gate explicitly prohibits speculative provider contracts and requires authorized isolated access or an owner decision to defer. No authorized Gemini test profile has been identified in the task evidence; no live provider behavior was verified during this review.
- Request attribution: BrowserAccountIntegrationBase.cs:36-38 and BrowserAccountSession.cs:193-201 propagate the message ID to the chat-scoped transport. electron/main.js:350-379 binds persistent renderer sends through page.invoke(sendPrompt); grok.ts demonstrates the existing mechanism. The revised design explicitly preserves this path and verified route declarations, or existing typed HTTP attribution.
- Exact-turn completion and guest compatibility: gemini.ts currently uses response counts, text stability and stop-control absence in the guest path. The revised design rejects these alone as authenticated completion evidence, requires a verified turn-specific positive completion signal and preserves the existing guest integration independently.
- No automatic replay: IntegrationRuntimeModels.cs:113-139 restores only on the designated continuation rejection and an existing ProviderId; MessageService.cs:375-410 uses bounded best-effort stop on cancellation. HttpAccountIntegrationBase.cs:60-103 can translate IsUnavailable into a continuation rejection, so any Gemini typed implementation must retain the default false classification unless non-submission and safe restoration are proven. The corrected design explicitly requires both conditions and prohibits replay after uncertain submission.
- Minimal-code direction: shared session ownership, admission, transport, model hooks, persistence and recovery are reused. The design selects one transport only after discovery, requires provider-code size measurements, and does not justify a new generic abstraction.

No production changes, builds, live provider requests or authentication attempts were performed. The authenticated discovery blocker remains mandatory before provider-specific implementation; this review does not waive it.

#### Architecture review (Batman)

Result: PASS - no additional architectural finding.

- BrowserAccountSession owns authorization, persistent profile and context lifetime; BrowserIntegrationBase owns admission and shared browser behavior. Gemini should not duplicate these responsibilities.
- Existing continuation and restoration hooks support the conservative ownership policy without a new identity store or generic abstraction. Core remains responsible for persistence and local history.
- Native page operations and typed HTTP already provide appropriate transport and request-attribution boundaries. Select one after authenticated discovery. The typed HTTP base has a sealed send implementation; use its endpoint hooks if selected.
- MessageService.cs:310-368 owns assistant message persistence, duplicate ID rejection and failure state. Provider code must establish exact-turn completion and must not compensate for failures by resubmission or separate persistence.
- Keep guest completion behavior independent. Reuse browser helpers only when their semantics match authenticated operations. No additional shared abstraction is supported by present evidence.

Authenticated discovery remains an unresolved prerequisite, not an architectural approval of any unverified protocol.

### 2026-12-13 — 5 — Development

Execution: exec_a0ea37a9d3054b5bb1acb04a89b18987

- Owner approved deferring authenticated discovery during Development; final acceptance requirements remain unchanged.
- Added provisional Gemini Account integration using BrowserAccountIntegrationBase, existing native page operations, shared admission, session ownership and scoped cancellation.
- Preserved Gemini Guest behavior and introduced no shared framework changes or second transport.
- Disabled implicit history restoration, unsupported model selection and attachments until verified.
- Bound conversation continuation to the current account and local chat; reject missing ownership and invalidate continuation after uncertain submission without automatic replay.
- Joker finding: authorization operation failures were concealed; corrected to invalidate ownership and report a sanitized error.
- Joker finding: ownership storage was unbounded; corrected with a 256-entry limit and fail-closed eviction.
- Joker finding: redundant readiness predicates; simplified while retaining validation at C# and browser trust boundaries.
- Updated design and runtime documentation to reflect the provisional native transport and authenticated verification limitations.
- Cancellation contract initially failed because the probe inherited a null account marker; corrected the probe to return a synthetic marker without weakening production authorization.
- Release solution and Gemini builds PASS with zero warnings and errors.
- Account login, Grok account login and embedded integration resource checks PASS.
- Cancellation contract PASS for all 9 integration registrations.
- Browser regression suite: 30 PASS, including 9 Gemini tests; 1 skipped because Electron was unavailable.
- Electron page-operation lifecycle and conversation context regressions: 21 PASS.
- Final provider-specific production delta against bd693c91b27f63810725e9aae759c862b46d62dd: 55 C# and 145 JavaScript lines added; none removed.
- JavaScript performs browser-dependent identity observation, navigation, native submission, turn association and completion detection.
- Authenticated account markers, DOM selectors, submission route, conversation URL format, completion signals and request attribution remain provisional and unverified against Gemini.
- Continuation after host restart is not supported until durable account ownership is established; model discovery and explicit selection remain pending.
- No credential values or active owner browser profiles were accessed; isolated authenticated testing and independent review remain required.


### 2026-12-13 — 6 — Testing

Execution: exec_e1112021970c40bd84fa75f2be27ebd4

- Initial candidate e9d75d242041ba5bf85382b6dd0726a3ad5fe73a passed Release build, 167 Node tests with one skip, seven Electron operation tests, account lifecycle, cancellation and embedded resource checks.
- Isolated instance started successfully with separate storage and browser profile; owner completed interactive Gemini login.
- Authenticated model endpoint returned the default-only catalog; actual provider model discovery remains unverified.
- Live first-turn test failed before submission because Gemini rejected RestoreConversation=true even when completed history was empty (16329, 16330).
- Removed the redundant RestoreConversation rejection while preserving history and remote identity checks and disabling implicit restoration.
- Updated first-turn regression to reproduce the Core-generated context; failed before correction (16342) and passed afterward (16344).
- Corrected Gemini Release build passed with zero warnings and errors; cancellation contract passed for all nine registrations; nine Gemini browser tests passed (16346-16348).
- Approved requirements and design remain unchanged.
- Provider production delta remains 55 C# and 145 JavaScript lines added.
- Isolated instance stopped and removed; Windows path-length cleanup failures required verified extended-length path removal (16350-16353).
- Corrected live delivery, continuation, provider request attribution and actual completion behavior remain unverified; renewed isolated authentication is required.
- No uncertain prompt was replayed; owner application storage and active browser profile were not used.

- Owner authorized retaining and reusing the dedicated inactive Gemini test profile across agents and isolated instances. Profile location: C:\Users\Dreigo\AppData\Local\Mezhs-TestProfiles\gemini-account\profile. Follow Credentials.md: use a verified directory junction, exclusive browser access and unlink before cleanup. Never use the active owner profile or export credential contents.
