# Design

## Structural changes

**Agent API and store**

- Add `POST /v1/executions/{executionId}/messages/{messageId}/retry`. Use the execution and failed message IDs from the path. The endpoint needs no request body. Resolve ownership and eligibility on the server.
- Persist a retry request on the original Agent execution. Accept it only for the latest eligible failed continuation in an unpaused chat without queued or active Agent work. Reject stale or duplicate requests. Reuse the Agent queue and expose the eligible message ID through the Agent chat projection.
- Record the outgoing Agent message ID and provider conversation ID when the provider acknowledges the turn. For older ChatGPT account failures, require a unique failed continuation within the execution interval, matching execution and request errors, and command evidence tied to the preceding assistant reply. Verify the preceding completed assistant marker against the stored remote conversation. Reject Core replay rows and cases with a newer or ambiguous Core turn.
- Recheck eligibility when the worker claims the request. A failed execution can still be releasing resources after its terminal status is written. Defer the retry claim until the prior worker task for that execution has finished.

**Agent worker and Core message processing**

- When the worker claims a retry, load the recorded failed request before the initial-prompt or general startup recovery path. Revalidate the target under existing Core per-chat serialization. Resume the same execution after the lookup.
- Route a recovered reply through the normal response persistence and Agent continuation. Reuse durable command results and staged attachment records. Restart recovery must recognize a queued or in-progress Retry and use its recorded target.
- Before dispatching commands from a new reply, save the exact reply ID as the durable continuation point. If an earlier recovery persisted the assistant row before stopping, validate its request linkage and reuse it to finish the original message. Leave its existing files and command records in place.
- Use the original stored message and its existing attachment IDs. Cancel stops the local lookup and follows the Agent cancellation state without asking the provider to stop the original turn.

**Provider integration**

- Reuse the ChatGPT account conversation reader for submitted continuations. Require a reply whose lineage reaches the original provider request without crossing another user turn. The original request's presence earlier in the conversation is insufficient. Import any output files through the normal pipeline.
- Return either the completed reply for that turn or a clear unavailable result. An unavailable reply leaves the execution failed and keeps the lookup available.

**Agent Web**

- Pass the Agent retry action to the existing `ErrorBox` for the server-identified message. Disable the action while it is queued or in progress. Display a retry error or pending state through the existing Agent status.

## Logical flow

```text
Retry(executionId, failedMessageId)
  Validate the execution and exact failed continuation together
  Schedule one durable retry on that execution
  Look up the exact submitted reply with a read-only provider request
  If the reply is unavailable, keep the error and allow another lookup
  Persist the reply and continue the existing Agent execution
```

## Change summary

- Add an Agent-specific retry action and durable retry target.
- Add exact-turn retrieval for an already submitted ChatGPT account continuation.
- Reuse the existing error box, Agent queue, command records, stored files, and reply processing.

## Verification

- Complete one shell command and one attachment command, then fail receipt of the command-result turn. Click Retry in Agent Web and recover the same provider turn from a deterministic fixture. Confirm one shell execution, one attachment staging record, and one provider submission.
- Test repeated clicks, an incomplete result, a reply belonging to another turn, a paused chat, a stale target, local cancellation, and restarting between retry queueing and response persistence.
- Test a retry queued while the previous worker is still cleaning up and a restart after the assistant row is saved but before the request and retry cursor are updated.
- Add a provider fixture where the failed request is an ancestor of a later user request and only the later reply is complete. Retry must reject that reply.
- Verify an eligible stored failure from before the change. Verify that insufficient evidence leaves the error visible and prevents a submission.
