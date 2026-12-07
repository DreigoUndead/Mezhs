# Design

## Structural changes

**Agent API and store**

- Add `POST /v1/executions/{executionId}/retry-model-turn`. Accept the failed message ID. Resolve eligibility and the retry target on the server.
- Persist a retry request on the original Agent execution. Accept it only for the latest eligible failed continuation in an unpaused chat without queued or active Agent work. Reject stale or duplicate requests. Reuse the Agent queue and expose the eligible message ID through the Agent chat projection.
- Record the outgoing Agent message ID and the provider correlation and submission state needed to resume it. For older failures, use the execution envelope, failed continuation IDs and timing, and stored provider context to identify the target. Restrict this fallback to unambiguous records with matching command evidence. Treat unknown submission state as potentially submitted.

**Agent worker and Core message processing**

- When the worker claims a retry, load the recorded failed request before the initial-prompt or general startup recovery path. Resume the same execution, using the existing Core queue and per-chat ordering.
- Route a recovered reply through the normal response persistence and Agent continuation. Reuse durable command results and staged attachment records. Restart recovery must recognize a queued or in-progress Retry and use its recorded target.
- Reuse the original file IDs on a permitted fresh submission. Use the existing message lineage and reply persistence mechanisms to distinguish original and retried requests.

**Provider integration**

- Reuse the ChatGPT account conversation reader and exact-turn matching for submitted continuations. Look up the original provider request ID in the identified conversation and import any output files through the normal pipeline.
- Expose a provider result of completed, still unavailable, or positively unsent. An unavailable or uncertain outcome leaves the execution failed. It does not trigger a new submission.

**Agent Web**

- Pass the Agent retry action to the existing `ErrorBox` for the server-identified message. Disable the action while it is queued or in progress. Display a retry error or pending state through the existing Agent status.

## Logical flow

```text
Retry(executionId, failedMessageId)
  Validate the execution and exact failed continuation together
  Schedule one durable retry on that execution
  If the original submission may have occurred
    Look up its exact reply
    If the reply is unavailable, keep the error and allow another lookup
  If the original submission definitely did not occur
    Send the stored model request with its original attachment IDs
  Persist the reply and continue the existing Agent execution
```

## Change summary

- Add an Agent-specific retry action and durable retry target.
- Add exact-turn retrieval for an already submitted ChatGPT account continuation.
- Reuse the existing error box, Agent queue, command records, stored files, and reply processing.

## Verification

- Complete one shell command and one attachment command, then fail receipt of the command-result turn. Click Retry in Agent Web and recover the same provider turn from a deterministic fixture. Confirm one shell execution, one attachment staging record, and one provider submission.
- Test repeated clicks, an incomplete result, a reply belonging to another turn, a definitely unsent request, a paused chat, a stale target, and restarting between retry queueing and response persistence.
- Verify an eligible stored failure from before the change. Verify that insufficient evidence leaves the error visible and prevents a submission.
