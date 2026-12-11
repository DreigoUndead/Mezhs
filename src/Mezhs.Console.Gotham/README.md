# Gotham console

Generic YAML workflow interpreter. Start with any syntactically valid YAML instruction list.

    Gotham Start .gotham/workflow/init.yaml
    Gotham Resume
    Gotham Response "1"
    Gotham Response "1" "Result description."
    Gotham StepBack 1
    Gotham Execute other.yaml

No arguments opens interactive mode and asks for the initial YAML file. Command mode
uses the MEŽS execution context when available, otherwise the current directory identifies
the session. Start on an existing session requests restart confirmation.

Set assigns a scalar/list/native null; Ask with Set assigns a response. Global declarations
register execution-wide variables and frame-scoped fallback handlers. Missing values request
input, IsSet tests assignment without prompting, and null is distinct from empty. Ask defaults
to Yes, No, Unknown, Do to Complete, Fail; Ask with Set without Options accepts text.
Default supplies a suggested response. Validators ValidLocalDir and ValidGitLocalDir validate
directories and normalize GitHub tree URLs. Errors do not advance the failed instruction.

Relative Execute/Read/Exists paths resolve against the containing file; Start resolves
against the current directory. File path lists are searched last-to-first. Execute invokes
only YAML, with optional Arguments and a Set return target. Return exits a frame; End
ends the workflow. Scoped handler lookup uses the local outcome first, then the innermost
matching frame. Failed Execute recovery returns to an explicit retry; failed Do remains pending.
StepBack restores state before an earlier YAML instruction. It cannot undo external side effects.
Restoring an automatic instruction requires Continue before executing it again.

State, checkpoints and append-only execution results are persisted in SQLite under
LocalApplicationData/Mezhs/gotham.sqlite. Old executions use an incompatible state format;
start a new execution. No bootstrap, manual web chat, shell script execution or Export.
Run regression scenarios with Gotham Test (or dotnet run --project src/Mezhs.Console.Gotham -- Test).
