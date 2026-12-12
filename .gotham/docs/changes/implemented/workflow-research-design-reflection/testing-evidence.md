# Historical isolated testing evidence

This record preserves observations previously embedded in `.agents/testing.md`.
The observations do not establish a general end-to-end test result.

Live evidence (2026-11-20, base SHA `72eac750eb2e6109d2b50a0f571920c70b1b5301`): an isolated API on port 5354 launched Electron using a directory junction to an inactive Grok profile, and model discovery returned HTTP 200. A real Grok message **failed**: the provider opened `tos-gate` instead of the prompt editor. Junction access is verified; end-to-end provider authorization and message delivery are **not** verified. This result is not an end-to-end PASS.

**Observed 2026-11-23:** Under explicit owner direction not to interrupt active MEZS agents, an isolated task-branch API on port 5374 used a disposable VSS-assisted clone and authenticated successfully. Live new/continued turns, overlapping requests, project resolution and a later file-reading turn completed; an earlier attachment stream failure remained unexplained and signed output-file download was unverified. This demonstrates a workable isolated verification method, **not** overall Testing PASS or a universal guarantee that cloned credentials will work.
