const { timingSafeEqual } = require("node:crypto");
const http = require("node:http");
const { getCookies, setCookies, removeCookie } = require("./cookies");
const { handleSessionHttp } = require("./http-transport");
const { dispatchInputEvent } = require("./input");
const { isAllowedNavUrl } = require("./session-manager");

function sendJson(res, statusCode, payload) {
  const body = JSON.stringify(payload);
  res.writeHead(statusCode, {
    "Content-Type": "application/json; charset=utf-8",
    "Content-Length": Buffer.byteLength(body, "utf8")
  });
  res.end(body);
}

function sendError(res, statusCode, code, message) {
  sendJson(res, statusCode, { code, message });
}

function readJsonBody(req, maxBytes = 2 * 1024 * 1024) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    let total = 0;
    req.on("data", (chunk) => {
      total += chunk.length;
      if (total > maxBytes) {
        reject(Object.assign(new Error("Request body exceeds maximum size."), { statusCode: 400, code: "body_too_large" }));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on("end", () => {
      if (total === 0) {
        resolve({});
        return;
      }
      try {
        resolve(JSON.parse(Buffer.concat(chunks).toString("utf8")));
      } catch {
        reject(Object.assign(new Error("Invalid JSON request body."), { statusCode: 400, code: "invalid_json" }));
      }
    });
    req.on("error", (err) => reject(err));
  });
}

function verifyBearer(req, expectedSecret) {
  // Block any browser cross-origin request by rejecting Origin header.
  if (req.headers.origin !== undefined) return false;
  const auth = req.headers.authorization;
  if (typeof auth !== "string" || !auth.startsWith("Bearer ")) return false;
  const supplied = Buffer.from(auth.slice(7), "utf8");
  const expected = Buffer.from(expectedSecret, "utf8");
  if (supplied.length !== expected.length) return false;
  return timingSafeEqual(supplied, expected);
}

function runBoundedOperation(sessionRecord, timeoutMs, fn) {
  return new Promise((resolve, reject) => {
    let settled = false;
    const ac = new AbortController();
    const release = sessionRecord.beginOperation(() => {
      ac.abort(new Error("Session closed."));
    });
    const timer = setTimeout(() => {
      ac.abort(new Error("Operation timed out."));
      if (!settled) {
        settled = true;
        release(false);
        reject(Object.assign(new Error("Operation timed out."), { statusCode: 504, code: "operation_timeout" }));
      }
    }, timeoutMs);

    const onAbort = () => {
      if (!settled) {
        settled = true;
        clearTimeout(timer);
        release(false);
        reject(Object.assign(new Error(ac.signal.reason?.message || "Operation aborted."), { statusCode: 409, code: "operation_aborted" }));
      }
    };
    ac.signal.addEventListener("abort", onAbort, { once: true });

    Promise.resolve()
      .then(() => fn(ac.signal))
      .then((result) => {
        if (!settled) {
          settled = true;
          clearTimeout(timer);
          ac.signal.removeEventListener("abort", onAbort);
          release(true);
          resolve(result);
        }
      })
      .catch((err) => {
        if (!settled) {
          settled = true;
          clearTimeout(timer);
          ac.signal.removeEventListener("abort", onAbort);
          release(false);
          reject(err);
        }
      });
  });
}

function waitForMainFrameNavigation(wc, trigger) {
  return new Promise((resolve, reject) => {
    let failed = null;
    const onStop = () => {
      cleanup();
      if (failed) reject(failed);
      else resolve();
    };
    const onFail = (_e, code, desc, _url, isMainFrame) => {
      if (!isMainFrame) return;
      failed = Object.assign(new Error(`Navigation failed (${code}): ${desc}`), { statusCode: 502, code: "navigation_failed" });
    };
    const cleanup = () => {
      wc.removeListener("did-stop-loading", onStop);
      wc.removeListener("did-fail-load", onFail);
    };
    wc.on("did-stop-loading", onStop);
    wc.on("did-fail-load", onFail);
    trigger();
  });
}

