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

### 2026-12-05 — Testing

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Completed: The owner authorized a second one-use snapshot. VSS copied 54 files with zero missing entries and removed the snapshot. The cloned cookie database passed its SQLite integrity check.
- Completed: Revision `4a695b98` completed a new turn (`11f103df-e76f-4e46-b500-e7b25771c69a`, 16.33 seconds) and its follow-up (`ed85b5b2-6429-4ac1-bd90-4b89a62be386`, 8.29 seconds). Both replies returned the exact requested markers and matched their submitted parents. The follow-up retained the same local and remote conversation. The runner submitted two local API requests, with no replay record for either.
- Completed: The collector read both terminal records from the isolated database and saved the sanitized evidence before cleanup. The test process tree and profile clone were removed. The owner API remained on port 5060.
- Findings: The native lookup failure did not recur. Live new-turn and continuation checks passed, and the synthetic failure checks cover the diagnostic fields. A live failing lookup is still needed to select the repair.

### 2026-12-05 — Code Review

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Completed: Reviewed the diagnostic diff for the asset allowlist, provider matching, redaction, and the pre-submission boundary. The 27 focused resolver and account tests passed again.
- Findings: The diagnostic can be reviewed on its own. The original resolver failure has no confirmed correction. The next endpoint-design work is to move the conduit request into C# while keeping its value scoped to the existing browser context and turn.

### 2026-12-05 — Finalization

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Agreed: The owner approved merging the published diagnostic branch. The separate conduit design remains in the operating worktree for follow-up.
- Changed: Archive the diagnostic evidence and prepare release `0.11.5`. The original lookup failure still awaits an observation that identifies the failing step.
- Completed: The integrated candidate passed all 144 Node tests, the typed C# ChatGPT protocol checks, and the Agent API Release build with zero warnings and errors.
