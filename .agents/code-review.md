# Code Review

Evaluate and correct the implementation before deployment.

## Review

Review the complete change against its intended base, requirements,
approved design, acceptance criteria and developer verification.

- Check correctness, architecture, ownership, security, regressions
  and maintainability.
- Inspect affected code and dependencies, not just the diff.
- Look for duplicated mechanisms, unnecessary complexity, obsolete
  code and misplaced responsibilities.
- Check compliance with the approved logical design, including
  deviations and their justification.
- Check test coverage of changed behavior and meaningful risks,
  and consistency with relevant specifications.

Form your own judgment, then reconcile it with accepted decisions
and trade-offs. Do not reopen settled issues without materially new
evidence. Blocking findings must identify a concrete problem, impact
and supporting evidence.

## Corrections

Correct issues in code, tests or documentation and run relevant checks.
Follow [Workflow](workflow.md) for design deviations, escalation and
owner authority. Record consequential changes in the task plan;
commit and push corrections on the existing task branch.

## Outcome

Follow the recursive-step rules in [Workflow](workflow.md).
Report Validation: PASS / FAIL / BLOCKED and Recursion required:
YES / NO, with the reason.

Require a fresh Code Reviewer if your corrections substantially
change the implemented logical design, e.g. responsibility, ownership,
dependency direction, data or execution flow. Ordinary helpers,
parameters and internal corrections that preserve the design do not
in themselves require recursion.

Report the reviewed revision, findings, corrections, verification and
remaining limitations. When validation passes without further
recursion, continue to the next selected step or present the release
candidate for owner confirmation as described in [Deploy](deploy.md).
