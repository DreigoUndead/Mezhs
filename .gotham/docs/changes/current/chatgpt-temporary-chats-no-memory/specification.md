# ChatGPT temporary chats without memory

## What
Add one optional ChatGPT Account connection setting, temporaryChat, in mezhs.yaml. Default: false. When true, use the native temporary-chat protocol without memory for new provider conversations.

## Requirements
- Configure the option per connection; no per-chat mode or Web selector.
- Apply the native temporary-chat URL and verified request parameters within the ChatGPT Account integration.
- Preserve normal behavior when the setting is absent or false.
- Use existing conversation IDs for continuation, even if the setting changes. Use existing recovery and history migration when a conversation becomes unavailable.
- Use typed integration-specific connection settings declared by the integration registration. ChatGPT Account owns temporaryChat and workspace. Preserve the existing flat YAML structure, common settings and other integrations' behavior.
- Do not add mode persistence, mode-switch restrictions, new public API contracts or special recovery logic.
- Do not change global account preferences or local chat retention.
- Verify provider behavior: continuation, authenticated restart or existing recovery, and saved-memory nonreference and no memory updates. Do not silently downgrade new temporary conversations to regular mode.

## Acceptance
- The setting can be enabled in mezhs.yaml and is disabled by default.
- Native and MEZS evidence establishes temporary URL and request mapping for initial and continuation turns.
- Existing continuation and unavailable-conversation recovery remain functional.
- Isolated authenticated testing verifies memory behavior for newly created temporary conversations.
- Existing regular and unrelated providers are unchanged.
- Record verification limitations; do not claim that changing the setting retroactively changes an existing provider conversation.
