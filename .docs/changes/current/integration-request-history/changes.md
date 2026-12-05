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
- Root cause of the review miss: The first specification narrowed general history to typed calls and one nested prepare operation. Plan Review accepted that scope and checked correctness within it. It did not enumerate existing egress paths or test whether an integration could issue a request without an observer. The Batman questions about autonomous management and shared responsibility should have exposed this gap.
- Corrected criterion: Review the request path matrix against the owner requirement. Require observation without any call-site opt-in. Test known bypass paths using the installed transport runtime.
- Experiment: Electron `34.5.8` captured an unannotated renderer fetch, asset, main-process `session.fetch`, simulated signed transfer, guest request, default `net.fetch`, both redirect hops, and a socket error. A raw Node fetch reached the loopback server outside Electron observation.
- Experiment: Parallel main-process requests to the same route had no window ID. Their local correlation markers matched distinct network IDs, and the upstream test server received neither marker.
- Correction: Observe each Electron session before it can send traffic. Cover direct C# at its shared outbound adapter. Treat provider response validation as an annotation to the network row. Keep static requests in storage and filter them in the default UI view.
