const { createHash } = require('node:crypto');
const { ORIGIN, API, accessToken, requireToken, apiFetch, webApiHeaders, nativeAccountTurnHeaders,
  authorizedAccountMarker, forgetRejectedSession } = require('./account-transport.js');
const { sendPrompt, stopGeneration } = require('./guest.js');
const conversationPaths = ["/backend-api/conversation", API.conversation];
const preparePaths = conversationPaths.map(path => path + "/prepare");
const providerId = /^(?:g-p-)?[a-f0-9]{8}(?:-?[a-f0-9]{4}){3}-?[a-f0-9]{12}$/i;

function identity(value) {
  if (value == null) return "absent";
  if (value === "client-created-root") return "root";
  // Keep the identifiers comparable between requests without storing their values.
  return typeof value === "string" && providerId.test(value)
    ? createHash("sha256").update(value).digest("hex").slice(0, 16) : "other";
}

function describeConversationRequest(path, uploadData) {
  const prepare = preparePaths.includes(path);
  if (!prepare && !conversationPaths.includes(path)) return;
  const stage = prepare ? "Prepare" : "Send";
  if (!uploadData?.length) return stage + " body unavailable";
  let length = 0;
  const chunks = [];
  for (const { bytes } of uploadData) {
    if (!Buffer.isBuffer(bytes)) return stage + " body unavailable";
    length += bytes.length;
    if (length > 256 * 1024) return stage + " body too large";
    chunks.push(bytes);
  }
  let body;
  try { body = JSON.parse(Buffer.concat(chunks, length).toString("utf8")); }
  catch { return stage + " body unreadable"; }
  const known = (value, values) => value == null ? "absent" : values.includes(value) ? value : "other";
  const mode = body?.conversation_mode;
  const model = body?.model;
  const summary = [
    "Mode " + known(mode?.kind, ["primary_assistant", "gizmo_interaction"]),
    "project " + identity(mode?.gizmo_id),
    "conversation " + identity(body?.conversation_id),
    "parent " + identity(body?.parent_message_id),
    "model " + (typeof model === "string" && /^(?:auto|gpt-[a-z0-9.-]{1,48}|o[1-9][a-z0-9.-]{0,24})$/.test(model)
      ? model : known(model, [])),
    "effort " + known(body?.thinking_effort, ["minimal", "low", "medium", "standard", "high", "extended", "xhigh", "heavy", "max", "ultra"]),
    "state " + known(body?.client_prepare_state, ["none", "sent", "success", "failed"])
  ];
  if (prepare) {
    const content = body?.partial_query?.content;
    const parts = Array.isArray(content?.parts) ? content.parts : [];
    const textLength = parts.reduce((total, part) => total + (typeof part === "string" ? part.length : 0), 0);
    summary.push(
      "dispatch " + known(body?.client_prepare_dispatch, ["debounced", "immediate"]),
      "source " + known(body?.client_prepare_source, ["composer_editor_state", "context_change"]),
      "query " + known(content?.content_type, ["text", "multimodal_text"]),
      "query parts " + parts.length,
      "query text length " + textLength
    );
  }
  return summary.join(" / ");
}

