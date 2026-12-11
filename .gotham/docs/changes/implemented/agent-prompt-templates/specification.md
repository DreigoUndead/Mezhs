# Configuration and agent prompt templates

## What

Replace the configuration loaders and duplicate configuration models with one shared in-memory YAML configuration container. Move fixed AgentPromptBuilder message text into agent.yaml.

## Why

Each configuration file must have one root class that defines its contents. Repeatable sections must have independent typed instances. The existing loaders, mutable options and separate policy models repeat configuration responsibilities.

## Requirements

- Use one static root configuration class per file. Use composition, not inheritance.
- Initialize static roots explicitly before host startup. Share file selection, file reading and override loading. The Configuration constructor accepts YAML content, not a file path.
- Configuration implements GetValue<T>(params string[] keys) and GetMemberValue<T> for properties with matching camel-case YAML keys. Typed declarations use this container or typed child sections. The container does not access files.
- Nested sections use immutable in-memory data without serializing and parsing each section again. Connections and policies are ordinary independent instances. Use virtual get-only instance properties with validation on access. Declare defaults with nullable typed reads and ??. Use member names for matching YAML keys, including sections. Trust explicit startup initialization.
- Keep Core options in Mezhs.Api and Agent options in Mezhs.Agent.Api. Give reusable services only required values or typed sections; preserve browser project boundaries.
- Preserve YAML override merging, explicit path semantics, relative path resolution and defaults. Validate values on property access or at the consuming boundary. Initialization loads configuration only. Missing sections use property defaults; do not validate cross-configuration connection references during initialization.
- Remove unused Core and Agent version keys and Core transport.type. Use ushort for idleMinutes and positive commandTimeoutSeconds. Use unsigned conversion for nonnegative browser limits, preserving the existing int range. Permit empty Core connection lists and duplicate display names. Keep unique connection IDs.
- Return the Agent workspace as DirectoryInfo and create the resolved directory on access.
- Keep the default Agent API listener on loopback. Remove the mandatory Agent API loopback binding check. The deployment environment controls network access. Preserve Agent Web, client, CORS and diagnostic restrictions.
- Ignore unused configuration keys. Do not add schema or reflection validation for unknown keys.
- Use one typed policy hierarchy for configured and effective policy data. Effective execution policies refer to detached, read-only trees.
- Preserve the existing command registry, command behavior and action decision enums, YAML policy structure, policy enforcement, command permissions, completion evidence, and snapshot contents. Restart recovery semantics remain unchanged.
- Do not introduce a live reload service, watchers, a template engine, or parallel configuration mechanisms.
- Extract the initial message, policy instruction heading, truncation notice and completion guidance from AgentPromptBuilder into YAML. Reject an invalid null completion error instead of masking it.
- Preserve command-result trust guidance, task and result data, nonrecursive replacement, prompt origins and custom DONE-required policy behavior.
- Preserve existing default prompt text for valid execution states.
- Standalone Agent configurations must add the new message keys. This migration was previously accepted by the owner.
- PolicyDecoder protocol prose and AgentWorker message prose are separate scope decisions. Keep them unchanged unless the owner expands scope.

## Acceptance

- There is one shared loading and value access implementation and one typed static configuration root per file.
- Remove obsolete loaders and the duplicate policy definition hierarchy. Do not retain compatibility wrappers solely for tests.
- No file read occurs when accessing configuration properties.
- Verify detached policy data, nullable property defaults, Convert.ChangeType failures, ignored unused keys, override merging, snapshots, recovery, prompt parity and literal placeholder handling.
- Run Release build, affected automated tests and isolated live Agent verification. Obtain independent review and owner approval before finalization.
- Update affected architecture and current specification documents.
