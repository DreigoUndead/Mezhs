# Design

Status: Owner-approved evidence-gathering design. The final repair design depends on an observed failure.

## Structural changes

File: `integrations/Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js`

- Mod: `nativeChatRequirementsHeaders` // Report bounded counts from the existing lookup: candidate URLs, import success and failure, available caches, rejected exports, and ambiguous semantic matches. Use Resource Timing and the existing per-document function cache. Keep the same origin and import allowlist.
- Rem: Reads of `document.scripts` and `document.readyState` in the resolver and its diagnostic // The owner requires a browser operation without DOM access. The failed run already had 68 candidate asset URLs and reported no CDN script tags.
- Mod: `nativeAccountTurnHeaders` failure handling // Carry the fixed categories and numeric counts through the existing pre-submission error. Retain the current failure classification. Use no new persistence or retry mechanism.

File: `tests/chatgpt-rspack-signature.test.js`

- Mod: Native resolver fixtures // Distinguish an import error, an imported module without a cache, an unrecognized export, and ambiguous exports. Exercise success, fresh-document failure, and reuse of the verified function. Verify that the resolver works without a `document` object.

File: `tests/chatgpt-account-api.test.js`

- Mod: Native preparation failure case // Verify that the failed lookup reports the bounded diagnostic and issues zero conversation POSTs. Keep the existing single-POST success case.

## Logical flow

```text
Run the existing native lookup in the conversation renderer.
Record the result of each observed step as a count.
If the lookup fails, return the fixed category and counts in the existing error.
Compare the failing observation with a successful isolated turn.
Use that evidence to design the smallest lookup correction.
```

## Change summary

- Affected files: One provider JavaScript file and two test files for this diagnostic step.
- Added elements: Fixed numeric observations in the existing failed-turn record.
- Modified elements: Native resolver diagnostics and their fixtures.
- Removed elements: DOM reads in the resolver.

## Work required after the evidence gate

1. Reproduce the observed failure. Specify a correction for that failure and test the same case before and after the change.
2. Move the conduit call and send sequence under the C# account protocol. Use the existing transport to confine the conduit and security values to the turn and browser context. Verify how the transport can preserve this guarantee before selecting an interface. The browser hook performs the browser-native requirements operation.
3. Use an isolated authenticated profile to verify that the normal endpoint flow sends a new turn and a follow-up exactly once and receives both replies.

The current native hook combines the ordinary conduit endpoint and the browser-native operation. A diagnostic-only change leaves that sequence in place. If the required native function is unavailable in the authenticated renderer, establish that finding and return to owner review before selecting a different endpoint.
