# Changes

### Planning and design

- Requested: General outbound request and response history with an Agent Web view. Reuse existing message, activity, and execution records instead of copying their contents.
- Evidence: Eleven offline prepare response cases showed that six different responses produce the same conduit exception. The current coercion lets a number or an object reach submission. Invalid JSON and an absent HTTP 204 body produce distinct failures. Nineteen existing focused tests passed.
- Review finding: The browser progress field keeps only the latest update. Use sequenced request observations on the existing browser operation instead. The request owner must be bound to the turn before dispatch, because different chats share an Electron session.
- Review finding: A log above the typed C# call would miss the nested ChatGPT prepare and could show a conversation request that did not reach fetch. Observe the actual HTTP dispatch and annotate response validation at the provider.
- Independent Plan Review: Limit the first implementation to the active Electron adapter. Bind both connection and turn identity before dispatch. Preserve the HTTP status when body consumption or validation fails. Deduplicate observations with a durable request key and recover interrupted rows on restart. Reuse an existing message reference in the panel.
- Native experiment: After the Agent API restart, a 60-second trace observed 17 backend events and no matching prepare or conversation POSTs. This does not establish how many calls the website makes when sending a turn.
- Pending: Owner approval of the history scope, storage fields, and UI placement before development.

### 2026-12-05 — Step 4 — Plan Review correction

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Owner rejected the per-call observer scope. Capture is mandatory at the deepest supported transport. JavaScript and C# provider requests use observed paths.
- Root cause of the review miss: The first specification narrowed general history to typed calls and one nested prepare operation. The original reviewer confirmed that the Batman pass evaluated correlation and dispatch accuracy within that written scope. The recommendation to defer direct C# capture reinforced the assumption. The review did not compare the owner's request with all outbound paths or test a caller with no logging code. The Batman questions on autonomous management, shared abstractions, and special handling by consumers applied directly.
- Corrected criterion: Review the request path matrix against the owner requirement. Require observation without any call-site opt-in. Test known bypass paths using the installed transport runtime.
- Experiment: Electron `34.5.8` captured an unannotated renderer fetch, asset, main-process `session.fetch`, simulated signed transfer, guest request, default `net.fetch`, both redirect hops, and a socket error. A raw Node fetch reached the loopback server outside Electron observation.
- Experiment: Parallel main-process requests to the same route had no window ID. Their local correlation markers matched distinct network IDs, and the upstream test server received neither marker.
- Experiment: A direct .NET handler observed only HTTP 200 when its inner handler followed a redirect. With redirects explicit, the same observer recorded HTTP 302 and HTTP 200. The loopback server saw both hops in both cases.
- Experiment: The Electron `session-created` hook and idempotent default-session registration captured the first request from the default, new partition, and disk-backed sessions once each.
- Correction: Observe each Electron session before it can send traffic. Cover direct C# at its shared outbound adapter. Treat provider response validation as an annotation to the network row. Keep static requests in storage and filter them in the default UI view.
- Independent re-review: Register observation before loading provider modules. Verify both the main and preload egress paths. Admit verified provider artifacts only. Persist a capture epoch with a clean-close watermark and recover it only after confirming that its owner left. Cover deletion racing late attribution. Count the conversation POST and its response stream as one request. Preserve the prepare HTTP status even when body decoding fails.
- Pending: Owner approval of the corrected design and the verified-provider boundary before development.

### 2026-12-06 — Step 5 — Development

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Agreed: The owner approved the corrected design at `42eec2c2`.
- Implemented: Observe outgoing Chromium HTTP at each Electron session and direct provider HTTP at the Core host handler. Verify packaged provider artifacts before loading. Persist metadata and known capture gaps. Add the Agent Web Request history disclosure.
- Implemented: Record the ChatGPT prepare response shape and rejection reason on its HTTP row. Require a string before token validation. Keep the existing single-submit behavior.
- Joker check: Kept session observation independent from message progress and provider parsing. Used one request row per reported hop. Bounded the capture output, preserved the underlying provider outcome, and surfaced known gaps.

