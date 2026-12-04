# Changes

### 2026-12-04 — Design

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Agreed: The owner withdrew the composer approach. Integration workflows call endpoints and perform no DOM work. JavaScript is limited to individual browser operations.
- Completed: Created branch `fix/chatgpt-endpoint-requirements` from `main` at `58c67694`. Identified the failing pre-submit boundary and the diagnostic fields needed to distinguish its causes.
- Findings: The stored incident cannot identify a failing import, cache, or export. The exact lookup correction requires new evidence. The existing hook combines the conduit endpoint with the browser operation. The secret lifetime must remain scoped when that endpoint moves to C# orchestration.
- Findings: The sanity check separated the diagnostic evidence gate from fix completion. The repair needs a reproduced failure, C# endpoint sequencing, and live verification before completion.

### 2026-12-04 — Plan Review

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Agreed: The owner approved the endpoint diagnostic design and its completion criteria.

### 2026-12-04 — Development

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Changed: The native resolver now records fixed counts for imports, inspection errors, missing and unmatched caches, rejected exports, and ambiguous caches. The failed-message error and terminal progress carry the same sanitized observation.
- Changed: Removed the resolver's DOM reads. Resource Timing supplies same-origin asset candidates. The verified function cache still applies to one renderer document.
- Completed: Passed all 144 Node tests, the typed C# ChatGPT protocol test, the Agent API Release build with zero warnings and errors, and the diff check. The fixtures verify zero conversation POSTs on preparation failure and one POST on success.
- Findings: The documented test-session export expired. Live testing requires a separate signed-in profile. The lookup correction and the move of conduit endpoint sequencing to C# remain follow-up work after the evidence gate.

### 2026-12-04 — Testing

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Completed: The owner authorized one VSS-assisted clone for the live test. The snapshot copied 55 files with zero missing entries and was removed. The cloned cookie database passed its SQLite integrity check.
- Completed: Ran revision `4a695b98` on a separate API on port 5399. The one new turn, `665ce7f6-8152-44f0-9ecb-e964088b45cb`, failed after about 11 seconds with `BrowserRequestNotSubmittedException`. No reply was present. A follow-up required a successful first turn and was skipped.
- Completed: Stopped the isolated process tree and removed the temporary test directory and profile clone. Confirmed the owner API stayed on port 5060.
- Findings: The evidence contains the exception type only. The runner did not retain the specific preparation step or exception reason before it deleted the test database. It detected no lookup payload. This run cannot establish whether the same native requirements failure recurred.
- Findings: Before releasing the next isolated test copy, record the terminal preparation stage and a sanitized failure reason for every pre-submission error, including errors without a native lookup payload.
