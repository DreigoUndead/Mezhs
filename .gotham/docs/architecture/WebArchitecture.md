# Web architecture

`Mezhs.Web.Lib` owns shared React chat UI, provider contracts, file handling, connection selection, composer, message rendering and common styles. See [supported rich UI](SupportedRichUi.md).

`Mezhs.Web` is the standalone host: it supplies runtime configuration and mounts the shared application against either Core or Agent API. `Mezhs.Agent.Web` extends the shared chat functionality with Agent-specific management, scheduling, listeners, policies, execution history and chat inspection. Agent Web requires Agent API. Keep Agent-specific functionality outside the generic chat library.

The shared library provides separate error and warning boxes. Chat errors display their first line by default and expand to show the full error. Activity warnings display their full text as status messages. The ordinary Web UI offers **Retry** for replayable requests; it uses the existing replay endpoint to create a new request with the original prompt, connection, model and attachments.
