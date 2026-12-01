# Agent Reference

## Responsibility

Define entry points, tool selection and instruction maintenance.

Use Codegraph to search code and analyze dependencies and impact.

Prefer connected Git tools for supported repository operations when
available and applicable.

For project architecture, read [Architecture](docs/architecture.md).

For development and repository authority, follow [Development Workflow](.agents/workflow.md).

## Agent instruction updates

Follow the current development workflow when you change its instructions.
Check affected instructions and references for consistency.
Define the responsibility of each instruction file. Check rule ownership
and remove duplicate rules when you change instructions.

Use the writing principles of [ASD-STE100](https://asd-ste100.org/) when
you write or update agent instructions.

- Use direct commands and active voice. Identify the actor when necessary.
- Give one instruction per sentence. Aim for 20 words or fewer.
- Use the same term for the same concept.
- State conditions before actions. Make prohibitions and exceptions explicit.
- Keep each paragraph on one topic. Use lists for sequences or alternatives.
- Define each rule in its owning file. Reference the rule instead of copying it.
- Remove unnecessary words. Preserve all requirements, technical terms and safeguards.

Use these principles for clarity, not formal STE compliance. Do not enforce
the STE dictionary, add a compliance gate or change meaning to shorten text.
