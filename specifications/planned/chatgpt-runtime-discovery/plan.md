# Restore ChatGPT runtime discovery for nested assets

ID: chatgpt-runtime-discovery
Branch: fix/chatgpt-runtime-discovery
Level: High-risk

## What

Restore recognition of observed same-origin ChatGPT CDN JavaScript in nested paths. Keep the existing flat asset rule and allow nested paths only when every path component has the expected asset-name characters. Use the existing native provider and submission flow.

## Why

Three fresh signed-in Electron renderers each reported 71 nested CDN JavaScript assets and zero assets accepted by the flat discovery rule. The failing deployed build had the current rule. Its request stopped before the conversation POST.

## Acceptance criteria

- [x] The discovery filter accepts normal nested ChatGPT JavaScript asset paths and preserves existing flat discovery.
- [x] The nested rule rejects off-origin URLs, traversal, encoded path separators, empty path components, and non-JavaScript resources.
- [x] A mocked nested runtime can complete the existing preparation flow. With only rejected candidates, the flow remains closed and issues no request.

## How

Update the renderer's existing CDN asset URL filter. Keep the literal HTTPS origin and CDN path prefix. Require ordinary path components in the nested case. Add regression cases to the existing renderer tests.

## Steps

1. **Plan Review** checks the observed cause, the proposed URL boundary, and verification.
2. **Development** implements and runs the existing regression suite.
3. **Code Review** independently checks the patch and results.
4. **Testing** independently verifies the changed behavior and records live verification limits.

## Verification

Run the ChatGPT native requirements and account transport tests plus related Electron browser tests. Build the ChatGPT integration as an embedded-resource check. A live conversation send requires an isolated authenticated profile.

## Changes

- Confirmed the signed-in renderer's nested asset layout in a read-only probe. The probe did not send a conversation request.

### 2026-11-30 — Repair and development verification

Independent Plan Review passed. The added nested candidate rule pins the same HTTPS origin and asset prefix and accepts ordinary path components. The original flat branch remains. A nested runtime fixture reproduced the original error before the correction and completed native preparation after it. The negative fixture verified no import or preparation call for rejected candidates. All 134 related Node tests passed, the ChatGPT integration built with zero warnings and errors, and git diff --check passed. The signed-in probe established the cause. The repaired build has not yet been used for a live conversation send.

### 2026-11-30 — Independent review and live filter verification

Independent Code Review passed at a25e4487. Independent Testing reran all 134 related Node tests, built the integration, and verified the embedded browser module byte for byte. Across three new signed-in Electron renderers, the old filter accepted zero assets. The repaired filter accepted all 51 nested CDN scripts at initial load and all 71 after two seconds in every renderer. Verification exercised the repaired URL filter on the live page. End-to-end conversation submission and deployment are pending.
