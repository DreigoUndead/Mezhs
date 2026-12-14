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
