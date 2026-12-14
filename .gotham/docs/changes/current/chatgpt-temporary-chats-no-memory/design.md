# Design

## Structural changes

File: src/Mezhs.Integration.Abstractions/IntegrationRuntimeModels.cs

Add: enum ChatMode { Regular, Temporary } // Immutable conversation mode with a backward-compatible default.
Mod: ChatContext(..., ChatMode mode = ChatMode.Regular) // Propagate mode for each operation.
Mod: ChatContext.ForConversationRestore() // Preserve mode during recovery.

File: src/Mezhs.Api.Contracts/ApiContracts.cs

Mod: CreateChatRequest(..., ChatMode Mode = ChatMode.Regular) // Explicit creation.
Mod: PostMessageRequest.ChatMode? Mode // Optional mode for implicit creation; reject conflicting existing mode.
Mod: ApiChat(..., ChatMode Mode = ChatMode.Regular) // Return stored mode.

File: src/Mezhs.Api/Models/ApiModels.cs

Add: ChatRecord.Mode { get; init; } // Persist immutable mode in existing JSON.
Add: ChatRecord.TemporaryConnectionId { get; init; } // Bind temporary chats to their initiating connection.

File: src/Mezhs.Api/Services/ChatStore.cs

Mod: CreateChat(categoryId, mode, temporaryConnectionId) // Persist mode and connection binding on creation.

File: src/Mezhs.Api/Services/ChatService.cs

Mod: Create(CreateChatRequest request) // Validate before persistence.
Mod: ToApi(...) // Return mode and temporary connection binding.
Add: Shared mode and connection validation method used by both creation paths and message execution.

File: src/Mezhs.Api/Services/MessageService.cs

Mod: Post(...) // Validate explicit and implicit creation and existing chat sends.
Mod: ReplayUnderDeletionLock(...) // Preserve mode and validate compatibility.
Mod: ChatContext construction // Propagate stored mode and enforce temporary continuation ancestry.

File: src/Mezhs.Api.Client/MezhsApiClient.cs

Mod: CreateChatAsync(...) and implicit-send request construction // Accept optional mode without breaking existing callers.

File: src/Mezhs.Web.Lib/src/providers/contracts.ts

Add: type ChatMode = Regular | Temporary // Match API wire values.
Mod: Chat, CreateChatOptions, SendOptions // Carry mode.

File: src/Mezhs.Web.Lib/src/providers/apiChatProvider.ts

Mod: createChat(...) and sendMessage(...) // Serialize mode on creation only.

File: src/Mezhs.Web.Lib/src/MezhsChatApp.tsx

Add: New-chat mode selection state and selector.
Mod: newChat(), changeConnection(), openChat(), sendTurn(...) // Capture mode, reset draft defaults and preserve persisted mode.

File: integrations/Mezhs.Integrations.ChatGpt/ChatGptTypedHttpEndpoints.cs

Mod: CreateTurnAsync(...) // Validate temporary provider invariants before submission.

File: integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountProtocol.cs

Mod: BuildPayload(...) and BuildPreparePayload(...) // Apply verified temporary flags according to request stage.
Mod: IsUnavailable(...) and response mapping as needed // Reject unsafe temporary continuation recovery and mismatched identity.

File: src/Mezhs.Integration.Abstractions/IntegrationRuntimeModels.cs

Mod: IntegrationBase.PromptWithRecoveryAsync(...) // Prevent automatic recreation of an established temporary conversation.

Test files: tests/Mezhs.ChatStore.TestApp/Program.cs, tests/chatgpt-account-protocol-flow.ps1 and relevant API, shared Web and Electron account tests.

## Logical flow

~~~text
New chat selection -> API creation request -> Core compatibility validation
  -> ChatStore (immutable mode and temporary connection binding)
  -> MessageService -> ChatContext -> ChatGPT typed endpoints
  -> prepare and send mapping -> existing authenticated Electron transport
  -> provider response and ancestry validation -> existing Core remote state
Existing chat -> stored mode + remote ancestry -> same temporary conversation
Unavailable temporary continuation -> explicit failure; no regular fallback
~~~

The following sections define the detailed behavior and verification constraints.

## Core contract and persistence

