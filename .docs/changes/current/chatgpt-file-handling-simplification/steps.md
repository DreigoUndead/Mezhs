# Steps

### #1 — Plan

Execution: exec_9bbd26ed20e547e39228c044b21ba99f

Created a new task branch from main at `131a9281dd7c62e56759e06d6c740d96c576b7b9`. Inspected current and pending-release file handling, the integration contracts, historical protocol task, and isolation requirements. Confirmed local PNG, GIF, JPEG and WebP dimension parsing, image rejection on missing dimensions, and two message payload dimension locations. Upload registration and processing requests do not send dimensions. The provider requirement remains unproven.

Recorded scope, evidence requirements, risks and acceptance criteria in specification.md. No production changes or live tests in Plan. The separate endpoint-driven task remains untouched; reconcile its release before implementation. The initial local directory probe failed because .agent was absent; connected Git reads and writes were used instead.

Next: Design #2. Investigate actual provider behavior in isolation before recommending a design; do not treat current request shape as proof of mandatory fields.

### #2 — Design (in progress; live access decision required)

Execution: exec_e18a6973f7d24653bcf79aa85f32610e

Read Gotham Design, Design document, RoleSwitch and Escalate procedures, project overrides and task specification. Connected Git confirmed main is still `131a9281dd7c62e56759e06d6c740d96c576b7b9`.

Source findings on the task base:
- `ChatGptAccountFiles.cs:11–12, 27–38, 40–83`: uploaded file record carries nullable dimensions. Upload uses the supplied MIME type or octet-stream fallback; MIME prefix selects multimodal versus my_files and indexing behavior. The local parser reads at most 256 KiB and rejects missing/nonpositive image dimensions before registration. Registration and processing send no dimensions. The registration response is used for file ID, transfer URL, strategy and headers; the processing verifier requires matching file ID and explicit completion, not dimensions. This does not establish whether the provider returns dimensions.
- `ChatGptAccountProtocol.cs`, BuildPayload: both image_asset_pointer and attachment metadata receive dimensions. Images select multimodal_text. Preserve file identity, name, size, MIME, pointer and image classification until evidence justifies a change.
- `tests/chatgpt-account-protocol-flow.ps1:334–360`: existing fake-host image test uses a 24-byte synthetic header (not a decodable PNG); asserts pointer, transfers and output artifact, not real image understanding or exact dimensions. Fake processing success has only event and file ID. Neither proves upstream requirements.
- Historical account protocol evidence verifies ordinary text attachment and generated artifact retrieval, not dimension omission.

Research plan: use a disposable isolated test instance and genuine native browser upload of a synthetic image with a unique visual marker not in the filename or prompt. Capture only allowlisted metadata (field names, statuses, dimensions, matching-file indicator) for registration, processing and the persisted submitted user message. Compare the unchanged semantic submission against a fresh equivalent submission with both width/height pairs absent (not null). If that fails with a confirmed response, vary the two locations independently, use fresh message IDs and do not replay uncertain turns. Check exact visual marker, persisted multimodal content and provider rejection stage. If omission succeeds, remove the local parser, pre-upload dimension rejection, record fields and both payload dimension pairs; otherwise evaluate verified provider-supplied dimensions or escalate. This is a conditional research direction, not an approved design or production change.

Local credential inspection (14307–14308): ignored export access-token expiration 2026-08-04T21:24:58Z and browser-session expiration 2026-10-29T15:40:44Z are past. No currently authorized dedicated inactive test profile was established. Existing owner profile must not be opened or cloned without fresh authorization under the credential procedure. Initial local directory probe used the nonexistent .agent path; corrected to branch-specific connected Git inspection. Temporary directory enumeration was overly broad and truncated; directory names do not establish authorization or session validity. No tokens were displayed, no live request submitted, no production files modified.

Status: Design not complete. Obtain authorization for a fresh one-use isolated VSS clone or dedicated test sign-in/profile; then perform the research before selecting the design. Do not hand off to PlanReview or waive mandatory evidence.
