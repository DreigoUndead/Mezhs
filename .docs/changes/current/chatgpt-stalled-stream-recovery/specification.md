# ChatGPT stalled stream recovery

## What
Complete a submitted ChatGPT Account turn when the provider has a final reply, without requiring the owner to open the native ChatGPT conversation. Detect and handle a stalled response path. Preserve normal response delivery.

## Why
On 7 December 2026 the owner reported that Agent `sh-command-parameters - PlanReview - #4` waited for approximately 25 minutes. Opening the native ChatGPT conversation immediately caused MEŽS to receive the completed response. The owner reports that this behavior is new.

Source inspection shows that MEŽS waits for the HTTP stream to return before it attempts final reply reconciliation. This can prevent recovery when the stream stalls. The cause of the reported incident is not yet established. Determine the first missing transition from available runtime evidence. Compare the recent integration and request-history changes where relevant.

## Where
- ChatGPT Account provider: submission, stream interpretation and exact-turn final reply selection.
- Shared HTTP account integration: stream execution, completion and reconciliation.
- Electron HTTP transport: ordered response event delivery, operation termination and cancellation.
- Integration request history and Agent execution records: diagnostic evidence.

Do not change other providers, Agent scheduling or unrelated UI behavior unless the investigation establishes a necessary shared change.

## Documentation
- [Integration runtime](../../../architecture/IntegrationRuntime.md)
- [ChatGPT integration diagnostics](../../../routine/ChatGptBrowserIntegrationDiagnostics.md)
- [Diagnostics](../../../routine/Diagnostics.md)
- [Testing](../../../routine/Testing.md)
- [Build](../../../routine/Build.md)
- [Isolated instance](../../../routine/IsolatedInstance.md)
- [Credentials](../../../routine/Credentials.md)
- [Endpoint-driven account integrations](../../implemented/endpoint-driven-account-integrations/plan.md)
- [ChatGPT account protocol minimization](../../implemented/chatgpt-account-protocol-minimization/plan.md)
- [Integration request history](../../implemented/integration-request-history/specification.md)

## Requirements
- Investigate the observed hang. Distinguish provider generation, HTTP stream activity, event delivery, reconciliation and Agent receipt. Use the affected execution and request history when available. Record missing evidence and do not claim a proven cause without evidence.
- Recover a completed reply automatically when the original response path does not complete. Do not require native UI navigation or interaction.
- Deliver only the final reply for the exact submitted user message in the correct conversation. Preserve reply metadata, files and supported citation data.
- Do not use a fixed short total generation timeout. Allow legitimate long-running reasoning and tool activity. Detect lack of progress and resolve it through bounded recovery or an explicit failure when the outcome cannot be established.
- Preserve one submission, no replay after uncertain submission, cancellation and scoped provider stop, ordered bounded event delivery, authentication, conversation ownership and concurrent chat isolation.
- Keep provider-specific completion semantics in the provider. Reuse shared transport and recovery mechanisms where applicable. Do not add a second HTTP client or browser session owner.
- Keep normal healthy-stream completion efficient. Bound additional recovery traffic and handle provider errors without retrying the submission.
- Preserve sanitized request history and distinguish transport completion from provider turn completion. Do not record credentials, raw response bodies or private stream content.

## Risks
- The native UI action may have resumed upstream generation rather than merely unblocking local receipt.
- An early completion signal can precede the final text, metadata or file references.
- Recovery can select a stale or unrelated reply if it does not correlate the exact user turn.
- Unbounded waits, excessive reads, duplicate sends or a shared cancellation can affect other chats.
- The affected local request history and live runtime are not accessible in the initial planning environment.

## Acceptance criteria
- A deterministic regression test reproduces the relevant stalled completion path and shows that the original implementation does not complete correctly. If the original incident cannot be reproduced, distinguish the reproduced failure from the reported incident.
- A completed exact-turn reply is returned without native UI interaction when the stream stalls or does not close. The turn is returned once and no second conversation POST occurs.
- An incomplete or unrelated reply is not returned as final. Legitimate ongoing generation remains supported, and unresolved inactivity has a bounded outcome.
- Healthy streams, new and continued conversations, projects, final metadata, files, cancellation, stream protocol errors and overlapping conversations retain their existing guarantees. Exercise the relevant shared transport tests.
- Verify with an isolated authenticated ChatGPT Account instance, including an Agent multi-turn flow, without opening the native conversation to cause completion. Record the revision, request counts, timing and outcome. Report any inability to reproduce or verify the live incident.
