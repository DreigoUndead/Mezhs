const { BrowserWindow, protocol, session } = require("electron");
const { randomUUID } = require("node:crypto");
const fs = require("node:fs/promises");
const { constants } = require("node:fs");
const path = require("node:path");

const SCHEME = "mezhs-image";
const PAGE = SCHEME + "://metadata/page";
const MAX_FILE_BYTES = 100 * 1024 * 1024;
const MAX_METADATA_BYTES = 2 * 1024 * 1024;
const CHUNK_BYTES = 64 * 1024;
const DEADLINE_MS = 5000;
const CSP = "default-src 'none'; img-src " + SCHEME + ":; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
const lifetime = new AbortController();
let privateSession;
let renderer;
let active;
let slot = Promise.resolve();

function registerImageDimensionsScheme() {
  protocol.registerSchemesAsPrivileged([{ scheme: SCHEME,
    privileges: { standard: true, secure: true, stream: true } }]);
}

const messages = {
  image_metadata_invalid: "Unsupported or invalid image metadata.",
  image_metadata_input_limit: "Image metadata exceeds the 2 MiB input limit.",
  image_metadata_deadline: "Image metadata deadline exceeded.",
  image_metadata_renderer: "Image metadata renderer failed.",
  image_metadata_cancelled: "Image metadata operation cancelled."
};

function failure(code) {
  return Object.assign(new Error(messages[code]), { code });
}

function waitFor(promise, signal) {
  return new Promise((resolve, reject) => {
    const abort = () => reject(signal.reason);
    if (signal.aborted) abort();
    else signal.addEventListener("abort", abort, { once: true });
    Promise.resolve(promise).then(resolve, reject).finally(() =>
      signal.removeEventListener("abort", abort));
  });
}

function allowed(url) {
  return url === PAGE || Boolean(active && url === active.url);
}

function serve(request) {
  if (request.method !== "GET") return new Response(null, { status: 405 });
  if (request.url === PAGE) return new Response("<!doctype html><meta charset=utf-8>", {
    headers: { "Content-Type": "text/html; charset=utf-8", "Content-Security-Policy": CSP }
  });
  const source = active;
  if (!source || request.url !== source.url || source.served || source.signal.aborted)
    return new Response(null, { status: 404 });
  source.served = true;
  const stream = new ReadableStream({
    async pull(controller) {
      try {
        if (source.signal.aborted || source.sent >= source.size) {
          controller.close();
          return;
        }
        if (source.sent >= MAX_METADATA_BYTES) {
          // Keep the response open until Chromium reports dimensions or the deadline.
          await waitFor(new Promise(() => {}), source.signal).catch(() => {});
          controller.close();
          return;
        }
        if (source.sent) await waitFor(new Promise(resolve => setTimeout(resolve, 20)), source.signal);
        const buffer = Buffer.allocUnsafe(Math.min(CHUNK_BYTES, source.size - source.sent,
          MAX_METADATA_BYTES - source.sent));
        const { bytesRead } = await source.file.read(buffer, 0, buffer.length, source.sent);
        if (source.signal.aborted || !bytesRead) { controller.close(); return; }
        source.sent += bytesRead;
        source.limitReached = source.sent === MAX_METADATA_BYTES && source.size > source.sent;
        controller.enqueue(buffer.subarray(0, bytesRead));
      } catch {
        if (!source.signal.aborted) source.readFailed = true;
        try { controller.error(failure("image_metadata_invalid")); } catch {}
      }
    }
  });
  return new Response(stream, { headers: {
    "Content-Type": source.contentType, "Content-Security-Policy": CSP,
    "Cache-Control": "no-store"
  } });
}

function destroyRenderer() {
  const previous = renderer;
  renderer = undefined;
  if (previous && !previous.isDestroyed()) previous.destroy();
}

