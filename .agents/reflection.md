# Workflow Reflection

Evaluate the efficiency of task execution.

## Reflect

Gather relevant available evidence from task records, execution
history, commands, validation, handoffs and resource usage.
If history is incomplete, identify the missing executions or evidence.

- Where did the task waste tokens, time or other resources?
- What caused the waste? How could the task avoid it?
- What changes to instructions, tools, workflow or agent decisions
  would improve future executions?
- What evidence supports the findings and recommendations?

Distinguish useful work and independent validation from unnecessary
repetition. Use measured costs when available. Identify proxies and
missing data. Do not invent metrics.

Evaluate recorded omissions and deviations from instructions or
guidelines. Were the reasons justified? What were the consequences?

## Report

Present findings and actionable suggestions to the owner.
Preserve findings only when this adds value:

- If an archived task plan exists, write `reflection.md` alongside it.
- If no plan exists, create `specifications/implemented/<id>/reflection.md`.
- If preservation adds no value, report the conclusion directly.

Commit and push only the reflection report to `main`.
This exception does not create a release.
Do not change the version, changelog, code, other task records or
instructions. Obtain owner approval before further corrective action.
