// Contract tests for Grok authentication, API-backed model discovery, and native UI send.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const grokFile = path.join(
  __dirname,
  "..",
  "integrations",
  "Mezhs.Integrations.Grok",
  "browser",
  "grok.ts"
);

function loadGrokModule() {
  const source = fs.readFileSync(grokFile, "utf8");
  const localModule = { exports: {} };
  new Function("module", "require", source)(localModule, require);
  return localModule.exports;
}

function fakeBrowser({ authorized = true } = {}) {
  const loaded = [];
  const pageCalls = [];
  return {
    loaded,
    pageCalls,
    window: {
      async loadURL(url) {
        loaded.push(url);
      },
      webContents: {
        getURL: () => "https://grok.com/",
        session: {
          cookies: {
            async get() {
              return authorized ? [{ name: "sso", value: "session" }] : [];
            }
          }
        }
      }
    },
    page: {
      async invoke(operation, args) {
        pageCalls.push({ operation, args });
        if (operation === "models") {
          return {
            models: [{ id: "auto", name: "Auto" }, { id: "expert", name: "Expert" }],
            defaultModelId: "auto"
          };
        }
        if (operation === "selectModel") return true;
        if (operation === "sendPrompt") {
          return {
            text: "reply",
            chatUrl: "https://grok.com/c/test"
          };
        }
        throw new Error(`Unexpected page operation '${operation}'.`);
      }
    }
  };
}

async function withChangedModelPicker(run, delayed = false) {
  const names = [
    "fetch", "window", "document", "HTMLElement",
    "PointerEvent", "MouseEvent", "KeyboardEvent", "getComputedStyle"
  ];
  const originals = new Map(names.map(name => [name, global[name]]));
  let current = "Fast";
  let expanded = false;
  let ready = !delayed;

  class FakeEvent {
    constructor(type, init = {}) {
      this.type = type;
      Object.assign(this, init);
    }
  }

  const trigger = {
    id: "",
    textContent: current,
    getAttribute(name) {
      if (name === "aria-label") return "Choose model";
      if (name === "aria-haspopup") return "dialog";
      if (name === "aria-expanded") return expanded ? "true" : "false";
      return null;
    },
    querySelector() {
      return null;
    },
    getBoundingClientRect() {
      return { left: 0, top: 0, width: 120, height: 32 };
    },
    dispatchEvent(event) {
      if (event.type === "pointerdown") expanded = true;
      if (event.type === "keydown" && event.key === "Escape") expanded = false;
      return true;
    }
  };

  const row = {
    id: "",
    textContent: "Expert",
    getAttribute(name) {
      if (name === "aria-disabled") return "false";
      return null;
    },
    matches() {
      return false;
    },
    querySelector(selector) {
      return selector === "span.font-semibold" ? { textContent: "Expert" } : null;
    },
    _click() {
      current = "Expert";
      trigger.textContent = current;
      expanded = false;
    }
  };

  global.fetch = async () => new Response(JSON.stringify({
    modes: [
      { id: "fast", title: "Fast", availability: { available: {} } },
      { id: "expert", title: "Expert", availability: { available: {} } }
    ],
    defaultModeId: "fast"
  }), {
    status: 200,
    headers: { "content-type": "application/json" }
  });
  global.window = {};
  global.PointerEvent = FakeEvent;
  global.MouseEvent = FakeEvent;
  global.KeyboardEvent = FakeEvent;
  global.HTMLElement = class HTMLElement {};
  global.HTMLElement.prototype.click = function () {
    this._click?.();
  };
  global.getComputedStyle = () => ({ display: "block", visibility: "visible" });
  global.document = {
    getElementById() {
      return null;
    },
    querySelector() {
      return null;
    },
    querySelectorAll(selector) {
      if (selector === 'button[aria-haspopup="menu"]') return [];
      if (selector === "button") return ready ? [trigger] : [];
      if (selector === '[role="menuitem"]') return expanded && !delayed ? [row] : [];
      if (selector === '[role="menuitemcheckbox"]') return expanded && delayed ? [row] : [];
      if (selector === '[role="menuitemradio"]' || selector === '[role="option"]') return [];
      if (selector === "span.font-semibold") return [];
      return [];
    }
  };

  try {
    return await run({ trigger, row, current: () => current, render: () => { ready = true; } });
  } finally {
    for (const [name, value] of originals) {
      if (value === undefined) delete global[name];
      else global[name] = value;
    }
  }
}

