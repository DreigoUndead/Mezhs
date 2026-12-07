# Changes

### 2026-12-07 — #3 — Design

Execution: exec_85f5eaeb89734f808332230724a1713f

- Owner accepted option A: use static genuine ChatGPT frontend call-site analysis and controlled isolated live omission evidence for the Design gate; do not require another authenticated native composer trace before PlanReview.
- Keep Linux, resource bounds, cancellation, final candidate live acceptance and independent review requirements unchanged.

### 2026-12-07 — #4 — PlanReview

Execution: exec_45dac9ca58dd43b1900d00de3681f443

- Dispatch local metadata operations before provider context resolution. Reuse operation state and cancellation without provider stop or context retirement. Preserve all existing provider operation behavior.
- Specify private-session network allowlist, page content policy, safe error mapping, and tests through real host cancellation endpoints.
- Require enforceable resource limits and process-tree measurements; measurements alone do not prove a hard bound. Keep all existing mandatory gates.

### 2026-12-07 — #5 — PlanReview

Execution: exec_5aba141bdb4d4022a2cf9bcff81cc53f

- Owner accepted option A: remove the global no-sandbox switch; retain sandbox: false for existing provider windows and popups; enable and verify the metadata renderer sandbox. Verify deployment compatibility on Windows and Linux. Do not weaken the sandbox or waive other gates.

### 2026-12-07 — #6 — PlanReview

Execution: exec_b0eaa943f11e4938af1978d85d326aa2

- Owner approved the reviewed design and progression to Development #7. All resource, Linux, sandbox, cancellation, reconciliation and independent validation gates remain mandatory.

### 2026-12-07 — #7 — Development

Execution: exec_4026a9fd6f1b4f13aca8d4ed98c3aafc

- Owner accepted option A: replace the hard decoded-memory-bound requirement with the effective renderer sandbox, serialized execution, 2 MiB metadata input limit and five-second deadline.
- Keep process-tree resource measurements and mandatory Linux verification. Do not claim a hard decoded-memory bound.

### 2026-12-07 — #7 — Development

Execution: exec_39dcec48e0624ff0881e51f1f78f72e9

- Owner deferred Linux runtime verification and deployment compatibility to a separate Linux deployment task. Linux verification is not a gate for the current task.
- Keep Linux compatibility as a design objective. Do not claim verified Linux support or weaken the renderer sandbox.
- Continue remaining Windows verification and independent acceptance.
