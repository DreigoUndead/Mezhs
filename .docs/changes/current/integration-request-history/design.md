# Design

## Structural changes

File: `transports/Mezhs.Browser.Abstractions/IChatBrowserTransport.cs`

- Add: `IntegrationHttpObservation` // Describe sanitized request start, response headers, and completion in one representation. The same operation ID and request ordinal identify each update to one request.
- Mod: `ForContext` // Carry the existing persisted message ID with the turn transport. Keep it independent from the stream ID used for Stop. A call outside a turn uses its connection context.

File: `electron/browser-http.js` and `electron/main.js`

- Add: `observeHttpFetch` // Record the start at fetch invocation and record HTTP status when headers arrive. Use a safe route label supplied by the integration. Normalize content type to a media type and drop its parameters. Return a local observation handle so the code that consumes the body can complete the same request.
- Mod: `executeBrowserHttp` and the provider operation status // Pass the observer to the typed fetch policy and its native hook. Complete the typed request after body or stream handling, including failures after HTTP headers. Return bounded, sequenced observation updates on existing operation polls. Include updates from failed operations. Keep updates separate from stream events and latest progress.

File: `integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js` and `integrations/Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js`

- Mod: `apiFetch` and the ChatGPT typed fetch policy // Use `observeHttpFetch` at `session.fetch`. The outer typed operation does not generate a second row. Use fixed route labels for known endpoints and omit dynamic path segments and queries.
- Mod: `nativeAccountTurnHeaders` // Observe the existing conduit request through `apiFetch` and complete the same row after parsing and token validation. Record the JSON container kind and expected field presence or type. Require `conduit_token` to be a string before trimming or validating it. Record missing body, invalid JSON, missing field, wrong type, blank value, length limit, or line break without propagating parser text. The existing native lookup diagnostics remain available for the later step.

File: `transports/Mezhs.Browser.Electron/ElectronBrowserTransport.cs`

- Mod: `InvokeCoreAsync` // Apply observation updates through the connection-bound sink before dispatching stream events from the same poll or returning an operation result. Deliver updates by operation ID, request ordinal, and monotonic update sequence. Close observed in-flight rows on known cancellation or report interrupted delivery when completion is unavailable. An observation or storage failure must leave the provider operation outcome authoritative.

File: `src/Mezhs.Integration.Browser/IBrowserIntegrationHost.cs`, `src/Mezhs.Integration.Browser/BrowserIntegrationBase.cs`, `src/Mezhs.Integration.Browser/BrowserAccountSession.cs`, and `integrations/Mezhs.Integrations.ChatGpt/ChatGptIntegration.cs`

- Mod: Browser transport creation and the account turn entry // Bind the browser host to the existing connection. Pass `PromptRequest.MessageId` into the per-use `ForContext` projection from ChatGPT account mode. A shared account session never owns a mutable current message ID.

File: `src/Mezhs.Api/Services/IntegrationHost.cs`, `src/Mezhs.Api/Services/ChatStore.cs`, and `src/Mezhs.Api/MezhsApi.cs`

- Mod: The integration transport factory // Bind each transport to its existing connection and the Core request-history sink. Supply the persisted message ID at turn entry. Never infer the message from a shared Electron session or the most recent chat.
- Add: `IntegrationHttpRequests` in `chats.sqlite` // Upsert one row per operation ID and request ordinal. Apply newer observations only. Use a message foreign key with cascade deletion and discard late updates after chat deletion. Store the connection ID only for a connection call without a message. Recover rows still open at Core startup as interrupted with unknown delivery. Keep duration unset when it was not observed.
- Add: `GET /v1/integration-requests` // Query one chat or one connection scope with a bounded cursor. For chat requests, read context from the joined message. Connection scope returns connection-only calls. Use existing resource validation and Web proxy.

File: `src/Mezhs.Agent.Web/src/App.tsx` and `src/Mezhs.Agent.Web/src/agent.css`

- Add: `Request history` disclosure near Execution history // Reuse the execution list styling. Load the selected scope on open. Show method, route, HTTP status, outcome, duration, validation reason, and existing message reference. Show older records through a bounded page action.

File: Existing browser HTTP, ChatGPT account, Core SQLite/API, and Agent Web tests

- Mod: Focused cases // Check wrong token types and failing prepare response shapes, the successful one-submit path, no phantom dispatch on hook failure, repeated browser polls, cancellation and interruption, message correlation, deletion, pagination, and on-demand UI loading. Verify that raw bodies, token values, signed query values, and headers are absent from stored rows and API output.

## Logical flow

```text
Core binds a provider transport to the persisted message or connection.
The provider reaches an HTTP dispatch and reports one sanitized request start.
The transport receives headers or a network failure and updates that request.
The body consumer completes the same request with the transport or validation outcome.
Core updates one row and a reference to the existing message or connection.
Agent Web loads a page when the Request history disclosure opens.
```

For ChatGPT, collect the conduit request where it is today. The history does not depend on the separate proposal to move prepare orchestration to C#. If that proposal is implemented, use the same physical fetch observer for the typed prepare call. The first implementation covers the active typed Electron path. Automatic page resources, native renderer internals, signed binary transfers, and MEŽS client-to-server traffic are outside this scope. The direct HTTP adapter has no active integration caller.

## Change summary

- Affected files: Core storage and API, shared browser HTTP transport, ChatGPT prepare validation, the Agent Web panel, and focused tests.
- Added elements: Sanitized HTTP observation, request history table and read route, and the Agent Web disclosure.
- Modified elements: Browser operation state, chat transport correlation, and the current prepare response validation.
- Removed elements: String coercion for the ChatGPT conduit token.
