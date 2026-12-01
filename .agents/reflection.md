# Workflow Reflection

Evaluate how effectively the task was executed.

## Reflect

Gather relevant available evidence from the task artifacts, execution
history, commands, validation, handoffs and resource usage. When
history is incomplete, state which executions or evidence are missing.

- Where were tokens, time or other resources wasted?
- What caused the waste, and how could it be avoided?
- What changes to instructions, tooling, workflow or agent decisions
  would improve future executions?
- What evidence supports the findings and recommendations?

Distinguish useful work and independent validation from unnecessary
repetition. Use actual measured costs where available; identify
proxies and missing data rather than inventing metrics. Explicitly
evaluate recorded omissions and deviations from instructions or
guidelines: were the reasons justified and what were the consequences?

## Report

Present findings and actionable suggestions to the owner. Preserve
them only when doing so adds value:

- Write `reflection.md` alongside the archived task plan.
- If no plan exists and the findings are worth preserving, create
  `specifications/implemented/<id>/reflection.md`.
- If there is nothing worth preserving, report the conclusion directly.

Commit and push only the reflection report to `main`. This is a
specific exception to the release-only rule and does not create a
release or change version/changelog, code, other task artifacts or
instructions. Do not take further corrective action without owner
approval.

