const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const test = require("node:test");

const packagePath = path.resolve(__dirname, "../electron/node_modules/electron");
const executable = process.env.MEZHS_TEST_ELECTRON || (fs.existsSync(path.join(packagePath, "path.txt"))
  ? path.join(packagePath, "dist", fs.readFileSync(path.join(packagePath, "path.txt"), "utf8").trim())
  : null);

test("real Electron sessions observe requests at dispatch without provider opt-in", {
  skip: !executable && !process.env.CI ? "Install Electron or set MEZHS_TEST_ELECTRON" : false
}, () => {
  assert.ok(executable, "Electron is required for the CI coverage test");
  const scratch = fs.mkdtempSync(path.join(os.tmpdir(), "mezhs-http-history-test-"));
  try {
    const env = { ...process.env };
    delete env.ELECTRON_RUN_AS_NODE;
    const result = spawnSync(executable, [path.join(__dirname, "fixtures/electron-request-history.cjs"), scratch],
      { encoding: "utf8", env, windowsHide: true, timeout: 25000 });
    assert.equal(result.status, 0, result.stderr || String(result.error));
    assert.match(result.stdout, /PASS: Electron request history/);
  } finally {
    fs.rmSync(scratch, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
  }
});
