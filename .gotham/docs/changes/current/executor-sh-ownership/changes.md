### 2026-12-21 - PlanReview #3 - PlanReview
Execution: exec_72af69552b2d44c2b838d4a70fc1dc96
- Require atomic and idempotent SQLite schema migration to prevent concurrent initialization races.
- Require bounded database operations while preserving heartbeat and deadline supervision.
- Preserve public Executor APIs and raw retrieval semantics while using lightweight polling and terminal delivery projections.
- Preserve historical explicit restart of Dead executions; block new restart admission and pending handoff after confirmed unhandled termination uncertainty.
- Require processing-worker containment after owner loss without introducing a global watchdog.
- Preserve intentional detached descendants and existing self-restart behavior.
- Require deterministic verification of migration races, storage contention, worker containment, restart admission and natural completion races.

### 2026-12-21 - PlanReview #3 - Owner
Execution: exec_99d18e04401346aeba910f8cccd78b18
- Rejected a separate ExecuteShell API; use a typed ShellOptions overload on the existing Execute admission path to preserve the standalone API and avoid a second admission surface.
