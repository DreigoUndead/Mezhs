# Design

## Structural changes

File: `electron/session-network-history.js`

- Add: `attachSessionNetworkHistory` // Register one set of `session.webRequest` listeners before the session sends traffic. Observe request start, response headers, redirect, completion, and error. Use the Electron request ID and a redirect ordinal to identify each hop. Report cache use separately from an upstream response.
- Add: Sanitized observation frames // Emit an ordered frame on the existing Electron stdout connection. Include the session ID, request ID, hop, safe route, method, resource category, time, media type without parameters, status, and outcome as applicable. Reduce paths to safe templates and discard raw headers, URL values, credentials, and bodies before writing a frame. Emit the final sequence when an orderly shutdown flushes the observation stream.
- Add: Local attribution registration // Use a renderer turn binding only when the association is verified. Record startup, shared authorization, popups, background traffic, and requests from overlapping renderer operations at connection scope unless they have an explicit association. For main-process calls that need attribution or a validation annotation, register an opaque local marker and match it in the request headers. Remove the marker case-insensitively before HTTP or HTTPS send. Release the association after its last redirect hop, abort, or failure.

File: `electron/main.js` and `electron/browser-identity.js`

- Mod: Provider session initialization, window creation, and context bindings // Register `app.on('session-created')` at bootstrap and attach the default session before loading provider modules. Make registration idempotent. Register browser window context before loading it. Keep observation independent of `typedHttp` and operation polling.
- Mod: `configureSessionBrowserIdentity` // Let the session own a single `onBeforeSendHeaders` listener. Preserve the existing HTTPS client hints and remove local attribution headers in the same listener. Do not rely on listener registration order.

File: `electron/browser-preload.js` and the provider module loader in `electron/main.js`

- Mod: Provider egress contract // The provider entry and preload both use Electron session networking or renderer HTTP. Reserve session observer registration to the Electron host. Review new provider entry points and preload imports against the same rule.

File: `src/Mezhs.Api/Services/IntegrationRegistry.cs`, `src/Mezhs.Api/Mezhs.Api.csproj`, `src/Mezhs.Agent.Api/Mezhs.Agent.Api.csproj`, and `.github/workflows/mezhs-core.yml`

- Mod: Provider discovery and packaging // Use the Core project's existing integration references as the packaged provider list and include their verified fingerprints in both host outputs. Validate installed extensions through the same provider checks and host-controlled manifest. Verify the fingerprint before provider registration or execution. The verification includes the provider's dependencies and preload paths. Report an unverified artifact at startup. Arbitrary external binaries require runtime egress isolation before they can be supported under the guarantee.

File: `electron/browser-http.js`, `electron/browser-transfer.js`, and `integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js`

- Mod: Managed main-process HTTP and signed transfers // Supply turn attribution when available. Start the request on its observed Electron session. The session observer creates the network row. Request factories check that the session is registered before assigning a local marker.

File: `integrations/Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js`

- Mod: `apiFetch` and `nativeAccountTurnHeaders` // Link typed and prepare calls to their existing turn. Complete prepare with a fixed result for an absent, unreadable, oversized, invalid UTF-8, or invalid JSON body. When parsing succeeds, report the JSON container kind, expected field type, and token validation reason. Require a string before token validation. Preserve the observed HTTP status and keep raw values inside Electron. Every network row exists independently of its annotation.

File: `transports/Mezhs.Browser.Abstractions/IChatBrowserTransport.cs`, `transports/Mezhs.Browser.Electron/ElectronBrowserTransport.cs`, `src/Mezhs.Integration.Browser/IBrowserIntegrationHost.cs`, `src/Mezhs.Integration.Browser/BrowserIntegrationBase.cs`, `src/Mezhs.Integration.Browser/BrowserAccountSession.cs`, and `integrations/Mezhs.Integrations.ChatGpt/ChatGptIntegration.cs`

- Mod: Transport factory and per-turn context // Bind the Electron transport to its Core connection when the host creates it. Carry the persisted message ID in the per-use turn context. Keep it independent of the existing stream stop key. Never infer ownership from the most recent request on a shared session.
- Mod: `ReadStdoutAsync` // Decode the bounded history frames independently of provider operation state. Supply the Core capture epoch ID and send frames to the connection-bound store. Detect a sequence gap, missing clean-close watermark, or persistence failure and report incomplete history. Keep that outcome separate from provider delivery. Handle requests made when no invoke operation is active.

File: `src/Mezhs.Integration.Abstractions/IntegrationContracts.cs`, `src/Mezhs.Integration.Abstractions/IntegrationHttpClient.cs`, and `src/Mezhs.Integration.Abstractions/IntegrationRuntimeModels.cs`

