const { randomUUID } = require("node:crypto");

const markerHeader = "x-mezhs-local-request";
const filter = { urls: ["http://*/*", "https://*/*", "ws://*/*", "wss://*/*"] };
const methods = new Set(["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"]);
const assets = new Set(["stylesheet", "script", "image", "font", "media"]);
const knownRoutes = [
  /^\/api\/auth\/session$/,
  /^\/rest\/modes$/,
  /^\/rest\/app-chat\/conversations\/new$/,
  /^\/backend-api\/(?:f\/)?conversation(?:\/(?:prepare|init|stop))?$/,
  /^\/backend-api\/sentinel\/chat-requirements(?:\/(?:prepare|finalize))?$/,
  /^\/backend-api\/(?:models|projects|files|settings\/user_last_used_model_config)$/
];
const dynamicRoutes = [
  [/^\/backend-api\/(?:f\/)?conversation\/[^/]+$/, "/backend-api/conversation/{conversation}"],
  [/^\/backend-api\/files\/[^/]+(?:\/download)?$/, "/backend-api/files/{file}"]
];
const mediaTypes = new Set(["application/json", "application/problem+json", "application/octet-stream",
  "application/x-ndjson", "text/event-stream", "text/html", "text/plain", "text/css",
  "text/javascript", "application/javascript"]);
const rendererSubmissions = new Set([
  "https://grok.com/rest/app-chat/conversations/new",
  "https://chatgpt.com/backend-api/conversation",
  "https://chatgpt.com/backend-api/f/conversation"
]);

function verifiedRendererSubmission(details) {
  if (details.resourceType !== "xhr" || details.method !== "POST") return false;
  const { origin, pathname } = new URL(details.url);
  return rendererSubmissions.has(origin + pathname);
}

function safeRoute(url, category) {
  const { pathname } = new URL(url);
  if (knownRoutes.some(route => route.test(pathname))) return pathname;
  for (const [pattern, template] of dynamicRoutes)
    if (pattern.test(pathname)) return template;
  if (category === "asset") return "browser asset";
  if (category === "navigation") return "browser navigation";
  return "provider request";
}

function mediaType(headers) {
  const key = Object.keys(headers ?? {}).find(name => name.toLowerCase() === "content-type");
  const type = key ? String(headers[key][0] ?? "").split(";", 1)[0].trim().toLowerCase() : null;
  return type && !mediaTypes.has(type) ? "other" : type;
}

