### 2026-12-06 — #4 — Plan Review

Execution: `chat-error-retry-plan`

- The owner requested separate error and warning box controls. Add one reusable control for each in the shared web library.
- The owner left the choice of retry endpoint open. Use the existing Core replay endpoint because it carries forward the original request fields and creates a linked request.
