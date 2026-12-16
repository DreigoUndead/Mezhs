# Gotham console

Generic YAML workflow interpreter. Start with any syntactically valid YAML instruction list.

    Gotham Start
    Gotham Resume
    Gotham Response "1"
    Gotham Response "1" "Result description."
    Gotham StepBack 1
    Gotham Execute other.yaml

Start defaults to .gotham/workflow/init.yaml; an explicit file path overrides it.
No arguments opens interactive mode and asks for the initial YAML file. Command mode
uses the MEŽS execution context when available, otherwise the current directory identifies
the session. Start on an existing session requests restart confirmation.

Set assigns a scalar/list/native null; Ask with Set assigns a response. Global declarations
register execution-wide variables and fallback handlers. Missing values request
input, IsSet tests assignment without prompting, and null is distinct from empty. Ask defaults
to Yes, No, Unknown, Do to Complete, Fail; Ask with Set without Options accepts text.
Default supplies a suggested response. Validators ValidLocalDir and ValidGitLocalDir validate
directories and normalize GitHub tree URLs. Errors do not advance the failed instruction unless the user selects Ignore.

Relative Execute/Read/Exists paths resolve against the containing file; Start resolves
against the current directory. File path lists are searched last-to-first. Execute invokes
only YAML, with optional Arguments and a Set return target. Return exits a frame; End
ends the workflow. Handler lookup uses the local outcome first, then the execution-wide handler. Redeclaration replaces the global handler. Failed automatic instructions offer Retry (1) or Ignore (2), including after Execute recovery.
Ignore records the instruction as Ignored and advances without assigning a result or running a
success handler. Failed Do responses remain pending.
StepBack restores state before an earlier YAML instruction. It cannot undo external side effects.
Restoring an automatic instruction requires Continue before executing it again.

State, checkpoints and append-only execution results are persisted in SQLite under
LocalApplicationData/Mezhs/gotham.sqlite. Restart old executions when migrating workflows. No bootstrap, manual web chat or shell script execution.
Run regression scenarios with Gotham Test (or dotnet run --project src/Mezhs.Console.Gotham -- Test).

Start accepts optional quoted name=value arguments, repeated names for lists, name for native null,
and name[] for an empty list. MEŽS execution context supplies environment=mezhs. Global declarations
validate imported values. Do with Set assigns the exact result only on Complete. Set From: Globals,
Format: Arguments, Exclude: [...] serializes assigned globals for handoffs. Exclude derived and sensitive
values. Read displays unchanged content only once per execution; Read with Set always assigns.

Command exceptions are reported by ConsoleApplication with nonzero exit status. Restart retains supplied startup arguments. For example:

    Gotham Start role.yaml "role=Design" "step=2" "taskName=my-task"

For migration, finish or restart existing workflows before using Gotham 2.0. The persisted state migration retains active global fallback handlers in registration order, but previously loaded YAML frames do not change.
