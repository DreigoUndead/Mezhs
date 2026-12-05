# Integration request history

## What

Record outbound provider HTTP requests and their outcomes. Show the history in Agent Web beside Execution history. Use the existing chat message and connection records to supply context.

## Why

A failed ChatGPT turn showed that prepare returned a success status and failed token validation. The message record does not show the response shape or validation reason. A single history should answer the same questions for other provider requests, including successful calls.

## Where

Core owns the history beside its message data. The HTTP transport observes the actual provider call. The provider summarizes any response fields that are necessary to explain protocol validation. Agent Web reads the history on demand.

## Requirements

- Record outbound calls made through the typed integration HTTP executor and the explicit ChatGPT prepare call inside its native hook. Include calls made during a turn and connection calls such as model discovery. Use the same format across captured calls.
- Store the method, safe route, start time, duration, HTTP status, response content type, and transport or validation outcome. Record a bounded summary when a provider requires a response field to proceed.
- Store the existing message ID for turn calls. Resolve chat and connection data from the message when reading. Store a connection ID for a call without a message. Reuse the transcript and execution records to view their contents.
- Do not collect raw headers, query strings, credentials, token values, request or response bodies, or stream chunks. Do not query or drive the browser DOM. Keep endpoint sequencing in C# when it is implemented or moved.
- Record a request only when its transport invokes fetch. Distinguish cancellation, network failure, interrupted delivery, upstream HTTP rejection, and invalid protocol data. A fetch invocation does not prove that the provider accepted the request. Keep send and recovery behavior unchanged.
- Load history on demand in Agent Web. Paginate the selected chat or connection scope. Keep request history out of the normal message and activity poll.

## Risks

- Browser transport progress retains only the latest update. Using progress for history can silently drop short calls.
- A browser process can exit before it reports dispatch or completion. A missing completion cannot establish whether the provider accepted a request.
- Paths, headers, error messages, and response fields can include private values. The transport must reduce observations to the approved fields before they cross the browser boundary.

## Acceptance criteria

- A failed ChatGPT prepare with an unusable token produces a prepare row with the HTTP status, response shape, and exact rejection reason. No conversation POST row appears for that turn.
- A successful chat turn shows one row per observed call, including one conversation POST. A streaming call remains one row. Independent chats sharing the same browser session keep separate history. A response can show HTTP 200 alongside a later validation or stream failure.
- The history API and UI show request evidence after a restart. They load a bounded page in an explicit chat or connection scope. Deleting a chat deletes history for its messages.
- The history uses references for existing database entities. It does not duplicate prompts, replies, execution details, or activity entries.
