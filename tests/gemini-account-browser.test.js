const assert = require("node:assert/strict");
const test = require("node:test");
const gemini = require("../integrations/Mezhs.Integrations.Gemini/browser/gemini.ts");

const providerId = "0123456789abcdef";
const chatUrl = gemini.homeUrl + "/" + providerId;
function browser() {
  let fingerprint = "account-a";
  let url = gemini.homeUrl;
  const calls = [];
  const window = {
    async loadURL(target) { url = target; },
    webContents: { session: {}, getURL: () => url, executeJavaScript: async () => fingerprint }
  };
  const page = { async invoke(operation, args) {
    calls.push({ operation, args });
    return { text: "reply", providerId, chatUrl };
  } };
  return { window, page, calls, setFingerprint(value) { fingerprint = value; } };
}

test("account marker and conversation ownership are scoped to the authorized session", async () => {
  const b = browser();
  assert.equal(await gemini.isAuthorized(b.window), true);
  const marker = gemini.authorizedAccountMarker(b.window);
  const args = { accountMarker: marker, chatId: "local-a", prompt: "hello", newChat: true };
  await gemini.operations.sendAccountTurn({ ...b, args });
  assert.equal(b.calls[0].operation, "sendPrompt");
  const continuation = { ...args, newChat: false, providerId, remoteChatUrl: chatUrl };
  await gemini.operations.sendAccountTurn({ ...b, args: continuation });
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args: { ...continuation, chatId: "local-b" } }), /ownership/);
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args: { ...continuation, remoteChatUrl: "https://example.com/app/" + providerId } }), /target/);
  b.setFingerprint("account-b");
  assert.equal(await gemini.isAuthorized(b.window), true);
  const nextMarker = gemini.authorizedAccountMarker(b.window);
  assert.notEqual(nextMarker, marker);
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args: continuation }), /ownership/);
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args: { ...continuation, accountMarker: nextMarker } }), /ownership/);
  assert.equal(b.calls.length, 2);
  b.setFingerprint(null);
  assert.equal(await gemini.isAuthorized(b.window), false);
  assert.equal(gemini.authorizedAccountMarker(b.window), undefined);
});

test("uncertain page failure never triggers another submission", async () => {
  const b = browser();
  await gemini.isAuthorized(b.window);
  const args = { accountMarker: gemini.authorizedAccountMarker(b.window), chatId: "local", prompt: "hello", newChat: true };
  let submissions = 0;
  b.page.invoke = async () => { submissions++; throw new Error("outcome is uncertain"); };
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args }), /uncertain/);
  assert.equal(submissions, 1);
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args: { ...args, newChat: false, providerId, remoteChatUrl: chatUrl } }), /ownership/);
  assert.equal(submissions, 1);
});

test("a failed continuation invalidates its previous ownership binding", async () => {
  const b = browser();
  await gemini.isAuthorized(b.window);
  const args = { accountMarker: gemini.authorizedAccountMarker(b.window), chatId: "local", prompt: "hello", newChat: true };
  await gemini.operations.sendAccountTurn({ ...b, args });
  const continuation = { ...args, newChat: false, providerId, remoteChatUrl: chatUrl };
  let attempts = 0;
  b.page.invoke = async () => { attempts++; throw new Error("outcome is uncertain"); };
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args: continuation }), /uncertain/);
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args: continuation }), /ownership/);
  assert.equal(attempts, 1);
});

