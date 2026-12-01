# Planning

Turn the request into a task with clear scope and executable steps.

## Understand the task

Check the request before planning.

- Establish goals, scope, constraints and acceptance criteria.
- Identify affected areas, dependencies, unknowns and risks.
- If requirements are unclear, use [Grill Me](skills/grill-me/SKILL.md).
  Do not ask questions that the code or specifications can answer.

## Create steps

Identify the research and design needed. Select roles from
[Workflow](workflow.md).

Create an ordered list of executable steps. Split a role into multiple
sequential steps when useful. Define each step's objective, deliverable,
dependencies, agent boundary and completion condition.

Justify the selected steps, meaningful omissions, agent boundaries
and verification. Include the owner confirmation gates.

## Update steps

When new evidence requires reevaluation, apply [Create steps](#create-steps)
to the remaining work. Consider the need for independent judgment.
Obtain owner approval before changing agreed workflow obligations.
Record the revised steps and rationale according to [Specification](specification.md).

## Record the plan

Create or reuse a task-named branch before repository changes.
Base a new branch on current `main`, or document its dependency on
an unmerged branch.

Use [Specification](specification.md) for the task record.
