### 2026-12-07 — #3 — Plan Review

Execution: `agent_retry_plan_review`

- Scope Retry to a read-only lookup of the submitted ChatGPT account continuation shown in the report.
- Require reply lineage within the exact provider turn and revalidate the failed Agent target before work starts.
- Defer the retry while the prior worker cleans up. Recover a partially persisted reply by its exact request link and reuse its stored files.
- Name the retry action on the failed message within its execution. Put both IDs in the route.
- Document the Agent Web proxy and ChatGPT conversation read. Tie attachment acknowledgement to the exact failed request and distinguish its saved input files from the recovered reply's output files.