async function exercisePage({ previous = false, missing = false, incomplete = false, changedAccount = false } = {}) {
  const names = ["location", "document", "HTMLElement", "InputEvent"];
  const originals = new Map(names.map(name => [name, global[name]]));
  const originalNow = Date.now;
  const email = "test@example.invalid";
  const fingerprint = require("node:crypto").createHash("sha256").update(email).digest("hex");
  let clock = 0, clicks = 0;
  const prompt = "hello";
  const control = () => ({ getClientRects: () => [{}], getAttribute: () => null });
  const editor = { ...control(), innerText: "", focus() {}, dispatchEvent() {} };
  const feedback = control();
  const turn = done => ({
    querySelector(selector) {
      if (selector === "user-query") return { querySelectorAll: () => [{ innerText: prompt }] };
      if (selector === "model-response .model-response-text") return { innerText: "same reply" };
      return null;
    },
    querySelectorAll(selector) {
      return selector === "model-response" || done ? [feedback] : [];
    }
  });
  const old = turn(true), fresh = turn(!incomplete);
  const send = { ...control(), click() { clicks++; global.location = new URL(chatUrl); } };
  Date.now = () => clock;
  global.location = new URL(previous ? chatUrl : gemini.homeUrl);
  global.HTMLElement = class {};
  global.HTMLElement.prototype.click = function () { this.click(); };
  global.InputEvent = class {};
  global.document = {
    execCommand(command, _, value) { if (command === "insertText") editor.innerText = value; return true; },
    querySelectorAll(selector) {
      if (selector === "[aria-label]") return [{ getAttribute: () => "Google Account: Test (" + (changedAccount ? "other@example.invalid" : email) + ")" }];
      if (selector.includes("infinite-scroller")) return [...(previous ? [old] : []), ...(clicks && !missing ? [fresh] : [])];
      if (selector.includes("rich-textarea")) return [editor];
      if (selector.includes("Send")) return [send];
      return [];
    }
  };
  try {
    const operation = gemini.pageOperations.sendPrompt({
      args: { prompt, fingerprint, newChat: !previous, target: previous ? chatUrl : gemini.homeUrl },
      sleep: async ms => { clock += ms; }
    });
    if (changedAccount) await assert.rejects(operation, /account identity changed/);
    else if (missing || incomplete) await assert.rejects(operation, /completion could not be established/);
    else assert.deepEqual(await operation, { text: "same reply", providerId, chatUrl });
    assert.equal(clicks, changedAccount ? 0 : 1);
  } finally {
    Date.now = originalNow;
    for (const [name, value] of originals) {
      if (value === undefined) delete global[name]; else global[name] = value;
    }
  }
}

test("candidate DOM contract correlates a new turn even with identical reply text", () => exercisePage({ previous: true }));
test("candidate DOM contract never returns an old reply", () => exercisePage({ previous: true, missing: true }));
test("candidate DOM contract requires the turn completion controls", () => exercisePage({ incomplete: true }));
test("candidate DOM contract rejects changed authorization before submission", () => exercisePage({ changedAccount: true }));

test("authorization operation failures are surfaced and invalidate ownership", async () => {
  const b = browser();
  await gemini.isAuthorized(b.window);
  assert.ok(gemini.authorizedAccountMarker(b.window));
  b.window.webContents.executeJavaScript = async () => { throw new Error("renderer failed"); };
  await assert.rejects(gemini.isAuthorized(b.window), /authorization check failed/);
  assert.equal(gemini.authorizedAccountMarker(b.window), undefined);
});

test("conversation ownership storage is bounded and evicted continuations fail closed", async () => {
  const b = browser();
  await gemini.isAuthorized(b.window);
  const accountMarker = gemini.authorizedAccountMarker(b.window);
  for (let i = 0; i <= 256; i++) {
    const id = i.toString(16).padStart(16, "0");
    b.page.invoke = async () => ({ text: "reply", providerId: id, chatUrl: gemini.homeUrl + "/" + id });
    await gemini.operations.sendAccountTurn({ ...b, args: { accountMarker, chatId: String(i), prompt: "hello", newChat: true } });
  }
  const evicted = "0000000000000000";
  b.page.invoke = async () => { throw new Error("Evicted conversation must not reach submission"); };
  await assert.rejects(gemini.operations.sendAccountTurn({ ...b, args: {
    accountMarker, chatId: "0", prompt: "follow-up", newChat: false,
    providerId: evicted, remoteChatUrl: gemini.homeUrl + "/" + evicted
  } }), /ownership/);
});
