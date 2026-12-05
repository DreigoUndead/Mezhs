### 2026-12-05 — Design — Design

Execution: exec_4af66828fe214fcebcd5252817382b39

- Inspected the provider, persistence, projection, parser and frontend paths. Used the semantic CodeGraph to confirm the call relationships.
- Added a code-level design for selected-turn source evidence, generic JSON data transport, existing SQLite persistence, registered Cite parameter resolution and shared UI rendering.
- Confirmed that stream and recovery paths use the same reply constructor. Live verification must still prove that a complete provider stream contains the same source evidence as recovery. If it does not, stop and escalate. Do not add a provider request.
- No production code changed. The existing `instructions.yaml` working-tree modification was not included or changed.

### 2026-12-05 — PlanReview — PlanReview

Execution: exec_dfa849f1eb4348e29505f09708c432a6

- Owner confirmed optional metadata in existing storage and one registered delegate for Cite resolution.
- Corrected native reference format and selected-turn evidence scope.
- Removed the separate provider extractor method.
- Preserve existing stream and recovery behavior.
- Require independent review of the revised design.

### 2026-12-05 - 4 - PlanReview

Execution: exec_ba9efc9b53b741ebaf712b2d50953277

- Clarified the source collection boundary to exclude descendants of the selected reply.
- Specified literal array admission and per-reference validation limits.
- Clarified message data lifetime and parser isolation.
- Corrected the parity test design to use successful equivalent replies and separate recovery-only tool evidence. The existing failure-path tests remain unchanged.
- Preserved the accepted architecture and production file inventory. No production code changed.

### 2026-12-05 - Owner correction

Execution: exec_175d0b1632c64bf19fb155b9a29dac1e

- Owner rejected server-side Cite resolution and requested raw provider metadata in TSX with minimal shared changes.
- Preserve native search_result_groups without a normalized sources schema.
- Forward opaque Data through existing message contracts and both Web hosts.
- Resolve citations in the existing Cite component using message-scoped React context.
- Remove the planned ParameterHandler abstraction and server-side resolver. Keep the existing parser and command dispatch independent of message data.
- The revised design requires independent PlanReview. No production code changed.
