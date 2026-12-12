const assert = require("node:assert/strict");
const http = require("node:http");
const path = require("node:path");
const { app, BrowserWindow, net, session } = require("electron");
const { createNetworkHistory } = require("../../electron/session-network-history");
const { requestHistory } = require("../../integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js");

app.setPath("userData", path.join(process.argv[2], "electron-profile"));
app.disableHardwareAcceleration();
const frames = [];
const observed = createNetworkHistory({
  writable: true,
  writableLength: 0,
  write(line, callback) {
    frames.push(JSON.parse(line));
    callback?.();
  }
});
app.on("session-created", observed.attach);

const served = [];
const server = http.createServer((request, response) => {
  assert.equal(request.headers["x-mezhs-local-request"], undefined);
  const route = new URL(request.url, "http://127.0.0.1").pathname;
  served.push({ route, method: request.method });
  response.setHeader("cache-control", "no-store");
  if (route === "/") {
    response.setHeader("content-type", "text/html");
    response.end('<!doctype html><script src="/asset.js"></script>');
  } else if (route === "/asset.js") {
    response.setHeader("content-type", "text/javascript");
    response.end("globalThis.loaded = true;");
  } else if (route === "/worker.js") {
    response.setHeader("content-type", "text/javascript");
    response.end("fetch('/worker-request').then(r => r.text()).then(postMessageValue => postMessage(postMessageValue));");
  } else if (route === "/redirect") {
    response.writeHead(302, { location: "/redirect-target" });
    response.end();
  } else if (route === "/socket-failure") {
    request.socket.destroy();
  } else {
    response.setHeader("content-type", "application/json; charset=utf-8");
    response.end('{"conduit_token":"synthetic-body-private"}');
  }
});

