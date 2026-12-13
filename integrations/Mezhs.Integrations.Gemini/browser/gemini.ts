module.exports = {
  name: "Gemini",
  homeUrl: "https://gemini.google.com/app",

  operations: {
    async stopGeneration({ window }) {
      // The send operation is in this same ephemeral window. This clicks
      // the provider's visible stop control, without implying server ack.
      return window.webContents.executeJavaScript(`(() => {
        const button = document.querySelector('button[aria-label*="Stop"], button[mattooltip*="Stop"]');
        if (!button || button.disabled) return { outcome: "unsupported" };
        button.click();
        return { outcome: "attempted" };
      })()`, true);
    },

    async sendPrompt({ window, args }) {
      if (args.newChat)
        await window.loadURL(module.exports.homeUrl);
      const prompt = JSON.stringify(String(args.prompt || ""));
      return window.webContents.executeJavaScript(`
        (async () => {
          const sleep = ms => new Promise(resolve => setTimeout(resolve, ms));
          const prompt = ${prompt};
          const assistantSelector = '.model-response-text, message-content, [data-test-id="model-response"], .response-content';
          const beforeCount = document.querySelectorAll(assistantSelector).length;
          let editor = null;
          const editorDeadline = Date.now() + 30000;
          while (!editor && Date.now() < editorDeadline) {
            editor = document.querySelector(
              'rich-textarea .ql-editor, .ql-editor[contenteditable="true"], [contenteditable="true"][role="textbox"], textarea'
            );
            if (!editor) await sleep(250);
          }
          if (!editor) return { ok: false, error: 'Gemini prompt editor was not found at ' + location.href };
          editor.focus();
          document.execCommand('selectAll', false, null);
          document.execCommand('insertText', false, prompt);
          editor.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: prompt }));

          let sendButton = null;
          const sendDeadline = Date.now() + 30000;
          while (Date.now() < sendDeadline) {
            sendButton = document.querySelector(
              'button[aria-label*="Send"], button.send-button, button[mattooltip*="Send"]'
            );
            if (sendButton && !sendButton.disabled) break;
            await sleep(250);
          }
          if (!sendButton || sendButton.disabled)
            return { ok: false, error: 'Gemini send button did not become available.' };
          sendButton.click();

          let lastText = '';
          let stableSamples = 0;
          while (true) {
            const messages = document.querySelectorAll(assistantSelector);
            const latest = messages[messages.length - 1];
            const text = latest?.innerText?.trim() || '';
            const stopButton = document.querySelector('button[aria-label*="Stop"], button[mattooltip*="Stop"]');
            if (messages.length > beforeCount && text && text === lastText) stableSamples++;
            else stableSamples = 0;
            lastText = text;
            if (text && !stopButton && stableSamples >= 6) return { ok: true, text };
            await sleep(500);
          }
        })()
      `, true);
    }
  }
};

// Account operations use the existing persistent browser and native page-operation boundary.
// DOM and route candidates require authenticated verification.
const { randomUUID } = require("node:crypto");
const accountMarkers = new WeakMap();
const maxConversationBindings = 256;
const conversationPath = /^\/app\/([0-9a-f]{16})$/i;

async function accountFingerprint() {
  if (location.origin !== "https://gemini.google.com" ||
      !/^\/app(?:\/[0-9a-f]{16})?\/?$/i.test(location.pathname) ||
      new URL(location.href).searchParams.has("authuser")) return null;
  const accounts = new Set([...document.querySelectorAll("[aria-label]")]
    .map(node => node.getAttribute("aria-label")?.trim())
    .filter(label => /^Google Account:\s*[\s\S]*\([^()@\s]+@[^()\s]+\)$/i.test(label || ""))
    .map(label => label.match(/\(([^()@\s]+@[^()\s]+)\)$/)[1].toLowerCase()));
  if (accounts.size !== 1) return null;
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode([...accounts][0]));
  return [...new Uint8Array(digest)].map(byte => byte.toString(16).padStart(2, "0")).join("");
}

module.exports.isAuthorized = async function (window) {
  const session = window.webContents.session;
  let fingerprint;
  try {
    fingerprint = await window.webContents.executeJavaScript("(" + accountFingerprint.toString() + ")()");
  } catch {
    accountMarkers.delete(session);
    throw new Error("Gemini account authorization check failed.");
  }
  if (!fingerprint) {
    accountMarkers.delete(session);
    return false;
  }
  if (accountMarkers.get(session)?.fingerprint !== fingerprint)
    accountMarkers.set(session, { fingerprint, marker: randomUUID(), conversations: new Map() });
  return true;
};

module.exports.authorizedAccountMarker = window => accountMarkers.get(window.webContents.session)?.marker;

// Candidate submission route; authenticated request attribution still requires live verification.
module.exports.requestHistory = {
  rendererSubmissions: ["/_/BardChatUi/data/assistant.lamda.BardFrontendService/StreamGenerate"]
};

