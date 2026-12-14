const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const root = path.resolve(__dirname, "..");
const chatgpt = require("../integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js");

function jsonResponse(value, status = 200) {
  return new Response(JSON.stringify(value), { status,
    headers: { "content-type": "application/json" } });
}
function mockSession(fetch) {
  return { fetch, cookies: { get: async () => [], set: async () => {} } };
}

test("browser operations use one Electron host with ordered scoped events", () => {
  const electron = fs.readFileSync(path.join(root, "electron/main.js"), "utf8");
  const transport = fs.readFileSync(path.join(root,
    "transports/Mezhs.Browser.Electron/ElectronBrowserTransport.cs"), "utf8");
  const contract = fs.readFileSync(path.join(root,
    "transports/Mezhs.Browser.Abstractions/IChatBrowserTransport.cs"), "utf8");
  assert.match(electron, /requestUrl\.pathname === "\/invoke"/);
  assert.match(electron, /queueProviderOperation\(body\)/);
  assert.match(electron, /acknowledgeOperationEvents/);
  assert.match(electron, /queueOperationEvent/);
  assert.match(electron, /request\.arguments\?\.turnMessageId/);
  assert.match(transport, /OperationPollInterval = TimeSpan\.FromMilliseconds\(100\)/);
  assert.match(transport, /InvokeWithEventsAsync/);
  assert.match(contract, /BrowserStreamProtocolException/);
  assert.match(contract, /BrowserOperationProgress/);
  assert.doesNotMatch(contract, /BrowserWebRequest|BrowserWebResponse/);
});

test("browser authorization allows bounded upstream probes and exposes safe session stages", () => {
  const transport = fs.readFileSync(path.join(root,
    "transports/Mezhs.Browser.Electron/ElectronBrowserTransport.cs"), "utf8");
  const session = fs.readFileSync(path.join(root,
    "src/Mezhs.Integration.Browser/BrowserAccountSession.cs"), "utf8");
  assert.match(transport, /Timeout = TimeSpan\.FromSeconds\(30\)/,
    "the local authorization request may await the external provider probe");
  assert.match(session, /Waiting for browser transport/);
  assert.match(session, /Starting browser host/);
  assert.match(session, /Waiting for browser account authorization/);
  assert.match(session, /Checking browser account authorization/);
  assert.doesNotMatch(session, /reportStage\?\.Invoke\([^)]*(?:token|cookie|url|header|secret)/i,
    "progress stages must not expose provider secrets");
});

test("authorization reuses a successful session lookup without fetching models", async () => {
  let requests = 0;
  const session = mockSession(async url => {
    requests++;
    assert.equal(new URL(String(url)).pathname, "/api/auth/session");
    return jsonResponse({ accessToken: "valid-token" });
  });
  assert.equal(await chatgpt.isAuthorized({ webContents: { session } }), true);
  assert.equal(await chatgpt.isAuthorized({ webContents: { session } }), true);
  assert.equal(requests, 1);
});

test("authorization releases a failed session response body", async () => {
  let cancellations = 0;
  const unreadBody = () => new ReadableStream({
    start(controller) { controller.enqueue(new TextEncoder().encode("{}")); },
    cancel() { cancellations++; }
  });
  const rejected = mockSession(async url => {
    assert.equal(new URL(String(url)).pathname, "/api/auth/session");
    return new Response(unreadBody(), { status: 401 });
  });
  assert.equal(await chatgpt.isAuthorized({ webContents: { session: rejected } }), false);
  assert.equal(cancellations, 1, "failed auth response must release its unread body");
});

