# Specification

Refactor the Gotham console and the Gotham workflow together on the gotham-console branches.
The console is a generic YAML interpreter, not a project or development workflow bootstrap.

- Start any valid YAML instruction list; no-argument interactive mode asks for the initial file.
- Retain Resume, Response, frames, local variables, scoped handlers, Arguments and Return.
- Add StepBack(count) with persisted pre-instruction state; retain historical results and never claim external side effects were undone.
- Add Execute(filePath) to suspend the pending instruction and resume it after a nested procedure.
- Global is an ordinary instruction containing variable declarations and outcome handlers. Global variables survive frame exit; handlers remain scoped.
- Set creates or assigns a variable. Ask optionally assigns through Set. Native null, missing, empty and list values are distinct; missing values prompt. IsSet never prompts.
- Default Ask options are Yes, No, Unknown; Do requires a result and defaults to Complete, Fail.
- Validate uses native directory validators; failure does not advance. Failed instructions remain pending; avoid recursive recovery.
- Resolve relative paths against their declaring YAML file; search array paths last-to-first. Start uses the current directory.
- Remove hardcoded bootstrap, script execution, Export, provider-specific interpreter state and legacy syntax.
- Preserve SQLite persistence, restart confirmation and independent execution contexts.

Gotham workflow requires a local project directory and command execution. Use two override roots,
explicit reusable informational variable files, environment guidance, versioned onboarding,
separate branch and workspace lifecycle operations, and role-scoped escalation after task setup.
MEŽS workspace overrides preserve credential and runtime isolation, existing release requirements
and independent handoffs. Standalone webChat is unsupported.

Exhaustive workflow-path execution/reporting is deferred. Do not merge either branch without owner approval.
