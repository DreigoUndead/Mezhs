# Planning

Turn the request into a scoped, executable task and select the workflow
that adds value. A separate written plan is not always necessary.

## Challenge the request

Sanity-check the request in the context of this repository before
making changes. Is it coherent, based on correct assumptions, needed,
and directed at the actual problem? Check readily verifiable facts,
existing functionality, requirements and architecture. Challenge
questionable requests rather than inventing work to make them fit.

Explain consequences and better alternatives where warranted. Respect
the owner's informed decision, including deliberate technical debt.
Do not argue again without materially new evidence.

## Understand and plan

- Establish goals, scope, constraints, acceptance criteria, affected
  areas, dependencies, uncertainty and risks.
- Use [Grill Me](skills/grill-me/SKILL.md) when requirements are unclear;
  do not ask questions the code or specifications can answer.
- Decide what research is needed and what code-level design must be
  established before implementation.
- Select steps, objectives, dependencies, completion conditions and
  verification according to actual value and risk.
- Justify selected steps and meaningful omissions, and identify which
  steps need fresh agents and why. Reuse the current agent where its
  knowledge is more valuable than independent judgment.
- Reassess this selection if complexity escalates.

## Record the plan

Create or reuse a task-named branch before repository changes. Base it
on current main or document any dependency on an unmerged branch.

Use `specifications/planned/<id>/plan.md` when preserving the plan adds
value. Follow [Specification](specification.md). For simple tasks,
a brief task description with the intended change, affected location,
verification and selected workflow is sufficient.

## Outcome

Continue with the next selected pre-development step, following
[Workflow](workflow.md) and [Next Role Prompt](next-role-prompt.md).
If this is the last pre-development activity, present the plan and
design for owner confirmation and stop. Report unresolved issues or
decisions instead of proceeding on unsupported assumptions.