module.exports = {
  name: "ChatGPT",
  homeUrl: ORIGIN + "/",
  requestHistory: {
    rendererSubmissions: conversationPaths,
    describeRequest: describeConversationRequest,
    describeRequestHeaders(path, headerNames) {
      if (conversationPaths.includes(path))
        return headerNames.some(name => name.toLowerCase() === "x-conduit-token") ? "conduit present" : "conduit absent";
    },
    routes: [
      API.session,
      ...preparePaths,
      ...conversationPaths.flatMap(path => [path + "/init", path + "/stop"]),
      "/backend-api/sentinel/chat-requirements",
      "/backend-api/sentinel/chat-requirements/prepare",
      "/backend-api/sentinel/chat-requirements/finalize",
      "/backend-api/models", "/backend-api/projects", "/backend-api/files",
      "/backend-api/settings/user_last_used_model_config"
    ],
    templates: [
      [/^\/backend-api\/(?:f\/)?conversation\/[^/]+$/, "/backend-api/conversation/{conversation}"],
      [/^\/backend-api\/files\/[^/]+(?:\/download)?$/, "/backend-api/files/{file}"]
    ]
  },
  // The Electron-owned HTTP executor handles validation, framing and delivery;
  // provider code supplies only the origin and authenticated fetch semantics.
  transfer: {
    origin: ORIGIN,
    // Only ChatGPT's known signed storage destinations may be accessed.
    signedHostSuffixes: [
      "blob.core.windows.net", "blob.core.usgovcloudapi.net",
      "blob.core.chinacloudapi.cn", "oaiusercontent.com",
      "openai.com", "chatgpt.com"
    ],
    uploadHeaderPrefix: "x-ms-",
    uploadHeaderDefaults: {
      "x-ms-blob-type": "BlockBlob",
      "x-ms-version": "2020-04-08"
    },
    async sameOriginDownload(session, url, signal, providerFetch = (target, options) => session.fetch(target, options)) {
      const token = await requireToken(session);
      const response = await providerFetch(url, {
        method: "GET", credentials: "include", redirect: "error",
        headers: { Authorization: "Bearer " + token },
        signal
      });
      if (response.status === 401) forgetRejectedSession(session, token);
      return response;
    }
  },
  http: {
    origin: ORIGIN,
    pathPrefix: "/backend-api/",
    async fetch({ session, endpoint, options, args, providerFetch }) {
      return apiFetch(session, await requireToken(session, args?.accountMarker), endpoint, options, providerFetch);
    },
    nativeHooks: {
      chatgptTurn: nativeAccountTurnHeaders,
      async chatgptWeb({ session, args, endpoint, signal }) {
        if (endpoint !== API.conversationInit ||
            typeof args?.clientSessionId !== "string")
          throw new Error("Invalid ChatGPT native HTTP preparation.");
        signal?.throwIfAborted();
        return webApiHeaders(session, endpoint, args.clientSessionId);
      }
    }
  },

  async isAuthorized(window) {
    return Boolean(await accessToken(window.webContents.session));
  },

  authorizedAccountMarker(window) {
    return authorizedAccountMarker(window.webContents.session);
  },

  operations: {
    // Aborts the active signed POST/SSE transport. The server may continue
    // computing; this is an attempted stop, never provider confirmation.
    async stopGeneration(context) {
      if (context.ephemeral === true)
        return stopGeneration(context);
      // Authenticated POST/SSE transport abort only; no provider confirmation.
      context.abort();
      return { outcome: "attempted" };
    },


    sendPrompt
  },

  pageOperations: {
    // Guest only: click the stop control in the same ephemeral context.
    stopGeneration() {
      const button = document.querySelector(
        'button[data-testid="stop-button"], button[aria-label="Stop streaming"], button[aria-label="Stop generating"]'
      );
      if (!button || button.disabled) return { outcome: "unsupported" };
      button.click();
      return { outcome: "attempted" };
    },

    async sendPrompt({ args, sleep }) {
      const fail = (errorCode, error, submissionAttempted = false) =>
        ({ ok: false, errorCode, error, submissionAttempted });
      // A visible login wall is evidence; the ordinary sign-in button in the header is not.
      const loginRequired = () => [...document.querySelectorAll(
        '[role="dialog"], [role="alertdialog"], [data-testid="login-required"]'
      )].some(element =>
        /log in|sign in|sign up|create an account/i.test(element.innerText || '') &&
        /continue|chat|send|start/i.test(element.innerText || '')
      );
      const loginFailure = attempted => fail('guest_login_required',
        'ChatGPT visibly requires login before continuing as a guest.', attempted);
      const editorSelector = [
        '#prompt-textarea', '#mobile-composer-prompt', '[data-mobile-composer-prompt]',
        'textarea[name="prompt-textarea"]', '[data-testid="prompt-textarea"]',
        '.ProseMirror[contenteditable="true"]', '[contenteditable="true"][role="textbox"]',
        '[contenteditable="true"][data-virtualkeyboard="true"]'
      ].join(', ');
      const legacySelector = '[data-message-author-role="assistant"]';
      const octaneSelector = '[data-conversation-transcript] [data-message-role="assistant"]';
      const userSelector = '[data-conversation-transcript] [data-message-role="user"], [data-message-author-role="user"]';
      const legacyBefore = document.querySelectorAll(legacySelector).length;
      const octaneBefore = document.querySelectorAll(octaneSelector).length;
      const usersBefore = document.querySelectorAll(userSelector).length;

      let editor = null;
      for (let i = 0; i < 120 && !editor; i++) {
        if (loginRequired()) return loginFailure(false);
        editor = document.querySelector(editorSelector);
        if (!editor) await sleep(250);
      }
      if (!editor) return fail('guest_editor_unavailable', 'ChatGPT prompt editor was not found.');

      const prompt = String(args.prompt || '');
      editor.focus();
      if (editor.tagName === 'TEXTAREA' || editor.tagName === 'INPUT') {
        const prototype = editor.tagName === 'TEXTAREA'
          ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
        const setter = Object.getOwnPropertyDescriptor(prototype, 'value')?.set;
        if (setter) setter.call(editor, prompt);
        else editor.value = prompt;
        editor.dispatchEvent(new Event('input', { bubbles: true }));
      } else {
        document.execCommand('selectAll', false, null);
        if (!document.execCommand('insertText', false, prompt))
          return fail('guest_prompt_insertion_failed', 'ChatGPT rejected prompt insertion.');
        editor.dispatchEvent(new InputEvent('input', {
          bubbles: true, inputType: 'insertText', data: prompt
        }));
      }

      let send = null;
      const enabled = button => button && !button.disabled &&
        button.getAttribute('aria-disabled') !== 'true';
      for (let i = 0; i < 120; i++) {
        if (loginRequired()) return loginFailure(false);
        send = editor.closest('form')?.querySelector('button[aria-label="Send message"]') ||
          document.querySelector('button[data-testid="send-button"], button[aria-label="Send prompt"], button[aria-label="Send message"]');
        if (enabled(send)) break;
        await sleep(250);
      }
      if (loginRequired()) return loginFailure(false);
      if (!enabled(send))
        return fail('guest_send_unavailable', 'ChatGPT send button did not become available.');

      // One click per requested turn. An ambiguous outcome must never replay the prompt.
      send.click();
      let lastText = '';
      let stable = 0;
      let blankCompleted = 0;
      let unsubmitted = 0;
      let submissionObserved = false;
      for (let i = 0; i < 240; i++) {
        if (loginRequired()) return loginFailure(true);
        const octaneMessages = document.querySelectorAll(octaneSelector);
        const octane = octaneMessages[octaneMessages.length - 1];
        const legacyMessages = document.querySelectorAll(legacySelector);
        const legacy = legacyMessages[legacyMessages.length - 1];
        submissionObserved ||= octaneMessages.length > octaneBefore ||
          legacyMessages.length > legacyBefore ||
          document.querySelectorAll(userSelector).length > usersBefore;

        if (octaneMessages.length > octaneBefore && octane?.hasAttribute('data-message-complete')) {
          // Octane may mark completion before the rendered reply text is available.
          const content = octane.children[1]?.innerText?.trim() || '';
          if (content) return { ok: true, text: content, submissionAttempted: true };
          if (++blankCompleted >= 10)
            return fail('empty_guest_reply', 'ChatGPT completed the guest reply without readable text.', true);
        }
        const text = legacy?.innerText?.trim() || '';
        const stop = document.querySelector('button[data-testid="stop-button"], button[aria-label="Stop streaming"]');
        stable = text && text === lastText ? stable + 1 : 0;
        lastText = text;
        if (legacyMessages.length > legacyBefore && text && !stop && stable >= 6)
          return { ok: true, text, submissionAttempted: true };

        if (!submissionObserved && ++unsubmitted >= 60)
          return fail('guest_submission_timeout',
            'Clicked Send, but ChatGPT did not show a new guest turn; delivery is uncertain.', true);
        await sleep(500);
      }
      return fail('guest_reply_timeout',
        'ChatGPT guest reply did not complete within the observation limit; delivery is uncertain.', true);
    }
  }
};
