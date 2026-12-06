const assert = require("node:assert/strict");
const { spawnSync } = require("node:child_process");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const test = require("node:test");
const { createNetworkHistory } = require("../electron/session-network-history");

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

test("renderer history links only verified submissions and preserves original redirect ownership", () => {
  const frames = [];
  const hooks = {};
  const session = { webRequest: Object.fromEntries(["onBeforeRequest", "onBeforeSendHeaders",
    "onHeadersReceived", "onBeforeRedirect", "onCompleted", "onErrorOccurred"].map(name =>
    [name, (_filter, observer) => { hooks[name] = observer; }])) };
  const history = createNetworkHistory({ writable: true, writableLength: 0,
    write(line) { frames.push(JSON.parse(line)); } });
  history.attach(session);
  history.bindWindow(session, 10, "turn-grok");

  function start(id, url) {
    hooks.onBeforeRequest({ id, url, method: "POST", resourceType: "xhr", webContentsId: 10 }, () => {});
  }
  start(1, "https://grok.com/service/analytics");
  hooks.onBeforeRedirect({ id: 1, statusCode: 307 });
  start(1, "https://grok.com/rest/app-chat/conversations/new");
  start(2, "https://grok.com/rest/app-chat/conversations/new");
  start(3, "https://example.test/rest/app-chat/conversations/new");

  assert.deepEqual(frames.filter(frame => frame.startedAt != null).map(frame =>
    [frame.requestId, frame.hop, frame.messageId ?? null]), [
    ["1", 0, null], ["1", 1, null], ["2", 0, "turn-grok"], ["3", 0, null]
  ]);
});
