# ChatGPT temporary chats without memory

## What
Add an option for MEZS to start authenticated ChatGPT Account conversations as genuine ChatGPT temporary chats with memory disabled. Existing regular conversations remain the default.

## Why
Allow ChatGPT Account use without saved memories influencing the conversation or being updated by it. The option must control provider behavior, not merely change the MEZS interface.

## Where
- Shared Web chat creation: expose the mode choice.
- Core API, chat model and persistence: retain the selected mode per chat.
- MessageService and ChatContext: propagate mode to the integration.
- ChatGPT Account HTTP integration: create and continue provider conversations with the selected mode.
- Electron authenticated transport: preserve account authentication and per-chat isolation without changing account-wide settings.

## Documentation
- .gotham/docs/architecture/IntegrationRuntime.md
- .gotham/docs/architecture/CoreApiAndPersistence.md
- .gotham/docs/architecture/WebArchitecture.md
- .gotham/docs/routine/IsolatedInstance.md
- .gotham/docs/routine/Credentials.md
- .gotham/project.md

## Requirements
1. Offer Regular and Temporary (no memory) when starting a new ChatGPT Account chat. Regular remains the default.
2. Select the mode per chat and preserve it across subsequent turns and application restarts.
3. Use the genuine ChatGPT temporary-chat protocol. Verify the provider request and behavior instead of assuming that a local setting disables remote memory.
4. In temporary mode, prevent saved-memory reference and updates according to the verified provider protocol. Distinguish this from any separate personalization or custom-instructions behavior.
5. Maintain correct temporary-chat continuation, message ancestry and conversation isolation. Do not mix temporary and regular remote conversation IDs.
6. If temporary mode cannot be established, report an explicit failure rather than silently sending a regular chat.
7. Preserve existing regular-chat behavior and other providers. Do not mutate account-global preferences or authenticated browser profiles.
8. Existing MEZS local chat persistence is unchanged; provider temporary mode does not imply automatic deletion from local MEZS storage.
9. Apply the option through the shared chat/API path so that supported callers are not dependent on UI-only state.

## Risks
- The ChatGPT account protocol is provider-controlled and may change.
- Temporary mode alone may not disable every form of personalization; verify the exact no-memory semantics.
- Incorrect request mapping or continuation could leak ordinary-chat context into a temporary conversation.
- Silent fallback could violate the user expectation of no memory.
- Live verification requires isolated application resources and authenticated provider access.

## Acceptance criteria
- A new ChatGPT Account chat can be created as Regular or Temporary (no memory); the default is Regular.
- Captured provider requests demonstrate that temporary-chat creation uses the verified temporary/no-memory mechanism.
- Temporary chats can send multiple turns and remain temporary after reopening MEZS.
- Regular and temporary chats can coexist without mode or continuation-state crossover.
- Failure to establish the required mode is visible and does not fall back to regular sending.
- Existing regular chats and unrelated providers continue to work.
- Automated tests cover mode propagation, persistence, continuation, isolation and failure handling.
- Live verification uses the documented isolated-instance procedure; outcomes and any unavailable checks are recorded.
