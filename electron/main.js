const { app, BrowserWindow, ipcMain, session } = require("electron");
const { randomUUID } = require("node:crypto");
const { mkdirSync } = require("node:fs");
const http = require("node:http");
const path = require("node:path");
const {
  cleanChromeUserAgent,
  configureSessionBrowserIdentity
} = require("./browser-identity");
const { invokeDiagnostic } = require("./diagnostics");
const { executeBrowserHttp } = require("./browser-http");
const { executeBinaryTransfer } = require("./browser-transfer");
const { createNetworkHistory } = require("./session-network-history");

if (process.env.MEZHS_PROFILE_DIRECTORY) {
  const defaultProfile = path.resolve(process.env.MEZHS_PROFILE_DIRECTORY, "sidecar-default");
  mkdirSync(defaultProfile, { recursive: true });
  app.setPath("userData", defaultProfile);
}
const networkHistory = createNetworkHistory(process.stdout);
app.on("session-created", networkHistory.attach);

let browserModule = null;
let authenticatedSession = null;
let management = null;
let keepVisible = false;
let managementAuthorizationDismissed = false;
let shuttingDown = false;
const guest = process.env.MEZHS_GUEST === "1";
const contexts = new Map(); // local ChatId -> Promise<context>
const providerOperations = new Map();
// The stream is separate from best-effort progress, with bounded backpressure.
// The acknowledgement cursor makes retried status polls lossless.
const MAX_OPERATION_EVENTS = 128;
// A 2 MiB framed event can expand up to ~12 MiB after JSON.stringify
// escapes control characters. Retain a finite 16 MiB serialized budget,
// ordered acknowledgement and bounded producer backpressure.
const MAX_OPERATION_EVENT_BYTES = 16 * 1024 * 1024;
const MAX_OPERATION_EVENT_BYTES_SINGLE = 16 * 1024 * 1024;
// Fixed classifications only: never transport a provider frame or arbitrary exception text.
const STREAM_FAILURE_REASONS = new Set([
  "invalid_utf8", "frame_oversized", "line_oversized", "sse_event_oversized",
  "missing_reader", "queue_invalid_event", "queue_event_oversized", "queue_cancelled", "reader_cleanup_failed"
]);

function streamFailureProgress(error) {
  if (error?.code !== "stream_delivery_failed") return null;
  const reason = STREAM_FAILURE_REASONS.has(error?.reason)
    ? error.reason : "unknown";
  return {
    state: "retrieving",
    detail: "Browser HTTP stream failed (" + reason + ").",
    analysis: null
  };
}

async function queueOperationEvent(state, value) {
  const encoded = JSON.stringify(value);
  if (typeof encoded !== "string")
    throw Object.assign(new Error("Browser HTTP stream produced an invalid event."),
      { code: "stream_delivery_failed", reason: "queue_invalid_event" });
  const bytes = Buffer.byteLength(encoded, "utf8");
  if (bytes > MAX_OPERATION_EVENT_BYTES_SINGLE)
    throw Object.assign(new Error("Browser HTTP serialized stream event exceeded the 16 MiB limit."),
      { code: "stream_delivery_failed", reason: "queue_event_oversized" });
  while (!state.cancelled && !state.retired &&
         (state.events.length >= MAX_OPERATION_EVENTS ||
          state.eventBytes + bytes > MAX_OPERATION_EVENT_BYTES)) {
    await new Promise(resolve => state.eventWaiters.push(resolve));
  }
  if (state.cancelled || state.retired || state.abortController.signal.aborted)
    throw Object.assign(new Error("Browser HTTP stream operation was cancelled."),
      { code: "stream_delivery_failed", reason: "queue_cancelled" });
  state.eventSequence++;
  state.events.push({ sequence: state.eventSequence, value, bytes });
  state.eventBytes += bytes;
}

