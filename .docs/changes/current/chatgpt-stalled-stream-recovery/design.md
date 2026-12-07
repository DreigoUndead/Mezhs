# Design

Status: Candidate. Incident root cause is not established. Do not treat this document as approval to implement. Obtain runtime evidence or an explicit owner decision about the unresolved evidence before implementation.

## Structural changes

File: src/Mezhs.Integration.Browser/HttpAccountIntegrationBase.cs

Mod: SendAccountTurnAsync(...) // Monitor a submitted stream independently of stream termination. Reuse normal completion and download paths. Select one result.

File: src/Mezhs.Integration.Browser/BrowserEndpoints.cs

Add: Optional stream-recovery contract on BrowserTurnEndpoints // Enable recovery only for providers that define how to inspect conversation state. Return a read-only observation of the exact turn and its progress. Do not change defaults for other providers.

File: src/Mezhs.Integration.Browser/BrowserHttpExecutor.cs

Mod: Stream operation support // Reuse the authorized transport for bounded conversation reads and operation retirement. Use elapsed monotonic time for inactivity. Do not retry submission.

File: integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountProtocol.cs

Mod: ChatGptAccountProtocol // Bind the recovery read to the known conversation and submitted user message. Map the selected final reply once. Keep the healthy stream completion path.

File: integrations/Mezhs.Integrations.ChatGpt/ChatGptConversationState.cs

Mod: Conversation inspection // Separate read-only progress and completion observation from final result mapping. Reject unrelated turns and replies without established terminal evidence. Preserve ancestry, model, analysis, citations and file references.

File: transports/Mezhs.Browser.Abstractions/IChatBrowserTransport.cs

Add: Operation-local stream retirement contract // Retire one stream without calling StopTurnAsync or destroying a shared browser context. Bind retirement to the context and submitted message.

File: transports/Mezhs.Browser.Electron/ElectronBrowserTransport.cs

Mod: Ordered stream operation handling // Distinguish normal termination, local retirement, stream failure and user cancellation. Drain ordered events on normal termination. Await retirement cleanup.

File: electron/main.js
File: electron/browser-http.js

Mod: Local operation retirement and stream reader cleanup // Abort only the retired stream reader. Release operation resources. Do not stop generation or discard the authorized context as part of recovery. Preserve the existing user-cancel behavior.

File: tests/chatgpt-account-protocol-flow.ps1
File: tests/browser-http-streaming.test.js
File: tests/browser-provider-operations.test.js

Add: Stalled stream, exact-turn recovery and retirement regressions // Verify the first missing transition and preserve healthy delivery and cancellation.

## Logical flow

1. Submit the user turn once through the existing typed HTTP endpoint.
2. Keep normal ordered stream processing. Record meaningful provider progress and the conversation ID.
3. When the stream does not terminate and meaningful progress is absent for the recovery interval, perform one bounded, authorized conversation read if the conversation ID is known.
4. If the read identifies a completed reply for the exact submitted user message, select that result. Retire the stream locally and await cleanup. Do not call provider stop.
5. If the read identifies ongoing activity or new progress, continue to wait. Limit recovery reads by interval, allow one read at a time and honor rate limiting. Do not treat a repeated active flag or transport heartbeat as proof of new progress. Define the inactivity policy from supported provider evidence; do not impose a short total generation timeout.
6. If the stream resumes, defer recovery reads. If it terminates normally, prefer the existing completion path and reconcile when necessary. Serialize completion selection and provider state mutation so the stream and recovery cannot publish two results.
7. If inactivity cannot be resolved within the bounded recovery policy, retire the local operation and report the uncertain outcome. Do not resend. If the user cancels, keep the existing scoped provider stop and cancellation.
8. Map and download the selected result once.

The conversation inspection must prove the requested conversation and user-message ancestry. Do not select a reply across a subsequent user turn. The existing stream path requires finished_successfully and end_turn. The existing conversation path accepts visible text with a status other than in_progress. Determine the authoritative terminal evidence for conversation reads before using them during an open stream. The existing test fixture omits end_turn. Do not assume that omission establishes completion. Preserve healthy-stream behavior and supported metadata.

Use a separate local retirement mechanism because the existing cancellation path calls provider stop and can discard the browser context. Do not use a linked timeout token as a substitute for retirement.

## Evidence and verification gates

- Source evidence: HttpAccountIntegrationBase awaits CallStreamAsync before reconciliation; ChatGptAccountProtocol disables repeated conversation polling; Electron waits for reader.read() and ordered operation termination. This establishes a reachable failure path, not the cause of the reported incident.
- Runtime evidence unavailable in the GitHub-connected reproduction. Inspect the affected execution and request history in MEŽS. Distinguish upstream generation, stream receipt, operation event delivery and Agent receipt.
- Add a deterministic test with one accepted POST, a stream that remains open and a completed exact-turn conversation GET. Run it against the original implementation to demonstrate the missing transition.
- Verify strict final-state interpretation and operation-local retirement against the actual transport before implementation approval. If evidence does not establish a safe completion signal, escalate.
- Test ongoing activity, stale or incomplete replies, missing conversation ID, 429, malformed stream events, user cancellation during recovery, normal completion racing a read, overlapping conversations, files and citations. Verify one POST, one result and bounded reads.
- Run the isolated authenticated multi-turn Agent test without opening the native conversation. Record inability to reproduce the original incident separately.

## Change summary

- Affected files: Candidate list above. Confirm the smallest implementation during review.
- Added elements: Optional recovery observation and local stream retirement.
- Modified elements: Shared stream orchestration, provider completion observation and scoped transport cleanup.
- Removed elements: None.
