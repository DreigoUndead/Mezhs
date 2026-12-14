# Design

## Configuration

Replace the string settings dictionary with typed ConnectionSettings in the existing IntegrationConnection. Keep connection identity, type and limits unchanged. Common ConnectionSettings owns DefaultModel; ChatGptAccountSettings derives from it and declares Workspace and TemporaryChat (Boolean, default false). Provider code consumes typed properties, not string keys.

Extend the existing IntegrationAttribute with SettingsType defaulting to typeof(ConnectionSettings). ChatGPT Account declares typeof(ChatGptAccountSettings). Preserve registration metadata in IntegrationRegistry discovery and validate that the registered settings type is concrete and derives from ConnectionSettings. Bind the typed settings before constructing the integration; no two-stage initialization.

Keep the existing flat YAML connection mapping and override-by-ID semantics. Reuse Configuration and YamlDotNet to bind the declared settings type with the existing camel-case keys. Exclude common connection metadata and limits from settings binding. Do not silently interpret an invalid TemporaryChat value as false. No ChatGPT-specific Boolean or settings type reference in generic configuration.

Preserve existing behavior: DefaultModel normalization, ChatGPT project resolution, legacy workspace API projection and rejection of nonblank workspace for unsupported providers. The compatibility projection may read the declared Workspace property from typed settings metadata; do not keep a second settings dictionary or add a new public API field. Preserve the existing ignored-unknown-key behavior. Validate normalized nonblank workspace against the declared settings type before filtering unmatched settings, so unsupported providers still reject it. The admission test provider declares its own typed Workspace setting. Migrate direct IntegrationConnection construction and existing test fixtures to typed settings.

## Structural changes

- src/Mezhs.Integration.Abstractions/IntegrationContracts.cs: define ConnectionSettings; replace dictionary with typed Settings; extend IntegrationAttribute with SettingsType.
- src/Mezhs.Api/Configuration/Configuration.cs and MezhsOptions.cs: expose runtime-type binding of the existing merged connection section; retain metadata and limits validation.
- src/Mezhs.Api/Services/IntegrationRegistry.cs: resolve declared settings type, bind and construct the connection, preserve existing projection.
- src/Mezhs.Api/Services/MessageService.cs: read common DefaultModel from typed settings.
- integrations/Mezhs.Integrations.ChatGpt/ChatGptIntegration.cs: declare ChatGptAccountSettings and registration metadata.
- integrations/Mezhs.Integrations.ChatGpt/ChatGptTypedHttpEndpoints.cs: read typed Workspace and TemporaryChat in CreateTurnAsync and pass to ChatGptAccountProtocol.
- integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountProtocol.cs: apply verified temporary flags in BuildPayload and BuildPreparePayload; pass temporary mode in existing native turn arguments. Explicitly handle absence of conversation_mode in prepare rather than synthesizing the regular default.
- integrations/Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js: apply the native temporary entry URL in the existing authenticated conversation window before preparation when needed. Do not navigate the shared management window or change global preferences.
- Migrate affected provider validation and test fixtures only as needed for typed settings.

No changes to public API shape, Web UI, ChatStore, generic recovery or conversation state. The owner-approved configuration architecture correction is the only shared contract change.

## Provider mapping
Native sanitized observations from executions 16759, 16760 and 16767: entry URL https://chatgpt.com/?temporary-chat=true. Initial prepare and send use history_and_training_disabled=true, is_do_not_remember=false and temporary_chat_requests_personalization=false. Continuation prepare uses the first two flags and omits the third. Initial native requests omit conversation_mode. These are JSON request fields, not HTTP headers.
Native continuation send mapping remains unverified. Obtain sanitized evidence before finalizing that mapping. Do not infer field semantics from names or invent security headers. Preserve regular payload mapping when temporaryChat is disabled.
The existing configuration uses workspace for ChatGPT projects. Verify native compatibility before supporting temporary mode combined with a project; if unsupported, fail explicitly within ChatGPT rather than silently sending regular or dropping the project setting.
Existing Electron authenticated session owns cookies. Native evidence shows conversation-scoped history_off and conv_key cookie issuance. Do not synthesize, export or persist cookie values separately.

## Continuation and recovery
Use the current provider conversation ID and parent as before. Configuration may change; do not add mode binding or detect mode transitions. The setting does not guarantee retroactive conversion of a previously regular provider conversation. If an existing conversation is unavailable, retain the current recovery classification and migration using local history. No special recovery or retry mechanism.

## Verification
Verify typed configuration binding, registration defaults, invalid Boolean rejection, YAML overrides, legacy workspace projection and unsupported-provider validation. Extend existing policy-decoder and browser-limits-config coverage to exercise typed settings binding, ignored unknown keys, normalized strings, case-sensitive camel-case lookup, captured configuration behavior and existing limit defaults. Migrate assertions for Workspace and DefaultModel to the typed binding boundary; retain virtual get-only connection metadata properties. Extend focused ChatGPT protocol tests for missing, false and true configuration, exact initial and verified continuation request shapes, and unchanged regular behavior. Verify the URL change through the existing provider hook and existing recovery behavior.
Use an isolated authenticated instance to verify new temporary conversations, multiple turns, restart continuity or normal unavailable-conversation recovery, cookie handling and actual saved-memory nonreference and no memory updates. Compare native behavior. Do not treat HTTP success or request flags alone as proof.
Continuation send evidence, authenticated testing and actual memory isolation remain open. Dedicated authenticated test profile was not established during Design. Use sanitized evidence only; never print or attach the HAR or secrets.

## Scope
Owner-approved typed settings architecture plus one ChatGPT Account option and targeted changes at existing URL/navigation and request-construction boundaries. Preserve unrelated behavior. No additional generic abstractions or persistent mode state.
