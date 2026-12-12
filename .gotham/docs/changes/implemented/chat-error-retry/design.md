# Design

## Structural changes

**`src/Mezhs.Web.Lib/src/ErrorBox.tsx`**

- Add a standalone `ErrorBox` control. Use a native `details` element with the first source line in its `summary` and the remaining lines in its body. Use “Message error” if the first line is blank.
- Accept an optional Retry callback and a pending flag from the host. Render the Retry button beside the summary when the host supplies the callback.

**`src/Mezhs.Web.Lib/src/WarningBox.tsx`**

- Add a standalone `WarningBox` control. Display the complete warning text with the existing warning styling and `role="status"`.

**`src/Mezhs.Web.Lib/src/ChatSurface.tsx`**

- Use `ErrorBox` for message errors and `WarningBox` for activity warnings. The transcript decides which messages qualify for replay and passes the existing action to `ErrorBox`. Model mismatch indicators remain inline in the message header.

**`src/Mezhs.Web.Lib/src/MezhsChatApp.tsx`**

- Modify the Core Web message renderer to use `ErrorBox`. Use the same terminal user requests that qualify for **Replay request**. Show **Retry** inline when a qualifying request has an error. For requests without an error, keep **Replay request** in the message footer.
- Connect Retry to the existing `replay(messageId)` function and its conversation-scoped pending state.

**`src/Mezhs.Web.Lib/src/styles.css`**

- Keep the summary to one visual line while collapsed. Truncate a long first line at the available width. Let long lines wrap once expanded. Position Retry next to the summary.

**`tests/chat-ui-browser.test.cjs`**

- Cover the initially collapsed error, expansion, collapse, full warning text, retry of the original request, and the pending lock.

## Logical flow

```text
Render a message with an error
  Start closed with the first source line in the summary
  Open the summary to show the full error
  Show Retry when the host can replay this terminal user request

Render an activity warning
  Display its full text in WarningBox
  Expose the warning as a status message

Select Retry
  Acquire the existing conversation lock
  POST /v1/messages/{originalMessageId}/replay
  Append the new request and poll for its result
  Release the lock when replay finishes
```

Core replay carries forward the original prompt, connection, model, and attachments. It creates a new request and preserves the original failed message.

Agent Web uses the shared error and activity warning boxes. Agent executions have a separate policy and lifecycle, so this design offers Retry through Core Web.

## Change summary

- Add separate shared error and warning controls, plus disclosure and retry styles for the error box.
- Update both message renderers and the chat browser tests.
- Use the existing replay endpoint, storage model, and pending lock.

## Verification

- Check multiline errors, a long first line, and keyboard expansion in Core Web and Agent Web.
- Verify that an activity warning shows its full text with status semantics.
- Verify that rapid repeat clicks send one replay POST while the request is pending.
- Verify that Retry appends a new request and preserves the original error and the text in the composer.
- Verify that replay uses the original prompt, connection, model, and attachment IDs and records the original message ID.
- Run both web builds, the browser suite, and the Core API smoke test.
