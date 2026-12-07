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
