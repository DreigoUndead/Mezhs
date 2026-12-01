# Development Workflow

The full workflow defines the available activities, not a mandatory
sequence of separate steps or agents.

## Starting work

For a new development request, start with [Plan](plan.md). For a
handoff, read the assigned role instructions, task plan or description,
design and relevant decisions. Apply [Batman](batman.md) and
[Robin](robin.md) throughout.

## Select steps and agents

For each step ask:

- Will this step add meaningful value?
- Will a fresh agent add more value than continuing with the current
  agent, considering independent judgment, context size and rediscovery?

The Planner justifies selected steps, meaningful omissions, verification
and agent boundaries. Combine or omit separate steps when justified;
their underlying responsibilities still need to be satisfied.
A trivial change may need only a brief description. Honor previously
agreed task-specific validation requirements.

## Steps

Follow the selected steps in order.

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
| [Workflow Reflection](reflection.md) | Final | Reflect on execution efficiency after successful Deploy. |

Initial steps produce a deliverable. Recursive steps validate and
correct a deliverable and may repeat according to the rules below.
Final steps complete the task. Reflection may be brief; unsuccessful
or abandoned tasks are reflected on only at the owner's request.

## Execution

Only one agent or chat may actively work on a task at a time.
The plan may define multiple sequential steps of the same role.
Follow planned agent boundaries; the role name alone does not require
a fresh agent.

Before advancing, complete the current step's deliverable and record
relevant evidence, limitations and decisions. Commit changes on the
task branch; push the relevant artifacts before a fresh handoff or
owner confirmation. Use [Next Role Prompt](next-role-prompt.md) for
fresh handoffs. Report unresolved obstacles and decisions instead of
advancing. Follow [Specification](specification.md) for task records.

## Confirmation gates

The agent completing the last selected activity before each gate
presents the candidate and stops for explicit owner confirmation.
Neither gate requires a separate agent.

- Before Development: present the plan and justified code-level
  design, including the affected file and location even for a
  trivial change. Planning artifacts and research experiments may
  precede approval; production implementation may not.
- Before Deploy: present the completed implementation using the
  release candidate information in [Deploy](deploy.md).

Approval of one gate does not authorize the other. A consequential change
to an approved candidate requires renewed confirmation. If owner
feedback materially invalidates a completed validation, reassess
which validation needs repeating; follow the escalation rules.

## Recursive steps

Validate, correct and verify. Form your own judgment, then reconcile
it with accepted decisions and trade-offs. Findings must identify a
concrete problem, impact and supporting evidence. Investigate causes and
related occurrences; correct related defects together without
expanding into speculative work.

On repetition, independently verify the previous iteration's
corrections and regressions first, then complete the normal scope.

Report the reviewed revision, findings, corrections, verification
and limitations, followed by two separate judgments and their reasons:

- Validation: PASS / FAIL / BLOCKED.
- Recursion required: YES / NO.

PASS means validation is complete and no blocking findings remain.
FAIL means unresolved validation failures; BLOCKED means an obstacle
or owner decision prevents completion. Never report PASS for required
verification that was not performed.

Recursion is required only when corrections warrant fresh validation:

- **Plan Review:** Substantially changed logical design, or substantial
  changes to requirements, verification or workflow that invalidate
  the prior assessment.
- **Code Review:** Substantially changed implemented logical design.
- **Testing:** Meaningful remaining risk of incorrect behavior or
  regressions from the corrections, considering verification evidence.
  No recursion when the risk is negligible.

Logical design includes ownership, responsibilities, dependency
direction, data and execution flow. Ordinary helpers, parameters and
clarifications do not themselves trigger recursion. Neither line
count nor the number of findings determines substantiality.

If recursion is required, hand off the corrected candidate to a fresh
agent for the same step, even when current validation passed.
Advance only with PASS and no further recursion. A failure or blocker
alone is not a reason to spawn another agent. Reassess stalled progress
and consult the owner when necessary.

## Escalation and judgment

When complexity escalates, reconsider the design, remaining steps,
agent boundaries and verification. Repeated fixes driven by the same
design or disproportionate complexity warrant reassessing the design
before further fixes.

Consequential deviations from the approved logical design, requirements
or guarantees require owner approval, including during review and
testing. Ordinary implementation details remain at the agent's
discretion. Do not reverse steps without owner approval.

Respect informed owner decisions, including accepted technical debt.
Do not reopen them without materially new evidence or create unsolicited
follow-up tasks.

Exercise judgment about instructions and guidelines that add no value.
Record omissions or deviations and their reasons for Reflection.
Do not bypass owner approval, agreed requirements or authority
restrictions on that basis. Explicit owner instructions take precedence.

Keep implementation on the task branch until approved for merging.
`main` is reserved for approved releases, except the narrowly scoped
report authorized in [Workflow Reflection](reflection.md) and explicit
owner instructions.

## Environment

Inside MEŽS, also follow [MEŽS](mezhs.md).