function acknowledgeOperationEvents(state, after) {
  if (!Number.isSafeInteger(after) || after < 0 || after > state.eventSequence)
    throw new Error("Invalid browser operation stream acknowledgement.");
  while (state.events.length && state.events[0].sequence <= after)
    state.eventBytes -= state.events.shift().bytes;
  if (state.events.length < MAX_OPERATION_EVENTS &&
      state.eventBytes < MAX_OPERATION_EVENT_BYTES) {
    for (const wake of state.eventWaiters.splice(0)) wake();
  }
  return state.events.slice(0, 64).map(({ sequence, value }) => ({ sequence, value }));
}

const parentProcessId = Number(process.env.MEZHS_PARENT_PROCESS_ID || 0);
const browserPreload = path.join(__dirname, "browser-preload.js");

app.commandLine.appendSwitch("no-sandbox");
app.commandLine.appendSwitch("disable-gpu");
app.commandLine.appendSwitch("disable-gpu-compositing");
app.commandLine.appendSwitch("disable-software-rasterizer");
app.commandLine.appendSwitch("disable-background-timer-throttling");
app.commandLine.appendSwitch("disable-backgrounding-occluded-windows");
app.commandLine.appendSwitch("disable-renderer-backgrounding");
app.userAgentFallback = cleanChromeUserAgent(app.userAgentFallback);
app.disableHardwareAcceleration();

if (parentProcessId > 0) {
  setInterval(() => {
    try { process.kill(parentProcessId, 0); }
    catch {
      shuttingDown = true;
      app.quit();
    }
  }, 2000).unref();
}

function sleep(ms) {
  return new Promise(resolve => setTimeout(resolve, ms));
}

function loadBrowserModule(modulePath) {
  if (!modulePath)
    throw new Error("Browser module path is required.");
  const resolved = path.resolve(modulePath);
  const implementation = require(resolved);
  if (!implementation?.homeUrl || !implementation.operations)
    throw new Error(`Browser module '${resolved}' is incomplete.`);
  return implementation;
}

function invokePageOperation(targetWindow, operation, args, timeoutMs = 0) {
  const responseChannel = `mezhs:page-operation-result:${randomUUID()}`;
  return new Promise((resolve, reject) => {
    const contents = targetWindow.webContents;
    let timer;
    const cleanup = () => {
      ipcMain.removeListener(responseChannel, onResponse);
      contents.removeListener("did-start-navigation", onNavigation);
      contents.removeListener("render-process-gone", onGone);
      contents.removeListener("destroyed", onGone);
      clearTimeout(timer);
    };
    const fail = reason => {
      cleanup();
      reject(new Error(reason));
    };
    const onResponse = (_event, response) => {
      cleanup();
      if (response?.ok) resolve(response.result);
      else reject(new Error(response?.error || `Browser page operation '${operation}' failed.`));
    };
    const onNavigation = (_event, details, isInPlace, isMainFrame) => {
      const inPlace = typeof details === "object" ? details?.isInPlace : isInPlace;
      const mainFrame = typeof details === "object" ? details?.isMainFrame : isMainFrame;
      if (mainFrame !== false && !inPlace)
        fail(`Browser navigated during '${operation}'; outcome is uncertain.`);
    };
    const onGone = () => fail(`Browser renderer disappeared during '${operation}'; outcome is uncertain.`);
    ipcMain.on(responseChannel, onResponse);
    contents.on("did-start-navigation", onNavigation);
    contents.on("render-process-gone", onGone);
    contents.on("destroyed", onGone);
    if (timeoutMs > 0)
      timer = setTimeout(() => fail(`Browser page operation '${operation}' timed out; outcome is uncertain.`), timeoutMs);
    try {
      if (contents.isDestroyed?.()) return onGone();
      contents.send("mezhs:page-operation", { responseChannel, operation, args: args ?? {} });
    } catch (error) {
      cleanup();
      reject(error);
    }
  });
}

