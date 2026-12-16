const { BrowserWindow, session } = require("electron");
const { randomUUID } = require("node:crypto");

const ALLOWED_NAV_PROTOCOLS = new Set(["http:", "https:", "about:"]);

function isAllowedNavUrl(rawUrl) {
  if (rawUrl === "about:blank") return true;
  try {
    const u = new URL(rawUrl);
    return ALLOWED_NAV_PROTOCOLS.has(u.protocol);
  } catch {
    return false;
  }
}

function createSessionManager(config, networkObserver, onLastSessionClosed) {
  const sessions = new Map();
  let activeCreates = 0;
  let shuttingDown = false;
  let everHadSession = false;

  const startupTimer = setTimeout(() => {
    if (!everHadSession && sessions.size === 0 && activeCreates === 0 && !shuttingDown) {
      shuttingDown = true;
      onLastSessionClosed("startup_grace_elapsed");
    }
  }, config.startupGraceMs);
  startupTimer.unref?.();

  const reaperTimer = setInterval(() => {
    const nowMono = performance.now();
    for (const [id, record] of Array.from(sessions.entries())) {
      if (record.closing) continue;
      if (record.activeOps.size > 0) continue;
      if (nowMono - record.lastActivityMono >= record.inactivityTimeoutMs) {
        closeSession(id, "inactivity_timeout").catch(() => { });
      }
    }
  }, 250);
  reaperTimer.unref?.();

  function maybeExitOnEmpty() {
    if (sessions.size === 0 && activeCreates === 0 && !shuttingDown) {
      shuttingDown = true;
      clearTimeout(startupTimer);
      clearInterval(reaperTimer);
      onLastSessionClosed("last_session_closed");
    }
  }

  function createSession(inactivityTimeoutSeconds) {
    if (shuttingDown) {
      throw Object.assign(new Error("Service is shutting down."), { statusCode: 503, code: "shutting_down" });
    }

    const timeoutSec = inactivityTimeoutSeconds ?? config.defaultInactivityTimeoutSeconds;
    if (typeof timeoutSec !== "number" || !Number.isFinite(timeoutSec) || timeoutSec <= 0) {
      throw Object.assign(new Error("inactivityTimeoutSeconds must be a positive number."), { statusCode: 400, code: "invalid_timeout" });
    }

    activeCreates++;
    try {
      const id = randomUUID();
      // Non-persistent partition (no "persist:" prefix) ensures isolated in-memory storage.
      const nativeSession = session.fromPartition(id);
      const observer = networkObserver.attachSession(nativeSession, id);

      const webPreferences = {
        partition: id,
        nodeIntegration: false,
        contextIsolation: true,
        sandbox: true,
        webSecurity: true,
        allowRunningInsecureContent: false,
        backgroundThrottling: false
      };

      const window = new BrowserWindow({
        show: false,
        width: 1280,
        height: 800,
        webPreferences
      });

      const createdAt = new Date().toISOString();
      const record = {
        id,
        nativeSession,
        networkObserver: observer,
        window,
        popups: new Set(),
        createdAt,
        lastActivityAt: createdAt,
        lastActivityMono: performance.now(),
        inactivityTimeoutSeconds: timeoutSec,
        inactivityTimeoutMs: timeoutSec * 1000,
        activeOps: new Set(),
        closing: false,
        beginOperation(onAbort) {
          const opToken = { onAbort };
          record.activeOps.add(opToken);
          return (renewActivity = true) => {
            record.activeOps.delete(opToken);
            if (renewActivity && !record.closing) {
              record.touchActivity();
            }
          };
        },
        touchActivity() {
          record.lastActivityMono = performance.now();
          record.lastActivityAt = new Date().toISOString();
        },
        toInfo() {
          const wc = record.window.isDestroyed() ? null : record.window.webContents;
          return {
            id: record.id,
            url: wc ? wc.getURL() || "about:blank" : "about:blank",
            title: wc ? wc.getTitle() || "" : "",
            isVisible: !record.window.isDestroyed() && record.window.isVisible(),
            createdAt: record.createdAt,
            lastActivityAt: record.lastActivityAt,
            inactivityTimeoutSeconds: record.inactivityTimeoutSeconds
          };
        }
      };

      // Owner rule: show/hide cannot close session. Closing a shown window via [X] hides it.
      window.on("close", (event) => {
        if (!record.closing) {
          event.preventDefault();
          if (!window.isDestroyed()) {
            window.hide();
          }
        }
      });

      const wc = window.webContents;
      wc.on("will-navigate", (event, url) => {
        if (!isAllowedNavUrl(url)) {
          event.preventDefault();
        }
      });
      wc.on("will-redirect", (event, url) => {
        if (!isAllowedNavUrl(url)) {
          event.preventDefault();
        }
      });

      // Allow temporary popup windows needed by website login inside the same isolated session.
      wc.setWindowOpenHandler(({ url }) => {
        if (!isAllowedNavUrl(url)) {
          return { action: "deny" };
        }
        return {
          action: "allow",
          overrideBrowserWindowOptions: {
            show: true,
            webPreferences
          }
        };
      });

      wc.on("did-create-window", (childWindow) => {
        record.popups.add(childWindow);
        childWindow.on("closed", () => {
          record.popups.delete(childWindow);
        });
        childWindow.webContents.on("will-navigate", (event, url) => {
          if (!isAllowedNavUrl(url)) event.preventDefault();
        });
      });

      everHadSession = true;
      clearTimeout(startupTimer);
      sessions.set(id, record);

      // Start at about:blank without waiting synchronously on load if not needed; loadURL returns a promise.
      window.loadURL("about:blank").catch(() => { });
      return record;
    } finally {
      activeCreates--;
    }
  }

  function getSession(id) {
    const record = sessions.get(id);
    if (!record || record.closing) return null;
    return record;
  }

  function listSessions() {
    const result = [];
    for (const record of sessions.values()) {
      if (!record.closing) {
        result.push(record.toInfo());
      }
    }
    return result;
  }

  async function closeSession(id) {
    const record = sessions.get(id);
    if (!record) return false;
    if (record.closing) {
      sessions.delete(id);
      maybeExitOnEmpty();
      return true;
    }

    record.closing = true;
    sessions.delete(id);

    for (const op of Array.from(record.activeOps)) {
      try { op.onAbort?.(); } catch { }
    }
    record.activeOps.clear();

    for (const popup of Array.from(record.popups)) {
      try {
        if (!popup.isDestroyed()) popup.destroy();
      } catch { }
    }
    record.popups.clear();

    try {
      if (!record.window.isDestroyed()) {
        record.window.destroy();
      }
    } catch { }

    try {
      await record.nativeSession.closeAllConnections();
    } catch { }

    try {
      await record.nativeSession.clearStorageData();
    } catch { }

    maybeExitOnEmpty();
    return true;
  }

  async function closeAll() {
    shuttingDown = true;
    clearTimeout(startupTimer);
    clearInterval(reaperTimer);
    for (const id of Array.from(sessions.keys())) {
      await closeSession(id);
    }
  }

  return {
    isShuttingDown: () => shuttingDown,
    createSession,
    getSession,
    listSessions,
    closeSession,
    closeAll
  };
}

module.exports = { createSessionManager, isAllowedNavUrl };
