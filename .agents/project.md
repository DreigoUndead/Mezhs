# MEŽS Project Instructions

## Responsibility

Define project-specific rules and explicit overrides of Gotham conventions.
These instructions describe the MEŽS product, not the agent's execution
environment. When operating inside MEŽS, use Gotham's
[MEŽS environment profile](https://github.com/DreigoUndead/Gotham/blob/main/environments/mezhs.md).

## Documentation

Use Gotham's [Documentation](https://github.com/DreigoUndead/Gotham/blob/main/conventions/documentation.md)
and [Specification](https://github.com/DreigoUndead/Gotham/blob/main/conventions/specification.md)
conventions. See the [documentation index](../.docs/index.md) for
project architecture, technical references and task records.

MEŽS also keeps current requirements and behavior in
`.docs/specifications/current/`. Keep these specifications aligned
with accepted requirements.

## Credentials

Follow [MEŽS Credentials](credentials.md) when a task needs credentials
in a new worktree or isolated environment.

## Isolated live testing

Follow [MEŽS Testing](mezhs-testing.md) when running isolated live tests
of the MEŽS product, regardless of the agent's execution environment.

## Repository and release

Use Gotham's default [Repository strategy](https://github.com/DreigoUndead/Gotham/blob/main/conventions/repository.md).
It preserves MEŽS task branches, main release authority, versioning,
changelog and release tags.

Before presenting the implementation for Finalization, update
[Agent tools](../.docs/reference/agent-tools.md) and
[Supported rich UI](../.docs/reference/supported-rich-ui.md) when documented behavior
changed. Base updates on the final candidate implementation, not planned
behavior. Include these changes in the candidate for owner confirmation.

Preserve accepted task-specific requirements and independent validation
obligations in existing plans.
