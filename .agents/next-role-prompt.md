# Next Role Prompt

## Responsibility

Define the content and independence of fresh-agent handoffs.
Use a minimal, neutral handoff. Identify the next role and assigned step.

## Template

    <Role> — <Step number> — <Task title>

    Repository: <repository, if needed>
    Branch: <task branch or main for post-deployment reflection>
    Plan: <plan path>
    Revision: <relevant commit SHA>

Use the step number and stable task identity defined in the plan.
Pin the revision of versioned artifacts the next agent must inspect.
The same role may appear in multiple sequential steps.

If no written plan exists, use the assigned step number.
If no numbering exists, use step 1.
Replace the Plan field with a brief task description.
Include the approved change and verification requirements when needed.
For Reflection, use the archived plan path or task identity and released revision.

## Independence

Do not include:

- Previous agent's actions or explanations.
- Earlier findings, fixes, suspicions or recommendations.
- Suggested conclusions or areas to investigate.
- Copied requirements, decisions or verification reports when they
  are available in the repository.
- Extra instructions unrelated to locating the assignment.

The next agent must obtain its context from the repository and task
plan, not from the caller's narrative. Reflection may also inspect
the actual execution history.
