### 2026-12-16 — Development — Developer

Execution: standalone

- Replaced thread-affine Windows Mutex in `ElectronServiceManager` with `SemaphoreSlim` and `startup.lock` `FileStream` lock because `await` calls inside startup can resume on different thread pool threads.
- Launched Electron on Windows via `CreateProcessW` with `bInheritHandles = false` and without `STARTF_USESHOWWINDOW` so child Electron processes do not inherit redirected caller stdio pipes or lock handles, and `Show()` can make windows visible.
- Waited for `page-title-updated` in `api-server.js` `navigate` when a non-blank page initially reports an empty or `about:blank` title, and waited for `LogHost` exit in `log-bridge.js` `close()` so SQLite file handles release before service shutdown finishes.
- Extracted `BoundedCaptureBuffer` in `DirectHttp.cs` during Joker code review to remove duplicate preview-buffering code between `TeeWriteStream` and `CapturingResponseStream`.
- Verified `dotnet build Mezhs.sln -c Release --nologo` (0 warnings, 0 errors), `node --check src/Mezhs.Http.Electron.Service/*.js`, and `dotnet run --project tests/Mezhs.Http.Tests/Mezhs.Http.Tests.csproj -c Release` (10/10 acceptance test groups passed). Live ChatGPT/Grok account validation was deferred to the future integration migration task.