async function run() {
  await app.whenReady();
  observed.attach(session.defaultSession);
  await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
  const origin = "http://127.0.0.1:" + server.address().port;
  observed.configureProvider({ homeUrl: origin + "/", requestHistory });
  const account = session.fromPath(path.join(process.argv[2], "provider-profile"));
  const guest = session.fromPartition("test-guest");
  const window = new BrowserWindow({ show: false, webPreferences: { session: account, sandbox: true } });
  await window.loadURL(origin + "/");
  assert.equal(await window.webContents.executeJavaScript("globalThis.loaded"), true);
  await window.webContents.executeJavaScript("fetch('/renderer', {method:'HEAD'}).then(r => r.text())");
  await window.webContents.executeJavaScript(`new Promise(resolve => {
    const worker = new Worker('/worker.js');
    worker.onmessage = ({ data }) => { worker.terminate(); resolve(data); };
  })`);

  const secondWindow = new BrowserWindow({ show: false, webPreferences: { session: account, sandbox: true } });
  await secondWindow.loadURL(origin + "/");
  const releaseFirst = observed.bindWindow(account, window.webContents.id, "renderer-turn-a");
  const releaseSecond = observed.bindWindow(account, secondWindow.webContents.id, "renderer-turn-b");
  await window.webContents.executeJavaScript("fetch('/unrelated-analytics', {method:'POST'}).then(r => r.text())");
  await Promise.all([window, secondWindow].map((target, index) => {
    const options = { method: "POST",
      body: JSON.stringify({ client_prepare_state: index ? "success" : "sent" }),
      headers: index ? { "x-conduit-token": "synthetic-conduit-private" } : {} };
    return target.webContents.executeJavaScript(
      `fetch('/backend-api/f/conversation', ${JSON.stringify(options)}).then(r => r.text())`);
  }));
  const releaseAmbiguous = observed.bindWindow(account, window.webContents.id, "other-window-operation");
  await window.webContents.executeJavaScript("fetch('/backend-api/f/conversation', {method:'POST'}).then(r => r.text())");
  releaseAmbiguous();
  releaseFirst();
  releaseSecond();

  window.webContents.setWindowOpenHandler(() => ({ action: "allow", overrideBrowserWindowOptions: { show: false } }));
  const popupCreated = new Promise(resolve => window.webContents.once("did-create-window", resolve));
  await window.webContents.executeJavaScript("window.open('/popup'); void 0;");
  const popup = await popupCreated;
  if (popup.webContents.isLoading()) await new Promise(resolve => popup.webContents.once("did-stop-loading", resolve));

  const cross = http.createServer((request, response) => {
    served.push({ route: "/cors", method: request.method });
    response.setHeader("Access-Control-Allow-Origin", origin);
    response.setHeader("Access-Control-Allow-Methods", "POST, OPTIONS");
    response.setHeader("Access-Control-Allow-Headers", "content-type");
    response.end("ok");
  });
  await new Promise(resolve => cross.listen(0, "127.0.0.1", resolve));
  const crossUrl = "http://127.0.0.1:" + cross.address().port + "/cors";
  await window.webContents.executeJavaScript("fetch(" + JSON.stringify(crossUrl) +
    ", {method:'POST', headers:{'content-type':'application/json'}, body:'{}'}).then(r => r.text())");

  const fetchText = response => response.then(value => value.text());
  await fetchText(account.fetch(origin + "/without-opt-in", { method: "OPTIONS" }));
  await fetchText(guest.fetch(origin + "/guest"));
  await fetchText(net.fetch(origin + "/default"));
  await fetchText(account.fetch(origin + "/redirect"));
  await fetchText(observed.fetchFor(account, "message-upload")(origin + "/signed?token=synthetic-query-private",
    { method: "PUT", body: "synthetic-upload-private" }));
  const prep = origin + "/backend-api/f/conversation/prepare?auth=synthetic-query-private";
  await Promise.all([
    ["message-a", "token_wrong_type", "field_object"],
    ["message-b", "invalid_utf8", "unparsed"]
  ].map(async ([messageId, validation, shape]) => {
    const response = await observed.fetchFor(account, messageId)(prep, { method: "POST" }, true);
    await response.text();
    observed.annotate(response, validation, shape);
  }));
  await assert.rejects(() => account.fetch(origin + "/socket-failure", { method: "PATCH" }));
  // Node's independent stack is a negative control for the provider egress guard.
  await fetchText(globalThis.fetch(origin + "/unmanaged", { method: "DELETE" }));
  await observed.close();

  const rows = new Map();
  for (const event of frames.filter(frame => frame.event === "http-observation")) {
    const key = `${event.sessionId}/${event.requestId}/${event.hop}`;
    rows.set(key, { ...rows.get(key), ...event });
  }
  const requests = [...rows.values()];
  const histogram = methods => methods.sort().join(" ");
  // Chromium can retry a broken socket below webRequest under the same request ID.
  assert.equal(histogram(requests.filter(row => row.method !== "PATCH").map(row => row.method)),
    histogram(served.filter(row => !["/unmanaged", "/socket-failure"].includes(row.route)).map(row => row.method)));
  assert.ok(requests.some(row => row.category === "asset"));
  assert.ok(requests.some(row => row.method === "OPTIONS" && !row.messageId));
  assert.ok(requests.some(row => row.method === "HEAD"));
  assert.ok(requests.some(row => row.outcome === "network_failure" && row.method === "PATCH"));
  assert.ok(requests.some(row => row.outcome === "redirected" && row.status === 302));
  assert.ok(requests.some(row => row.method === "PUT" && row.messageId === "message-upload"));
  assert.ok(served.some(row => row.route === "/popup"));
  assert.ok(served.some(row => row.route === "/cors" && row.method === "OPTIONS"));
  const rendererTurns = requests.filter(row => row.route === "/backend-api/f/conversation");
  assert.deepEqual(rendererTurns.map(row => row.messageId ?? "connection").sort(),
    ["connection", "renderer-turn-a", "renderer-turn-b"]);
  assert.match(rendererTurns.find(row => row.messageId === "renderer-turn-a").requestSummary, /state sent \/ conduit absent$/);
  assert.match(rendererTurns.find(row => row.messageId === "renderer-turn-b").requestSummary, /state success \/ conduit present$/);
  assert.ok(requests.some(row => row.method === "POST" && row.route === "provider request" && !row.messageId));
  const prepares = requests.filter(row => row.route === "/backend-api/f/conversation/prepare");
  assert.deepEqual(prepares.map(row => [row.messageId, row.validation, row.responseShape]).sort(), [
    ["message-a", "token_wrong_type", "field_object"],
    ["message-b", "invalid_utf8", "unparsed"]
  ]);
  assert.ok(prepares.every(row => row.status === 200 && row.mediaType === "application/json"));
  assert.doesNotMatch(JSON.stringify(frames), /synthetic-(?:query|body|upload|conduit)-private/);
  assert.deepEqual(frames.at(-1), { event: "http-history-closed", sequence: frames.length - 1 });
  window.destroy();
  secondWindow.destroy();
  if (!popup.isDestroyed()) popup.destroy();
  server.close();
  cross.close();
  process.stdout.write("PASS: Electron request history\n", () => app.exit(0));
}

run().catch(error => process.stderr.write((error.stack ?? String(error)) + "\n", () => app.exit(1)));
setTimeout(() => app.exit(3), 20000).unref();
