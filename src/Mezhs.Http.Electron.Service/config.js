const fs = require("node:fs");
const path = require("node:path");

function loadConfig(explicitConfigPath) {
  const candidates = [];
  if (explicitConfigPath) candidates.push(path.resolve(explicitConfigPath));
  if (process.env.ELECTRONHTTP_CONFIG) candidates.push(path.resolve(process.env.ELECTRONHTTP_CONFIG));
  candidates.push(path.join(__dirname, "http.config.json"));

  let chosenPath = null;
  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      chosenPath = candidate;
      break;
    }
  }

  let raw = {};
  if (chosenPath) {
    raw = JSON.parse(fs.readFileSync(chosenPath, "utf8"));
  }

  const baseDir = chosenPath
    ? path.dirname(chosenPath)
    : (process.env.ELECTRONHTTP_CONFIG_DIR ? path.resolve(process.env.ELECTRONHTTP_CONFIG_DIR) : __dirname);

  function resolvePath(val, fallbackRelative) {
    const candidate = typeof val === "string" && val.trim().length > 0 ? val : fallbackRelative;
    return path.isAbsolute(candidate) ? path.resolve(candidate) : path.resolve(baseDir, candidate);
  }

  const num = (v, def) => (typeof v === "number" && Number.isFinite(v) && v > 0 ? v : def);
  const nonNeg = (v, def) => (typeof v === "number" && Number.isFinite(v) && v >= 0 ? v : def);

  const envInactivity = Number(process.env.ELECTRONHTTP_DEFAULT_INACTIVITY_SECONDS);
  const envOpTimeout = Number(process.env.ELECTRONHTTP_OPERATION_TIMEOUT_SECONDS);
  const envStartupGrace = Number(process.env.ELECTRONHTTP_STARTUP_GRACE_MS);

  return {
    configPath: chosenPath,
    baseDir,
    networkLogDatabasePath: resolvePath(raw.networkLogDatabasePath, "http-network.sqlite"),
    discoveryDirectory: resolvePath(
      process.env.ELECTRONHTTP_DISCOVERY_DIR || raw.discoveryDirectory,
      path.join("data", "electron-http")
    ),
    maxCapturedRequestBodyBytes: nonNeg(raw.maxCapturedRequestBodyBytes, 262144),
    maxCapturedResponseBodyBytes: nonNeg(raw.maxCapturedResponseBodyBytes, 1048576),
    defaultInactivityTimeoutSeconds: num(
      Number.isFinite(envInactivity) && envInactivity > 0 ? envInactivity : raw.defaultInactivityTimeoutSeconds,
      1800
    ),
    defaultOperationTimeoutSeconds: num(
      Number.isFinite(envOpTimeout) && envOpTimeout > 0 ? envOpTimeout : raw.defaultOperationTimeoutSeconds,
      120
    ),
    defaultRequestTimeoutSeconds: num(raw.defaultRequestTimeoutSeconds, 300),
    maxHeaderMetadataBytes: num(raw.maxHeaderMetadataBytes, 65536),
    maxExecuteResultBytes: num(raw.maxExecuteResultBytes, 1048576),
    startupGraceMs: num(
      Number.isFinite(envStartupGrace) && envStartupGrace > 0 ? envStartupGrace : raw.startupGraceMs,
      15000
    )
  };
}

module.exports = { loadConfig };
