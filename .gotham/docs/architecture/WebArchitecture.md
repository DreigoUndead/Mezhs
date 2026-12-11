# Web architecture

The ordinary Web UI can target either Core or Agent API. Agent Web requires Agent API. Shared rendering and chat functionality belong in `Mezhs.Web.Lib`; see [supported rich UI](SupportedRichUi.md).

The shared web library provides separate error and warning boxes. Chat message errors show their first line by default and expand to show the full error. Activity warnings display their full text as status messages. The ordinary Web UI offers **Retry** next to errors on replayable requests. Retry uses the existing replay endpoint and creates a new request with the original prompt, connection, model, and attachments.

## Composer focus

Both Web applications use the shared focusComposerTextarea handler in ChatSurface.tsx. A click on non-interactive content inside the composer form focuses the message textarea when it is enabled. Clicks on interactive controls and their descendants retain their normal behavior. The handler does not change draft state, text selection or submission logic.

## Web design record

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 3. Web Architecture

The current web interface should remain a standalone generic chat application.

Its reusable React functionality should be extracted into a shared web library.

**Shared-library extraction: DONE.** The generic chat UI, provider contracts, file handling, and common styling now live in `Mezhs.Web.Lib`. `Mezhs.Web` is the standalone host that supplies runtime configuration and mounts the shared application. The future Agent Dashboard can consume the same library without adding agent dependencies to the generic web host.

The intended structure is:

```text
MEŽS Shared Web Components
        │
        ├── MEŽS Web
        │     generic chat UI
        │     no agent dependencies
        │
        └── MEŽS Agent Dashboard
              agent management
              schedules
              listeners
              policies
              execution history
              agent chat inspection
```

Shared components may include:

- chat rendering;
- message rendering;
- composer;
- file handling;
- connection selectors;
- common styling and controls.

The Agent Dashboard can reuse the ordinary chat components without introducing agent concepts into the generic MEŽS Web application.

**Agents are an extension, not a modification.**
