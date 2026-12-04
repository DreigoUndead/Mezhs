# Changes

### 2026-12-04 — Plan

Execution: exec_59f23e9c817b411898a5590381669fff

- Completed: Read MEŽS and Gotham entry instructions, planning procedures, Agent architecture, current runtime specification, relevant testing routine, and historical instruction configuration change. Inspected AgentPromptBuilder, agent.yaml, instructions.yaml, AgentOptions, PolicyModels and PolicyDecoder. Classified as new change.
- Changed: Created agent-prompt-templates from main revision 75e24d2aa878ad77037d844db921c52a7499c18a. Recorded specification.
- Agreed: Move model-facing prose out of the builder; retain policy enforcement in code. Owner authorized starting workflow, not implementation or merge.
- Findings: Completion guidance is currently appended conditionally to every RequireDone continuation and command result. Moving it only to development would affect custom policies. PolicyDecoder separately emits hardcoded protocol instructions. Design must address compatibility and identify any additional scope for owner approval.
- Findings: GitHub inspection covers committed main only; local overrides and environment-specific workflow files are not verified. The documented Gotham environments/mezhs.md URL returned 404.