test("ChatGPT account JavaScript contains only native hook and browser session policy", () => {
  assert.equal(chatgpt.operations.newChat, undefined);
  assert.equal(chatgpt.operations.send, undefined);
  assert.equal(chatgpt.operations.typedHttp, undefined);
  assert.equal(typeof chatgpt.operations.sendPrompt, "function");
  assert.equal(typeof chatgpt.http.fetch, "function");
  assert.equal(typeof chatgpt.http.nativeHooks.chatgptTurn, "function");
  const entry = fs.readFileSync(path.join(root,
    "integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js"), "utf8");
  assert.doesNotMatch(entry, /sendAccountMessage|require\(['"].*account-messages/);
  const protocol = fs.readFileSync(path.join(root,
    "integrations/Mezhs.Integrations.ChatGpt/ChatGptAccountProtocol.cs"), "utf8");
  const httpBase = fs.readFileSync(path.join(root,
    "src/Mezhs.Integration.Browser/HttpAccountIntegrationBase.cs"), "utf8");
  assert.match(httpBase, /CallStreamAsync/);
  assert.match(httpBase, /http\.PollAsync\(/);
  assert.match(httpBase, /request\.MessageId, Report, cancellationToken/);
  assert.match(protocol, /ChatGptConversationState\.Inspect/);
  assert.match(protocol, /ChatGptAccountFiles\.UploadAsync/);
});

test("browser-native Sentinel and conduit preparation run once on exact turn", async () => {
  const requests = [];
  const session = mockSession(async (url, options = {}) => {
    const target = new URL(String(url));
    requests.push({ path: target.pathname, method: options.method, headers: options.headers });
    if (target.pathname === "/api/auth/session")
      return jsonResponse({ accessToken: "private-token", user: { id: "account-1" } });
    if (target.pathname === "/backend-api/f/conversation/prepare")
      return jsonResponse({ conduit_token: "server-conduit" });
    throw new Error("Unexpected network request.");
  });
  let scriptCount = 0;
  const window = { webContents: { executeJavaScript: async source => {
    scriptCount++;
    assert.match(source, /lXE/);
    assert.doesNotMatch(source, /document\.querySelector/);
    return { forceLogin: false, headers: {
      "openai-sentinel-chat-requirements-token": "native-requirements",
      "openai-sentinel-proof-token": "native-proof"
    } };
  } } };
  const args = { clientSessionId: "b534dc12-6ee8-4f33-886b-dc112c04801a",
    prepare: { action: "next", model: "chosen", partial_query: { content: { parts: ["hello"] } } } };
  const headers = await chatgpt.http.nativeHooks.chatgptTurn({
    window, session, endpoint: "/backend-api/f/conversation", args,
    signal: new AbortController().signal
  });
  assert.equal(scriptCount, 1);
  assert.equal(headers["x-conduit-token"], "server-conduit");
  assert.equal(headers["openai-sentinel-chat-requirements-token"], "native-requirements");
  assert.equal(headers["x-openai-target-path"], "/backend-api/f/conversation");
  assert.ok(requests.some(x => x.path === "/backend-api/f/conversation/prepare" &&
    x.method === "POST"));
  assert.equal(requests.filter(x => x.path === "/backend-api/f/conversation").length, 0);
  await assert.rejects(chatgpt.http.nativeHooks.chatgptTurn({
    window, session, endpoint: "/backend-api/files", args
  }), /Invalid ChatGPT native turn preparation/);
});

test("temporary account turn navigates its own window before preparation", async () => {
  const calls = [];
  let url = "https://chatgpt.com/";
  const session = mockSession(async (target) => {
    const path = new URL(String(target)).pathname;
    calls.push(path);
    if (path === "/api/auth/session") return jsonResponse({ accessToken: "synthetic-token", user: { id: "account-1" } });
    if (path === "/backend-api/f/conversation/prepare") return jsonResponse({ conduit_token: "synthetic-conduit" });
    throw new Error("Unexpected network request.");
  });
  const window = {
    loadURL: async target => { calls.push("navigate"); url = target; },
    webContents: { getURL: () => url, executeJavaScript: async () => ({ forceLogin: false, headers: { "openai-sentinel-chat-requirements-token": "synthetic-requirements" } }) }
  };
  const args = { temporaryChat: true, clientSessionId: "b534dc12-6ee8-4f33-886b-dc112c04801a", prepare: { action: "next" } };
  const turn = () => chatgpt.http.nativeHooks.chatgptTurn({ window, session, args, endpoint: "/backend-api/f/conversation" });
  await turn();
  await turn();
  assert.equal(url, "https://chatgpt.com/?temporary-chat=true");
  assert.equal(calls[0], "navigate");
  assert.equal(calls.filter(call => call === "navigate").length, 1);
  assert.equal(calls.filter(call => call === "/backend-api/f/conversation/prepare").length, 2);
});

test("account native modules do not use DOM composer or debugger submission", () => {
  const directory = path.join(root, "integrations/Mezhs.Integrations.ChatGpt/browser/modules");
  const transport = fs.readFileSync(path.join(directory, "account-transport.js"), "utf8");
  assert.doesNotMatch(transport, /document\.querySelector|sendInputEvent|Network\.requestWillBeSent/);
  const entry = fs.readFileSync(path.join(directory, "entry.js"), "utf8");
  const guestOnly = entry.indexOf("  pageOperations: {");
  assert.ok(guestOnly >= 0, "Guest page operations are retained independently");
  const accountSection = entry.slice(0, guestOnly);
  assert.doesNotMatch(accountSection, /document\.querySelector|sendInputEvent|Network\.requestWillBeSent/);
  assert.match(entry.slice(guestOnly), /document\.querySelector/,
    "Unrelated guest composer must remain present");
});
