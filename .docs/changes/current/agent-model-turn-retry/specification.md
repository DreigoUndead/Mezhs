# Retry a failed Agent model turn

## What

Put **Retry** beside a failed command-result message in Agent Web when MEŽS can identify the failed model turn and its owning Agent execution. Retry resumes the same execution from that turn.

## Why

A shell command can finish successfully and the provider can still fail to return a completed reply to its output. The operator needs to recover the model turn and keep the completed command's result.

## Where

Agent Web renders the existing error box. Agent API validates and schedules the retry. Core message processing and the provider integration recover the failed model turn.

## Requirements

- Use the exact failed request and existing Agent execution. Keep the original command and attachment records.
- Retrieve the response to an already submitted turn by its original provider request ID. Use a fresh submission only if MEŽS has positive evidence that the earlier send did not happen.
- When a fresh submission is permitted, reuse the stored request content, connection, requested model, and file IDs.
- For older failures, offer the action when the failed continuation, Agent execution, and provider context can be matched from stored records.
- Prevent duplicate retries, tell the operator when the provider reply is still unavailable, and keep the original error visible if recovery fails.

## Risks

The provider can accept a request without returning a completed reply. An incomplete read does not prove that the request was unsent. Older records can also lack enough context to identify the original provider conversation.

## Acceptance criteria

- After a successful shell command and failed provider response, an eligible error box in Agent Web shows Retry.
- Retry obtains the exact submitted reply and resumes the original execution. The recorded shell and attachment commands execute only once.
- A provider response that is still incomplete keeps the execution failed and allows another lookup. It causes no additional provider submission.
- An explicitly unsent turn is retried once with the original input and attachment IDs. Duplicate clicks and stale targets do not schedule extra work.