test("Grok keeps model discovery semantic but sends through the native UI", () => {
  const grok = loadGrokModule();
  const source = fs.readFileSync(grokFile, "utf8");

  assert.equal(typeof grok.pageOperations?.models, "function");
  assert.equal(typeof grok.pageOperations?.selectModel, "function");
  assert.equal(typeof grok.pageOperations?.sendPrompt, "function");
  assert.match(source, /\/rest\/modes/);
  assert.deepEqual(grok.requestHistory.rendererSubmissions, ["/rest/app-chat/conversations/new"]);
  assert.doesNotMatch(source.replace(/^ +rendererSubmissions: \["\/rest\/app-chat\/conversations\/new"\],\r?$/m, ""),
    /\/rest\/app-chat\/conversations\/new/);
  assert.match(source, /PointerEvent\("pointerdown"/);
  assert.match(source, /data-testid=\\?"chat-submit/);
  assert.doesNotMatch(source, /executeJavaScript/);
});

test("Grok authorization follows the persistent Grok session cookie", async () => {
  const grok = loadGrokModule();
  const { window } = fakeBrowser();
  assert.equal(await grok.isAuthorized(window), true);
  const marker = grok.authorizedAccountMarker(window);
  assert.ok(marker);
  assert.equal(await grok.isAuthorized(window), true);
  assert.equal(grok.authorizedAccountMarker(window), marker);
  window.webContents.session.cookies.get = async () => [{ name: "sso", value: "different-session" }];
  assert.equal(await grok.isAuthorized(window), true);
  assert.notEqual(grok.authorizedAccountMarker(window), marker);
  assert.equal(
    await grok.isAuthorized(fakeBrowser({ authorized: false }).window),
    false
  );
});

test("Grok model discovery follows the current account catalog contract", async () => {
  const grok = loadGrokModule();
  const originalFetch = global.fetch;
  let request;
  global.fetch = async (url, options) => {
    request = { url: String(url), options };
    return new Response(JSON.stringify({
      modes: [
        { id: "auto", title: "Auto", availability: { available: {} } },
        { id: "expert", title: "Expert", availability: { available: {} } },
        { id: "heavy", title: "Heavy", availability: { requiresUpgrade: { message: "Upgrade" } } },
        { id: "disabled", title: "Disabled" },
        { id: "auto", title: "Duplicate Auto", availability: { available: {} } }
      ],
      defaultModeId: "auto"
    }), {
      status: 200,
      headers: { "content-type": "application/json" }
    });
  };

  try {
    assert.deepEqual(
      await grok.pageOperations.models({}),
      {
        models: [{ id: "auto", name: "Auto" }, { id: "expert", name: "Expert" }],
        defaultModelId: "auto"
      }
    );
    assert.equal(request.url, "https://grok.com/rest/modes");
    assert.equal(request.options.method, "POST");
    assert.equal(request.options.headers["Content-Type"], "application/json");
    assert.deepEqual(JSON.parse(request.options.body), {
      locale: globalThis.navigator?.language || "en-US"
    });
    assert.equal(request.options.credentials, "include");
    assert.equal(request.options.cache, "no-store");
  } finally {
    global.fetch = originalFetch;
  }
});

test("Grok selectModel survives picker selector changes", async () => {
  const grok = loadGrokModule();
  await withChangedModelPicker(async ({ current }) => {
    global.fetch = async () => { throw new Error("picker must use the supplied catalog"); };
    const result = await grok.pageOperations.selectModel({
      args: {
        model: "expert",
        catalog: {
          models: [{ id: "fast", name: "Fast" }, { id: "expert", name: "Expert" }],
          defaultModelId: "fast"
        }
      },
      sleep: async () => {}
    });
    assert.equal(result, true);
    assert.equal(current(), "Expert");
  });
});

test('Grok waits for delayed model picker and selects checkbox menu row', async () => {
  const grok = loadGrokModule();
  await withChangedModelPicker(async ({ current, render }) => {
    assert.equal(await grok.pageOperations.selectModel({
      args: { model: 'expert', catalog: { models: [{ id: 'fast', name: 'Fast' }, { id: 'expert', name: 'Expert' }], defaultModelId: 'fast' } },
      sleep: async () => render()
    }), true);
    assert.equal(current(), 'Expert');
  }, true);
});

test("Grok selecting the sole available provider mode does not require a model picker", async () => {
  const grok = loadGrokModule();
  const names = ["fetch", "document", "navigator"];
  const originals = new Map(names.map(name => [name, global[name]]));

  global.fetch = async () => { throw new Error("picker must use the supplied catalog"); };
  global.document = {
    getElementById() {
      throw new Error("default mode should not query the DOM");
    },
    querySelector() {
      throw new Error("default mode should not query the DOM");
    },
    querySelectorAll() {
      throw new Error("default mode should not query the DOM");
    }
  };

  try {
    assert.equal(await grok.pageOperations.selectModel({
      args: {
        model: "fast",
        catalog: { models: [{ id: "fast", name: "Fast" }], defaultModelId: "fast" }
      },
      sleep: async () => {}
    }), true);
  } finally {
    for (const [name, value] of originals) {
      if (value === undefined) delete global[name];
      else global[name] = value;
    }
  }
});

async function verifyReplyDetection(missingReply, currentDom = false) {
  const grok = loadGrokModule();
  const names = [
    "document", "window", "location", "HTMLElement", "InputEvent",
    "getComputedStyle", "getSelection"
  ];
  const originals = new Map(names.map(name => [name, global[name]]));
  let clicks = 0;
  let clock = 0;
  const originalNow = Date.now;
  Date.now = () => clock;

  const element = (text = "") => ({
    tagName: "DIV",
    textContent: text,
    getBoundingClientRect: () => ({ width: 100, height: 30 }),
    matches: () => false,
    dispatchEvent: () => true,
    _focus: () => {},
    _click: () => {}
  });
  const editor = element();
  const send = element();
  send._click = () => { clicks++; };
  const reply = element("GROK_OK");
  const previousReply = element("GROK_PREVIOUS");
  const container = element("promptGROK_OKSuggestion oneSuggestion two");

  global.window = {};
  global.location = { href: "https://grok.com/c/test" };
  global.InputEvent = class InputEvent {};
  global.HTMLElement = class HTMLElement {};
  global.HTMLElement.prototype.focus = function () { this._focus?.(); };
  global.HTMLElement.prototype.click = function () { this._click?.(); };
  global.getComputedStyle = () => ({ display: "block", visibility: "visible" });
  global.getSelection = () => ({ removeAllRanges() {}, addRange() {} });
  global.document = {
    execCommand: () => true,
    createRange: () => ({ selectNodeContents() {} }),
    querySelectorAll(selector) {
      if (selector === 'div[data-testid="chat-input"] div[contenteditable="true"]')
        return [editor];
      if (selector === 'button[data-testid="chat-submit"]') return [send];
      if (currentDom && selector === '[data-testid="assistant-message"] [class~="sd:whitespace-normal"]') return clicks && !missingReply ? [previousReply, reply] : [previousReply];
      if (!clicks || missingReply) return [];
      if (selector === ".response-content-markdown") return currentDom ? [previousReply] : [reply];
      if (selector === "#last-reply-container") return [container];
      return [];
    }
  };

  try {
    const operation = grok.pageOperations.sendPrompt({
      args: { prompt: "prompt" },
      sleep: async ms => { clock += ms; }
    });
    if (missingReply) {
      await assert.rejects(operation, /timed out after submission; outcome is uncertain/);
      assert.equal(clock, 300000);
    } else {
      const result = await operation;
      assert.equal(result.text, "GROK_OK");
      assert.equal(result.chatUrl, "https://grok.com/c/test");
    }
    assert.equal(clicks, 1);
  } finally {
    Date.now = originalNow;
    for (const [name, value] of originals) {
      if (value === undefined) delete global[name];
      else global[name] = value;
    }
  }
}

test("Grok reply extraction prefers the specific response over its surrounding container", () => verifyReplyDetection(false));

test("Grok missing response terminates without resubmission", () => verifyReplyDetection(true));

test("Grok extracts the latest assistant content from the current DOM", () => verifyReplyDetection(false, true));

test("Grok does not return the previous assistant message when the current reply is missing", () => verifyReplyDetection(true, true));

test("Grok model discovery uses the current provider page", async () => {
  const grok = loadGrokModule();
  const fake = fakeBrowser();

  const result = await grok.operations.getModels({
    window: fake.window,
    page: fake.page,
    args: {}
  });

  assert.deepEqual(result, {
    models: [{ id: "auto", name: "Auto" }, { id: "expert", name: "Expert" }],
    defaultModelId: "auto"
  });
  assert.deepEqual(fake.loaded, []);
  assert.deepEqual(fake.pageCalls, [{ operation: "models", args: {} }]);
});

test("Grok new chat selects the requested discovered mode before native send", async () => {
  const grok = loadGrokModule();
  const fake = fakeBrowser();
  const catalog = {
    models: [{ id: "auto", name: "Auto" }, { id: "expert", name: "Expert" }],
    defaultModelId: "auto"
  };

  const result = await grok.operations.newChat({
    window: fake.window,
    page: fake.page,
    args: { prompt: "hello", model: "expert", catalog }
  });

  assert.equal(fake.loaded[0], "https://grok.com/");
  assert.equal(result.text, "reply");
  assert.deepEqual(fake.pageCalls, [
    { operation: "selectModel", args: { model: "expert", catalog } },
    { operation: "sendPrompt", args: { prompt: "hello", model: "expert", catalog } }
  ]);
});

test("Grok default send does not touch the model picker", async () => {
  const grok = loadGrokModule();
  const fake = fakeBrowser();

  await grok.operations.newChat({
    window: fake.window,
    page: fake.page,
    args: { prompt: "hello" }
  });

  assert.deepEqual(fake.pageCalls, [
    { operation: "sendPrompt", args: { prompt: "hello" } }
  ]);
});