async function createWindow(browserSession, visible, isManagement = false, onCreated) {
  const target = new BrowserWindow({
    width: 1200,
    height: 850,
    show: visible,
    title: `MEŽS - ${browserModule.name}`,
    webPreferences: {
      session: browserSession,
      preload: browserPreload,
      contextIsolation: true,
      sandbox: false,
      backgroundThrottling: false
    }
  });
  target.webContents.setWindowOpenHandler(() => ({
    action: "allow",
    overrideBrowserWindowOptions: {
      webPreferences: {
        session: browserSession,
        preload: browserPreload,
        contextIsolation: true,
        sandbox: false
      }
    }
  }));
  if (isManagement) {
    target.on("close", event => {
      if (shuttingDown) return;
      managementAuthorizationDismissed = true;
      event.preventDefault();
      target.hide();
    });
  }
  target.webContents.on("did-fail-load", (_event, code, description, url) => {
    console.error(`Navigation failed (${code} ${description}): ${url}`);
  });
  target.webContents.on("console-message", (_event, level, message, line, sourceId) => {
    if (level >= 2)
      console.error(`${browserModule.name} renderer: ${message} (${sourceId}:${line})`);
  });
  target.once("ready-to-show", () => {
    if (visible && !target.isDestroyed()) {
      target.show();
      target.focus();
    }
  });
  // Conversation owners can close the window even while loadURL is pending.
  onCreated?.(target);
  try {
    await target.loadURL(browserModule.homeUrl);
    if (typeof browserModule.afterInitialize === "function")
      await browserModule.afterInitialize({ window: target, session: browserSession, sleep });
    if (!visible && !target.isDestroyed()) target.hide();
    return target;
  } catch (error) {
    if (!target.isDestroyed()) target.destroy();
    throw error;
  }
}

function closeContext(context) {
  if (!context || context.closed) return;
  context.closed = true;
  if (context.window && !context.window.isDestroyed()) context.window.destroy();
}

function createContext(ephemeral) {
  const browserSession = ephemeral
    ? session.fromPartition(`mezhs-guest-${randomUUID()}`) // no "persist:" prefix
    : authenticatedSession;
  if (!browserSession)
    throw new Error("Authenticated browser session is unavailable.");
  if (ephemeral)
    configureSessionBrowserIdentity(browserSession, process, networkHistory.setClientHints);
  const context = { window: null, session: browserSession, ephemeral, busy: 0, retire: false, closed: false };
  const pending = createWindow(browserSession, false, false, window => {
    context.window = window;
  }).then(() => {
    if (context.closed) throw new Error("Browser context closed while loading.");
    return context;
  });
  // Expose the window before navigation resolves, not after.
  pending.context = context;
  return pending;
}

function contextPromise(contextId, ephemeral) {
  if (!contextId) {
    if (!management) throw new Error("Browser management context is unavailable.");
    return Promise.resolve(management);
  }
  if (ephemeral) return createContext(true);
  if (guest) throw new Error("Guest requests must use an ephemeral browser context.");
  let pending = contexts.get(contextId);
  if (!pending) {
    pending = createContext(false);
    contexts.set(contextId, pending);
    const current = pending;
    void pending.catch(() => {
      if (contexts.get(contextId) === current) contexts.delete(contextId);
    });
  }
  return pending;
}

function discardContext(contextId, pending) {
  if (contextId && contexts.get(contextId) === pending)
    contexts.delete(contextId);
  // Close the actual window now, even if navigation never resolves.
  if (pending.context) closeContext(pending.context);
  else void pending.then(closeContext).catch(() => {});
}

function releaseContext(contextId) {
  const pending = contexts.get(contextId);
  if (!pending) return;
  contexts.delete(contextId); // A later explicit send gets a new context.
  const context = pending.context;
  if (context) {
    context.retire = true;
    if (context.busy === 0) closeContext(context);
  } else {
    void pending.then(ready => {
      ready.retire = true;
      if (ready.busy === 0) closeContext(ready);
    }).catch(() => {});
  }
}

