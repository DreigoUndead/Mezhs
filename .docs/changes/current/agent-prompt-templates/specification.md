# Configuration and agent prompt templates

## What

Replace the configuration loaders and duplicate configuration models with one shared YAML-backed configuration base. Move fixed AgentPromptBuilder message text into agent.yaml.

## Why

Each configuration file must have one root class that defines its contents. Each section must have one class. The existing loaders, mutable options and separate policy models repeat configuration responsibilities.

## Requirements

- All root and section configuration classes inherit ConfigurationBase.
- Each configuration root constructor calls Refresh. The base reads the file and keeps its contents in memory.
- The base implements protected GetValue<T>(params string[] keys). Properties use GetValue or nested configuration classes.
- Nested sections use the in-memory tree. They do not read files.
- Preserve YAML override merging, explicit path semantics, relative path resolution, defaults and startup validation.
- Preserve unknown-key rejection, except for existing open mapping contracts.
- Use one typed policy hierarchy for configured and effective policy data. Effective execution policies refer to detached, read-only trees.
- Preserve policy enforcement, command permissions, completion evidence, and snapshot contents. Restart recovery semantics remain unchanged.
- Do not introduce a live reload service, watchers, a template engine, or parallel configuration mechanisms.
- Extract the initial message, policy instruction heading, truncation notice and completion guidance from AgentPromptBuilder into YAML. Reject an invalid null completion error instead of masking it.
- Preserve command-result trust guidance, task and result data, nonrecursive replacement, prompt origins and custom DONE-required policy behavior.
- Preserve existing default prompt text for valid execution states.
- Standalone Agent configurations must add the new message keys. This migration was previously accepted by the owner.
- PolicyDecoder protocol prose and AgentWorker message prose are separate scope decisions. Keep them unchanged unless the owner expands scope.

## Acceptance

- There is one shared loading and value access implementation and one configuration class hierarchy per file.
- Remove obsolete loaders and the duplicate policy definition hierarchy. Do not retain compatibility wrappers solely for tests.
- No file read occurs when accessing configuration properties.
- Verify detached policy data, configuration validation, merging, snapshots, recovery, prompt parity and literal placeholder handling.
- Run Release build, affected automated tests and isolated live Agent verification. Obtain independent review and owner approval before finalization.
- Update affected architecture and current specification documents.
