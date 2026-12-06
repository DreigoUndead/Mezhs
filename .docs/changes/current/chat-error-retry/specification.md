# Chat error disclosure and retry

## What

Collapse chat message errors by default. Show a Retry button beside a replayable request's error.

## Why

Keep the transcript readable when a failure includes several lines of diagnostics. Let the user retry from the failed message.

## Where

Use the shared chat message error display in the ordinary Web UI and Agent Web. The ordinary Web UI uses the existing Core replay endpoint.

## Requirements

- Show the first line when the error is collapsed.
- Let the user expand the error to read all lines and collapse it again.
- Place **Retry** beside the error when the chat supports replay for that request.
- Use the original request's prompt, connection, model, and attachments for Retry.

## Risks

Agent Web runs turns through Agent execution. Core replay is only available as a chat action in the ordinary Web UI.

## Acceptance criteria

- A multi-line error starts collapsed and expands to display its details.
- Activating **Retry** sends one replay request for the original message and displays the resulting request in the conversation.
- While the request is in flight, the retry control is disabled.
