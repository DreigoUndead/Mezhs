# Reflection

Date 2026-12-16

## Windows detached launch and startup synchronization

Two Windows-specific concurrency bugs surfaced only under real multi-process acceptance testing. `ElectronServiceManager` held a thread-affine `Mutex` across `await`, and `Process.Start` inherited the CLI launcher's redirected stdio and lock handles into Electron while `STARTF_USESHOWWINDOW` (`SW_HIDE`) suppressed the first `window.show()`.

Recommendation. Use `SemaphoreSlim` + `FileStream` (`startup.lock`) instead of `Mutex` across `await`, and launch detached Windows background services with `CreateProcessW` (`bInheritHandles = false`, no `STARTF_USESHOWWINDOW`).

## Workflow gates for domain-independent tasks

Gotham's `main.yaml` required `Credentials.md` provisioning (`data/.credentials-provisioned`) even though this task builds standalone generic HTTP components without MEŽS provider tests, and `CodeReview` checked for `plan.md` while `main.yaml` produces `specification.md`, `design.md`, and `changes.md`. Also `Gotham.exe` was not on `PATH` and `npm.ps1` was blocked by PowerShell execution policy.

Recommendation. Gate `Credentials.md` provisioning on whether the task requires authenticated provider testing, align `CodeReview`'s artifact check with `main.yaml` (`specification.md` and `design.md`), and document running `npm.cmd` on Windows when `npm.ps1` is unsigned.
