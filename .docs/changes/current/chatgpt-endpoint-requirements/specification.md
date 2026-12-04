# Diagnose and restore ChatGPT account endpoint submission

## What

Identify why the native requirements lookup sometimes fails before ChatGPT account submission. Correct the confirmed cause in the endpoint integration.

## Why

In the failed `cite-ui-support` turn, the conduit endpoint returned a valid token. The next operation found 68 eligible JavaScript assets and no verified native requirements function. The stored error shows where preparation failed. It does not show whether an import failed, an imported module exposed no cache, or the available exports failed recognition.

## Where

- `ChatGptAccountProtocol.SendAsync` owns the ChatGPT turn flow, including typed endpoint calls, response correlation, and reply reads.
- `BrowserHttpExecutor` and the Electron transport own authenticated browser HTTP execution. The session and request-scoped security values stay with that transport.
- `nativeChatRequirementsHeaders` runs the browser-native requirements operation. It is the place to observe the lookup result in the conversation renderer.

## Requirements

- Use endpoints for integration operations. Do not query or drive the DOM.
- Use JavaScript only for an individual operation that needs the browser runtime. Keep provider workflow sequencing in C#.
- Preserve the existing account, conversation, project, attachment, and single-submit guarantees.
- Keep credentials, request and response content, asset URLs, raw exceptions, and security values out of the new diagnostic.
- Establish the failing lookup condition in the conversation renderer before choosing a lookup correction. Keep the candidate acceptance rules during this investigation.

## Risks

- The native function is private and can move between ChatGPT web releases.
- Resource Timing can lose entries. The cached function belongs to its renderer document. Verify a fresh renderer and a warm renderer separately.
- Moving the existing conduit endpoint out of the JavaScript hook needs a request-scoped secret handoff with the current Electron transport. Verify that boundary before changing the endpoint sequence.

## Acceptance criteria

### Evidence gate

- The failed message records which lookup steps succeeded or failed in the same conversation renderer. It distinguishes import failures, missing caches, and missing, rejected, or ambiguous exports without exposing data.
- Match the live observation to a reproducible failure before changing how the resolver selects an export.

### Fix completion

- The reproduced lookup failure succeeds after the correction. A new and a continued turn complete through the ordinary account integration with an isolated authenticated profile.
- C# sequences the conduit endpoint and conversation submission. The JavaScript hook performs only the browser-native requirements operation. The integration send path performs no DOM work.
- A preparation failure submits nothing. A successful turn has one submission. A turn with uncertain delivery has no replay.
- The conduit and security values remain confined to the same turn and browser context.
