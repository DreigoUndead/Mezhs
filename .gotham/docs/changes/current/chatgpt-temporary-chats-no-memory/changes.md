### 2026-12-14 — Step 2 — Design

Execution: exec_c57542243df044eebd6f5e4c1397ca54

- Identified Core, Web and ChatGPT Account integration boundaries.
- Owner supplied native temporary-chat capture and confirmed entry URL.
- Verified initial prepare/send and continuation prepare flags in execution 16760.
- Observed conversation-scoped cookie issuance in execution 16767.
- Defined persistent per-chat mode and fail-closed continuation.
- Preserved accepted specification.
- Continuation submission, restart continuity and memory isolation remain unverified.
- Authenticated isolated testing remains required.
- Initial HAR inspection exposed authentication material; owner was informed. Subsequent inspection was sanitized.

### 2026-12-14 — Step 3 — PlanReview

Execution: exec_1fd7ed79bfb74916add8b4986b1b64ff

- Reviewed Design revision c11015bc471ea18411962151487d38cd2a3f8762 against the accepted specification and existing source.
- Corrected HIGH finding: persist submission uncertainty and block unsafe follow-up or replay after ambiguous initial or continuation sends; existing MessageService, BuildHistory and restart handling cannot establish non-submission.
- Corrected HIGH finding: validate authoritative conversation identity and submitted-turn ancestry during stream completion and reconciliation, including interrupted streams; reuse existing parsing.
- Corrected MEDIUM finding: use the stored temporary connection binding for empty-chat projection, filtered listing, list state and omitted connection resolution; reuse ApiChat.ConnectionId.
- Corrected MEDIUM finding: keep API and integration enum boundaries independent, map modes explicitly and reject numeric or undefined mode values.
- Retained Regular defaults, local history, existing JSON persistence, per-chat execution gates and authenticated Electron session ownership.
- Batman review found no additional architecture issues; avoid redundant public fields, generic retry machinery, a new shared project or additional session owner.
- Existing authenticated session.fromPath and cookie flushing do not establish restart continuity; verify cookie scope and lifetime without recording values.
- Mandatory verification remains open: native continuation send mapping, authenticated restart continuity, saved-memory nonreference and no memory updates. HTTP success alone does not establish isolation.
- Preserved the accepted specification and integrated corrections into the current design without changing owner decisions.
- Source evidence: executions 16810-16820 and 16822-16831; original design and specification inspection: 16805-16807; document validation: 16841 and 16845.
- Static review only; no authenticated provider experiment, build or implementation acceptance performed. HAR not accessed, printed or attached.
- Initial attempt to record the evaluated findings failed with a PowerShell parser error; corrected and verified in executions 16835-16836.

### 2026-12-14 — Step 3 — PlanReview owner feedback

Execution: exec_54670a74c08a409f86e303a62b220406

- Owner rejected per-chat architecture and approved one optional ChatGPT Account temporaryChat setting in mezhs.yaml, default false.
- Removed proposed Core/API/Web/persistence changes and special mode validation and recovery.
- Owner approved freely changing the setting on an existing connection; retain existing conversation IDs and unavailable-conversation migration.
- Earlier four findings against the rejected architecture are superseded; retain existing generic behavior.
- Source inspection 16858-16866 identifies provider request construction and existing native turn hook as targeted implementation boundaries.
- Retained native continuation mapping and authenticated memory behavior verification gates; project compatibility remains to be verified.

### 2026-12-14 — Step 4 — PlanReview

Execution: exec_8e06f7415fe840fcb9d4df18dc1e024f

- Reviewed revision 9ea464392c0425ca2f8bf98c518b50a48423cefc.
- HIGH: The proposed YAML setting cannot reach IntegrationConnection.GetSetting. ConnectionOptions exposes only existing named settings; IntegrationRegistry.Create explicitly forwards only workspace and defaultModel. Evidence: executions 16889-16891. Minimal correction requires internal configuration plumbing in these two files, without changing public API contracts, Core, Web or persistence. This conflicts with a literal prohibition on all API-project changes and requires scope clarification.
- Confirmed provider-specific request construction and native hook are suitable existing boundaries. Prepare currently synthesizes conversation_mode even when absent from send; temporary mapping must handle that distinction explicitly. Evidence: 16884-16887.
- Existing authenticated conversation windows and unavailable-conversation handling support the simplified architecture. Preserve these mechanisms. Evidence: 16888-16889.
- Existing sample ChatGPT Account configuration includes workspace: Mezhs. Native project compatibility remains an explicit verification gate; do not silently drop it. Evidence: 16890.
- Native continuation send mapping, authenticated operation and memory isolation remain unverified. No HAR accessed or exposed. Static review only.
- Initial attempt to record findings failed with PowerShell syntax error in execution 16892; corrected using compatible syntax.

