const { app } = require("electron");
const { randomBytes } = require("node:crypto");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const { createApiServer } = require("./api-server");
const { loadConfig } = require("./config");
const { createLogBridge } = require("./log-bridge");
const { createNetworkObserver } = require("./network-observer");
const { createSessionManager } = require("./session-manager");

function parseArg(flag) {
  const idx = process.argv.indexOf(flag);
  if (idx >= 0 && idx + 1 < process.argv.length) {
    return process.argv[idx + 1];
  }
  return null;
}

process.stdout.on("error", () => { });
process.stderr.on("error", () => { });

// Keep Electron userData isolated per instance so no persistent profile is shared across restarts.
const tempUserData = fs.mkdtempSync(path.join(os.tmpdir(), "electron-http-service-"));
app.setPath("userData", tempUserData);

// Prevent Electron from exiting just because all BrowserWindows are hidden or closed until sessionManager decides.
app.on("window-all-closed", (event) => {
  event.preventDefault();
});

const explicitConfigPath = parseArg("--config");
const config = loadConfig(explicitConfigPath);
const secret = randomBytes(32).toString("hex");
const logBridge = createLogBridge(__dirname, config);
const networkObserver = createNetworkObserver(logBridge);

const discoveryFile = path.join(config.discoveryDirectory, "service.json");

function removeDiscoveryFile() {
  try {
    if (fs.existsSync(discoveryFile)) {
      const current = JSON.parse(fs.readFileSync(discoveryFile, "utf8"));
      if (current.pid === process.pid) {
        fs.unlinkSync(discoveryFile);
      }
    }
  } catch {
    // ignore cleanup race
  }
}

function writeDiscoveryFile(port) {
  fs.mkdirSync(config.discoveryDirectory, { recursive: true, mode: 0o700 });
  const tempFile = path.join(config.discoveryDirectory, `service.${process.pid}.${Date.now()}.tmp`);
  const payload = JSON.stringify({
    pid: process.pid,
    baseUrl: `http://127.0.0.1:${port}`,
    token: secret,
    configPath: config.configPath,
    startedAt: new Date().toISOString()
  });
  fs.writeFileSync(tempFile, payload, { encoding: "utf8", mode: 0o600 });
  fs.renameSync(tempFile, discoveryFile);
  try {
    fs.chmodSync(discoveryFile, 0o600);
  } catch {
    // Windows handles permissions via profile/ACL.
  }
}

let server = null;
let exitStarted = false;

async function shutdownService() {
  if (exitStarted) return;
  exitStarted = true;
  removeDiscoveryFile();
  if (server) {
    await new Promise((resolve) => {
      server.close(() => resolve());
      setTimeout(resolve, 1000);
    });
  }
  await logBridge.close();
  try {
    fs.rmSync(tempUserData, { recursive: true, force: true });
  } catch { }
  app.quit();
}

const sessionManager = createSessionManager(config, networkObserver, () => {
  shutdownService().catch(() => app.exit(0));
});

app.whenReady().then(async () => {
  try {
    await logBridge.ping();
  } catch (err) {
    process.stderr.write(`LogHost initialization failed: ${err.message}\n`);
    app.exit(1);
    return;
  }

  server = createApiServer({ config, secret, sessionManager, logBridge });
  server.listen(0, "127.0.0.1", () => {
    const addr = server.address();
    writeDiscoveryFile(addr.port);
    // Emit minimal non-secret readiness signal on stdout for startup launcher.
    process.stdout.write(JSON.stringify({ ready: true, baseUrl: `http://127.0.0.1:${addr.port}`, pid: process.pid }) + "\n");
  });
});

process.on("SIGINT", () => {
  sessionManager.closeAll().finally(() => shutdownService());
});
process.on("SIGTERM", () => {
  sessionManager.closeAll().finally(() => shutdownService());
});
