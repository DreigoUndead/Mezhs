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
