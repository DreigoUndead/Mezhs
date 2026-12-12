### 2026-12-07 — #3 — Plan Review

Execution: `agent_retry_plan_review`

- Scope Retry to a read-only lookup of the submitted ChatGPT account continuation shown in the report.
- Require reply lineage within the exact provider turn and revalidate the failed Agent target before work starts.
- Defer the retry while the prior worker cleans up. Recover a partially persisted reply by its exact request link and reuse its stored files.
- Name the retry action on the failed message within its execution. Put both IDs in the route.
- Document the Agent Web proxy and ChatGPT conversation read. Tie attachment acknowledgement to the exact failed request and distinguish its saved input files from the recovered reply's output files.
- Batman review found duplicate state in the proposed provider acknowledgement and continuation tracking. Record the provider conversation only on the recoverable failure, and reuse ChatGPT's existing request ID and Core's reply links.

### 2026-12-07 — #4 — Development

Execution: `agent-model-turn-retry`

- Keep retry eligibility separate from chat deletion. Query terminal Executor evidence for the exact parent execution and trigger message through a read-only result.
- Exclude legacy turns with conversation restoration activity. The prior successful provider conversation can be different after restoration.

### 2026-12-07 — #6 — Code Review

Execution: `agent_retry_code_review`

- Match reply text and files within the same provider turn. Require successful final completion for Agent Retry.
- Keep a queued retry ahead of later work for its chat while the prior worker finishes cleanup.
- Save the successor's link to the recovered request before queueing it. Use the saved successor when the Agent restarts before clearing the retry target.
