# Design

Status: Independent PlanReview #6 passed; owner approved implementation on 2026-12-07. Owner approved Chromium as the design direction and accepted static genuine frontend call-site evidence plus isolated live omission evidence for the Design gate. The authenticated native composer trace remains incomplete. Resource bounds and Linux runtime behavior remain unverified and mandatory development gates. No implementation acceptance or release approval.

Source baseline: main at `15cf6e87ccd152b244c71cf56b6b87787539ce18`. Reconcile the operating branch with main before development. Recheck the affected declarations after reconciliation.

## Structural changes

File: src/Mezhs.Integration.Browser/BrowserHttpExecutor.cs

Add: public Task<BrowserImageDimensions> ReadImageDimensionsAsync(string localPath, string contentType, CancellationToken cancellationToken) // Invoke a local Electron metadata operation through the existing transport before file registration.

Add: public sealed record BrowserImageDimensions(int Width, int Height) // Return only positive image dimensions.

File: electron/main.js

Mod: queueProviderOperation(...) // Dispatch the reserved internal imageDimensions operation to the local helper before resolving a provider context. Reuse the existing operation state, terminal result and AbortSignal. Do not create a second operation queue or use a provider window/session.

Mod: stopProviderOperation(...) // Return notActive for this local operation; do not invoke provider stopGeneration.

Mod: cancelProviderOperation(...) // Abort the local operation through the existing controller. It has no provider context to retire. Keep cancellation and context retirement unchanged for all existing provider operations.

Mod: application startup and shutdown // Remove the global no-sandbox switch. Preserve sandbox: false for existing provider windows and popups. Register the helper's private scheme before app readiness. Dispose the helper on quit. Keep existing provider context and cancellation behavior. Do not enable a global sandbox override or pass --no-sandbox from launch scripts. Verify that the helper renderer is actually sandboxed, not only configured as sandboxed, and that existing provider windows and operations remain functional on Windows and Linux. If the supported deployment cannot start with the sandbox enabled, escalate; do not disable the helper sandbox as a workaround.

File: electron/image-dimensions.js

Add: readImageDimensions({localPath, contentType, signal}) // Use Chromium Image.naturalWidth and naturalHeight with bounded incremental input. Do not implement format-specific header parsing.

Add: disposeImageDimensions() // Close the helper renderer, remove its protocol handler and cancel its active request.

Use a separate in-memory Electron session and hidden renderer with sandbox: true with nodeIntegration disabled, contextIsolation enabled, no preload, no account cookies and no external network. Allow only the fixed local page and the current operation's private image URL. Enforce the network allowlist in the private session and restrict page content with a Content Security Policy. Deny navigation to other pages, popups, downloads and permissions. Do not grant the private scheme privileges that bypass the Content Security Policy. Do not expose a path or arbitrary file request to the renderer. The protocol handler serves only the validated current input file, not a path supplied in a URL.

Serialize requests per Electron host. Wait with cancellation. Use a single private renderer; recreate it after a timeout, cancellation or renderer failure. No image bytes in the C# transport payload, progress or logs. Stream at most 2 MiB of the local file to the renderer, stop when dimensions are obtained, and use a five-second metadata deadline after admission. The 100 MiB upload cap remains unchanged. The 2 MiB metadata cap replaces the existing 256 KiB cap and permits the demonstrated large JPEG metadata case. A cap failure is a local metadata limit, not a provider rejection. Return safe error codes for invalid/unsupported metadata, deadline, input limit or renderer failure. Map filesystem, protocol and renderer exceptions to safe messages before they reach the existing operation error/stack reporting; do not expose local paths or image data. On cancellation or failure, remove the active source, close its file stream and destroy only the helper renderer if necessary. Do not terminate an authenticated window or the shared Electron host.

Do not claim a hard decoded-memory bound from the compressed-byte cap, early naturalWidth availability or renderer isolation. Measure peak and retained memory across the Electron host process tree, not just the helper renderer. Exercise valid high-pixel-count, compressed, malformed, repeated and concurrent inputs in the supported deployment environments. Verify resource consumption and cancellation before the candidate can pass. Measurements alone do not prove a hard bound; document the enforceable limit and its failure behavior. If a safe bound cannot be established, stop and request an owner decision; do not silently add a pixel limit or fall back to full decoding. A 32 million pixel candidate limit was explored but is not selected: it adds a restriction not justified by provider evidence and cannot prevent allocation before dimensions are reported.

File: integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountFiles.cs

Rem: using System.Buffers.Binary;

Rem: private static Task<(int? Width, int? Height)> ReadImageDimensions(...) // Remove the format-specific reader.

Mod: UploadAsync(...) // Determine image classification from the existing MIME rule. Request real dimensions only for images, before registration. Validate positive dimensions; retain existing file size, MIME fallback, names, use case, upload, processing checks and output download behavior.

