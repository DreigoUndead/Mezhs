### #1 — Implementation and verification

Execution: `chat-error-retry` based on `05d43481`

- Core Web and Agent Web passed TypeScript checks and Vite production builds.
- `node --test tests/chat-ui-browser.test.cjs tests/integration-model-mismatch.test.cjs` passed. Chromium verified initial collapse, expansion, one replay POST across two immediate clicks, and recovery of the Retry control after completion.
- `tests/api-smoke.ps1` passed with a separate test database and the deterministic integration. It verified that the Core replay endpoint retains the original connection and model and links to the original request.
