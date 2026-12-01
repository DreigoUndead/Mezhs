# Research & Design

Resolve technical unknowns. Propose a justified code-level design
before production implementation.

## Research

Inspect the actual code, ownership, dependencies and constraints.
Investigate unknown protocols, endpoints, library compatibility or
runtime behavior as needed. Use experiments, prototypes and tools
when useful. Distinguish verified evidence from assumptions.
Report environment limitations and unresolved unknowns.

Challenge the existing architecture as well as the proposed feature.
If a feature requires changes in many places, investigate the underlying
design. Consider reuse, consolidation, removal of responsibilities
or prerequisite refactoring. Present only meaningful alternatives
and trade-offs.

## Design

Describe the design in code, not the production implementation.
Scale the proposal to the task. Even for a simple change, identify
the actual file and relevant line or symbol.

For nontrivial changes, provide:

- A change footprint: affected files, types, methods and other locations.
  Count the locations that require changes.
- An inventory of code to add, modify and remove. Give exact locations
  and the reason for each change.
- Proposed signatures and parameters, including private methods.
  Identify new or changed types, fields, dependencies and abstractions.
- Ownership, responsibilities, dependency direction, data and control
  flow. Use code, signatures, pseudocode or selected fragments.
- Evidence and rationale for each new abstraction or method change.
  Explain why existing mechanisms are insufficient when relevant.

Use signatures to communicate the proposed logical design, not an exact
implementation contract. They show responsibilities, dependencies and
flow. See [Workflow](workflow.md#escalation-and-judgment) for deviations.

Do not write complete production method bodies.
Use experiments or code fragments to establish feasibility or explain
important decisions.

Keep the design in the plan or a linked `design.md` when warranted.
Preserve substantial research in a linked `research.md` when useful.
Follow [Specification](specification.md).
Report limitations rather than inventing technical details.