async function initialize({ profileDirectory, showBrowser, modulePath, requireAuthorization }) {
  await app.whenReady();
  networkHistory.attach(session.defaultSession);
  browserModule = loadBrowserModule(modulePath);
  networkHistory.configureProvider(browserModule);
  keepVisible = Boolean(showBrowser);
  if (!guest) {
    authenticatedSession = session.fromPath(path.resolve(profileDirectory));
    configureSessionBrowserIdentity(authenticatedSession, process, networkHistory.setClientHints);
    const window = await createWindow(authenticatedSession, keepVisible, true);
    management = { window, session: authenticatedSession, busy: 0, closed: false };
    if (requireAuthorization) {
      while (!(await checkAuthorization(keepVisible)).authorized) {
        if (!keepVisible) {
          const error = new Error(`${browserModule.name} authorization is required.`);
          error.code = "authorization_required";
          throw error;
        }
        await sleep(1000);
      }
    }
  }
  return { ready: true };
}

async function checkAuthorization(interactive) {
  if (!management || typeof browserModule.isAuthorized !== "function")
    throw new Error(`${browserModule.name} does not support authorization.`);
  const authorized = await browserModule.isAuthorized(management.window);
  if (authorized) {
    await authenticatedSession.flushStorageData();
    await authenticatedSession.cookies.flushStore();
  } else if (interactive && !managementAuthorizationDismissed) {
    management.window.show();
    management.window.focus();
  }
  return {
    authorized,
    accountMarker: authorized ? browserModule.authorizedAccountMarker?.(management.window) : undefined
  };
}

async function authorizeRequest(interactive, first) {
  if (interactive && first) managementAuthorizationDismissed = false;
  if (interactive && managementAuthorizationDismissed)
    return { authorized: false, dismissed: true };
  const authorization = await checkAuthorization(interactive);
  return { ...authorization, dismissed: interactive && managementAuthorizationDismissed };
}

function invokeProvider(context, { operation, arguments: args, historyMessageId }, reportProgress, signal, reportEvent) {
  if (!browserModule || !context || context.closed)
    throw new Error("Electron browser is not initialized.");
  const { window, session: browserSession } = context;
  const providerFetch = networkHistory.fetchFor(browserSession, historyMessageId);
  if (operation === "binaryTransfer")
    return executeBinaryTransfer({ session: browserSession, args: args ?? {},
      providerFetch, reportProgress, signal }, browserModule.transfer);
  if (operation === "typedHttp")
    return executeBrowserHttp({ window, session: browserSession, args: args ?? {},
      providerFetch, annotateResponse: networkHistory.annotate, reportProgress, reportEvent, signal }, browserModule.http);
  if (String(operation || "").startsWith("$diagnostics/"))
    return invokeDiagnostic(String(operation).slice("$diagnostics/".length), args ?? {},
      { window, browserModule, sleep });
  const method = browserModule.operations[operation];
  if (typeof method !== "function")
    throw new Error(`${browserModule.name} does not support provider operation '${operation}'.`);
  return method({
    window,
    session: browserSession,
    page: {
      async invoke(pageOperation, pageArgs, timeoutMs = 0) {
        // The account renderer send runs inside the existing dedicated chat window.
        // Bind only the actual send, after provider navigation and model selection.
        const release = pageOperation === "sendPrompt" && historyMessageId && !context.ephemeral
          ? networkHistory.bindWindow(browserSession, window.webContents.id, historyMessageId)
          : null;
        try { return await invokePageOperation(window, pageOperation, pageArgs, timeoutMs); }
        finally { release?.(); }
      }
    },
    args: args ?? {},
    sleep,
    reportProgress,
    reportEvent,
    signal
  });
}

