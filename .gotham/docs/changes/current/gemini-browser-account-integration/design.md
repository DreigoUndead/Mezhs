# Design

## Structural changes

File: integrations/Mezhs.Integrations.Gemini/GeminiIntegration.cs

Add: GeminiAccountIntegration : BrowserAccountIntegrationBase // Register gemini-web-account and reuse account infrastructure.
Add: DiscoverModelsAsync // Discover and normalize verified account models.
Add: SendAccountTurnAsync // Validate request, account and continuation state; invoke provider operations; map the verified result.
Add: CanContinue override // Recognize valid provider-specific continuation state without silently treating invalid continuation as new.
Add: RestoreHistoryForNewConversation override // Disable implicit restoration unless account ownership is established.
Add: SupportsModelSelection override for native account operations only when model selection is verified; the typed HTTP base already enables this hook.
Add: Private typed operation request and response records // Keep protocol mapping in C#.

Retain GeminiWebIntegration and guest behavior. Reject unsupported workspace settings consistently with existing providers.

File: integrations/Mezhs.Integrations.Gemini/browser/gemini.ts

Mod: BrowserModule authorization and account-marker hooks // Establish account authorization through verified provider behavior.
Add: Account model discovery and selection operations.
Add: Account turn operations for indispensable navigation, editor interaction, single submission and exact-turn response observation.
Mod: Existing helpers only where reuse preserves guest behavior.
Retain: stopGeneration, if verified applicable to account turns.

Use the existing native page-operation transport for the provisional implementation. Operation names, selectors, URL format, account marker, submission route and completion controls remain subject to authenticated verification. Reconsider transport only if provider evidence justifies it; do not implement two transports speculatively.

File: mezhs.yaml

Add: gemini-account connection using gemini-web-account // Separate persistent profile and configuration from gemini-guest.
Default maxParallel: 1. Do not configure an unverified default model.

File: tests/

Add: Focused Gemini account and browser-operation tests using existing patterns.
Mod: Registration and resource checks where necessary.
Retain guest, Grok and ChatGPT regression coverage.

File: .gotham/docs/architecture/IntegrationRuntime.md

Mod: Document verified implementation behavior and limitations.

## Logical flow

### Authenticated discovery gate

Establish actual provider behavior in an isolated browser before finalizing protocol details. No authorized Gemini test profile was identified during Design. Use an authorized dedicated inactive profile or separate interactive owner login. Never copy or open the active owner profile, bypass login restrictions, expose credentials or assume ChatGPT authorization applies.

Observe authorization, account identity, models, new conversation creation, exact-turn completion, continuation after context recreation, cancellation and optional capabilities. Use sanitized evidence only. Keep unverified behavior disabled and record authentication blockers. Development may proceed with provisional provider contracts under the explicit owner-approved deferral of authenticated discovery. Before authenticated acceptance, establish authorized isolated access and verify or correct those contracts. If access remains unavailable, record the verification blocker and obtain an explicit owner decision on further progression. A disabled scaffold or guest-derived behavior does not satisfy authenticated integration acceptance.

### Account send

    PromptWithRecoveryAsync
      - BrowserIntegrationBase.PromptAsync
      - BrowserAccountIntegrationBase.SendCoreAsync
      - BrowserAccountSession.UseAsync
      - GeminiAccountIntegration.SendAccountTurnAsync
        validate request and expected account
        validate continuation ownership or establish new conversation
        verify selected model when requested
        observe pre-submission turn state
        submit exactly once
        observe corresponding response and positive completion signal
        validate bounded result and remote conversation identity
      - PromptResult
      - Core-owned persistence

Reuse existing session ownership, admission, cancellation, context retention, page-operation timeouts and stop routing. No second browser host, session manager, polling framework or persistence store. Keep orchestration and mapping in C#; JavaScript performs only browser-dependent actions and observations.

For native authenticated sends, reuse the existing page.invoke(sendPrompt) boundary with the current message ID and verified provider route declarations so Electron attributes renderer requests to the correct turn. Use existing page-operation routing and scoped stop; do not introduce provider-specific logging or a second dispatch mechanism. Typed HTTP, if selected, retains its existing request attribution. Preserve the ephemeral guest path independently.

### Account identity and continuation

Operation-local markers are not durable account identities. Existing ChatGPT and Grok markers are random UUIDs in process-local state. Verify the expected account immediately before submission; reject missing or changed authorization.

Persist a validated conversation identifier through PromptResult.ProviderId and a sanitized same-origin deep link through RemoteChatUrl. Use an opaque account-scoped ProviderId only if authenticated research establishes a stable, non-secret account identifier and confirms compatibility with Core consumers. Never persist cookies, tokens, credential-derived fingerprints or raw personal account details.

