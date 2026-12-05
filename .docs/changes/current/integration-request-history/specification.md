# Integration request history

## What

Capture outbound provider HTTP traffic at the transport that sends it. Show the history in Agent Web beside Execution history. Use existing chat messages and connections for context.

## Why

A failed ChatGPT turn showed that prepare returned a success status and failed token validation. The message record does not show the response shape or validation reason. A single history should answer the same questions for other provider requests, including successful calls.

## Where

Electron observes each provider browser session. The shared direct HTTP adapter observes C# provider calls that run outside Electron. Core owns the history beside its message data. Provider code can add a safe validation reason to an observed request. Agent Web reads the history on demand.

## Requirements

- Install the observer on every provider Electron session before authentication or navigation. Capture browser renderer traffic, assets, main-process `session.fetch`, file transfers, guest sessions, and Electron default-session requests without a per-call logging switch. Capture every redirect hop. The UI can hide asset rows by default after capture.
- Route C# provider HTTP through the shared observed HTTP adapter. Integration code uses an observed transport for all outbound HTTP. Cover both transport families in the architecture checks.
- Store the method, safe route, resource category, start time, duration when known, HTTP status, media type, and transport outcome. A provider can annotate the same row with a fixed validation result. The request gets a row regardless of whether an annotation exists.
- Store the existing message ID when attribution is reliable. Resolve chat and connection data from the message when reading. Use the existing connection identity for a request without a message link. Use transcript and execution records for their contents.
- Capture only approved metadata. Exclude raw headers, query strings, signed URLs, credentials, token values, bodies, and stream chunks. Use no DOM operations. Preserve the existing operation flow and single-submit behavior.
- Load history on demand. Paginate chat and connection views. Keep history out of the normal message poll. Keep HTTP status separate from transport completion and provider validation. Indicate interrupted or incomplete capture when an observation was lost.

## Risks

- Main-process `session.fetch` may have no browser window ID. Record the request at connection scope when there is no verified turn association.
- Electron and Node use different HTTP stacks. A provider can bypass Electron observation by using a raw Node HTTP client. Keep provider egress in the observed paths and guard this in CI. MEŽS client-to-server and sidecar loopback traffic are outside provider scope.
- A browser process can exit before it reports completion. An incomplete row does not establish whether the provider accepted a request. Capture gaps must be visible.

## Acceptance criteria

- An isolated test makes requests from a renderer, an asset, unannotated `session.fetch`, a signed transfer, a guest session, the default Electron session, and direct C# HTTP. Each appears once per HTTP hop. A failure before an HTTP request creates no request row.
- Two parallel turns on the same connection receive the correct message links. Unattributed calls remain in connection history. The upstream server never sees a local correlation marker.
- A prepare HTTP 200 with an unusable token shows the status, response shape, and exact rejection reason in the same row. The turn has no conversation POST row. A successful turn has one conversation POST and one row for its stream.
- The persisted history survives restart. Chat deletion removes its linked requests. The Agent Web panel loads a bounded page on demand and can show asset rows. Prompts, replies, execution details, and activity entries stay in existing records.