function readJson(request) {
  return new Promise((resolve, reject) => {
    let body = "";
    request.setEncoding("utf8");
    request.on("data", chunk => body += chunk);
    request.on("end", () => {
      try { resolve(body ? JSON.parse(body) : {}); }
      catch (error) { reject(error); }
    });
    request.on("error", reject);
  });
}

function writeJson(response, status, value) {
  const body = JSON.stringify(value);
  response.writeHead(status, {
    "Content-Type": "application/json",
    "Content-Length": Buffer.byteLength(body)
  });
  response.end(body);
}

function queueProviderOperation(request) {
  const operationId = randomUUID();
  const contextId = typeof request.contextId === "string" && request.contextId.trim()
    ? request.contextId : null;
  const ephemeral = request.ephemeral === true;
  const state = {
    status: "queued", result: undefined, error: null, code: null, progress: null,
    cancelled: false, retired: false, contextId, ephemeral, pending: null,
    retirable: request.operation === "typedHttp" && !ephemeral, settled: null,
    messageId: typeof request.arguments?.messageId === "string"
      ? request.arguments.messageId
      : typeof request.arguments?.turnMessageId === "string"
        ? request.arguments.turnMessageId : null,
    dispatched: false, stopPromise: null,
    events: [], eventBytes: 0, eventSequence: 0, eventWaiters: [],
    abortController: new AbortController()
  };
  providerOperations.set(operationId, state);
  state.settled = (async () => {
    let context;
    try {
      state.status = "running";
      state.pending = contextPromise(contextId, ephemeral);
      context = await state.pending;
      if (state.cancelled || state.retired || context.closed) return;
      context.busy++;
      state.dispatched = true;
      const releaseHistoryWindow = context.ephemeral && request.historyMessageId
        ? networkHistory.bindWindow(context.session, context.window.webContents.id, request.historyMessageId)
        : null;
      try {
        state.result = await invokeProvider(context, request, progress => {
          if (state.cancelled || state.retired || !progress || typeof progress !== "object") return;
          const progressState = String(progress.state || "").trim();
          if (!progressState) return;
          state.progress = {
            state: progressState,
            detail: progress.detail == null ? null : String(progress.detail),
            analysis: progress.analysis == null ? null : String(progress.analysis)
          };
        }, state.abortController.signal, value => queueOperationEvent(state, value));
        if (!state.cancelled && !state.retired) state.status = "completed";
      } finally {
        releaseHistoryWindow?.();
        context.busy--;
        if (ephemeral) closeContext(context);
        else if (context.retire && context.busy === 0)
          discardContext(contextId, state.pending);
      }
    } catch (error) {
      const expectedRetirement = state.retired &&
        (error?.name === "AbortError" || error?.reason === "queue_cancelled");
      if (!state.cancelled && !expectedRetirement) {
        // Retirement must not turn a concurrent protocol/cleanup failure
        // into success. Keep the terminal result for ordered polling.
        state.retired = false;
        const safeCode = typeof error?.code === "string" &&
          /^[a-z0-9_-]{1,80}$/i.test(error.code) ? error.code : null;
        state.error = String(error?.stack ?? error);
        state.code = safeCode;
        if (safeCode === "stream_delivery_failed")
          state.progress = streamFailureProgress(error);
        state.status = "failed";
      }
    } finally {
      if (state.cancelled || state.retired) providerOperations.delete(operationId);
      else {
        // Retire unpolled terminal results without imposing a timeout on model work.
        setTimeout(() => providerOperations.delete(operationId), 10 * 60 * 1000).unref();
      }
    }
  })();
  return operationId;
}

function findActiveProviderTurn(contextId, messageId) {
  return [...providerOperations.values()].find(state =>
    state.contextId === contextId && state.messageId === messageId &&
    state.status === "running" && !state.cancelled && !state.retired) || null;
}

