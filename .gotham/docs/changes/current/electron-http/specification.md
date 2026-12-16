# ElectronHttp and DirectHttp

## What

Build a generic, domain-agnostic local Electron browser service and .NET HTTP client stack consisting of:

- `Mezhs.Http.Direct` (`DirectHttp`): generic .NET HTTP client library with streaming response support, standard `HttpRequestMessage`/`HttpResponseMessage` abstractions, configuration-driven SQLite network logging, and zero domain/provider dependencies.
- `Mezhs.Http.Electron.Service`: standalone Electron/Node service managing isolated remote browser sessions (`one session = one isolated Electron Session + one main WebContents`), local authenticated HTTP API, native `session.fetch` streaming HTTP transport, navigation, JS execution, native input events, screenshots, cookie CRUD, window show/hide/geometry, inactivity expiry, auto-exit on last session close, and single-source SQLite network logging via a persistent .NET `LogSql` helper child process.
- `Mezhs.Http.Electron` (`ElectronHttp`): .NET client library inheriting/compatible with `DirectHttp`, owning remote session lifetime (`Dispose()` closes session), on-demand service startup/discovery, cancellation, and full session/browser operations.
- `Mezhs.Http.Electron.Console`: CLI console application using `Mezhs.Console` conventions to invoke `ElectronHttp.Service` operations across independent short-lived CLI invocations without implicitly closing sessions on command exit.

## Why

Current MEŽS browser integrations couple Electron hosting, persistent provider storage, and provider-specific JS protocols together. Separating generic HTTP and browser session primitives into `Mezhs.Http.*` enables simpler lifetime management, strict session isolation, unified SQLite network logging without duplicate records, and reusable CLI/library consumers. Existing MEŽS integration refactoring is deferred to a separate task.

## Where

- `src/Mezhs.Http.Direct/` — generic `DirectHttp` library (`Mezhs.Http.Direct.csproj`), reusing `Mezhs.Console.Log.Sql` and `Mezhs.Sqlite`.
- `src/Mezhs.Http.Electron/` — `ElectronHttp` .NET client library (`Mezhs.Http.Electron.csproj`).
- `src/Mezhs.Http.Electron.Console/` — CLI executable (`Mezhs.Http.Electron.Console.csproj`), reusing `Mezhs.Console`.
- `src/Mezhs.Http.Electron.Service/` — Electron service (`package.json`, JS service modules) plus persistent .NET SQLite log-writer helper reusing `Mezhs.Console.Log.Sql` / `Mezhs.Sqlite`.
- `Mezhs.sln` — solution registration for the new .NET projects and tests.
- `tests/` — automated local-fixture acceptance tests covering lifecycle, expiry, caller independence, isolation, HTTP, streaming, browser primitives, SQLite logging, security, and recovery.

## Documentation

- Input specification: `d:\Downloads\ElectronHttp-API-Specification.md`
- [Overall.md](../../../architecture/Overall.md)
- [ArchitecturePrinciples.md](../../../architecture/ArchitecturePrinciples.md)
- [ConsoleFramework.md](../../../architecture/ConsoleFramework.md)
- [IntegrationRuntime.md](../../../architecture/IntegrationRuntime.md)
- [SecurityBoundaries.md](../../../architecture/SecurityBoundaries.md)
- [Build.md](../../../routine/Build.md)
- [Testing.md](../../../routine/Testing.md)
- [integration-request-history](../../implemented/integration-request-history/specification.md)

## Requirements

- Zero MEŽS domain, AI provider, conversation, model, turn, or provider-auth references in any `Mezhs.Http.*` project; reuse existing MEŽS library projects (`Mezhs.Console.Log.Sql`, `Mezhs.Sqlite`, `Mezhs.Console`) where applicable.
- Management UI (`ElectronHttp.Management`) is skipped in this task.
- One `ElectronHttp` instance = one remote session = one isolated non-persistent Electron partition + one main `WebContents` (initially hidden `BrowserWindow`). No public page/tab resource, no profile management, no caller ownership model, and no heartbeat.
- Local API runs over loopback HTTP protected by a per-service secret stored with restricted local permissions and never logged or sent to destination websites.
- Default configuration (inactivity timeout, operation timeouts, SQLite log path, capture/redaction limits) lives in a config file next to the executable; relative paths resolve relative to the config file directory.
- `Show`/`Hide` cannot close a session; clicking `[X]` on a shown window hides the window rather than closing the session. Only explicit `DELETE /sessions/{id}` (`Dispose()`) or inactivity timeout closes a session. When the last session closes, Electron exits cleanly.
- `DirectHttp` and `ElectronHttp.Service` persist outbound HTTP logs once per request via `Mezhs.Console.Log.Sql` / `Mezhs.Sqlite` (no duplicate client+server rows, fail-closed pre-dispatch write for explicit outbound requests, no automatic retries, redact secrets/cookies/auth headers).
- Support streaming request/response bodies with bounded backpressure, early status/header delivery, cancellation abort, and terminal failure propagation.

## Risks

- Electron 34 `session.fetch` request/response streaming, content-encoding header handling, and mid-stream abort semantics must be verified against local HTTP fixtures.
- Concurrent service startup and last-session-close vs new-create races must be synchronized without duplicate Electron hosts or lost sessions.
- Persistent .NET `LogSql` helper stdio/ack protocol must guarantee fail-closed pre-dispatch logging for explicit outbound requests and safe concurrent SQLite WAL access, while documenting browser-autonomous capture gaps honestly.

## Acceptance criteria

All 10 automated acceptance test categories from specification §10 pass against local fixtures:
1. Lifecycle (on-demand start, multi-session independence, last-close exit, idempotent close, concurrent create / last-close race).
2. Expiry (short configurable timeout expiry + exit, background polling does not renew, inspect/list does not renew, active bounded operation not prematurely expired, stalled operation bounded).
3. Caller independence (cross-CLI-process session create/use/close, killed client does not kill session, `Dispose()` closes own session only).
4. Isolation (cookie isolation across sessions, explicit import/mutation isolation, attribute round-trip, no profile persistence across restart).
5. HTTP (method/headers/body echo, JSON/text/binary/multipart, destination 401/403/429 preserved, redirect handling, no local-secret/correlation leak, no automatic replay).
6. Streaming (incremental chunk delivery before EOF, large binary/SSE bytes, bounded backpressure, pre/post-header cancellation and failure propagation).
7. Browser (navigate, title/URL, back/forward/reload/stop, JS execute/error, PNG screenshot, show/hide/geometry, `[X]` hides window, input events, cookie sharing between nav and `session.fetch`, no Node integration in page JS).
8. Logging (single record per destination request, snapshotted `ContextId`/`CorrelationId`, no client+server duplication, no credentials/secrets, SQL failure before dispatch blocks send, SQL failure post-headers does not replay, documented browser-autonomous capture limits).
9. Security (unauthorized local API rejected, remote page cannot call local API, no external listening, no secret leakage in logs/errors).
10. Regression & recovery (repeated create/close cycles, client crash, service crash/recovery, expired IDs, bounded shutdown, no leaked Electron processes).
Live ChatGPT/Grok account validation is out of scope for this task and will be explicitly reported as unverified/deferred.
