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
