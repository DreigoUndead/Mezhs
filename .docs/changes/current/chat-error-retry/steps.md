### #1 — Plan

Execution: `chat-error-retry-plan`

Carried forward the existing specification. Started the planning branch from `05d43481` to keep the planning review free of application changes. The earlier candidate remains at `3951f749` on `chat-error-retry`.

### #2 — Design

Execution: `chat-error-retry-plan`

Traced the two chat message renderers and the Core replay service. Prepared a shared disclosure design with inline retry where the host supports replay. The design is ready for Plan Review.

### #3 — Plan Review

Execution: `chat_error_plan_review`

Independent review of `a8978d58` confirmed the existing replay service preserves the request fields and that the conversation lock blocks repeat clicks while pending. Added an explicit attachment check to the verification plan. Owner approval of the design and Core Web Retry scope is pending.

Automatic approval review blocked publication of the planning branch because authorization for the remote destination was not established. The review used the local planning commit.

### #4 — Plan Review

Execution: `chat-error-retry-plan`

Revised the specification and design after owner feedback. Independent review of `38116303` confirmed that the separate controls preserve existing warning behavior and that Core replay reuses the original request fields and pending lock. Owner approval of the revised design and Core Web Retry scope is pending.

The owner approved the revised design at planning revision `84fc4cae`.

### #5 — Development

Execution: `chat-error-retry`

Preserved the pre-approval candidate `3951f749` as a parent commit. Its build, browser, and Core API results remain recorded in that revision.

Added separate error and warning controls and connected them to the chat message renderers. The host still determines replay eligibility and calls the existing endpoint. Reviewed the code for duplicated responsibilities and error handling.

- Core Web and Agent Web passed TypeScript and production Vite builds.
- Chromium and model mismatch tests passed. The browser test covered the separate boxes, long error summary, expansion, duplicate-click protection, and draft preservation.
- The Core API smoke test passed with the deterministic integration. Replay preserved the original prompt, connection, model, and attachment ID and created a new request linked to the original.
