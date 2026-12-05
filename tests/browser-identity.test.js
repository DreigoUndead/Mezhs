// Unit tests for the Chrome-facing identity used by Electron provider windows.
const assert = require("node:assert/strict");
const test = require("node:test");
const {
  CHROME_RUNTIME_SHIM,
  cleanChromeUserAgent,
  configureSessionBrowserIdentity
} = require("../electron/browser-identity");
const { createNetworkHistory } = require("../electron/session-network-history");

test("Chrome user agent removes Electron and Mezhs product tokens", () => {
  const userAgent = cleanChromeUserAgent(
    "Mozilla/5.0 Chrome/132.0.6834.210 Safari/537.36 Electron/34.5.8 mezhs-browser-electron-sidecar/0.1.0");

  assert.equal(
    userAgent,
    "Mozilla/5.0 Chrome/132.0.6834.210 Safari/537.36");
});

test("session browser identity keeps UA and client hints consistent", () => {
  let sessionUserAgent = null;
  const listeners = new Map();
  const browserSession = {
    getUserAgent() {
      return "Mozilla/5.0 Chrome/132.0.6834.210 Safari/537.36 Electron/34.5.8 mezhs/0.1";
    },
    setUserAgent(value) {
      sessionUserAgent = value;
    },
    webRequest: Object.fromEntries(["onBeforeRequest", "onBeforeSendHeaders", "onHeadersReceived",
      "onBeforeRedirect", "onCompleted", "onErrorOccurred"].map(name =>
      [name, (_filter, listener) => { assert.ok(!listeners.has(name)); listeners.set(name, listener); }]))
  };
  const runtime = {
    versions: { chrome: "132.0.6834.210" },
    platform: "win32",
    arch: "x64",
    getSystemVersion() { return "10.0.26100"; }
  };

  const history = createNetworkHistory({ writable: false });
  history.attach(browserSession);
  const identity = configureSessionBrowserIdentity(browserSession, runtime, history.setClientHints);

  assert.equal(identity.userAgent, sessionUserAgent);
  assert.match(sessionUserAgent, /Chrome\/132\.0\.6834\.210/);
  assert.doesNotMatch(sessionUserAgent, /Electron|mezhs/i);
  const details = { url: "https://example.test/", requestHeaders: { Existing: "value" } };
  let sentHeaders = null;
  listeners.get("onBeforeSendHeaders")(details, result => sentHeaders = result.requestHeaders);

  assert.equal(sentHeaders.Existing, "value");
  assert.match(sentHeaders["Sec-CH-UA"], /"Chromium";v="132"/);
  assert.match(sentHeaders["Sec-CH-UA"], /"Google Chrome";v="132"/);
  assert.equal(sentHeaders["Sec-CH-UA-Platform"], '"Windows"');
  assert.equal(sentHeaders["Sec-CH-UA-Full-Version"], '"132.0.6834.210"');
});

test("Electron 34 Chrome runtime shim defines only the compatibility surface", () => {
  assert.match(CHROME_RUNTIME_SHIM, /window\.chrome\.app/);
  assert.match(CHROME_RUNTIME_SHIM, /window\.chrome\.csi/);
  assert.match(CHROME_RUNTIME_SHIM, /window\.chrome\.loadTimes/);
});