function createNetworkHistory(output, matchesRendererSubmission = verifiedRendererSubmission) {
  const sessions = new WeakMap();
  const responses = new WeakMap();
  let sequence = 0;
  let pending = 0;
  let closed = false;

  function emit(observation) {
    if (closed) return;
    const frame = JSON.stringify({ event: "http-observation", sequence: ++sequence, ...observation });
    // Keep serving traffic if the consumer stalls. The sequence exposes any gap.
    if (output.writable && output.writableLength < 1024 * 1024) output.write(frame + "\n");
  }

  function attach(session) {
    if (sessions.has(session)) return;
    const sessionId = randomUUID();
    const requests = new Map();
    const markers = new Map();
    const windows = new Map();
    const identity = { clientHints: null };
    const observation = (row, fields) => emit({ sessionId, requestId: String(row.id), hop: row.hop, ...fields });
    sessions.set(session, { markers, windows, identity, observation });

    session.webRequest.onBeforeRequest(filter, (details, callback) => {
      try {
        const previous = requests.get(details.id);
        if (!previous) pending++;
        const category = assets.has(details.resourceType) ? "asset" :
          ["mainFrame", "subFrame"].includes(details.resourceType) ? "navigation" : "request";
        const bindings = windows.get(details.webContentsId);
        const row = { id: details.id, hop: previous ? previous.hop + 1 : 0,
          startedAt: Date.now(), started: performance.now(), messageId: previous ? previous.messageId :
            (bindings?.size === 1 && matchesRendererSubmission(details)
              ? bindings.values().next().value.messageId : null),
          marker: previous?.marker };
        if (row.marker) row.marker.row = row;
        requests.set(details.id, row);
        observation(row, { startedAt: row.startedAt, messageId: row.messageId,
          method: methods.has(details.method) ? details.method : "OTHER",
          route: safeRoute(details.url, category), category });
      } finally { callback({}); }
    });

    session.webRequest.onBeforeSendHeaders(filter, (details, callback) => {
      const requestHeaders = details.requestHeaders;
      try {
        for (const name of Object.keys(requestHeaders)) {
          if (name.toLowerCase() !== markerHeader) continue;
          const marker = markers.get(requestHeaders[name]);
          delete requestHeaders[name];
          const row = requests.get(details.id);
          if (marker && row) {
            row.marker = marker;
            marker.row = row;
            if (marker.messageId && marker.messageId !== row.messageId) {
              row.messageId = marker.messageId;
              observation(row, { messageId: row.messageId });
            }
          }
        }
        if (details.url.startsWith("https://") && identity.clientHints)
          Object.assign(requestHeaders, identity.clientHints);
      } finally { callback({ requestHeaders }); }
    });

    session.webRequest.onHeadersReceived(filter, (details, callback) => {
      try {
        const row = requests.get(details.id);
        if (row) observation(row, { status: details.statusCode, mediaType: mediaType(details.responseHeaders) });
      } finally { callback({}); }
    });

    function finish(details, outcome) {
      const row = requests.get(details.id);
      if (!row) return;
      observation(row, { outcome, status: details.statusCode || undefined,
        fromCache: details.fromCache, durationMs: Math.round(performance.now() - row.started) });
      if (outcome !== "redirected") {
        requests.delete(details.id);
        pending--;
      }
    }
    session.webRequest.onBeforeRedirect(filter, details => finish(details, "redirected"));
    session.webRequest.onCompleted(filter, details => finish(details, "completed"));
    session.webRequest.onErrorOccurred(filter, details =>
      finish(details, details.error === "net::ERR_ABORTED" ? "cancelled" : "network_failure"));
  }

  function setClientHints(session, clientHints) {
    sessions.get(session).identity.clientHints = clientHints;
  }

  function bindWindow(session, windowId, messageId) {
    const { windows } = sessions.get(session);
    let active = windows.get(windowId);
    if (!active) windows.set(windowId, active = new Set());
    const binding = { messageId };
    active.add(binding);
    return () => {
      active.delete(binding);
      if (active.size === 0) windows.delete(windowId);
    };
  }

  function fetchFor(session, messageId) {
    const state = sessions.get(session);
    if (!state) throw new Error("Provider browser session has no network observer.");
    return async (url, options, trackResponse = false) => {
      if (!messageId && !trackResponse) return session.fetch(url, options);
      const id = randomUUID();
      const marker = { messageId, row: null };
      state.markers.set(id, marker);
      try {
        const headers = new Headers(options?.headers);
        headers.set(markerHeader, id);
        const response = await session.fetch(url, { ...options, headers });
        if (trackResponse && marker.row) responses.set(response, { state, marker });
        return response;
      } finally { state.markers.delete(id); }
    };
  }

  function annotate(response, validation, responseShape) {
    const entry = responses.get(response);
    if (!entry || !/^[a-z_]{1,48}$/.test(validation) || !/^[a-z_]{1,48}$/.test(responseShape)) return;
    entry.state.observation(entry.marker.row, { validation, responseShape });
    responses.delete(response);
  }

  function close() {
    if (closed || !output.writable) return Promise.resolve();
    closed = true;
    // An active network request can still produce events as Chromium shuts down.
    // Leave the epoch incomplete rather than confirming a truncated stream.
    if (pending !== 0) return Promise.resolve();
    return new Promise(resolve => output.write(JSON.stringify({ event: "http-history-closed", sequence }) + "\n", resolve));
  }

  return { attach, setClientHints, bindWindow, fetchFor, annotate, close };
}

module.exports = { createNetworkHistory };