// This is strictly one in-flight operation; never stop by account, session, or
// conversation alone. A successful local request is not proof of remote stop.
async function stopProviderOperation(state) {
  if (!state || state.cancelled || state.retired || state.status !== "running" || !state.dispatched)
    return { outcome: "notActive" };
  if (!state.stopPromise) {
    state.stopPromise = (async () => {
      const context = await state.pending;
      if (state.cancelled || state.retired || context.closed) return { outcome: "notActive" };
      const stop = browserModule?.operations?.stopGeneration;
      if (typeof stop !== "function") return { outcome: "unsupported" };
      const result = await stop({
        window: context.window,
        session: context.session,
        args: { messageId: state.messageId },
        ephemeral: state.ephemeral,
        page: {
          invoke: (operation, args, timeoutMs = 0) =>
            invokePageOperation(context.window, operation, args, timeoutMs)
        },
        signal: state.abortController.signal,
        abort: () => state.abortController.abort()
      });
      return { outcome: ["notActive", "unsupported", "attempted", "providerConfirmed"]
        .includes(result?.outcome) ? result.outcome : "unsupported" };
    })().catch(() => ({ outcome: "unsupported" }));
  }
  // A failed/hung provider stop cannot delay the definitive local cancellation.
  return Promise.race([
    state.stopPromise,
    new Promise(resolve => setTimeout(() => resolve({ outcome: "unsupported" }), 1500))
  ]);
}

// Retirement is local to one typed HTTP operation. Never invoke provider stop
// or discard its authorized context. A terminal operation or undelivered
// ordered events take precedence over retirement.
async function retireProviderOperation(operationId, after) {
  const state = providerOperations.get(operationId);
  if (!state || !state.retirable || state.cancelled)
    return { outcome: "unsupported" };
  if (state.status === "completed" || state.status === "failed")
    return { outcome: "terminal" };
  if (!Number.isSafeInteger(after) || after < 0 || after > state.eventSequence)
    throw new Error("Invalid browser operation stream acknowledgement.");
  if (after !== state.eventSequence) return { outcome: "eventsPending" };
  state.retired = true;
  state.abortController.abort();
  for (const wake of state.eventWaiters.splice(0)) wake();
  let timer;
  try {
    return await Promise.race([
      state.settled.then(() => ({ outcome: state.status === "failed" ? "terminal" : "retired" })),
      new Promise(resolve => { timer = setTimeout(() => resolve({ outcome: "cleanupTimeout" }), 3000); })
    ]);
  } finally { clearTimeout(timer); }
}

function cancelProviderOperation(operationId) {
  const state = providerOperations.get(operationId);
  if (!state) return false;
  state.cancelled = true;
  state.abortController.abort();
  for (const wake of state.eventWaiters.splice(0)) wake();
  providerOperations.delete(operationId);
  if (state.pending) {
    // Only the cancelled operation's browser context is destroyed. Never stop the shared host.
    if (state.ephemeral) {
      if (state.pending.context) closeContext(state.pending.context);
      else void state.pending.then(closeContext).catch(() => {});
    } else if (state.contextId) discardContext(state.contextId, state.pending);
  }
  return true;
}

