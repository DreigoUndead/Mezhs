# Chat error disclosure and retry

## What

Use separate error and warning box controls in the chat interface. Collapse error boxes by default. Show a Retry button beside a replayable request's error.

## Why

Keep the transcript readable when a failure includes several lines of diagnostics. Let the user retry from the failed message.

## Where

Put the two reusable controls in the shared web library. Use them at the existing chat error and activity warning box locations.

## Requirements

- Show the first line when the error is collapsed.
- Let the user expand the error to read all lines and collapse it again.
- Display the full warning text in the warning box. Keep warnings available as status messages.
- Place **Retry** beside the error when the chat supports replay for that request.
- Use the original request's prompt, connection, model, and attachments for Retry.

## Risks

Agent Web runs turns through Agent execution. Core replay is only available as a chat action in the ordinary Web UI.

## Acceptance criteria

- A multi-line error starts collapsed and expands to display its details.
- A warning displays its full text in a separate warning box.
- Activating **Retry** sends one replay request for the original message and displays the resulting request in the conversation.
- While the request is in flight, the retry control is disabled.
