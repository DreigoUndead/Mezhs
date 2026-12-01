# Development Workflow

This workflow defines the available activities. It does not require a
separate step or agent for each activity.

## Starting work

Read and apply [Batman](batman.md) and [Robin](robin.md) throughout.
For a new development request, start with [Plan](plan.md).
For a handoff, read the assigned role instructions, task plan or
description, design and relevant decisions.

## Steps

Follow the steps in the task plan in the order below.
Combine or omit separate steps when justified.
Satisfy their underlying responsibilities.
Honor previously agreed task-specific validation requirements.

| Step | Type | Purpose |
| --- | --- | --- |
| [Plan](plan.md) | Initial | Establish scope and select the workflow. |
| [Research & Design](research-design.md) | Initial | Resolve unknowns and propose a justified code-level design. |
| [Plan Review](plan-review.md) | Recursive | Validate and correct the plan and design. |
| **Owner confirmation** | Gate | Authorize Development. |
| [Development](development.md) | Initial | Implement the approved design. |
| [Code Review](code-review.md) | Recursive | Validate and correct the implementation. |
| [Testing](testing.md) | Recursive | Verify behavior and correct failures. |
| **Owner confirmation** | Gate | Authorize Deploy. |
| [Deploy](deploy.md) | Final | Release the approved implementation. |
| [Workflow Reflection](reflection.md) | Final | Evaluate execution efficiency after successful Deploy. |

Initial steps produce a deliverable. Recursive steps validate and
correct a deliverable. Repeat recursive steps according to the rules
below. Final steps complete the task.

Reflection may be brief.

## Execution

Only one agent or chat may actively work on a task at a time.
Follow planned agent boundaries. A role name alone does not require
a fresh agent.

Before advancing:

- Complete the current step's deliverable.
- Record relevant evidence, limitations and decisions.
- Commit changes on the task branch.
- Push relevant artifacts before a fresh handoff or owner confirmation.

Use [Next Role Prompt](next-role-prompt.md) for fresh handoffs.
If an obstacle or unresolved decision prevents progress, report it.
Follow [Specification](specification.md) for task records.

## Confirmation gates

The agent completing the last selected activity before each gate
presents the candidate to the owner. Stop for explicit confirmation.
Neither gate requires a separate agent.

- Before Development: present the plan and justified code-level design.
  Include the affected file and location even for a trivial change.
  You may prepare planning artifacts and run research experiments before
  approval. Do not start production implementation before approval.
- Before Deploy: present the completed implementation.
  Use the release candidate information in [Deploy](deploy.md).

Approval of one gate does not authorize the other.
If a consequential change affects an approved candidate, obtain renewed
confirmation. If owner feedback materially invalidates a completed
validation, reassess which validation needs repeating. Follow the
escalation rules.

## Recursive steps

Validate, correct and verify. Form your own judgment before comparing
it with accepted decisions and trade-offs. Identify the problem,
impact and supporting evidence for each finding.

Investigate causes and related occurrences. Correct related defects
together. Do not expand the task into speculative work.

On repetition, independently verify the previous iteration's
corrections and check for regressions. Then complete the normal scope.

Report the reviewed revision, findings, corrections, verification and
limitations. Report two separate judgments and explain each:

- Validation: PASS / FAIL / BLOCKED.
- Recursion required: YES / NO.

PASS: Validation is complete and no blocking findings remain.
FAIL: Unresolved validation failures remain.
BLOCKED: An obstacle or owner decision prevents completion.

Evaluate acceptance criteria relevant to the current step.
Record unmet and unverified criteria.
Never report PASS for required verification that you did not perform.

Require recursion only when corrections warrant fresh validation:

- **Plan Review:** Substantial changes to the proposed logical design,
  or substantial changes to requirements, verification or workflow that
  invalidate the prior assessment.
- **Code Review:** Require recursion when a correction meets one or
  more of these conditions:
  - Substantially changes the implemented logical design.
  - Substantially changes behavior or guarantees.
  - Introduces meaningful security or regression risks.
  - Invalidates significant previous verification.
  - Requires independent judgment that the current verification cannot provide.
- **Testing:** Meaningful remaining risk of incorrect behavior or
  regressions from the corrections. Consider verification evidence.
  Do not require recursion when the risk is negligible.

Logical design includes ownership, responsibilities, dependency
direction, data and execution flow. Ordinary helpers, parameters and
clarifications do not themselves trigger recursion. Do not use line
count or number of findings to determine whether a change is substantial.

If recursion is required, hand off the corrected candidate to a fresh
agent for the same step. Do this even if validation passed.
Advance only with PASS and no further recursion.
Require recursion only when a fresh agent can meaningfully validate a
corrected candidate. Do not use recursion to transfer unresolved blockers.
If progress stalls, reassess the approach. Consult the owner when necessary.

## Escalation and judgment

If new evidence changes task complexity, risk or uncertainty, reconsider
the design and revise the remaining steps as needed. Follow
[Planning](plan.md#update-steps) to reassess agent boundaries and verification.
If repeated fixes originate from
the same design, reassess the design before another fix. Reassess the
design before introducing disproportionate complexity.

Obtain owner approval for consequential deviations from the approved
logical design, requirements or guarantees. This includes changes
during review and testing. Choose ordinary implementation details
at your discretion. Do not return to an earlier step without owner approval.

Respect informed owner decisions, including accepted technical debt.
Do not reopen decisions without materially new evidence.
Do not create unsolicited follow-up tasks.

Exercise judgment about instructions and guidelines that add no value.
Record omissions or deviations and their reasons for Reflection.
Do not use this discretion to bypass owner approval, agreed requirements
or authority restrictions. Explicit owner instructions take precedence.

Keep implementation on the task branch until the owner approves the merge.
Modify `main` only for approved releases, the report authorized in
[Workflow Reflection](reflection.md), or explicit owner instructions.

## Environment

Inside MEŽS, also follow [MEŽS](mezhs.md).
