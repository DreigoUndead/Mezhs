# Design

## Structural changes

File: `electron/session-network-history.js`

- Add: `attachSessionNetworkHistory` // Register one set of `session.webRequest` listeners before the session sends traffic. Observe request start, response headers, redirect, completion, and error. Use the Electron request ID and a redirect ordinal to identify each hop. Report cache use separately from an upstream response.
- Add: Sanitized observation frames // Emit an ordered frame on the existing Electron stdout connection. Include the session ID, request ID, hop, safe route, method, resource category, time, media type without parameters, status, and outcome as applicable. Reduce paths to safe templates and discard raw headers, URL values, credentials, and bodies before writing a frame.
- Add: Local attribution registration // Use the owning `webContents` and its turn binding for renderer calls. For main-process calls that need attribution or a validation annotation, register an opaque local marker and match it in the request headers. Remove the marker case-insensitively before send. Calls without a link are still recorded at connection scope.

File: `electron/main.js` and `electron/browser-identity.js`

- Mod: Provider session initialization, window creation, and context bindings // Install the observer on the authenticated, guest, and default Electron sessions before any provider authentication or navigation. Register the browser window context before loading it. Bind a message for the duration of a known turn. Keep observation independent of `typedHttp` and operation polling.
- Mod: `configureSessionBrowserIdentity` // Let the session own a single `onBeforeSendHeaders` listener. Preserve the existing HTTPS client hints and remove local attribution headers in the same listener. Do not rely on listener registration order.

File: `electron/browser-http.js`, `electron/browser-transfer.js`, and `integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js`

- Mod: Managed main-process HTTP and signed transfers // Supply turn attribution when available. Start the request on its observed Electron session. The session observer creates the network row. Request factories check that the session is registered before assigning a local marker.

File: `integrations/Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js`

- Mod: `apiFetch` and `nativeAccountTurnHeaders` // Link typed and prepare calls to their existing turn. After prepare body validation, add the JSON container kind, expected field type, and fixed reason to the observed response hop. Require a string before token validation. Keep response parsing and raw values inside Electron. A missing annotation does not suppress the network row.

File: `transports/Mezhs.Browser.Abstractions/IChatBrowserTransport.cs`, `transports/Mezhs.Browser.Electron/ElectronBrowserTransport.cs`, `src/Mezhs.Integration.Browser/IBrowserIntegrationHost.cs`, `src/Mezhs.Integration.Browser/BrowserIntegrationBase.cs`, `src/Mezhs.Integration.Browser/BrowserAccountSession.cs`, and `integrations/Mezhs.Integrations.ChatGpt/ChatGptIntegration.cs`

- Mod: Transport factory and per-turn context // Bind the Electron transport to its Core connection when the host creates it. Carry the persisted message ID in the per-use turn context. Keep it independent of the existing stream stop key. Never infer ownership from the most recent request on a shared session.
- Mod: `ReadStdoutAsync` // Decode the bounded history frames independently of provider operation state. Supply the Core transport instance ID and send frames to the connection-bound store. Detect a sequence gap or persistence failure and report incomplete history. Keep that outcome separate from provider delivery. Handle requests made when no invoke operation is active.

File: `src/Mezhs.Integration.Abstractions/IntegrationContracts.cs`, `src/Mezhs.Integration.Abstractions/IntegrationHttpClient.cs`, and `src/Mezhs.Integration.Abstractions/IntegrationRuntimeModels.cs`

- Add: `IIntegrationHost.CreateProviderHttpClient` // Obtain a host-created client with an observer at its outbound handler. Reject an unconfigured host. No active provider uses the direct adapter today.
- Mod: `ApiIntegrationBase.Http` and `IntegrationHttpClient.ForHttpClient` // Use the host-created client in provider code instead of accepting an arbitrary client at provider entry. The adapter completes the request observation after body handling. Provider code uses this factory or an observed Electron session for outbound HTTP.

File: `src/Mezhs.Api/Services/IntegrationHost.cs`, `src/Mezhs.Api/Services/ChatStore.cs`, and `src/Mezhs.Api/MezhsApi.cs`

- Add: `IntegrationHttpRequests` in `chats.sqlite` // Upsert one row per transport instance, session, Electron request ID, and hop. Use the equivalent request key for direct HTTP. Apply ordered updates and preserve HTTP status when validation or stream delivery fails. Mark unfinished rows as interrupted after a transport exit or Core restart when the terminal state is unavailable.
- Mod: Core transport configuration // Route metadata from both transport families to the same sink. Configure the direct provider handler with automatic redirects disabled so a provider following a redirect explicitly uses the same observed adapter. Store a message foreign key with cascade deletion when known. Store the connection ID only for a request without a message link. Discard a late update for a deleted message. Use connection scope for unattributed requests, including session background traffic.
- Add: `GET /v1/integration-requests` // Query one chat or one connection with a bounded cursor. Derive chat and connection metadata from the existing message where linked. Support the resource category filter and report known capture gaps. Leave the existing transcript and execution APIs in place.

File: `src/Mezhs.Agent.Web/src/App.tsx` and `src/Mezhs.Agent.Web/src/agent.css`

- Add: `Request history` disclosure beside Execution history // Reuse the list styling. Load the selected scope on open. Show method, route, HTTP status, duration, transport outcome, validation reason, and existing message reference. Hide ordinary asset rows in the default view and provide a control to include them. Show capture gaps with the affected interval when known.

File: Browser network, direct HTTP, SQLite, and Agent Web tests

- Add: A real Electron coverage test // Exercise authenticated and guest sessions, the default session, renderer fetch, a page asset, main-process fetch without attribution, signed transfer, redirect hops, and socket failure against a loopback server. Verify same-route concurrent turn attribution and confirm that the local marker never reaches the server.
- Add: Provider egress architecture check // Enumerate provider network entry points in C# and main-process JavaScript. Keep raw Node HTTP and unobserved direct HTTP clients outside provider egress. Include the typed Electron path and direct adapter in the verification matrix.
- Mod: Prepare and persistence fixtures // Verify the prepare response shape and rejection reason share the network row. Verify one conversation dispatch on success, zero on failed prepare, stable repeated updates, interruption, chat deletion, pagination, and on-demand UI loading. Verify that raw sensitive data stays out of stored rows and UI results.

## Logical flow

```text
Install the observer before a provider session makes its first request.
Electron sees the request and opens a row even without a turn or provider annotation.
Record headers, redirect hops, completion, or failure on the same request keys.
If available, attach a verified turn link and the provider's validation result.
Core updates the history from transport events independently of message progress.
Agent Web queries one bounded page and applies the selected display filters.
```

An Electron observer sees traffic sent through Chromium. Direct C# provider HTTP must use the observed adapter. A raw Node fetch uses a different stack and is not a supported provider path. The local Electron experiment verified this boundary. Capture has no per-request opt-out on the supported paths. An operating system or storage failure can still leave incomplete evidence. The UI shows known gaps without changing send behavior.

## Change summary

- Affected files: Electron session initialization and network events, provider transport context, the direct HTTP adapter, Core storage and API, the Agent Web panel, and tests.
- Added elements: Mandatory session observation, network history frames, request history table and read route, and the Agent Web disclosure.
- Modified elements: Browser identity listener, transport correlation, ChatGPT prepare validation, and the shared direct HTTP adapter.
- Removed elements: Per-call capture opt-in from the rejected design and string coercion of the conduit token.