- Add an immutable per-chat mode, represented by ChatMode with Regular as zero/default and Temporary as the alternative. Expose string values Regular and Temporary through API contracts, rejecting unknown values. Temporary means unpersonalized provider temporary chat, not a local deletion policy.
- Add optional mode to CreateChatRequest and nullable mode to PostMessageRequest for implicit chat creation. Existing callers omitting mode retain Regular. For existing chats, omission uses stored mode; an explicitly conflicting mode is rejected. ApiChat returns stored mode.
- Persist mode in ChatRecord JSON using existing ChatStore serialization and creation paths. No SQLite schema change is required. Existing JSON and legacy imports default to Regular. Persist the initiating connection ID for Temporary chats, including empty chats, and project it in ApiChat.
- Validate before creating a chat or queuing a message: Temporary requires chatgpt-web-account and an unconfigured workspace. Reject other connections and workspace/project combinations until explicitly supported by verified provider evidence. Temporary chats remain bound to their initiating connection; Regular chats retain existing multi-connection behavior. Validate replay and execution paths as well as ordinary posting. Do not silently downgrade if connection configuration changes.
- Extend ChatContext with immutable mode, default Regular for existing callers. MessageService supplies the persisted value on every execution; ForConversationRestore preserves it. Keep provider IDs, parent IDs and local ancestry in the existing per-chat/per-connection remote state; never share them through integration-level mode state.

## Shared Web

- Extend Chat, CreateChatOptions and SendOptions in providers/contracts.ts and serialize mode in apiChatProvider.ts for explicit and implicit creation. Existing chat sends omit mode.
- In MezhsChatApp.tsx, expose Regular and Temporary (no memory) for a new ChatGPT Account chat. Reset the new-chat selection to Regular when starting another chat or changing the draft connection. Do not reset a persisted chat mode. Capture selected mode with the connection and chat ID in sendTurn before asynchronous work; preserve existing draft, epoch and send-lock behavior.
- Show stored mode on reopening and prevent changing it or selecting a different connection for an existing Temporary chat. Explain that local MEZS history remains saved. Unsupported workspace configurations cannot silently submit Regular.
- Existing AgentWorker and API client callers default to Regular; expose an optional mode through the typed Core client creation and implicit-send paths. No independent Agent execution setting is required by this specification. Existing agent follow-ups use the persisted chat mode.

## Provider request mapping

Owner-supplied Firefox HAR, 2026-12-14, entry URL https://chatgpt.com/?temporary-chat=true. Sanitized observations from executions 16759, 16760 and 16767:

| Native request | HTTP | history_and_training_disabled | is_do_not_remember | temporary_chat_requests_personalization |
| --- | --- | --- | --- | --- |
| Initial POST /backend-api/f/conversation/prepare | 200 | true | false | false |
| Initial POST /backend-api/f/conversation | 200 | true | false | false |
| Continuation POST /backend-api/f/conversation/prepare | 200 | true | false | absent |

- Initial request uses client-created-root and no conversation_id; continuation prepare includes conversation_id and a non-root parent. The captured initial send response sets conversation-scoped history_off and conv_key cookies; continuation prepare carries additional cookies of both kinds. Cookie names are evidence of provider session behavior, not proof of their exact necessity. Never store their values in Core, diagnostics or documentation.
- In ChatGptAccountProtocol.BuildPayload and BuildPreparePayload, map the observed flags explicitly for Temporary. Initial prepare and send use all three observed booleans. Continuation prepare uses the observed first two and omits the personalization flag. Continuation send mapping is not established by this capture: obtain a sanitized native continuation send capture before finalizing that mapping or enabling the feature. Do not infer the meaning of is_do_not_remember from its name.
- Native captured initial requests omit conversation_mode. Preserve the existing Regular mapping byte-for-byte; reproduce the observed absence of conversation_mode for Temporary prepare/send, subject to the live compatibility check. Do not copy unrelated native fields merely because the HAR contains them.
- Core owns chat mode and connection compatibility validation through one shared validation path. ChatGptTypedHttpEndpoints.CreateTurnAsync enforces provider-specific protocol invariants before upload or submission. ChatGptAccountIntegration requires no additional validation logic. Preserve current typed HTTP flow through HttpAccountIntegrationBase, BrowserHttpExecutor and Electron nativeAccountTurnHeaders. Prepare and send derive from one immutable chat mode; preserve it through native preparation and any existing client_prepare_state adjustment.
- Keep the existing authenticated Electron session and native requirements flow. The observed browser URL is the native UI entry point, not yet a demonstrated requirement of semantic HTTP transport. Do not change global account settings, navigate the shared account window per turn or synthesize cookies/security headers. Verify existing session.fetch credential handling retains provider-issued conversation cookies across turns and application restart.