async function getRenderer(signal) {
  if (renderer && !renderer.isDestroyed()) return renderer;
  if (!privateSession) {
    privateSession = session.fromPartition("mezhs-image-" + randomUUID(), { cache: false });
    privateSession.webRequest.onBeforeRequest((details, callback) => callback({ cancel: !allowed(details.url) }));
    privateSession.setPermissionRequestHandler((_contents, _permission, callback) => callback(false));
    privateSession.setPermissionCheckHandler(() => false);
    privateSession.setDevicePermissionHandler(() => false);
    privateSession.on("will-download", event => event.preventDefault());
    privateSession.protocol.handle(SCHEME, serve);
  }
  const window = new BrowserWindow({ show: false, webPreferences: {
    session: privateSession, sandbox: true, nodeIntegration: false, contextIsolation: true,
    backgroundThrottling: false
  } });
  renderer = window;
  window.webContents.setWindowOpenHandler(() => ({ action: "deny" }));
  for (const event of ["will-navigate", "will-frame-navigate", "will-redirect"])
    window.webContents.on(event, e => e.preventDefault());
  window.webContents.on("render-process-gone", () => {
    if (renderer === window) destroyRenderer();
  });
  await waitFor(window.loadURL(PAGE), signal);
  return window;
}

async function readImageDimensions({ localPath, contentType, signal }) {
  const admission = AbortSignal.any([signal, lifetime.signal]);
  const previous = slot;
  let release;
  const gate = new Promise(resolve => { release = resolve; });
  slot = previous.then(() => gate);
  try { await waitFor(previous, admission); }
  catch { release(); throw failure("image_metadata_cancelled"); }

  const operation = new AbortController();
  const combined = AbortSignal.any([admission, operation.signal]);
  const timer = setTimeout(() => operation.abort(failure("image_metadata_deadline")), DEADLINE_MS);
  let file;
  let source;
  let success = false;
  try {
    if (admission.aborted) throw failure("image_metadata_cancelled");
    if (typeof localPath !== "string" || !path.isAbsolute(localPath) ||
        typeof contentType !== "string" || !/^image\/[a-z0-9!#$&^_.+-]+$/i.test(contentType))
      throw failure("image_metadata_invalid");
    const initial = await waitFor(fs.stat(localPath), combined);
    if (!initial.isFile() || initial.size < 1 || initial.size > MAX_FILE_BYTES)
      throw failure("image_metadata_invalid");
    file = await waitFor(fs.open(localPath, constants.O_RDONLY | (constants.O_NONBLOCK || 0)).then(handle => {
      if (combined.aborted) { void handle.close().catch(() => {}); throw combined.reason; }
      return handle;
    }), combined);
    const stat = await waitFor(file.stat(), combined);
    if (!stat.isFile() || stat.size < 1 || stat.size > MAX_FILE_BYTES)
      throw failure("image_metadata_invalid");
    const window = await getRenderer(combined);
    source = { file, size: stat.size, sent: 0, served: false, contentType,
      signal: combined, url: SCHEME + "://metadata/image/" + randomUUID() };
    active = source;
    const script = '(async () => new Promise(resolve => {' +
      'const image = new Image(); let timer; ' +
      'const finish = result => { clearInterval(timer); image.onerror = null; image.removeAttribute("src"); resolve(result); }; ' +
      'const check = () => { if (image.naturalWidth > 0 && image.naturalHeight > 0) ' +
      'finish({width:image.naturalWidth,height:image.naturalHeight}); }; ' +
      'image.onerror = () => finish(null); timer = setInterval(check, 10); image.src = ' +
      JSON.stringify(source.url) + '; }))()';
    const result = await waitFor(window.webContents.executeJavaScript(script), combined);
    if (source.readFailed || !result || !Number.isSafeInteger(result.width) || result.width < 1 ||
        !Number.isSafeInteger(result.height) || result.height < 1)
      throw failure(source.limitReached ? "image_metadata_input_limit" : "image_metadata_invalid");
    if (combined.aborted) throw combined.reason;
    success = true;
    return { width: result.width, height: result.height };
  } catch (error) {
    if (admission.aborted) throw failure("image_metadata_cancelled");
    if (operation.signal.aborted) throw failure(source?.limitReached ? "image_metadata_input_limit" : "image_metadata_deadline");
    if (Object.hasOwn(messages, error?.code)) throw failure(error.code);
    throw failure(source || renderer ? "image_metadata_renderer" : "image_metadata_invalid");
  } finally {
    clearTimeout(timer);
    active = undefined;
    operation.abort();
    if (!success) destroyRenderer();
    try { if (file) await file.close(); } catch {}
    release();
  }
}

function disposeImageDimensions() {
  lifetime.abort();
  destroyRenderer();
  if (privateSession) privateSession.protocol.unhandle(SCHEME);
}

module.exports = { registerImageDimensionsScheme, readImageDimensions, disposeImageDimensions };
