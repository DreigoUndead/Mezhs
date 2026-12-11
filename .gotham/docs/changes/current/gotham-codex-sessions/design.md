# Design

## Structural changes

- `Program.cs` adds an explicit session ID to each existing workflow command. Resolve named sessions under a `standalone-session:` key and retain the existing key calculation when the caller omits the ID.
- `Program.cs` accepts a YAML path or a saved ID on the first interactive input line. A new run prints its generated ID. A resumed run loads the stored prompt and uses the existing response loop.
- `Program.cs` lets command exceptions reach `ConsoleApplication`, which writes the error to stderr and exits nonzero. The interactive loop still handles rejected input and prompts again.
- `WorkflowStore.cs` separates rendering the pending prompt from replaying the previous output. `WorkflowState.cs` defines the shared prompt lines, and `WorkflowEngine.cs` uses them when displaying a new instruction. The interactive loop receives the pending prompt and its persisted state from the same store operation.
- `WorkflowTests.cs` covers compact resume output and rejected input preserving the pending prompt. A two-process test covers stale input after another terminal advances the shared session. The README documents standalone usage and the existing MEŽS context order.

## Logical flow

1. With zero arguments, read the first line. A valid 32-character ID identifies a stored standalone run. A YAML path starts a new run and prints a generated ID. Both paths use the existing store and response loop.
2. A CLI command with an explicit ID resolves the same key as the interactive console. A CLI command without an ID keeps the original chat, parent execution, execution, or current-directory key.
3. An explicit resume returns the pending prompt, choices, default, and result requirement. The optional full-output flag retrieves the preceding instructions and context. An implicit resume retains full output by default.
4. Keep the persisted state snapshot together with the prompt shown to the interactive user. Pass its state token back with the answer. Reject it if the store has moved to another state, and redraw the current prompt from a fresh snapshot. Keep the existing conditional update to cover changes between checking the token and persisting the response.
5. A rejected request throws before persisting a new workflow state. A valid response can record a workflow-level failure and leave the instruction pending. StepBack and Execute continue to use existing SQLite checkpoints and frames.

## Change summary

- Affected files: the Gotham entry point, prompt state and formatting, workflow store, interpreter tests, and CLI README.
- Added elements: explicit standalone session keys, an interactive recovery prompt, and compact resume output.
- Modified elements: existing CLI commands take an optional session ID and use the framework's existing nonzero exit handling.
- Removed elements: the Gotham command wrapper that converted exceptions into successful string results.

The SQLite schema and persisted MEŽS session keys stay compatible. The implementation at `7d916ddd` and `df95f236` is the draft candidate. Binding interactive answers to the prompt snapshot is a proposed correction for Development after owner plan approval.
