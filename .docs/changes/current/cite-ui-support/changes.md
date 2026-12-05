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