module.exports.operations.sendAccountTurn = async function ({ window, page, args }) {
  const identity = accountMarkers.get(window.webContents.session);
  if (!identity || identity.marker !== args.accountMarker)
    throw new Error("Gemini account ownership is unavailable or changed.");
  if (!args.newChat && identity.conversations.get(args.chatId) !== args.providerId)
    throw new Error("Gemini conversation ownership cannot be established in this browser session.");
  const target = args.newChat ? module.exports.homeUrl : args.remoteChatUrl;
  const url = new URL(target);
  if (url.origin !== "https://gemini.google.com" || url.search || url.hash ||
      (args.newChat ? url.pathname !== "/app" : conversationPath.exec(url.pathname)?.[1] !== args.providerId))
    throw new Error("Invalid Gemini conversation target.");
  if (args.newChat || window.webContents.getURL() !== target) await window.loadURL(target);
  // An uncertain turn invalidates the previously established continuation.
  identity.conversations.delete(args.chatId);
  const result = await page.invoke("sendPrompt", { prompt: args.prompt, fingerprint: identity.fingerprint,
    newChat: args.newChat, target }, 370000);
  if (accountMarkers.get(window.webContents.session) !== identity ||
      !result?.providerId || conversationPath.exec(new URL(result.chatUrl).pathname)?.[1] !== result.providerId ||
      (!args.newChat && result.providerId !== args.providerId))
    throw new Error("Gemini conversation identity changed; submission outcome is uncertain.");
  if ([...identity.conversations.values()].includes(result.providerId))
    throw new Error("Gemini conversation belongs to another local chat; submission outcome is uncertain.");
  // Bound host-local ownership evidence; eviction makes later continuation fail closed.
  if (identity.conversations.size >= maxConversationBindings)
    identity.conversations.delete(identity.conversations.keys().next().value);
  identity.conversations.set(args.chatId, result.providerId);
  return result;
};

module.exports.pageOperations = {
  async sendPrompt({ args, sleep }) {
    const turns = () => [...document.querySelectorAll("infinite-scroller.chat-history > .conversation-container")];
    const visible = node => node && node.getClientRects().length > 0 && !node.disabled &&
      node.getAttribute("aria-disabled") !== "true";
    const button = (root, selector) => [...root.querySelectorAll(selector)].find(visible);
    const stop = () => button(document, "button[aria-label*='Stop' i], button[mattooltip*='Stop' i]");
    const completed = turn => !!turn && !!button(turn, "button[aria-label='Good response']") &&
      !!button(turn, "button[aria-label='Bad response']") && !stop();
    const normalize = value => String(value || "").replace(/\s+/g, " ").trim();
    const currentTarget = () => location.origin + location.pathname;
    const checkAccount = async () => {
      if (await accountFingerprint() !== args.fingerprint)
        throw new Error("Gemini account identity changed or could not be established.");
    };
    const wait = async (predicate, timeout) => {
      const deadline = Date.now() + timeout;
      do {
        const result = predicate();
        if (result) return result;
        await sleep(250);
      } while (Date.now() < deadline);
      return null;
    };
    const editor = await wait(() => {
      const candidate = [...document.querySelectorAll("rich-textarea .ql-editor, .ql-editor[contenteditable='true']")].find(visible);
      const history = turns();
      return candidate && (args.newChat ? history.length === 0 && !stop() : completed(history.at(-1))) ? candidate : null;
    }, 30000);
    if (!editor || currentTarget() !== args.target) throw new Error("Gemini conversation is not ready.");
    await checkAccount();
    const before = turns();
    editor.focus();
    document.execCommand("selectAll", false, null);
    if (!document.execCommand("insertText", false, args.prompt)) throw new Error("Gemini prompt insertion failed.");
    editor.dispatchEvent(new InputEvent("input", { bubbles: true, inputType: "insertText", data: args.prompt }));
    if (normalize(editor.innerText) !== normalize(args.prompt)) throw new Error("Gemini prompt insertion could not be verified.");
    const send = await wait(() => button(document, "button[aria-label*='Send' i], button.send-button"), 30000);
    if (!send) throw new Error("Gemini send control unavailable.");
    await checkAccount();
    if (currentTarget() !== args.target || stop() || turns().length !== before.length ||
        turns().some((turn, index) => turn !== before[index]) ||
        normalize(editor.innerText) !== normalize(args.prompt))
      throw new Error("Gemini conversation changed before submission.");
    HTMLElement.prototype.click.call(send);

    const deadline = Date.now() + 300000;
    while (Date.now() < deadline) {
      await checkAccount();
      const history = turns();
      const url = new URL(location.href);
      const providerId = conversationPath.exec(url.pathname)?.[1];
      if (url.origin !== "https://gemini.google.com" || (!args.newChat && currentTarget() !== args.target))
        throw new Error("Gemini navigated unexpectedly after submission; outcome is uncertain.");
      if (history.length > before.length + 1 || before.some((turn, index) => history[index] !== turn))
        throw new Error("Gemini turn association changed after submission; outcome is uncertain.");
      const turn = history.length === before.length + 1 ? history.at(-1) : null;
      const query = turn?.querySelector("user-query");
      const queryText = query && [...query.querySelectorAll(".query-text-line")].map(line => line.innerText).join("\n");
      const response = turn?.querySelector("model-response .model-response-text");
      const text = response?.innerText?.trim();
      if (text?.length > 1000000) throw new Error("Gemini response exceeds the supported size; outcome is uncertain.");
      if (providerId && queryText && normalize(queryText) === normalize(args.prompt) &&
          text && completed(turn) && turn.querySelectorAll("model-response").length === 1)
        return { text, providerId, chatUrl: url.origin + url.pathname };
      await sleep(500);
    }
    throw new Error("Gemini response completion could not be established; submission outcome is uncertain.");
  }
};
