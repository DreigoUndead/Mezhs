# Specification

Add Mezhs.Console.Gotham, a C# CLI based on Mezhs.Console and Mezhs.Sqlite.
AI drives one workflow execution per MEŽS agent using Start and Response.
The application executes YAML instructions and control flow, persists state and
results, and presents the next AI question or action. Existing workflow branch
management and converting the external Gotham repository are outside this task.

Acceptance: persisted independent executions; numbered options; required Do
results; local and inherited handlers; scoped variables and return values;
ordered local/URL file resolution; loops; deterministic advancement; repeated
Read; existing console exception handling.

Print appends text to the next output without requiring an AI response.
It supports variable substitution and use in Global handler blocks.

The external workflow owns task classification. Bootstrap obtains environment
options from the directories in the selected workflow repository. Options can
use a generic directory source instead of a static sequence.
