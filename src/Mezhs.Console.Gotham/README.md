# Gotham console

Gotham executes YAML procedures and asks an AI agent for decisions and work.
It does not communicate with a model provider.

Gotham is an installed MEŽS application. Invoke it directly; the MEŽS source
repository and a project build are not required for normal use.
Run `Gotham Start` within a MEŽS agent execution. The files init.yaml and
gotham.yaml are deployed next to the executable. init.yaml defines the startup
instructions; gotham.yaml defines StartPrompt. Edit these files to change the
startup sequence or instructions without recompiling. The supplied init.yaml
asks the Gotham repository root and environment. If the project override root
is not supplied by the launcher, it asks for that directory separately.
Task classification belongs to the external workflow.
Use a physical directory, GitHub tree URL, or raw GitHub content URL with the
intended branch, tag or commit. GitHub tree URLs are normalized to raw content
URLs before validation, directory discovery and file resolution. Gotham then
loads [workflow]/global.yaml, which establishes shared handlers and execution availability before executing [workflow]/[entryPoint]. The default entry point is init.yaml.
The external workflow must be converted to YAML before it can be used.
The Gotham root is required and must contain readable workflow/init.yaml and workflow/global.yaml.
The project override directory is optional: enter an
empty value to omit it. A supplied override must be accessible, but may be
empty. Raw GitHub directory URLs are checked through the public contents API;
other HTTP override roots must return a successful HTTP response. Invalid
roots leave the current question pending.

The application obtains the chat ID and project workspace from
MezhsExecutionContext. Each MEŽS chat has one workflow context that persists
across agent and shell executions. Calls without a chat ID use the parent
execution ID, or the execution ID if there is no parent. Existing workflow
states saved under execution IDs are not migrated automatically.
A repeated Start asks whether to restart.
Answer 1 to begin a new run under that context, retaining earlier SQLite
results, or 2 to resume the previous pending question unchanged. A pending
confirmation survives separate command invocations. Resume redisplays the
current output without requesting restart.

Use Gotham.exe Start "Roles/Research.yaml" to select a relative YAML entry
point. The local bootstrap still configures the project, workflow roots and
environment; the selected procedure runs through global.yaml instead of bypassing shared initialization. Local Global handlers override inherited handlers. All entry points use normal override precedence.

Use Gotham.exe Response "1" for a numbered option, or
Gotham.exe Response "value" for a free-text value. Do requires an additional
result description: Gotham.exe Response "1" "Build passed."
Help and Test are provided through ConsoleApplication.

## Interactive mode

Launch Gotham.exe without arguments outside a MEŽS execution to start a new
interactive session. Enter the target project directory before starting the
workflow. The nearest Git repository root above the working directory is
suggested when available; the selected directory does not require existing
Gotham metadata. Interactive mode automatically uses the selected project's
.gotham/workflow directory when present; otherwise it omits project overrides.
It does not ask for a second project directory. After selecting the repository
root and environment, enter a relative workflow YAML entry point or press Enter
to use init.yaml. Agent command mode retains the
explicit optional override root question for remote and custom override paths.
The same YAML
workflow is executed and the same SQLite store persists the session under a
new session ID. Enter option numbers or free-text values directly in the
window. For Do, enter the outcome followed by a result description. No Start
or Response commands are required. When advancement fails, the error is displayed
and the pending question and options are shown again. Failed advancements do not
commit state or results. Startup and store errors offer a retry that resumes the current execution. The window
waits for Enter before closing at completion. The startup
text for this mode is InteractiveStartPrompt in gotham.yaml.


## Procedure format

A file contains an instruction sequence or a mapping with Global and Instructions.
Example:

    Global:
      Do:
        Any:
          Fail:
            - Print: The preceding action failed.
            - Execute: "[workflow]/Owner/Escalate.yaml"
    Instructions:
      - Ask: Are there findings?
        Yes:
          - Do: Correct findings.
          - Loop
      - Execute: "[workflow]/Analysis/Sanity.yaml"
        Arguments: Review the changes.
        Set: sanityPassed
      - If: sanityPassed = true
        Yes:
          - Do: Continue.
      - Return

Supported actions:

