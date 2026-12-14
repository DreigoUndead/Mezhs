# Design

## Configuration
Add optional temporaryChat: true to the chatgpt-web-account connection in mezhs.yaml. Read it through existing IntegrationConnection.GetSetting. Missing or false preserves existing behavior. The setting is connection-level only. Do not enable it by default in the owner configuration.

## Structural changes
File: integrations/Mezhs.Integrations.ChatGpt/ChatGptTypedHttpEndpoints.cs
Mod: CreateTurnAsync(...) - read the ChatGPT-specific setting and pass it to the existing turn protocol.

File: integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountProtocol.cs
Mod: BuildPayload(...) and BuildPreparePayload(...) - apply the verified temporary flags and preserve absent-versus-false distinctions. Pass the setting through existing native turn arguments if needed for navigation.

File: integrations/Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js
Mod: nativeAccountTurnHeaders(...) - use the native temporary-chat entry URL in the existing authenticated conversation context when needed. Prefer this existing provider-specific hook over adding generic transport configuration. Do not navigate the shared management window or change global preferences.

No changes to Core API, Web UI, ChatStore, generic recovery or integration contracts. No new session owner, mode persistence or special migration logic.

## Provider mapping
Native sanitized observations from executions 16759, 16760 and 16767: entry URL https://chatgpt.com/?temporary-chat=true. Initial prepare and send use history_and_training_disabled=true, is_do_not_remember=false and temporary_chat_requests_personalization=false. Continuation prepare uses the first two flags and omits the third. Initial native requests omit conversation_mode. These are JSON request fields, not HTTP headers.
Native continuation send mapping remains unverified. Obtain sanitized evidence before finalizing that mapping. Do not infer field semantics from names or invent security headers. Preserve regular payload mapping when temporaryChat is disabled.
The existing configuration uses workspace for ChatGPT projects. Verify native compatibility before supporting temporary mode combined with a project; if unsupported, fail explicitly within ChatGPT rather than silently sending regular or dropping the project setting.
Existing Electron authenticated session owns cookies. Native evidence shows conversation-scoped history_off and conv_key cookie issuance. Do not synthesize, export or persist cookie values separately.

## Continuation and recovery
Use the current provider conversation ID and parent as before. Configuration may change; do not add mode binding or detect mode transitions. The setting does not guarantee retroactive conversion of a previously regular provider conversation. If an existing conversation is unavailable, retain the current recovery classification and migration using local history. No special recovery or retry mechanism.

## Verification
Extend focused ChatGPT protocol tests for missing, false and true configuration, exact initial and verified continuation request shapes, and unchanged regular behavior. Verify the URL change through the existing provider hook and existing recovery behavior.
Use an isolated authenticated instance to verify new temporary conversations, multiple turns, restart continuity or normal unavailable-conversation recovery, cookie handling and actual saved-memory nonreference and no memory updates. Compare native behavior. Do not treat HTTP success or request flags alone as proof.
Continuation send evidence, authenticated testing and actual memory isolation remain open. Dedicated authenticated test profile was not established during Design. Use sanitized evidence only; never print or attach the HAR or secrets.

## Scope
One provider-specific configuration setting and targeted changes at existing URL/navigation and request-construction boundaries. Preserve unrelated behavior. No generic abstractions or persistent mode state.