async function start() {
  const server = http.createServer(async (request, response) => {
    try {
      const requestUrl = new URL(request.url || "/", "http://127.0.0.1");
      if (request.method === "POST" && requestUrl.pathname === "/invoke") {
        const body = await readJson(request);
        const operationId = queueProviderOperation(body);
        writeJson(response, 202, { operationId });
      } else if (request.method === "GET" && requestUrl.pathname.startsWith("/invoke/")) {
        const operationId = decodeURIComponent(requestUrl.pathname.slice("/invoke/".length));
        const state = providerOperations.get(operationId);
        if (!state) {
          writeJson(response, 404, { error: "Provider operation was not found." });
          return;
        }
        const rawAfter = requestUrl.searchParams.get("after");
        const after = rawAfter === null ? 0 : Number(rawAfter);
        const events = acknowledgeOperationEvents(state, after);
        // A socket finish does not prove the C# caller received the final result.
        // Keep terminal results available for retry until existing TTL cleanup.
        writeJson(response, 200, {
          status: state.status, result: state.result, error: state.error,
          code: state.code, progress: state.progress, events,
          lastSequence: state.eventSequence
        });
      } else if (request.method === "POST" && /^\/invoke\/[^/]+\/stop$/.test(requestUrl.pathname)) {
        const operationId = decodeURIComponent(requestUrl.pathname.slice(8, -5));
        writeJson(response, 200, await stopProviderOperation(providerOperations.get(operationId)));
      } else if (request.method === "POST" && requestUrl.pathname === "/turns/stop") {
        const { contextId, messageId } = await readJson(request);
        if (typeof contextId !== "string" || !contextId.trim() ||
            typeof messageId !== "string" || !messageId.trim())
          throw new Error("A contextId and messageId are required.");
        writeJson(response, 200,
          await stopProviderOperation(findActiveProviderTurn(contextId, messageId)));
      } else if (request.method === "POST" && /^\/invoke\/[^/]+\/retire$/.test(requestUrl.pathname)) {
        const operationId = decodeURIComponent(requestUrl.pathname.slice(8, -7));
        const { after } = await readJson(request);
        writeJson(response, 200, await retireProviderOperation(operationId, after));
      } else if (request.method === "POST" && /^\/invoke\/[^/]+\/cancel$/.test(requestUrl.pathname)) {
        const operationId = decodeURIComponent(requestUrl.pathname.slice(8, -7));
        writeJson(response, 200, { cancelled: cancelProviderOperation(operationId) });
      } else if (request.method === "POST" && requestUrl.pathname === "/contexts/release") {
        const body = await readJson(request);
        if (typeof body.contextId !== "string" || !body.contextId.trim())
          throw new Error("A contextId is required.");
        releaseContext(body.contextId);
        writeJson(response, 200, { released: true });
      } else if (request.method === "POST" && requestUrl.pathname === "/authorize") {
        const body = await readJson(request);
        writeJson(response, 200, await authorizeRequest(body.interactive === true, body.first === true));
      } else if (request.method === "POST" && requestUrl.pathname === "/show") {
        management?.window.show();
        management?.window.focus();
        writeJson(response, 200, { shown: Boolean(management) });
      } else if (request.method === "POST" && requestUrl.pathname === "/shutdown") {
        shuttingDown = true;
        await authenticatedSession?.flushStorageData();
        await authenticatedSession?.cookies.flushStore();
        writeJson(response, 200, { stopped: true });
        server.close(() => app.quit());
      } else {
        writeJson(response, 404, { error: "Not found" });
      }
    } catch (error) {
      writeJson(response, 500, { ok: false, error: String(error?.stack ?? error) });
    }
  });

  server.listen(0, "127.0.0.1", async () => {
    try {
      await initialize({
        profileDirectory: process.env.MEZHS_PROFILE_DIRECTORY,
        showBrowser: process.env.MEZHS_SHOW_BROWSER === "1",
        modulePath: process.env.MEZHS_BROWSER_MODULE,
        requireAuthorization: process.env.MEZHS_REQUIRE_AUTHORIZATION === "1"
      });
      const address = server.address();
      process.stdout.write(`${JSON.stringify({ event: "ready", port: address.port })}\n`);
    } catch (error) {
      process.stdout.write(`${JSON.stringify({
        event: "error",
        code: error?.code || null,
        error: String(error?.stack ?? error)
      })}\n`);
      server.close(() => app.quit());
    }
  });
}

start();

app.on("window-all-closed", event => {
  if (!shuttingDown) event.preventDefault();
});

app.on("will-quit", event => {
  event.preventDefault();
  void networkHistory.close().finally(() => app.exit(0));
});
