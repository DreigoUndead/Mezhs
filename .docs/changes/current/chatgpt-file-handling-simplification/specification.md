# ChatGPT file handling simplification

## What

Investigate and simplify ChatGPT Account input-file handling. Remove format-specific image header parsing and local format restrictions when evidence shows that they are not necessary. Determine if the provider can supply or derive image dimensions after upload, or requires the client to send them with a conversation message. Preserve ordinary attachments and multimodal image understanding.

## Why

The current client reads up to 256 KiB from each image before upload and parses PNG, GIF, JPEG and WebP headers. It rejects images if this parser cannot find positive dimensions. This is a local format restriction, not evidence of a provider restriction. It adds provider code and can reject files that the provider could process.

## Where

- Base: main at `131a9281dd7c62e56759e06d6c740d96c576b7b9`.
- `integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountFiles.cs`: file registration, binary upload, processing confirmation, uploaded-file metadata and download resolution. `ReadImageDimensions` implements the format-specific checks.
- `ChatGptAccountProtocol.cs` in the same directory: maps uploaded files to message attachment metadata and, for images, `image_asset_pointer` parts in `multimodal_text`. The current mapper includes width and height in image pointers and image attachment metadata.
- On the base, file registration and processing requests send MIME type and use case, but do not send dimensions. The current processing verifier only establishes completion; it does not extract dimensions. This is source evidence, not proof that dimensions are optional in a submitted message.
- Related contracts: [integration architecture](../../../architecture/integrations.md), [integration runtime](../../../specifications/current/integration-runtime.md), [ChatGPT diagnostics](../../../reference/chatgpt-private-api-debugging.md), [isolated instance](../../../routine/isolated-instance.md), [credentials](../../../routine/credentials.md).
- The separate owner-approved `endpoint-driven-account-integrations` branch at observed revision `de79559f182e38a6eb60753eb2c5796ec36f237c` still has the same dimension dependency. Its pending release changes endpoint ownership and protocol code. It is not the base of this task and must not be modified by this task.

## Requirements

- Determine which file metadata is necessary for registration, upload processing and message submission. Distinguish provider requirements from current client assumptions.
- Inspect genuine browser behavior and bounded provider response metadata. Compare it with the current implementation. Establish whether the upload or processing response, or another necessary existing response, contains trustworthy dimensions. For the Design gate, the owner accepts static analysis of genuine frontend call sites plus controlled isolated live submission evidence in place of another authenticated native composer trace. Record the incomplete trace and evidence limits. All final candidate live acceptance tests remain mandatory.
- Use controlled, isolated live evidence to determine whether width and height can be omitted from image pointer parts and attachment metadata. Compare known-good submissions with otherwise equivalent dimension-omission variants. If necessary, distinguish the two dimension locations independently. Check actual visual understanding and persisted conversation content, not HTTP success alone.
- Prefer eliminating local image format parsing. If dimensions are required for message submission, prefer verified provider-supplied values if available without disproportionate complexity. If neither omission nor provider metadata works, document the evidence and propose the smallest justified solution for owner review. Do not invent dimensions or silently send images as ordinary documents.
- Retain MIME type and image/document classification only where required for correct provider behavior. Preserve supplied names, sizes, file references and existing unknown-MIME fallback where applicable. Remove unnecessary restrictions; do not promise provider support for every file format.
- Preserve upload processing validation, cancellation, limits, signed-transfer security, credential isolation and no replay after uncertain submission. Keep ordinary attachment and output file behavior intact. No changes to unrelated providers, public contracts, session ownership or transport security.
- Use approved isolated testing and credential routines. Use synthetic non-sensitive fixtures. Do not log or commit tokens, signed URLs, raw sensitive requests or credential data. No production implementation before approved requirements and design. Any exploratory variation must be disposable, isolated and not shipped.
- Reconcile with the endpoint-driven release when it reaches main, before implementing against or validating the final candidate. Confirm the new main baseline and reassess affected mappings and tests. Do not merge or publish the other task, or overwrite its accepted decisions.

## Risks

- The private provider protocol may require dimensions in one or both message locations, even though upload requests omit them.
- A successful upload or text reply does not demonstrate that the model received the image correctly.
- Removing the client rejection can expose real upstream format limits; separate provider rejection from local parsing rejection.
- Existing mocks may assert the current payload rather than the actual upstream requirement. Native behavior may change between tests.
- The pending endpoint release may change affected files. Avoid conflicting edits and verify against the integrated revision.
- Authenticated test access or provider availability may block decisive evidence. Record the blocker; do not infer success or waive required verification.

## Acceptance criteria

- Record the current parser and all consumers of its output, with source references. Explain why the current code handles file types and dimensions.
- Record sanitized live evidence of registration, processing and message behavior. Establish which dimension fields are necessary, optional or provider-derived, or explicitly report inconclusive results and obtain an owner decision before choosing a fallback.
- Approved implementation removes unnecessary format-specific parsing and restrictions, with a before/after source inventory. Any retained format-specific behavior has a documented demonstrated need.
- Relevant automated tests verify payload mapping, ordinary files, image parts, processing failures, cancellation and existing security boundaries. Do not replace meaningful checks with weaker assertions.
- Independent live testing on the final candidate verifies ordinary attachment content, mixed text/file/image input, known visual content for previously supported image formats, at least one case previously limited by local parsing where the provider supports it, a continued conversation, and existing output-file retrieval. Compare controls and report provider rejection separately. A failed or inconclusive mandatory test blocks completion unless explicitly resolved by the owner.
- Build and applicable integration tests pass. Relevant documentation describes verified behavior, not hypothetical provider guarantees.
- Independent plan review precedes implementation. Independent Testing and CodeReview precede Finalize. Main remains release-only; obtain explicit owner approval before integration and release.
