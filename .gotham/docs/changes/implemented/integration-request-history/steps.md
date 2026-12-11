# Steps

### #1 — Plan

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

Define the outbound request history scope and reuse Core messages, connections, and the Agent Web history layout. Base the task branch on `386f0af3`.

### #2 — Design

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

Trace the browser dispatch, operation polling, persisted messages, and Agent Web history. Record HTTP observations at provider fetch and store one row per request.

### #3 — Plan Review

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

Independent review confirmed the need for durable correlation, distinct HTTP and validation results, connection and turn scoping, and explicit handling of interruption. Apply these corrections in the design. Await owner approval before development.

### #4 — Plan Review correction

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

The owner rejected the call-site capture boundary. Replace it with mandatory session observation. Verify the transport boundaries with Electron `34.5.8` and direct C# loopback probes. Record the original review miss. The independent re-review confirmed the corrections and cleared the design for owner approval.

### #5 — Development

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

Record owner approval of `42eec2c2`. Implement mandatory browser and direct capture, provider verification, durable history, ChatGPT prepare diagnostics, and the Agent Web view. Apply the Joker check and add focused regressions.

### #6 — Testing

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

Run the Agent API and Web builds, Node and Chromium tests, account and typed protocol fixtures, and isolated Core and Electron history probe. The loopback application checks passed. Authenticated live ChatGPT verification remains open.

### #7 — Code Review

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

The independent review found a packaging gate gap, a typed contract fixture mismatch, missing Grok turn correlation, blocking history writes, and direct metadata normalization issues. Correct these issues and repeat the affected tests before independent re-review.

The final independent re-review confirmed the corrections. The signed-in provider check remains open before release review.

### #8 — Code Review corrections

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

The owner approved fixes for three confirmed findings. Add the browser module type, preserve `invalid_utf8` in Electron, and use endpoint-owned templates for direct HTTP history. The Agent API Release build, Grok typecheck and architecture check, 154 Node tests, typed integration probe, and isolated Electron-to-Core probe passed. Hand off the correction to independent Code Review.

### #9 — Independent Code Review

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

Independent review of `1b741b64` cleared all three findings. The reviewer reran Grok typechecking, 14 focused Node tests, and the isolated request-history probe. Signed-in ChatGPT delivery and owner release approval are open for the overall task.

### #10 — Finalize

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

The owner approved a minor release with signed-in ChatGPT first-turn and continuation verification outstanding. Archive the approved task and integrate the release with version 0.16.0. Record the verification exception in the release notes.

The integrated release passed the Agent API and both Web builds, 154 Node tests, Grok typechecking, three Chromium checks, the typed integration probe, and the isolated Electron-to-Core probe.

### #11 — Reflection

Execution: `01a2370d-d948-7a30-9acd-139142f805bf`

Published `v0.16.0` at `57322993`. Recorded improvements for review coverage, signed-in test preparation, and distinguishing publication from deployment.
