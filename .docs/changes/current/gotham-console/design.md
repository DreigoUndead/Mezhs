# Design

- ConsoleApplication exposes Start, Response and inherited Help/Test.
- The bootstrap asks task type, repository root, project override root and
  environment. Subsequent behavior is defined in external YAML.
- WorkflowEngine uses a stack of procedure frames and instruction blocks.
  Scope and handler lookup walk ancestor frames. Branch blocks share the
  procedure scope. The application advances until it needs AI participation.
- WorkflowFiles uses YamlDotNet and resolves ordered path candidates.
- WorkflowStore uses Mezhs.Sqlite. An SQLite transaction commits the instruction
  results and serialized execution state together. Use the parent execution ID
  for MEŽS shell calls: the executor assigns a different child ID to each call.
  The caller remains at Execute until its child procedure returns; the generic
  result handler processes the completion.
- No role-specific actions, automatic recovery, model integration, or workflow
  version management.

Batman: existing ConsoleApplication and SqliteDatabase solve command and storage
infrastructure. A single stack and generic result-handler mechanism avoid
parallel execution mechanisms. Keep project-specific workflow logic outside C#.

Robin: agents previously interpreted workflow control flow themselves; the
interpreter eliminates that responsibility from the agent. AI still judges
semantic conditions and reports its own results. No claim is made that the
interpreter can verify the truth of AI responses.
