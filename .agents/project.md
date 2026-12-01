# MEŽS Project Instructions

## Responsibility

Define project-specific rules and explicit overrides of Gotham conventions.
These instructions describe the MEŽS product, not the agent's execution
environment. When operating inside MEŽS, use Gotham's
[MEŽS environment profile](https://github.com/DreigoUndead/Gotham/blob/main/environments/mezhs.md).

## Documentation paths

Override the Structure section of Gotham's
[Documentation](https://github.com/DreigoUndead/Gotham/blob/main/conventions/documentation.md) and task record
locations in [Specification](https://github.com/DreigoUndead/Gotham/blob/main/conventions/specification.md).

Use the existing project paths:

- `docs/`: architecture, technical references and backlog.
- `specifications/current/`: current requirements and behavior.
- `specifications/planned/`: active task records.
- `specifications/implemented/`: archived task records and Reflection reports.

Read [Architecture](../docs/architecture.md) for system ownership and
boundaries. Consult [Agent tools](../docs/agent-tools.md),
[Supported rich UI](../docs/supported-rich-ui.md) and relevant
[current specifications](../specifications/current/) for specific behavior.
Use [ChatGPT integration diagnostics](chatgpt-private-api-debugging.md)
when investigating those integrations.

Keep existing paths. Do not create a parallel .docs tree.
Maintain documentation according to Gotham's documentation conventions.
Keep current specifications aligned with accepted requirements.

## Isolated live testing

Follow [MEŽS Testing](mezhs-testing.md) when running isolated live tests
of the MEŽS product, regardless of the agent's execution environment.

## Repository and release

Use Gotham's default [Repository strategy](https://github.com/DreigoUndead/Gotham/blob/main/conventions/repository.md).
It preserves MEŽS task branches, main release authority, versioning,
changelog and release tags.

Before presenting the implementation for Finalization, update
[Agent tools](../docs/agent-tools.md) and
[Supported rich UI](../docs/supported-rich-ui.md) when documented behavior
changed. Base updates on the final candidate implementation, not planned
behavior. Include these changes in the candidate for owner confirmation.

Preserve accepted task-specific requirements and independent validation
obligations in existing plans.
