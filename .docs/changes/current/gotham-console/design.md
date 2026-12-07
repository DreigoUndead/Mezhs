# Design

- ConsoleApplication exposes Start, Response and inherited Help/Test.
- The bootstrap loads init.yaml next to the executable. The startup prompt is
  read from gotham.yaml next to the executable. All startup questions and path
  definitions remain editable without recompilation.
- WorkflowAction objects own the action name and behavior for execution,
  response, and procedure return. The interpreter resolves an action object
  and delegates to it. Execute declares its Set property, so the parser has
  no special-case knowledge of Execute.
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

- Options may use a directory source with Root and Directories properties.
  The shared WorkflowFiles resolver lists immediate local directories or
  queries the GitHub contents API for a raw GitHub repository root.
  Task classification is not part of local bootstrap.

Export reads persisted and buffered results for the current execution and
appends a Markdown checkpoint. The execution state tracks the exported
result count. A retry replaces the same checkpoint. Export operates outside
the SQLite write transaction; the workflow commits the resulting local file.

WorkflowState retains a pending restart request separately from its pending
instruction. Start and confirmation transitions use existing compare-and-save
transactions. Decline preserves the stack and output; confirm resets the stack,
retains existing results, records Restart and sets the export offset to the
previous result count. Resume is read-only. Bootstrap sets entryPoint and the
local YAML executes [workflow]/[entryPoint].
