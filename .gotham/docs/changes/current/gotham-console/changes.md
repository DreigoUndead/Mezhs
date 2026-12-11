# Changes

- Owner selected AI-driven execution, executable YAML, generic handlers and
  scoped variables. Read executes every time.
- Added the isolated console project and solution entry.
- Added an executable regression suite. The available environment has no .NET
  SDK; compilation and execution remain unverified.
- External Gotham YAML migration is not included.

## Confirmed Batman/Robin findings

- Agent identity: Shell.cs supplies the parent agent ID, ExecutorStore captures
  it as ParentExecutionId and ExecutorRunner assigns a fresh command execution
  ID. Using ExecutionId alone would break persistence across commands. Corrected
  the key to use ParentExecutionId first and added a regression scenario.
- Execute completion: marking a procedure complete at entry could report a
  false result and bypass generic completion handlers. Keep the caller at
  Execute until the child returns; use the existing result handler on return.
  Removed the separate return-target field and added a regression scenario.
- No separate error recovery, workflow versioning, model API, or caching was
  introduced. The proposed interpreter eliminates control-flow decisions from
  AI, not semantic judgment or the possibility of inaccurate AI results.

## Owner-requested refactoring

- Replaced keyword list and action dispatch ladders with registered action
  objects. Each action owns its name and behavior. Generic interpreter logic
  delegates execution, responses and procedure returns to the same object.
- Moved bootstrap instructions to init.yaml and startup prompt to gotham.yaml.
  Both files copy to build and publish output. No recompilation is required
  to edit them.
- Retained existing instruction semantics and regression suite. Build and
  runtime verification remain outstanding.

- Added Print as a registered deterministic action, available in ordinary
  procedures and Global result handlers. It expands variables, appends text
  to the existing output buffer, and records completion without asking AI
  for a response. Added regression checks for ordering, scoped handlers,
  one-time output, and persisted results.

- Moved task classification from local init.yaml to the external workflow.
- Added generic directory-backed Options for AI prompts. Local roots enumerate
  directories; raw GitHub roots query the public contents API using the selected
  revision. Environment names are not hardcoded. Tests cover new directories,
  exclusion of files, startup order, and remote URL/response parsing.

- Moved workflow advancement outside SQLite write transactions. State and
  buffered instruction results commit together; a revision check prevents a
  concurrent advance from overwriting the same execution. Added a regression
  scenario requiring a second agent to advance during a stalled HTTP read.
  Build and regression execution remain unverified (no .NET SDK available).

- Added standalone interactive mode on launch without arguments. It uses the
  existing YAML interpreter, store and response validation, with a separate
  configurable startup message and action-provided result requirement. A new
  execution uses the current directory as its project root. Added a regression
  scenario for interactive input, invalid response retry, persisted Do result
  and workflow completion. Build and execution remain unverified.

- Hardcoded validation for workflowRoot and projectWorkflowRoot. The main
  root must supply init.md and init.yaml. The project override is optional
  and is checked for access only. Empty override candidates are skipped.
  Added regression scenarios for rejection, retry, empty overrides, fallback
  and remote directory URL construction. Runtime verification is outstanding.

- Owner approved YAML-only startup validation after cross-repository review.
  Removed the init.md requirement and updated the regression fixture to use
  only init.yaml. Missing init.yaml still rejects the main root. The optional
  override validation and interactive mode are unchanged. Runtime verification
  remains outstanding.

- Accept GitHub browser tree URLs for both bootstrap roots. Normalize to raw
  content URLs before validation and storage; directory discovery also accepts
  tree URLs. Preserve branch and override paths. Added regression checks for
  the reported Gotham URL, raw URL compatibility and invalid blob URLs.
  Existing YAML-only startup validation is retained. Tests not run (no SDK).

- Added gothamConsole capability and a generic Export action. Export writes
  unrecorded SQLite results and current advancement results to local Markdown,
  retaining previous entries and retrying the same checkpoint without duplication.
  Added regression coverage; build and tests remain unverified.

- Interactive mode requests the target project directory and suggests the
  nearest enclosing Git root. Workflow advancement errors redisplay the same
  pending question and allow retry. Startup/store errors offer retry without
  changing the execution ID. Regression scenarios added for project selection
  and a missing Read target after a response. Runtime verification pending.

- Robin: interactive bootstrap exposed the override root as a second project
  question; a normal missing override candidate threw before fallback. Batman:
  initialize the existing override variable from the selected project in the
  interactive launcher context, reuse the existing YAML conditional and shared
  resolver; no new action or mode-specific resolver. Skip missing local files
  before reading. Keep explicit override selection for agent command mode.
  Added regression coverage for automatic overrides, absent overrides and
  shared Plan fallback. Runtime verification remains outstanding.

- Added persisted restart confirmation, read-only Resume and direct relative
  YAML entry points for CLI and interactive execution. Previous SQLite results
  survive restart; new exports omit results from the preceding run. Added
  regression cases for confirmation persistence, decline, restart, direct
  override resolution and interactive recovery. Build and tests not run.

- Owner approved console discovery by project naming convention instead of
  centralized build output or a path manifest. Moved Executor, Log.Data,
  Log.Sql, Log.Shared and WhatsApp projects under Mezhs.Console.* and kept
  their existing assembly names. Executor registers built sibling console
  application directories when constructing the child shell environment.
  Build outputs stay separate. Updated project references, solution entries,
  current documentation and tests. Build and live verification remain open.

## Workflow and interpreter simplification

Owner-approved direction: replace the old bootstrap and legacy manual/script/export mechanisms;
retain frames and scoped handlers, use explicit reusable variable procedures, add StepBack and
external Execute, require local execution, and separate branch/workspace management. Both
repositories remain on gotham-console for review. Actual build and runtime testing are pending.