Validate the target conversation and its account ownership before insertion or submission. Reject unverifiable or mismatched ownership; never send local history into another account or silently restore on account mismatch.

Core can suppress previous remote identity when local history diverges, and its recovery context also clears that identity. BrowserAccountIntegrationBase can construct a restore prompt before the provider send operation. Therefore disable implicit history restoration through RestoreHistoryForNewConversation unless safe account-bound restoration is established. With no valid continuation state, distinguish a genuinely new chat with no prior history from one requiring restoration using the existing ChatContext history. For the latter, fail before submission if ownership cannot be proven; neither silently drop history nor transmit it to the current account. Use existing persisted provider state only if discovery establishes a durable, non-secret account binding and its compatibility. Until then, retain at most 256 conversation bindings in the current browser host, scoped to the current account and local chat. Account changes, authorization-check failures, uncertain submission, eviction and host restart invalidate the affected ownership evidence. Reject continuation when its binding is unavailable.

Use ConversationContinuationRejectedException only for a provider rejection that establishes non-submission and for which safe account-bound restoration through the existing recovery path is established. Otherwise propagate the failure without automatic replay.

### Completion and cancellation

Associate the new response with the actual submitted turn using verified provider identifiers or unambiguous turn-specific browser observations. Text change or stability alone is insufficient. Require a positive completion signal established through authenticated observation. Bound preparation, observation and response sizes.

After submission begins, ambiguous timeout, navigation failure, authorization loss or missing completion evidence is an uncertain outcome. Fail explicitly; never replay automatically. Use scoped best-effort stop for the existing operation. Report remote stop confirmation only when established by provider evidence.

### Models and optional features

Expose only the framework default model until actual account models and selection behavior have been verified. Reject unsupported explicit selections before submission. Discover actual available account models and normalize with IntegrationModel when verified. Do not cache across account identities. Reuse existing model cache only when its scope and lifetime are valid. Verify explicit model selection before submission and return the best-known observed model. Do not represent a selection label as independent execution verification.

Keep AllowFiles false until authenticated file behavior is established. Do not fabricate model IDs, endpoint contracts, citation evidence or unsupported capabilities.

### Verification

- Test separate registration, profiles, guest compatibility and authorization lifecycle.
- Test new turns and continuation after reload, host restart and context eviction.
- Test stale and duplicate response text, unrelated turns, incomplete generations, unexpected navigation and oversized results.
- Test account switching, missing or invalid continuation state, divergent local history, restoration and recovery with cleared remote identity; assert that unverifiable ownership prevents history transmission and submission. Verify genuine new chats still work. Test explicit model selection through the existing framework hook and rejection of unavailable models before submission.
- Test concurrent local chat isolation, cancellation, stop routing and failures before and after submission. Assert no replay after uncertain submission. Verify sanitized request attribution to the correct message ID through the chosen existing transport.
- Run focused automated checks, browser/account regressions and Release build.
- Run isolated authenticated end-to-end checks; record actual provider evidence or explicit blockers.
- Measure added and removed provider-specific C# and JavaScript lines against baseline bd693c91b27f63810725e9aae759c862b46d62dd. Explain remaining browser code.

## Change summary

- Affected files: Gemini integration, browser module, connection configuration, relevant tests and integration runtime documentation.
- Added elements: Account integration, minimal verified provider operations, separate connection and focused tests.
- Modified elements: Shared Gemini browser helpers only where compatible; relevant configuration and documentation.
- Removed elements: None planned. Remove duplication discovered during implementation rather than relocating unnecessary code.
- Shared framework changes: None justified by current evidence. Reassess only against demonstrated requirements.

## Research evidence and limitations

Codegraph and targeted source inspection established the account infrastructure and provider boundaries. BrowserAccountIntegrationBase, BrowserAccountSession, BrowserIntegrationBase, IntegrationRuntimeModels, MessageService and Electron main provide the common lifecycle and persistence mechanisms. Existing typed HTTP transport supports JSON request encoding and JSON, text, SSE and NDJSON response formats; Gemini compatibility is not established. Existing Gemini guest response selectors and text stability are insufficient evidence of authenticated exact-turn correctness.

Architecture review identified the distinction between operation-local markers and durable conversation ownership. The corrected design addresses that distinction without introducing a generic identity abstraction.

No authenticated Gemini session was available from documented credential sources during Design. No provider request was submitted and no temporary application was started. Provider-specific authentication, completion, continuation and capability details remain unverified. Previously mentioned public protocol references were not independently verified and are not relied upon.
