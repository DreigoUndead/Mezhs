# Research & Design

Resolve technical unknowns and establish a justified code-level
implementation proposal before production coding begins.

## Research

Inspect the actual code, ownership, dependencies and constraints.
Investigate unknown protocols, endpoints, library compatibility or
runtime behavior as needed. Use experiments, prototypes and available
tools when useful; distinguish verified evidence from assumptions.
Report environment limitations and unresolved unknowns.

Challenge the existing architecture as well as the proposed feature.
If a feature requires changes in many places, investigate the
underlying design and whether reuse, consolidation, elimination of
responsibilities or prerequisite refactoring would be better.
Consider alternatives; present only meaningful alternatives and
trade-offs rather than manufacturing options.

## Design

Describe the idea in code, not the production implementation.
Scale the proposal to the task. Even a simple change must identify
the actual file and relevant line or symbol.

For nontrivial changes, provide:
- A change footprint: affected files, types, methods and other relevant
  locations, including the count of places requiring changes.
- An inventory of code to add, modify and remove, with exact locations
  and the reason for each change.
- Proposed signatures and parameters, including private methods,
  and any new or changed types, fields, dependencies and abstractions.
- Ownership, responsibilities, dependency direction, data and control
  flow expressed using code, signatures, pseudocode or selected fragments.
- Evidence and rationale for introducing each abstraction or method
  change, including why existing mechanisms are insufficient when relevant.

Apply [Batman](batman.md) to challenge the necessity and placement
of each meaningful change and the design as a whole. Do not write
complete production method bodies; experiments and code fragments
may establish feasibility or explain important decisions.

Keep the design in the plan or a linked `design.md` when warranted;
preserve substantial research in a linked `research.md` when useful.
Follow [Specification](specification.md). Report limitations rather
than inventing technical details.

## Outcome

Commit relevant planning artifacts on the task branch. Continue to
the next selected pre-development step, or present the plan and
code-level design for owner confirmation and stop. Do not begin
production implementation before confirmation.
