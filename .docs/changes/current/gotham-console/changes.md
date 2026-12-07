# Changes

- Owner selected AI-driven execution, executable YAML, generic handlers and
  scoped variables. Start questions are hardcoded. Read executes every time.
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