- Add: `IIntegrationHost.CreateProviderHttpClient` // Obtain a host-created client with an observer at its outbound handler. Reject an unconfigured host. No active provider uses the direct adapter today.
- Mod: `ApiIntegrationBase.Http` and `IntegrationHttpClient.ForHttpClient` // Use the host-created client in provider code instead of accepting an arbitrary client at provider entry. The adapter carries a fixed history route template from the endpoint definition in local HTTP request options and completes the observation after body handling. Requests without an approved template use a generic label. Provider code uses this factory or an observed Electron session for outbound HTTP.

File: `src/Mezhs.Api/Services/IntegrationHost.cs`, `src/Mezhs.Api/Services/ChatStore.cs`, and `src/Mezhs.Api/MezhsApi.cs`

- Add: `IntegrationHttpCaptureEpochs` and `IntegrationHttpRequests` in `chats.sqlite` // Save the capture epoch with its connection reference and owning process identity before starting the transport. Advance its committed sequence in the transaction that updates the request. Confirm clean closure only after the final sequence is persisted. Keep an incomplete interval for a gap or confirmed unclean exit, even if the epoch has no requests. On restart, reconcile only epochs whose owners are known to have exited so concurrent Core and Agent hosts cannot close each other's capture. Upsert one row per epoch, session, Electron request ID, and hop. Use the equivalent key for direct HTTP. Preserve HTTP status if validation or delivery fails. Mark an unfinished request as interrupted when the terminal state is unavailable.
- Mod: Core transport configuration // Route metadata from both transport families to the same sink. Configure the direct provider handler with automatic redirects disabled so each explicit follow uses the observed adapter. Store a message foreign key with cascade deletion when known. Derive connection scope from the capture epoch. Keep unattributed requests at connection scope. Use the existing chat deletion gate. If verified attribution arrives after deletion, discard any provisional connection row for that request and ignore its late updates.
- Add: `GET /v1/integration-requests` // Query one chat or one connection with a bounded cursor. Derive chat metadata from the linked message and connection metadata from the capture epoch. Support the resource category filter and report known capture gaps. Leave the existing transcript and execution APIs in place.

File: `src/Mezhs.Agent.Web/src/App.tsx` and `src/Mezhs.Agent.Web/src/agent.css`

- Add: `Request history` disclosure beside Execution history // Reuse the list styling. Load the selected scope on open. Show method, route, HTTP status, duration, transport outcome, validation reason, and existing message reference. Hide ordinary asset rows in the default view and provide a control to include them. Show capture gaps with the affected interval when known.

File: Browser network, direct HTTP, SQLite, and Agent Web tests

- Add: A real Electron coverage test // Exercise authenticated and guest sessions, the default session, a preload page operation, renderer and worker fetches, a page asset, a popup, CORS preflight, main-process fetch without attribution, signed transfer, redirect hops, and socket failure against loopback servers. Verify same-route concurrent turn attribution and confirm that the local marker never reaches the server. Compare requests the servers receive with history rows.
- Add: Provider egress architecture check // Verify provider entry points and their imports in the main process and preload. Add negative fixtures for raw Node or Undici HTTP, global fetch in Node, bypassing observed C# clients, or provider code registering a replacement session listener. Renderer fetch remains valid. Exercise direct requests through the actual Core host factory. Verify the default session and a newly created session before their first request.
- Mod: Prepare and persistence fixtures // Verify the prepare response shape and rejection reason share the network row. Verify one conversation dispatch on success, zero on failed prepare, stable repeated updates, no-record tail loss, unclean restart, deletion racing late attribution, pagination, and on-demand UI loading. Verify that raw sensitive data stays out of stored rows and UI results.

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

## Coverage check

| Request path | Mandatory observer |
| --- | --- |
| C# typed browser call, nested prepare, session auth, Stop, recovery, or signed transfer | The provider's Electron session |
| Renderer fetch, preload page operation, native browser requests, popups, workers, or page assets | The window's Electron session |
| Guest session or default Electron `net.fetch` or `net.request` | The guest or default Electron session |
| C# provider request outside Electron | The Core-created direct HTTP handler |
| Raw Node HTTP in provider code | Unsupported egress path. Reject it in the provider architecture check. |

## Change summary

- Affected files: Electron session initialization and network events, provider transport context, the direct HTTP adapter, Core storage and API, the Agent Web panel, and tests.
- Added elements: Mandatory session observation, network history frames, capture epochs and request history, the history route, and the Agent Web disclosure.
- Modified elements: Browser identity listener, verified provider discovery, transport correlation, ChatGPT prepare validation, and the shared direct HTTP adapter.
- Removed elements: Per-call capture opt-in from the rejected design and string coercion of the conduit token.
