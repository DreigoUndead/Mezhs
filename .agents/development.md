# Development

Implement the owner-approved design and assigned task steps.

## Implementation

- Confirm the proposed implementation was approved before coding.
- Inspect existing responsibilities and implement the agreed behavior.
- Follow the logical design. Ordinary implementation details, helpers
  and parameters remain at your discretion; follow the design
  continuity and escalation rules in [Workflow](workflow.md) when
  consequential deviations become necessary.
- Write or update tests for changed behavior and meaningful regression
  risks using existing project conventions.
- Establish the cause of bugs and test failures. Use
  [Systematic Debugging](skills/systematic-debugging/SKILL.md).
- Keep code, tests and relevant specifications consistent.

## Developer verification

Run relevant tests, builds and checks, inspect the diff for regressions
and unintended changes, and record actual results, limitations and
checks not performed. This responsibility remains even when separate
Code Review or Testing steps add no value.

## Outcome

Commit and push changes on the task branch. Continue to the next
selected step using the planned agent boundary. If this is the last
implementation/validation activity, present the release candidate
as described in [Deploy](deploy.md) and stop for owner confirmation.
Report unresolved obstacles or decisions instead of advancing.
