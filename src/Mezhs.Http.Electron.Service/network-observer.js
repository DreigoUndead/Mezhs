const { randomUUID } = require("node:crypto");

const MARKER_HEADER = "x-electronhttp-marker";
const NETWORK_PROTOCOLS = new Set(["http:", "https:", "ws:", "wss:"]);

function normalizeHeaders(raw) {
  if (!raw || typeof raw !== "object") return null;
  const result = {};
  for (const [key, val] of Object.entries(raw)) {
    result[key] = Array.isArray(val) ? val.map(String) : [String(val)];
  }
  return result;
}

function extractContentType(headers) {
  if (!headers) return null;
  for (const [key, values] of Object.entries(headers)) {
    if (key.toLowerCase() === "content-type" && values.length > 0) {
      return String(values[0]);
    }
  }
  return null;
}

function createNetworkObserver(logBridge) {
  const attached = new WeakMap();

  function attachSession(session, sessionId) {
    if (attached.has(session)) {
      return attached.get(session);
    }

    const requests = new Map();
    const markers = new Map();

    function enqueueLog(promise) {
      promise.catch(() => {
        // Browser-autonomous observation is best-effort; explicit HTTP requests use logBridge directly.
      });
    }

    session.webRequest.onBeforeRequest((details, callback) => {
      try {
        let parsed;
        try {
          parsed = new URL(details.url);
        } catch {
          return;
        }
        if (!NETWORK_PROTOCOLS.has(parsed.protocol)) {
          return;
        }

        const previous = requests.get(details.id);
        const hop = previous ? previous.hop + 1 : 0;
        requests.set(details.id, {
          id: details.id,
          hop,
          kind: previous?.kind ?? null,
          marker: previous?.marker ?? null,
          logId: previous?.logId ?? null,
          startedAt: new Date().toISOString(),
          startedPerf: performance.now(),
          method: details.method || "GET",
          url: details.url,
          webContentsId: details.webContentsId
        });
      } finally {
        callback({});
      }
    });

    session.webRequest.onBeforeSendHeaders((details, callback) => {
      const requestHeaders = { ...(details.requestHeaders || {}) };
      try {
        const entry = requests.get(details.id);
        let marker = entry?.marker ?? null;

        for (const name of Object.keys(requestHeaders)) {
          if (name.toLowerCase() === MARKER_HEADER) {
            const markerId = String(requestHeaders[name] || "");
            delete requestHeaders[name];
            const found = markers.get(markerId);
            if (found) {
              marker = found;
              markers.delete(markerId);
            }
          }
        }

        if (entry) {
          if (marker) {
            entry.kind = "explicit";
            entry.marker = marker;
            if (!marker.hop0Claimed && entry.hop === 0) {
              marker.hop0Claimed = true;
              entry.logId = marker.opLogId;
              marker.activeLogId = marker.opLogId;
            } else if (!entry.logId) {
              // Redirect hop of an explicit session.fetch request
              entry.logId = randomUUID();
              marker.activeLogId = entry.logId;
              const normReqHeaders = normalizeHeaders(requestHeaders);
              enqueueLog(logBridge.begin({
                id: entry.logId,
                source: "ElectronHttp",
                sessionId,
                contextId: marker.contextId || null,
                correlationId: marker.correlationId || null,
                requestKey: marker.opLogId,
                hop: entry.hop,
                method: entry.method,
                url: details.url,
                requestHeaders: normReqHeaders,
                requestContentType: extractContentType(normReqHeaders),
                startedAt: entry.startedAt,
                captureFlags: "redirect_hop"
              }));
            }
          } else if (entry.kind !== "explicit") {
            entry.kind = "browser";
            if (!entry.logId) {
              entry.logId = randomUUID();
              const normReqHeaders = normalizeHeaders(requestHeaders);
              enqueueLog(logBridge.begin({
                id: entry.logId,
                source: "ElectronBrowser",
                sessionId,
                contextId: null,
                correlationId: null,
                requestKey: `web:${details.id}`,
                hop: entry.hop,
                method: entry.method,
                url: details.url,
                requestHeaders: normReqHeaders,
                requestContentType: extractContentType(normReqHeaders),
                startedAt: entry.startedAt,
                captureFlags: "browser_autonomous,body_capture_unavailable"
              }));
            }
          }
        }
      } finally {
        callback({ requestHeaders });
      }
    });

    session.webRequest.onHeadersReceived((details, callback) => {
      try {
        const entry = requests.get(details.id);
        if (entry?.kind === "browser" && entry.logId) {
          const normResp = normalizeHeaders(details.responseHeaders);
          enqueueLog(logBridge.headers({
            id: entry.logId,
            statusCode: details.statusCode,
            responseHeaders: normResp,
            responseContentType: extractContentType(normResp),
            status: null,
            captureFlags: "browser_autonomous,body_capture_unavailable"
          }));
        }
      } finally {
        callback({});
      }
    });

    session.webRequest.onBeforeRedirect((details) => {
      const entry = requests.get(details.id);
      if (!entry?.logId) return;

      const normResp = normalizeHeaders(details.responseHeaders);
      const durationMs = Math.max(0, Math.round(performance.now() - entry.startedPerf));
      enqueueLog(logBridge.complete({
        id: entry.logId,
        status: "Redirected",
        statusCode: details.statusCode || null,
        responseHeaders: normResp,
        responseContentType: extractContentType(normResp),
        requestBodyBytes: 0,
        requestBodyTruncated: false,
        requestBodyPreviewBase64: null,
        requestContentType: null,
        responseBodyBytes: 0,
        responseBodyTruncated: false,
        responseBodyPreviewBase64: null,
        completedAt: new Date().toISOString(),
        durationMs,
        captureFlags: entry.kind === "explicit"
          ? "redirect_hop"
          : "browser_autonomous,body_capture_unavailable,redirect_hop",
        errorCode: null,
        errorMessage: null
      }));
      // Next hop onBeforeRequest will inherit kind + marker and create hop+1 logId.
      entry.logId = null;
    });

    session.webRequest.onCompleted((details) => {
      const entry = requests.get(details.id);
      if (!entry) return;
      requests.delete(details.id);

      if (entry.kind === "browser" && entry.logId) {
        const normResp = normalizeHeaders(details.responseHeaders);
        const durationMs = Math.max(0, Math.round(performance.now() - entry.startedPerf));
        enqueueLog(logBridge.complete({
          id: entry.logId,
          status: "Completed",
          statusCode: details.statusCode || null,
          responseHeaders: normResp,
          responseContentType: extractContentType(normResp),
          requestBodyBytes: 0,
          requestBodyTruncated: false,
          requestBodyPreviewBase64: null,
          requestContentType: null,
          responseBodyBytes: 0,
          responseBodyTruncated: false,
          responseBodyPreviewBase64: null,
          completedAt: new Date().toISOString(),
          durationMs,
          captureFlags: details.fromCache
            ? "browser_autonomous,body_capture_unavailable,from_cache"
            : "browser_autonomous,body_capture_unavailable",
          errorCode: null,
          errorMessage: null
        }));
      }
    });

    session.webRequest.onErrorOccurred((details) => {
      const entry = requests.get(details.id);
      if (!entry) return;
      requests.delete(details.id);

      if (entry.kind === "browser" && entry.logId) {
        const durationMs = Math.max(0, Math.round(performance.now() - entry.startedPerf));
        const cancelled = details.error === "net::ERR_ABORTED";
        enqueueLog(logBridge.complete({
          id: entry.logId,
          status: cancelled ? "Cancelled" : "Failed",
          statusCode: null,
          responseHeaders: null,
          responseContentType: null,
          requestBodyBytes: 0,
          requestBodyTruncated: false,
          requestBodyPreviewBase64: null,
          requestContentType: null,
          responseBodyBytes: 0,
          responseBodyTruncated: false,
          responseBodyPreviewBase64: null,
          completedAt: new Date().toISOString(),
          durationMs,
          captureFlags: "browser_autonomous,body_capture_unavailable",
          errorCode: cancelled ? "cancelled" : "network_error",
          errorMessage: details.error || "Network error"
        }));
      }
    });

    const controller = {
      registerExplicitRequest(opLogId, contextId, correlationId) {
        const markerId = randomUUID();
        const marker = {
          markerId,
          opLogId,
          activeLogId: opLogId,
          contextId,
          correlationId,
          hop0Claimed: false
        };
        markers.set(markerId, marker);
        return {
          markerHeaderName: MARKER_HEADER,
          markerId,
          getActiveLogId: () => marker.activeLogId,
          cleanup: () => markers.delete(markerId)
        };
      }
    };

    attached.set(session, controller);
    return controller;
  }

  return { attachSession };
}

module.exports = { createNetworkObserver };