| Action | Behavior |
| --- | --- |
| Do | Prompt AI; default options Complete, Fail; require result description. |
| Ask | Prompt AI; default options Yes, No, Other. |
| Set | Assign Value (scalar or sequence), or prompt Question with optional Options. Scalar integer expressions support + and - with spaces around the operator. |
| If | Compare variable with a literal using = or !=, or check a local path with Exists(path); select Yes or No. |
| Loop | Repeat the nearest enclosing instruction within the procedure. |
| Read | Read file each time; append contents to output. |
| Print | Append text to the next output without requesting a response. |
| Execute | Call a YAML procedure or run a Bash script; optional scalar or sequence Arguments and Set return target. |
| Return | Leave procedure, optionally returning a named variable. |
| End | End execution. |
| Export | Export unrecorded execution results to a local Markdown file. |

Example deterministic operations:

    - Set: step
      Value: "[step] + 1"
    - If: "Exists([project]/.docs/)"
      No:
        - Do: Prepare project documentation.

Arithmetic uses signed 32-bit integers; invalid operands and overflow fail the
advancement. Exists checks local files and directories only. It rejects HTTP
URLs and unresolved paths; missing files or directories return No. Access
errors fail the advancement rather than count as absence. It does not inspect
Git branches or remote repository state.

Options override the defaults. Options can be a literal sequence or a directory
source, for example:

    - Set: environment
      Question: What is your environment?
      Options:
        Root: "[workflowRoot]"
        Directories: environments
        Append: [other]

Directory options contain immediate subdirectory names in ordinal order.
Root can be a physical directory or a GitHub tree or raw repository root including
the branch, tag or commit. Remote listing uses the public GitHub contents API;
arbitrary HTTP servers do not provide a standard directory-listing interface.
New environment directories appear automatically without editing the bootstrap.
Optional Append values follow the discovered names; duplicate options are removed.
Select other when no named environment applies. The common workflow is used
when there is no corresponding environment override.

Local result blocks override inherited Global
handlers. Global matches an action, Any, and an outcome. Variables and Global
handlers are local to the procedure and visible to descendant procedures.
Print supports variable substitution and works in ordinary instruction blocks
and Global result handlers. Multiple Print instructions accumulate in order
until the next AI prompt or execution end. They require no response.
Set writes locally unless the name is declared in an active procedure's
Global.Variables list. Assignments to declared variables (including Execute
Set targets) update the outermost declaring procedure's frame and remain
visible after a child returns. Global declarations and values persist with
the execution state; undeclared variables remain local. Arguments initializes
the local arguments variable, without inheriting arguments from a caller.
Return transfers a value to the named Set target in the caller.

Bracketed variable references are expanded before use. Missing required values pause the current instruction, request a value and retain it for the execution; explicit comparisons with #undefined test for absence. A collection used in a Read or Execute path supplies ordered
candidate paths; the first existing file wins. Read and Execute resolve paths
from the project override directory, environment workflow directory and Gotham
workflow directory through the workflow variable initialized by Start.
No role-specific instructions are embedded in the interpreter.

Execute resolves .sh files using the same resolver as YAML. Bash (Git Bash on Windows, located via the Git installation) receives the script text on standard input and each argument separately. No temporary script file is created. Stdout, stderr and the exit code are recorded. Set captures stdout on success; a failed script produces Fail, including when a script or interpreter is unavailable. The selected workflow root must be trusted because scripts run with local permissions.

The built-in gothamConsole variable is true in both application modes. Manual
workflow execution sets it to false. Export appends the results since the last
export in the current execution, including the results from the current
advancement. Optional Heading and Details are expanded like Print. The target
is a local file in the project workspace; the workflow commits it to the
operating branch. Export preserves existing records and replaces a repeated
checkpoint on retry. SQLite retains the complete history, including instructions
that run after the last export. Example:

    - Export: "[operating]/steps.md"
      Heading: "#[step] — [role]"
      Details: "Environment: [environment]"

SQLite stores the procedure stack, current pending instruction, last output,
and instruction results under the workflow context ID in
LocalApplicationData/Mezhs/gotham.sqlite. Each command commits results and
state together. Exceptions use ConsoleApplication's existing error handling.

Run the installed application's regression scenarios with `Gotham Test`.

For developers modifying Gotham itself, run the source project's tests:

    dotnet run --project src/Mezhs.Console.Gotham -- Test
