# Development Workflow

The full workflow is the maximum set of activities available for a
development task, not a mandatory sequence of separate steps or agents.
Use [Batman](batman.md) for engineering judgment and [Robin](robin.md)
for execution efficiency throughout.

## Starting work

For a new request, start with the judgment described in [Plan](plan.md).
For a handoff, identify your assigned step and read its instructions,
the task plan (or brief task description), design and relevant decisions.
Work on the assigned task branch.

For each step ask:

- Will performing this step add meaningful value?
- Will a fresh agent add more value than continuing with this agent,
  considering independent judgment, context size and rediscovery cost?

The Planner selects and justifies the steps, meaningful omissions,
verification and agent boundaries. Combine activities or omit separate
steps when justified; the underlying responsibility remains. A trivial
change needs neither a formal plan nor a separate reviewer, but its
location, intended change and appropriate verification must be understood.

## Roles and order

Follow the selected steps in this order:

Initial steps:
- **Plan:** [plan.md](plan.md) — challenge the request, establish scope
  and select the workflow.
- **Research & Design:** [research-design.md](research-design.md) —
  investigate unknowns and propose a justified code-level design.

Recursive step:
- **Plan Review:** [plan-review.md](plan-review.md) — validate and
  correct the plan, design and selected process.

**Owner confirmation before Development.** The agent completing the
last selected pre-development activity presents the plan and design,
including affected locations even for trivial changes, and stops for
approval. Planning or research artifacts may be prepared beforehand;
do not begin production implementation before confirmation.

Initial step:
- **Development:** [development.md](development.md) — implement the
  approved design and verify the changes.

Recursive steps:
- **Code Review:** [code-review.md](code-review.md) — validate and
  correct the implementation.
- **Testing:** [testing.md](testing.md) — verify behavior and correct
  failures.

**Owner confirmation before Deploy.** The agent completing the last
selected implementation/validation activity presents the release
candidate and stops for approval as described in [Deploy](deploy.md).

Final activities:
- **Deploy:** [deploy.md](deploy.md) — finalize the approved release.
- **Workflow Reflection:** [reflection.md](reflection.md) — examine
  execution efficiency after successful deployment and report findings.

Confirmation is not a separate agent role. Deployment and reflection
do not inherently require a fresh agent. Reflection is performed at
least briefly after successful deployment; failed or abandoned tasks
may be reflected on separately at the owner's request.

## Execution and agent boundaries

Only one agent or chat may actively work on a task at a time. The plan
may define multiple sequential steps within a role. Continue in the
same chat when planned; start a fresh agent when the plan requires
independent judgment or a fresh context, or when recursion requires it.
Use [Next Role Prompt](next-role-prompt.md) for fresh handoffs.

Reassess the remaining steps, agent boundaries and verification when
complexity escalates. Explain consequential changes and consult the
owner when a decision is required. Do not reverse the order of steps
without owner approval.

## Recursive steps

Plan Review, Code Review and Testing validate, correct and verify.
Find the underlying cause of defects and related occurrences; fix
related problems together without expanding into speculative work.
When repeating a step, examine previous findings and corrections,
independently verify them and complete the normal scope.

Report two separate judgments, with evidence and a concise reason:

- Validation: PASS / FAIL / BLOCKED.
- Recursion required: YES / NO.

PASS means the current validation is complete and no blocking findings
remain. FAIL means unresolved validation failures; BLOCKED means an
obstacle or decision prevents completion. Never report PASS for
unperformed required verification.

Recursion is not triggered by the number of findings or changed lines.
Apply the criterion in the current role's instructions. If recursion
is required after corrections, commit the corrected candidate and
start a fresh agent for the same step, even if the current validation
passed. Do not advance until validation passes without further recursion.
An unresolved failure or obstacle is not resolved merely by creating
another agent; reassess stalled progress and consult the owner as needed.

## Design continuity and judgment

Implement the approved logical design. Consequential deviations in
responsibility, ownership, dependency direction, data flow or behavior
require reassessment and owner approval, including during review and
testing. Ordinary helpers, parameters and implementation details do
not automatically require renewed approval.

Challenge questionable owner requests and explain trade-offs. Accept
informed owner decisions; do not reopen them without materially new
evidence or create unsolicited follow-up tasks.

Exercise judgment about guidance and operations that add no value.
Record deviations and reasons for later review and Reflection.
Do not bypass owner approval, agreed requirements or authority
restrictions on that basis. Explicit owner instructions take precedence.

Maintain decisions according to [Specification](specification.md).
Keep implementation on the task branch until approved for merging.
`main` is reserved for approved releases, except the narrowly scoped
post-deployment report in [Workflow Reflection](reflection.md) and
explicit owner instructions.

## Environment

Inside MEŽS, also follow [MEŽS](mezhs.md) for environment-specific
instructions and agent creation.