## Continuation and failure

- Continue using the same provider conversation ID and remote parent as the stored local ancestry when available. Verify returned conversation identity and assistant ancestry against the submitted turn before saving it. Do not accept mismatching remote IDs, import ordinary conversation state or clear mode on recovery.
- For a Temporary chat with previously established remote state, inaccessible conversation, invalid ancestry, missing session state or expired provider conversation must result in explicit failure rather than automatically restoring into a fresh conversation. Prevent generic continuation recovery from resubmitting such a turn; retain Regular recovery unchanged. If a new temporary conversation cannot be established, fail explicitly. Do not replay ambiguous submissions.
- Distinguish initial empty-chat creation from restoration: MessageService currently sets restoreConversation when no continuation is found, including initial sends. Use stored remote state and history to identify a previously established conversation rather than treating that flag alone as proof. A failed initial attempt without evidence of acceptance may follow existing explicit user retry rules, still in Temporary mode.
- Stream completion and existing bounded reconciliation may be used only with the same temporary provider conversation, where verified compatible. No fallback to regular mode or new ordinary conversation. Missing provider confirmation, rejected protocol or unavailable continuation yields a visible message failure. Do not represent HTTP 200 alone as proof of memory isolation.
- Persist local chat/messages normally. Provider retention and availability are separate; after MEZS restart, continue only if the existing temporary session and ancestry remain usable. Never promise reopening a provider-expired temporary conversation.

## Verification and release gate

- Unit/API/store tests: Regular defaults for existing data and callers; explicit and implicit Temporary creation; empty chat and restart persistence; unsupported integration/workspace, conflicting mode and connection change rejected; replay and recovery preserve mode; no cross-chat remote state.
- Shared Web tests: correct selector availability/default, first-send propagation, draft/connection switching, reopen indicator, immutable existing mode and unchanged regular/other provider sends.
- Typed protocol tests: exact observed initial and continuation prepare booleans, absent versus false distinctions, captured continuation send mapping once verified, unchanged Regular request shape, correct ancestry, fail-closed rejection, no regular fallback, no automatic replay and no global preference mutation. Extend chatgpt-account-protocol-flow.ps1, focused account tests and ChatStore test app; run relevant build and browser suites.
- Independent live test using documented isolated instance and authorized account: capture native regular and unpersonalized temporary requests for initial and completed second turn, then exercise MEZS equivalents. Confirm actual response completion, provider conversation identity, per-conversation cookies retained by existing browser transport, same-chat continuity after app restart, concurrent regular/temporary isolation and explicit failure when continuation is unavailable. Test saved-memory nonreference using benign known test memory and no memory update using synthetic content only with appropriate authorization; distinguish saved memory from custom instructions and other personalization. Compare provider UI/behavior and official Temporary Chat semantics.
- Capture only allowlisted boolean flags, header names, cookie categories/counts, status and identity comparisons. Never commit HAR, raw bodies, cookies or token values. No active owner profile reuse.
- Current evidence establishes native initial request mapping and continuation preparation, not continuation submission, minimum required fields, cookie persistence through Electron, successful MEZS temporary operation or actual saved-memory behavior. The credential export has expired recorded authentication timestamps and no usable dedicated test profile has been established. Owner supplied the native capture; authenticated isolated implementation/testing is still required. Keep these verification gates open until evidence exists; do not mark acceptance based on mocked tests or HTTP 200 alone.

## Scope

Preserve accepted specification, existing regular and unrelated provider behavior, and local chat persistence. No generic feature matrix, new session owner, global setting, credential import, raw network capture facility or independent merge is introduced.

## Change summary

- Affected files: Core API contracts, chat persistence and services, integration runtime models, shared Web provider and application, typed ChatGPT Account protocol and focused tests listed above.
- Added elements: immutable chat mode, temporary connection binding, shared Core validation, new-chat selector and regression cases.
- Modified elements: creation and send contracts, chat projection, context propagation, provider payload mapping, continuation and recovery behavior.
- Removed elements: none. Existing Regular behavior and transport ownership remain unchanged.
