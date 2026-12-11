const { randomUUID } = require("node:crypto");

const markerHeader = "x-mezhs-local-request";
const networkProtocols = new Set(["http:", "https:", "ws:", "wss:"]);
const methods = new Set(["GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS"]);
const assets = new Set(["stylesheet", "script", "image", "font", "media"]);
const annotationLabel = /^[a-z0-9_]{1,48}$/;
const mediaTypes = new Set(["application/json", "application/problem+json", "application/octet-stream",
  "application/x-ndjson", "text/event-stream", "text/html", "text/plain", "text/css",
  "text/javascript", "application/javascript"]);

function mediaType(headers) {
  const key = Object.keys(headers ?? {}).find(name => name.toLowerCase() === "content-type");
  const type = key ? String(headers[key][0] ?? "").split(";", 1)[0].trim().toLowerCase() : null;
  return type && !mediaTypes.has(type) ? "other" : type;
}

function createNetworkHistory(output) {
  const sessions = new WeakMap();
  const responses = new WeakMap();
  let sequence = 0;
  let pending = 0;
  let closed = false;
  let providerOrigin;
  let routes = new Set();
  let templates = [];
  let rendererSubmissions = new Set();
  let describeRequest;
  let describeRequestHeaders;

  function configureProvider({ homeUrl, requestHistory }) {
    providerOrigin = new URL(homeUrl).origin;
    rendererSubmissions = new Set(requestHistory?.rendererSubmissions);
    routes = new Set(requestHistory?.routes);
    templates = requestHistory?.templates ?? [];
    describeRequest = requestHistory?.describeRequest;
    describeRequestHeaders = requestHistory?.describeRequestHeaders;
  }

  function safeRoute({ origin, pathname }, category) {
    if (origin === providerOrigin) {
      if (routes.has(pathname) || rendererSubmissions.has(pathname)) return pathname;
      for (const [pattern, label] of templates)
        if (pattern.test(pathname)) return label;
    }
    if (category === "asset") return "browser asset";
    if (category === "navigation") return "browser navigation";
    return "provider request";
  }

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

    session.webRequest.onBeforeRequest((details, callback) => {
      try {
        const url = new URL(details.url);
        if (!networkProtocols.has(url.protocol)) return;
        const previous = requests.get(details.id);
        if (!previous) pending++;
        const category = assets.has(details.resourceType) ? "asset" :
          ["mainFrame", "subFrame"].includes(details.resourceType) ? "navigation" : "request";
        const bindings = windows.get(details.webContentsId);
        const isSubmission = bindings?.size === 1 && details.resourceType === "xhr" &&
          details.method === "POST" && url.origin === providerOrigin && rendererSubmissions.has(url.pathname);
        const row = { id: details.id, hop: previous ? previous.hop + 1 : 0,
          startedAt: Date.now(), started: performance.now(), messageId: previous ? previous.messageId :
            (isSubmission ? bindings.values().next().value.messageId : null),
          marker: previous?.marker };
        if (row.marker) row.marker.row = row;
        requests.set(details.id, row);
        const requestSummary = url.origin === providerOrigin && details.method === "POST" &&
            (routes.has(url.pathname) || rendererSubmissions.has(url.pathname))
          ? describeRequest?.(url.pathname, details.uploadData) : undefined;
        row.requestSummary = requestSummary;
        row.route = safeRoute(url, category);
        observation(row, { startedAt: row.startedAt, messageId: row.messageId,
          method: methods.has(details.method) ? details.method : "OTHER",
          route: row.route, category, requestSummary });
      } finally { callback({}); }
    });

    session.webRequest.onBeforeSendHeaders((details, callback) => {
      const requestHeaders = details.requestHeaders;
      try {
        const row = requests.get(details.id);
        for (const name of Object.keys(requestHeaders)) {
          if (name.toLowerCase() !== markerHeader) continue;
          const marker = markers.get(requestHeaders[name]);
          delete requestHeaders[name];
          if (marker && row) {
            row.marker = marker;
            marker.row = row;
            if (marker.messageId && marker.messageId !== row.messageId) {
              row.messageId = marker.messageId;
              observation(row, { messageId: row.messageId });
            }
          }
        }
        if (details.url.startsWith("https:") && identity.clientHints)
          Object.assign(requestHeaders, identity.clientHints);
        if (row?.requestSummary && describeRequestHeaders) {
          const headerSummary = describeRequestHeaders(row.route, Object.keys(requestHeaders));
          if (headerSummary) observation(row, { requestSummary: row.requestSummary + " / " + headerSummary });
        }
      } finally { callback({ requestHeaders }); }
    });

    session.webRequest.onHeadersReceived((details, callback) => {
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
    session.webRequest.onBeforeRedirect(details => finish(details, "redirected"));
    session.webRequest.onCompleted(details => finish(details, "completed"));
    session.webRequest.onErrorOccurred(details =>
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

  function annotate(response, validation, responseShape, responseSummary) {
    const entry = responses.get(response);
    if (!entry || typeof validation !== "string" || typeof responseShape !== "string" ||
        !annotationLabel.test(validation) || !annotationLabel.test(responseShape)) return;
    const summary = typeof responseSummary === "string" && /^[a-z0-9 /_.-]{1,384}$/i.test(responseSummary)
      ? responseSummary : undefined;
    entry.state.observation(entry.marker.row, { validation, responseShape, responseSummary: summary });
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

  return { attach, configureProvider, setClientHints, bindWindow, fetchFor, annotate, close };
}

module.exports = { createNetworkHistory };
