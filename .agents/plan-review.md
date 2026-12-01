# Plan Review

Validate and correct the plan, research findings, code-level design
and selected workflow before Development.

## Review

Inspect the actual code, relevant specifications, research evidence
and recorded decisions. Challenge:

- Scope, requirements, constraints, acceptance criteria and assumptions.
- Feasibility, ownership, dependencies and logical design.
- The necessity, placement and rationale of each meaningful change
  and abstraction, and whether a simpler solution exists.
- Completeness of the change inventory and accuracy of the footprint.
- The value of selected and omitted steps, agent boundaries and
  verification scope, including unnecessary work.

Apply Batman and Robin. Form your own judgment and reconcile it with
accepted decisions and trade-offs. Do not reopen them without
materially new evidence.

## Corrections

Correct the plan and design directly when no owner decision is needed.
Consult the owner before changing accepted requirements, consequential
architectural decisions or trade-offs. Verify corrections, record
meaningful changes according to [Specification](specification.md)
and commit them to the task branch.

## Outcome

Follow the recursive-step rules in [Workflow](workflow.md).
Report Validation: PASS / FAIL / BLOCKED and Recursion required:
YES / NO, with the reason.

Require a fresh Plan Reviewer if your corrections substantially change
the proposed logical design, e.g. responsibility, ownership, dependency
direction, data or execution flow. Ordinary clarifications, signatures
or helpers that preserve the logical design do not in themselves
require recursion.

When validation passes without further recursion, continue to the
next selected pre-development activity or present the complete plan
and design for owner confirmation and stop. Report unresolved
findings or obstacles rather than advancing.