### 2026-12-06 — Step 6 — Testing

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Verified: The 148 Node tests passed with installed Electron. The Core integration probe verified launch and persistence through the real Electron sidecar, unknown provider rejection, HTTP 200 on failed prepare, zero conversation POSTs, direct HTTP, pagination, late attribution, deletion, and capture gaps.
- Verified: Agent API Release build, the Agent admission fixture, typed C# ChatGPT protocol checks, and ChatGPT account login and browser session fixtures passed. Agent Web built, and the Chromium fixture passed on-demand history loading, pagination, asset filtering, and connection scope.
- Finding: Chromium can retry a broken socket under one webRequest request ID. History records the request and outcome Chromium exposes. It cannot count those lower-level attempts as independent HTTP hops.
- Pending: Authenticated verification against live ChatGPT in a separately authorized profile. The isolated loopback browser did not use an owner's provider session.

### 2026-12-06 — Step 7 — Code Review corrections

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Corrected: Run egress checks before the Core build fingerprints provider artifacts. Check the provider projects, private module imports, and the Electron preload path. Update the typed HTTP contract fixture for the observed adapter.
- Corrected: Attribute renderer POSTs during a single known account or guest send. Leave ambiguous requests at connection scope. Verify parallel renderer turns, popup requests, and CORS preflight in installed Electron.
- Corrected: Remove synchronous history writes from provider dispatch and Electron stdout consumption. Use a bounded writer, a short startup allowance for opening an epoch, and a final sequence to report any lost updates.
- Corrected: Keep approved direct route names and media types, and discard arbitrary media subtypes. Verify restart reconciliation distinguishes a stale process identity from a live peer.
- Rechecked: 148 Node tests, the real Electron-to-Core probe, the V2 typed contracts, Agent API Release build, and the Agent admission fixture passed after these corrections.

### 2026-12-06 — Step 7 — Final review corrections

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Corrected: Link renderer traffic only for a verified provider submission route. Preserve the initial link across redirects. Unrelated or ambiguous requests remain visible at connection scope.
- Corrected: Keep a temporary capture start marker before dispatch so a peer's SQLite write lock cannot erase evidence of an interrupted capture. Reconcile markers by process identity and remove them after durable storage.
- Corrected: Reject external compiler sources, embedded resources and assembly references in provider projects. Normalize the provider verification input to one absolute path before building the admission manifest.
- Rechecked: 149 Node tests, real Electron and Core, V2, crash-start reconciliation, held SQLite write lock, and provider verification with an absolute intermediate output path passed. Live signed-in verification is pending access to an isolated test session.
- Independent re-review: The reviewer confirmed the verified renderer links, startup marker recovery, provider input restrictions, and normalized build path. No code blocker remains in the shipped provider graph.

### 2026-12-07 — Sync with main

- Incorporated MEŽS v0.15.0 and kept main's endpoint-driven account flow. The shared account send path passes the existing message ID into Electron request capture. ChatGPT retains its safe progress categories and records the prepare response shape and validation in history.
- Passed the Agent API Release build, both production Web builds, 154 Node tests, the real Electron-to-Core loopback probe, the typed ChatGPT protocol checks for new and continued turns, and the Chromium checks for Request history and chat retry.
- Authenticated ChatGPT verification for request history remains open.

### 2026-12-07 — Batman review correction

- Confirmed ownership finding. The earlier review verified attribution behavior and left the provider route table in the shared observer. ChatGPT and Grok now declare their own route metadata. Electron uses the loaded provider's home origin and retains requests from other origins with generic labels.
- Passed 154 Node tests, the Grok architecture check, and the real Electron-to-Core probe. The loopback tests cover known routes, unrelated traffic, redirects, and turn attribution.

### 2026-12-07 — Step 8 — Code Review corrections

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- Declared browser request-history metadata in `BrowserModule` so Grok uses the shared TypeScript contract.
- Allowed digits in bounded Electron annotations and verified `invalid_utf8` on the observed prepare row with HTTP 200.
- Removed the direct HTTP route table. A typed endpoint can supply a fixed template through local HTTP request options. Requests without an approved label use a generic route.
- These corrections affect history and its type contract. Signed-in provider delivery for the overall request-history task remains open.

### 2026-12-07 — Step 9 — Independent Code Review

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- The independent reviewer cleared `1b741b64` after Batman, Catwoman, and Joker checks. Grok typechecking, 14 focused Node tests, and the isolated Core/Electron request-history probe passed independently.

### 2026-12-07 — Step 10 — Finalize

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

- The owner approved release as a minor version after reviewing the open signed-in ChatGPT verification gap.
- Archived the task and prepared v0.16.0 from main v0.15.0. The isolated browser did not authenticate, so live first-turn and continuation delivery remain unverified for this release.
