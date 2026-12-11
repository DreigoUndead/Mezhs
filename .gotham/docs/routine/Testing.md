# Automated verification

- Read relevant test scripts and select checks for changed behavior.
- Use [MEŽS Core CI](../../../.github/workflows/mezhs-core.yml) as the current full Windows verification recipe. It includes Node regression tests, Release build, integration probes, SQLite migration, API and Agent smoke tests, rich UI and Chromium, cancellation, packaging and recovery.
- Run relevant tests in the current environment. Record commands, revision, results and unavailable checks.
- For live application tests, follow [isolated instance](IsolatedInstance.md) and [credentials](Credentials.md).
