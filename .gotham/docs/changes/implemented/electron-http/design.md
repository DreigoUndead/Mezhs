# Design

## Structural changes

File: `src/Mezhs.Http.Direct/Mezhs.Http.Direct.csproj` and C# sources
- Add: `HttpClientConfig`, `HttpConfigLoader` // Load JSON configuration near executable/library (`http.config.json`), resolving relative paths relative to config directory.
- Add: `HttpNetworkLogStore` (using `Mezhs.Console.Log.Sql.LogSql` and `Mezhs.Sqlite`) // Single-source SQLite network logging (`HttpRequests` table), WAL mode, fail-closed pre-dispatch insert and completion/failure update, secret redaction, bounded body capture.
- Add: `DirectHttp` (`HttpRequestMessage` -> `HttpResponseMessage`) // Standard streaming HTTP transport, default header merging with origin-scoped sensitive header protection, snapshotted `ContextId`/`CorrelationId`, single-pass transparent capture stream, virtual dispatch hook for `ElectronHttp` without allocating unused `SocketsHttpHandler` or duplicating logs.

File: `src/Mezhs.Http.Electron.Service/LogHost/` (`.csproj` + `Program.cs`)
- Add: Persistent stdio NDJSON log-writer helper referencing `Mezhs.Http.Direct` // Reuses `HttpNetworkLogStore` and redaction rules so Electron persists SQLite logs through MEŽS's `LogSql`/`Mezhs.Sqlite` stack with synchronous request-ack semantics before outbound dispatch.

File: `src/Mezhs.Http.Electron.Service/` (`package.json`, `main.js`, `api-server.js`, `session-manager.js`, `http-transport.js`, `network-observer.js`, `log-bridge.js`, `cookies.js`, `input.js`)
- Add: Loopback HTTP API server protected by per-service bearer secret (discovery metadata written with restricted local file permissions, never logged).
- Add: Isolated session manager (`partition: "mem:" + uuid` or non-persistent unique partition, hidden `BrowserWindow`, `nodeIntegration: false`, `contextIsolation: true`, `sandbox: true`, `[X]` close intercepted to hide window).
- Add: Monotonic inactivity timer per session (renewed on completion of qualifying operations; never renewed by `/health`, `/sessions`, `/sessions/{id}`, or background page activity) + bounded operation timeout + automatic exit when last session closes (with startup/last-close synchronization).
- Add: Native `session.fetch` HTTP endpoint (`POST /sessions/{id}/http`) with bounded base64url metadata header (`X-ElectronHttp-Request` / `X-ElectronHttp-Response`), streaming request/response body, early status/header flush, stripped `Content-Encoding` / stale `Content-Length`, no automatic retries, abort on client disconnect/cancel.
- Add: Navigation (`navigate`, `back`, `forward`, `reload`, `stop`), `execute` (`webContents.executeJavaScript` with size/time bounds), `input` (`webContents.sendInputEvent`), `screenshot` (`capturePage` PNG bytes), `cookies` (`GET`/`PUT`/`DELETE` with loss-aware attribute mapping), and `show`/`hide`/`window` geometry.
- Add: Chromium `session.webRequest` observer correlated with explicit `session.fetch` requests so each request produces one SQLite row without duplication and gaps on browser-autonomous body capture are explicitly recorded.

File: `src/Mezhs.Http.Electron/Mezhs.Http.Electron.csproj` and C# sources
- Add: `ElectronServiceManager` // `SemaphoreSlim` + `startup.lock` lockfile-synchronized discovery, readiness wait, and detached (`bInheritHandles = false` on Windows) on-demand Electron launch without duplicate hosts or leaked handles.
- Add: `ElectronHttpClient` // Non-owning local API client for service/session CRUD, navigation, JS, input, screenshots, cookies, window state, and streaming HTTP.
- Add: `ElectronHttp : DirectHttp` // Owning session wrapper creating a remote session in constructor, overriding `SendAsync` to route exclusively via `ElectronHttpClient` (`/sessions/{id}/http`), exposing browser/cookie/window methods, and explicitly closing its remote session in `Dispose()`.

File: `src/Mezhs.Http.Electron.Console/` (`Mezhs.Http.Electron.Console.csproj`, `Program.cs`, `ElectronHttpConsoleApplication.cs`)
- Add: `Mezhs.Console`-based CLI (`SessionCreate`, `SessionList`, `SessionInfo`, `SessionClose`, `Navigate`, `Back`, `Forward`, `Reload`, `Stop`, `Execute`, `Screenshot`, `Show`, `Hide`, `Window`, `CookiesGet`, `CookiesSet`, `CookiesRemove`, `Input`, `Http`) operating across independent CLI invocations without closing sessions on command exit.

File: `Mezhs.sln` and `tests/Mezhs.Http.Tests/`
- Mod: `Mezhs.sln` // Register new `Mezhs.Http.*` projects and test project.
- Add: `tests/Mezhs.Http.Tests/` // Automated local-fixture acceptance suite covering §10 items 1–10.

## Logical flow

```text
[DirectHttp]
  SendAsync(req) -> snapshot ContextId/CorrelationId, scope headers
    -> HttpNetworkLogStore.BeginRequest (fail-closed SQLite write via LogSql)
    -> SocketsHttpHandler.SendAsync(ResponseHeadersRead)
    -> wrap response stream in single-pass capture stream -> update SQLite on EOF/cancel/error

[ElectronHttp : DirectHttp]
  new ElectronHttp(timeout) -> ElectronServiceManager.EnsureStarted() -> POST /sessions -> id
  SendAsync(req) -> POST /sessions/{id}/http (X-ElectronHttp-Request + stream body)
    -> Electron Service:
         BeginRequest -> LogBridge -> LogHost (LogSql) [fail-closed ack]
         -> session.fetch(url, { headers, body, signal })
         -> write 200 + X-ElectronHttp-Response -> pipe response chunks -> UpdateRequest on EOF/abort
    -> ElectronHttp returns HttpResponseMessage (destination status/headers + streaming HttpContent)
  Dispose() -> DELETE /sessions/{id} (idempotent; Electron exits when last session closes)
```

## Change summary

- Affected files: `Mezhs.sln`
- Added elements: `src/Mezhs.Http.Direct/`, `src/Mezhs.Http.Electron/`, `src/Mezhs.Http.Electron.Console/`, `src/Mezhs.Http.Electron.Service/` (including `LogHost/`), `tests/Mezhs.Http.Tests/`
- Modified elements: `Mezhs.sln` (project entries)
- Removed elements: None (existing `electron/` and MEŽS integrations remain untouched)
