Add file attachment support through drag and drop and clipboard paste to the MEŽS UI, Agent UI and Web UI.

Users must be able to attach files by dropping them onto the composer, paste clipboard images, inspect pending attachments and remove them before submission.

Preserve the existing file picker and supported file types.

## Why

Provide a natural attachment workflow for screenshots, images and documents without requiring users to open the file picker.

All three interfaces must provide consistent attachment behavior.

## Where

Inspect the existing chat composers, file picker, upload pipeline, provider integration and Agent execution submission. Identify the actual components and contracts before implementation.

Extend established upload behavior and verify how uploaded file identifiers reach messages and Agent executions.

## Documentation

Review the existing chat composer, file handling, provider integration and Agent execution architecture. Reuse existing upload contracts and persistence mechanisms where applicable.

## Requirements

1. Support drag and drop of files onto each applicable chat composer.
2. Support pasting clipboard images into each applicable composer.
3. Preserve ordinary text paste behavior.
4. Support multiple pending attachments where existing upload contracts permit.
5. Display attachment names, previews where applicable, upload progress and errors.
6. Allow removal of pending attachments.
7. Prevent submission while required uploads are in progress.
8. Include attachment identifiers in submitted messages and Agent executions.
9. Respect provider-specific attachment capabilities.
10. Preserve file picker behavior, drafts and message submission.
11. Keep behavior consistent across UI, Agent and Web.
12. Release temporary preview resources when attachments are removed or cleared.

## Risks

- Composer implementations may have different upload capabilities.
- Agent execution submission may require additional attachment transport.
- Clipboard handling must not interfere with ordinary text paste.
- Drag and drop must not trigger browser navigation or lose the draft.
- Asynchronous uploads must not cause duplicate submissions or orphaned attachments.
- Provider-specific restrictions must remain effective.

## Acceptance criteria

1. Files can be dropped onto the composer and attached successfully in all three interfaces.
2. Clipboard images can be pasted and attached successfully in all three interfaces.
3. Ordinary text paste continues to work.
4. Multiple attachments can be handled without losing previously selected files.
5. Pending attachment previews, names and upload errors are displayed correctly.
6. Attachments can be removed before submission.
7. Submitted messages and Agent executions contain the correct attachment references.
8. Existing file picker upload functionality continues to work.
9. Existing drafts and message submission behavior remain intact.
10. Automated regression tests cover drag and drop, clipboard paste, upload lifecycle and submission.
11. Release builds and relevant UI and integration tests pass.