function createApiServer({ config, secret, sessionManager, logBridge }) {
  const opTimeoutMs = config.defaultOperationTimeoutSeconds * 1000;

  const server = http.createServer(async (req, res) => {
    try {
      if (!verifyBearer(req, secret)) {
        sendError(res, 401, "unauthorized", "Missing or invalid local API authorization.");
        return;
      }

      const parsed = new URL(req.url || "/", "http://127.0.0.1");
      const pathname = parsed.pathname;
      const method = (req.method || "GET").toUpperCase();

      if (method === "GET" && pathname === "/health") {
        if (sessionManager.isShuttingDown()) {
          sendError(res, 503, "shutting_down", "Service is shutting down.");
          return;
        }
        sendJson(res, 200, { status: "ok", version: "0.1.0" });
        return;
      }

      if (method === "POST" && pathname === "/sessions") {
        const body = await readJsonBody(req);
        const record = sessionManager.createSession(body?.inactivityTimeoutSeconds);
        sendJson(res, 201, record.toInfo());
        return;
      }

      if (method === "GET" && pathname === "/sessions") {
        sendJson(res, 200, sessionManager.listSessions());
        return;
      }

      const match = pathname.match(/^\/sessions\/([^/]+)(?:\/([^/]+))?$/);
      if (!match) {
        sendError(res, 404, "not_found", "Unknown endpoint.");
        return;
      }

      const sessionId = decodeURIComponent(match[1]);
      const action = match[2] ? decodeURIComponent(match[2]) : null;

      if (method === "DELETE" && !action) {
        await sessionManager.closeSession(sessionId);
        res.writeHead(204);
        res.end();
        return;
      }

      const sessionRecord = sessionManager.getSession(sessionId);
      if (!sessionRecord) {
        sendError(res, 404, "session_not_found", "Session was not found or has expired.");
        return;
      }

      if (method === "GET" && !action) {
        sendJson(res, 200, sessionRecord.toInfo());
        return;
      }

      if (method === "POST" && action === "http") {
        await handleSessionHttp(req, res, sessionRecord, config, logBridge);
        return;
      }

      if (method === "POST" && action === "navigate") {
        const body = await readJsonBody(req);
        const url = typeof body.url === "string" ? body.url : "";
        if (!isAllowedNavUrl(url)) {
          sendError(res, 400, "invalid_url", "Only http, https, and about:blank URLs are allowed.");
          return;
        }
        const info = await runBoundedOperation(sessionRecord, opTimeoutMs, async (signal) => {
          const wc = sessionRecord.window.webContents;
          let aborted = false;
          const abortHandler = () => {
            aborted = true;
            try { wc.stop(); } catch { }
          };
          signal.addEventListener("abort", abortHandler, { once: true });
          try {
            await wc.loadURL(url);
            if (aborted || signal.aborted) {
              throw Object.assign(new Error("Navigation aborted."), { statusCode: 409, code: "navigation_aborted" });
            }
            if (url !== "about:blank" && (!wc.getTitle() || wc.getTitle() === "about:blank")) {
              await new Promise((resolve) => {
                const done = () => {
                  clearTimeout(timer);
                  wc.removeListener("page-title-updated", done);
                  resolve();
                };
                const timer = setTimeout(done, 250);
                wc.once("page-title-updated", done);
              });
            }
            return sessionRecord.toInfo();
          } finally {
            signal.removeEventListener("abort", abortHandler);
          }
        });
        sendJson(res, 200, info);
        return;
      }

      if (method === "POST" && action === "back") {
        const info = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          const wc = sessionRecord.window.webContents;
          if (wc.navigationHistory.canGoBack()) {
            await waitForMainFrameNavigation(wc, () => wc.navigationHistory.goBack());
          }
          return sessionRecord.toInfo();
        });
        sendJson(res, 200, info);
        return;
      }

      if (method === "POST" && action === "forward") {
        const info = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          const wc = sessionRecord.window.webContents;
          if (wc.navigationHistory.canGoForward()) {
            await waitForMainFrameNavigation(wc, () => wc.navigationHistory.goForward());
          }
          return sessionRecord.toInfo();
        });
        sendJson(res, 200, info);
        return;
      }

      if (method === "POST" && action === "reload") {
        const info = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          const wc = sessionRecord.window.webContents;
          await waitForMainFrameNavigation(wc, () => wc.reload());
          return sessionRecord.toInfo();
        });
        sendJson(res, 200, info);
        return;
      }

      if (method === "POST" && action === "stop") {
        if (!sessionRecord.window.isDestroyed()) {
          sessionRecord.window.webContents.stop();
        }
        sessionRecord.touchActivity();
        sendJson(res, 200, sessionRecord.toInfo());
        return;
      }

      if (method === "POST" && action === "execute") {
        const body = await readJsonBody(req);
        if (typeof body.script !== "string" || body.script.length === 0) {
          sendError(res, 400, "invalid_script", "Script must be a non-empty string.");
          return;
        }
        const result = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          const wc = sessionRecord.window.webContents;
          let value;
          try {
            value = await wc.executeJavaScript(body.script, true);
          } catch (err) {
            throw Object.assign(new Error(err?.message || "JavaScript execution failed."), { statusCode: 422, code: "script_error" });
          }
          let encoded;
          try {
            encoded = JSON.stringify(value === undefined ? null : value);
          } catch {
            throw Object.assign(new Error("JavaScript return value is not JSON-serializable."), { statusCode: 422, code: "non_serializable_result" });
          }
          if (typeof encoded === "string" && Buffer.byteLength(encoded, "utf8") > config.maxExecuteResultBytes) {
            throw Object.assign(new Error("JavaScript execution result exceeded maximum size."), { statusCode: 413, code: "result_too_large" });
          }
          return value === undefined ? null : JSON.parse(encoded);
        });
        sendJson(res, 200, { result });
        return;
      }

      if (method === "POST" && action === "input") {
        const body = await readJsonBody(req);
        const result = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          return await dispatchInputEvent(sessionRecord.window.webContents, body);
        });
        sendJson(res, 200, result);
        return;
      }

      if (method === "GET" && action === "screenshot") {
        const png = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          const image = await sessionRecord.window.webContents.capturePage();
          return image.toPNG();
        });
        res.writeHead(200, {
          "Content-Type": "image/png",
          "Content-Length": png.length
        });
        res.end(png);
        return;
      }

      if (method === "GET" && action === "cookies") {
        const cookies = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          return await getCookies(sessionRecord.nativeSession, {
            url: parsed.searchParams.get("url"),
            name: parsed.searchParams.get("name"),
            domain: parsed.searchParams.get("domain")
          });
        });
        sendJson(res, 200, cookies);
        return;
      }

      if (method === "PUT" && action === "cookies") {
        const body = await readJsonBody(req);
        const result = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          return await setCookies(sessionRecord.nativeSession, body);
        });
        sendJson(res, 200, result);
        return;
      }

      if (method === "DELETE" && action === "cookies") {
        const url = parsed.searchParams.get("url");
        const name = parsed.searchParams.get("name");
        const result = await runBoundedOperation(sessionRecord, opTimeoutMs, async () => {
          return await removeCookie(sessionRecord.nativeSession, url, name);
        });
        sendJson(res, 200, result);
        return;
      }

      if (method === "POST" && action === "show") {
        if (!sessionRecord.window.isDestroyed()) {
          sessionRecord.window.show();
        }
        sessionRecord.touchActivity();
        sendJson(res, 200, sessionRecord.toInfo());
        return;
      }

      if (method === "POST" && action === "hide") {
        if (!sessionRecord.window.isDestroyed()) {
          sessionRecord.window.hide();
        }
        sessionRecord.touchActivity();
        sendJson(res, 200, sessionRecord.toInfo());
        return;
      }

      if (method === "PATCH" && action === "window") {
        const body = await readJsonBody(req);
        if (!sessionRecord.window.isDestroyed()) {
          const bounds = sessionRecord.window.getBounds();
          const next = { ...bounds };
          for (const key of ["width", "height", "x", "y"]) {
            if (body[key] != null) {
              const n = Number(body[key]);
              if (!Number.isFinite(n)) {
                sendError(res, 400, "invalid_window_bounds", `Window property '${key}' must be a finite number.`);
                return;
              }
              if ((key === "width" || key === "height") && (n < 100 || n > 10000)) {
                sendError(res, 400, "invalid_window_bounds", `Window '${key}' must be between 100 and 10000.`);
                return;
              }
              if ((key === "x" || key === "y") && (n < -32000 || n > 32000)) {
                sendError(res, 400, "invalid_window_bounds", `Window '${key}' is out of range.`);
                return;
              }
              next[key] = Math.round(n);
            }
          }
          sessionRecord.window.setBounds(next);
        }
        sessionRecord.touchActivity();
        sendJson(res, 200, sessionRecord.toInfo());
        return;
      }

      sendError(res, 404, "not_found", "Unknown session endpoint.");
    } catch (err) {
      const status = typeof err?.statusCode === "number" ? err.statusCode : 500;
      const code = typeof err?.code === "string" ? err.code : "internal_error";
      const message = err?.message || "Unexpected service error.";
      sendError(res, status, code, message);
    }
  });

  return server;
}

module.exports = { createApiServer };