Keep ChatGptUploadedFile width/height fields for pointer mapping. No change to signed binary transfer request/result or the provider's registration and processing endpoints.

File: integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountProtocol.cs

Mod: BuildPayload(...) // Keep width and height in image_asset_pointer; omit both from attachment metadata. Keep all other message fields unchanged.

File: tests/chatgpt-account-protocol-flow.ps1

Mod: FakeTransport.InvokeAsync and TestImageUploadAndDownload(...) // Simulate the typed metadata operation, use real image fixtures, assert dimensions in the pointer only and retain the output-download assertion.

Add: cases for non-image input, mixed input, invalid/missing dimension response, cancellation before registration, and unchanged processing failure behavior. Verify that a metadata failure does not register or upload that image. Verify no dimensions are invented and no silent document fallback occurs.

File: tests/electron-image-dimensions.test.cjs (new)

Add: Electron runtime probe and contract tests // Exercise real Chromium, not an image-parser mock. Use synthetic valid PNG, GIF, JPEG, progressive/large-metadata JPEG, WebP variants, and BMP as a browser recognition test. Verify EXIF orientation behavior and provider acceptance separately. Exercise bounded stream input, invalid metadata, deadline, cancellation while queued and active, repeated requests, concurrent isolation, renderer crash recovery, disallowed URLs, shutdown and subsequent healthy provider operations. Test large compressed and high-pixel-count inputs with measured process-tree memory under controlled limits. Exercise the actual host /invoke, /stop and /cancel paths as well as the helper: metadata cancellation must not call provider stopGeneration, create or retire provider contexts, or interrupt concurrent provider operations; existing provider cancellation tests must remain unchanged in meaning. Test sanitized filesystem errors and blocked external/file URL requests. Use real Windows and Linux Electron 34.5.8 in the existing deployment environment; verify effective helper sandbox status with a runtime diagnostic, no global no-sandbox flag, and existing provider window startup, popup and operation behavior. No new runtime packages or disabled sandbox as a workaround.

File: .docs/specifications/current/integration-runtime.md

Mod: browser transport description // Document the local internal metadata operation and verified behavior only after implementation validation.

## Logical flow

```csharp
var isImage = contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
var dimensions = isImage
    ? await http.ReadImageDimensionsAsync(file.Path, contentType, cancellationToken)
    : null;
// Validate positive dimensions for image input.
cancellationToken.ThrowIfCancellationRequested();
// Existing registration -> signed upload -> processing confirmation.
// Store dimensions with the uploaded file.
// Map dimensions to the image pointer, not attachment metadata.
```

```javascript
// Conceptual flow; implementation must establish the stream and renderer lifecycle.
await acquireMetadataSlot(signal);
try {
  // Validate absolute regular-file path and existing file-size limit.
  // Bind a unique URL to one bounded local stream in the private session.
  // Start deadline; load the image without inserting it into a provider document.
  // Poll naturalWidth and naturalHeight; return positive integers as soon as available.
  // Reject error, timeout, cancellation or invalid result.
} finally {
  // Stop loading and release stream, active URL, deadline and slot.
}
```

The Windows disposable probe established early natural dimensions before complete receipt for a 9,014,202-byte PNG (65,536 bytes delivered) and a 460,854-byte BMP (65,536 bytes delivered). All ten valid fixtures returned correct browser dimensions, including the JPEG with 300,020 bytes of APP2 metadata and the orientation-6 JPEG. It did not establish zero pixel decoding or a universal decoder memory bound. The malformed 12,000 x 12,000 PNG header alone was rejected, which does not establish how a valid high-pixel-count image behaves. Browser recognition is not provider acceptance.

The separate metadata operation adds one internal round trip per image. It preserves pre-registration rejection and the generic signed transfer contract. Putting dimensions in the upload result would save a round trip but register a remote file before validating its dimensions and change transfer semantics. No provider page access, private export call, new dependency, conversion or resizing is needed.

## Change summary

- Affected files: browser HTTP executor, Electron operation routing and local-operation cancellation, new image metadata helper, ChatGPT input-file and payload mapping, tests and runtime documentation.
- Added elements: one typed internal metadata operation, one dimensions result, one isolated Chromium helper and real Electron regression coverage.
- Modified elements: ChatGPT upload orchestration, attachment mapping, local Electron lifecycle, global sandbox switch removal and protocol tests.
- Removed elements: four format-specific C# parsing branches, binary primitives import and duplicate attachment dimensions.
- Unchanged: public integration contracts, all other providers, original uploaded bytes, signed transfers, processing confirmation, provider mutation/no-replay rules, ordinary attachments and output files.
- Mandatory gates: independent PlanReview, Windows and Linux runtime tests, resource/cancellation tests, final isolated live acceptance from specification.md, independent Testing and CodeReview. Docker Linux engine was unavailable during design (14416); no Linux success claimed.
