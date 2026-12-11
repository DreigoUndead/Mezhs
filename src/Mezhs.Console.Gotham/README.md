# Gotham console

Generic YAML workflow interpreter. Start with any syntactically valid YAML instruction list.

    Gotham Start .gotham/workflow/init.yaml
    Gotham Resume
    Gotham Response "1"
    Gotham Response "1" "Result description."
    Gotham StepBack 1
    Gotham Execute other.yaml

**Standalone sessions outside MEŽS**

Use this interactive session-ID workflow only when running Gotham outside the MEŽS
execution environment, for example in Codex.

Run `Gotham` without arguments and enter a YAML file to start, or enter an existing
session ID to resume. Save the ID printed on startup to recover the same prompt after
closing the terminal. For example, with the printed ID in the PowerShell variable
`$sessionId`:

    Gotham Resume $sessionId
    Gotham Response 1 "Result description." $sessionId
    Gotham Response 1 null $sessionId
    Gotham StepBack 1 $sessionId
    Gotham Execute other.yaml $sessionId

The `null` result is a placeholder for a question that needs only an answer. With an
explicit session ID, `Resume` displays the pending question, options and result requirement;
`Gotham Resume $sessionId true` includes the previous command's full output.

**MEŽS execution context**

In MEŽS, use the commands at the top of this README without an explicit session ID.
Gotham identifies the session by the MEŽS chat, parent execution, or execution context,
in that order. Command mode falls back to the current directory when no session ID or
MEŽS context is available. Implicit resume retains its previous output by default.

Start on an existing session requests restart confirmation. Rejected command-mode
requests exit nonzero. An accepted response such as reporting a Do failure can leave
a prompt pending and still exit successfully.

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