#### Evaluated findings
- Confirmed HIGH: Add one optional Boolean property to ConnectionOptions and forward it through the existing IntegrationRegistry settings dictionary for ChatGPT Account. Use the existing Boolean configuration reader pattern (16895). Missing or false must preserve regular behavior.
- This requires only internal configuration plumbing, not an API endpoint, DTO, integration contract, persistence change or generic abstraction.
- Discard all findings associated with the rejected per-chat architecture.
- Retain the existing provider verification gates; no additional architecture is justified.

#### Batman architecture review
- No additional architecture findings. Existing IntegrationConnection settings, ChatGPT protocol builders, authenticated browser context and conversation recovery already provide the required boundaries.
- Retain the single provider-specific option and minimal configuration forwarding correction. No new abstractions, persistent state, session management, mode-switch safeguards or generic recovery changes are justified.

### 2026-12-14 — Step 4 — PlanReview owner feedback

Execution: exec_3ef1567428374d679918b16153980c64
- Owner rejected a generic TemporaryChat property and then rejected untyped generic forwarding as undiscoverable.
- Approved typed ConnectionSettings with ChatGptAccountSettings derived from it, declaring Workspace and TemporaryChat; use existing IntegrationAttribute registration metadata to declare SettingsType before constructing the integration.
- Preserve flat YAML, common connection metadata and limits, current workspace projection and validation, and unrelated provider behavior.
- Source evidence 16905-16908: current registration discovery discards attribute metadata; existing IntegrationConnection is a sealed record with string dictionary; workspace is also used by the admission probe and explicitly rejected by unsupported providers. Migrate those callers and fixtures without changing their behavior.
- The owner decision supersedes the earlier recommendation to add TemporaryChat to generic ConnectionOptions.


### 2026-12-14 - Step 5 - PlanReview

Execution: exec_4d8c4b629b844b40b20e5f5312b32152

- Reviewed fdb284da91e6521ff2f022905ed24077b7c0211e against the accepted specification and existing source.
- MEDIUM: Typed settings binding must preserve the existing treatment of unknown YAML connection keys while explicitly rejecting nonblank workspace for registrations without a typed Workspace property. Existing ConnectionOptions reads only named keys; unsupported providers currently reject workspace in their constructors. Ignoring unmatched properties without the separate validation would silently accept an invalid workspace; rejecting all unmatched properties would change existing configuration behavior. Validate workspace before discarding unmatched keys. Evidence: 16939-16942.
- MEDIUM: Preserve the existing configuration reader semantics and update configuration-level tests, not only direct IntegrationConnection fixtures. Existing policy-decoder assertions directly access ConnectionOptions.DefaultModel and Workspace and require its public properties to be virtual and get-only; browser-limits-config checks null defaults, case-sensitive camel-case lookup and snapshot behavior. Evidence: 16939, 16941, 16944-16945.
- Registration metadata and typed binding before construction are appropriate existing boundaries. No new settings dictionary, factory, generic integration hierarchy or mode state is needed.
- Existing project initialization and continuation prepare differ from initial non-project sends; retain the explicit native project compatibility and continuation mapping gates. Evidence: 16943-16944.
- Authenticated operation, restart/recovery and actual memory isolation remain unverified. Static plan review only; no HAR accessed or displayed.


#### Evaluated findings

- Confirmed compatibility clarification, not a new architecture defect: the design already requires unsupported-workspace rejection. Explicitly preserve ignored unknown connection keys and perform the existing normalized workspace validation before filtering provider settings. Reuse the merged Configuration section and declared settings type; do not introduce a second dictionary or a new validation abstraction.
- Confirmed test coverage clarification: migrate policy-decoder assertions for DefaultModel and Workspace to the new typed binding boundary. Retain the existing virtual get-only metadata properties, exact camel-case lookup, limit defaults and captured configuration behavior. Extend existing tests rather than introducing a separate configuration framework.
- Both corrections fit the approved architecture and require no owner decision. No outstanding high-severity design finding identified. Native continuation, project compatibility, authenticated operation and memory isolation remain mandatory verification gates.


#### Batman architecture review

- No additional architecture findings. The existing IntegrationAttribute and IntegrationRegistry are appropriate owners of settings type discovery and construction. Configuration owns YAML binding; providers own their typed settings and provider-specific behavior.
- Common ConnectionSettings requires only DefaultModel. Keep Workspace compatibility validation and projection localized at the configuration/registry boundary; do not introduce a shared workspace interface or another settings representation.
- Existing authenticated browser transport, request construction and conversation recovery remain sufficient. No new lifecycle, persistent mode state, generic retry policy or integration factory is justified.
- The evaluated compatibility and test clarifications are sufficient within the owner-approved scope.
