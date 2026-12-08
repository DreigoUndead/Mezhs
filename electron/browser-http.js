// Transport-agnostic browser HTTP mechanics. The provider alone supplies authenticated
// fetch and explicitly named browser-native request hooks. No credential lives here.
const MAX_REQUEST_BYTES = 8 * 1024 * 1024;
const MAX_RESPONSE_BYTES = 16 * 1024 * 1024;
// Keep provider SSE lines bounded while allowing large tool-result JSON events.
// The Electron queue accommodates up to sixfold JSON escaping overhead.
const MAX_FRAME_BYTES = 2 * 1024 * 1024;
const ALLOWED_ACCEPT = new Set([
  "application/json", "text/event-stream", "application/x-ndjson", "*/*"
]);
function protocolFailure(message, reason) {
  const error = new Error(message);
  error.code = "stream_delivery_failed";
  // Only fixed failure categories cross into operation progress; never stream data.
  error.reason = reason;
  return error;
}

function classifyFailure(error, code, reason) {
  const failure = new Error(error?.message ?? String(error));
  failure.stack = error?.stack ?? failure.stack;
  failure.code = code;
  failure.reason = reason;
  return failure;
}

function validateRequest(args, policy) {
  const method = String(args?.method || "").toUpperCase();
  const endpoint = args?.path;
  const body = args?.body;
  const accept = args?.accept;
  const stream = args?.stream === true;
  const headersOnly = args?.headersOnly === true;
  if (!["GET", "POST", "PATCH"].includes(method) ||
      typeof endpoint !== "string" ||
      !endpoint.startsWith(policy.pathPrefix) ||
      endpoint.startsWith("//") || endpoint.includes("\\") ||
      endpoint.includes("#") || /[\r\n]/.test(endpoint))
    throw new Error("Browser HTTP method or endpoint is not allowed.");

  const url = new URL(endpoint, policy.origin);
  if (url.origin !== policy.origin ||
      !url.pathname.startsWith(policy.pathPrefix) ||
      url.pathname + url.search !== endpoint ||
      (method === "GET" && body != null) ||
      (method !== "GET" && body != null && typeof body !== "string") ||
      (body != null && Buffer.byteLength(body, "utf8") > MAX_REQUEST_BYTES) ||
      (accept != null && !ALLOWED_ACCEPT.has(accept)) ||
      (stream && !["text/event-stream", "application/x-ndjson"].includes(accept)) ||
      (args?.headersOnly != null && typeof args.headersOnly !== "boolean") ||
      (headersOnly && (method !== "GET" || stream)))
    throw new Error("Browser HTTP endpoint, request or accept header is not allowed.");

  const hook = args?.nativeHook;
  if (hook != null && (typeof hook !== "string" ||
      !Object.hasOwn(policy.nativeHooks || {}, hook)))
    throw new Error("Browser HTTP native preparation hook is not allowed.");
  return { method, endpoint, body, accept, stream, headersOnly, hook };
}

function checkedHeaders(value) {
  if (value == null) return {};
  if (typeof value !== "object" || Array.isArray(value))
    throw new Error("Native browser preparation returned invalid headers.");
  const headers = {};
  for (const [key, entry] of Object.entries(value)) {
    if (!/^[a-z][a-z0-9-]{0,70}$/i.test(key) ||
        ["authorization", "cookie", "host", "proxy-authorization", "content-length",
          "transfer-encoding"].includes(key.toLowerCase()) ||
        typeof entry !== "string" || /[\r\n]/.test(entry) ||
        entry.length > 8192)
      throw new Error("Native browser preparation returned unsafe headers.");
    headers[key] = entry;
  }
  return headers;
}

class StreamFramer {
  constructor(format, reportEvent) {
    this.format = format;
    this.reportEvent = reportEvent;
    this.decoder = new TextDecoder("utf-8", { fatal: true });
    this.pending = "";
    this.eventData = [];
    this.eventBytes = 0;
  }

  async write(bytes, final = false) {
    let text;
    try {
      text = typeof bytes === "string"
        ? bytes : this.decoder.decode(bytes || new Uint8Array(0), { stream: !final });
    } catch (error) {
      throw classifyFailure(error, "stream_delivery_failed", "invalid_utf8");
    }
    // A transport read may contain hundreds of small events. Bound each
    // incomplete frame, not the aggregate number of frames in one read.
    let cursor = 0;
    while (cursor < text.length) {
      const newline = text.indexOf("\n", cursor);
      const end = newline < 0 ? text.length : newline;
      const fragment = text.slice(cursor, end);
      if (Buffer.byteLength(this.pending, "utf8") +
          Buffer.byteLength(fragment, "utf8") > MAX_FRAME_BYTES)
        throw protocolFailure("Browser HTTP stream frame exceeded 2 MiB.", "frame_oversized");
      this.pending += fragment;
      if (newline < 0) break;
      const line = this.pending.replace(/\r$/, "");
      this.pending = "";
      await this.line(line);
      cursor = newline + 1;
    }
    if (final) {
      if (this.pending) await this.line(this.pending.replace(/\r$/, ""));
      this.pending = "";
      if (this.format === "text/event-stream") await this.dispatch();
    }
  }

  async line(line) {
    if (Buffer.byteLength(line, "utf8") > MAX_FRAME_BYTES)
      throw protocolFailure("Browser HTTP stream line exceeded 2 MiB.", "line_oversized");
    if (this.format === "application/x-ndjson") {
      if (line.trim()) await this.reportEvent(line.trim());
      return;
    }
    if (line === "") { await this.dispatch(); return; }
    if (line.startsWith("data:")) {
      const data = line.slice(5).replace(/^ /, "");
      // Count newline separators between SSE data lines, including empty lines.
      this.eventBytes += Buffer.byteLength(data, "utf8") + (this.eventData.length ? 1 : 0);
      if (this.eventBytes > MAX_FRAME_BYTES)
        throw protocolFailure("Browser HTTP SSE event exceeded 2 MiB.", "sse_event_oversized");
      this.eventData.push(data);
    }
  }

  async dispatch() {
    if (this.eventData.length) {
      const data = this.eventData.join("\n");
      this.eventData = [];
      this.eventBytes = 0;
      if (data !== "[DONE]") await this.reportEvent(data);
    }
  }
}

// Abort a pending reader even when the response body does not react to fetch abort.
function bindReaderAbort(reader, signal) {
  let cancellation;
  const cancel = () => cancellation ??= Promise.resolve()
    .then(() => reader.cancel());
  // Observe the promise immediately, then await the same cleanup in finally.
  const onAbort = () => { void cancel().catch(() => {}); };
  signal?.addEventListener("abort", onAbort, { once: true });
  if (signal?.aborted) onAbort();
  return async completed => {
    signal?.removeEventListener("abort", onAbort);
    try {
      if (!completed || cancellation) await cancel();
    } catch (error) {
      // A fetch abort may already have errored the body. An independent
      // cleanup error must not be reported as a successful retirement.
      if (signal?.aborted && error?.name !== "AbortError")
        throw Object.assign(new Error("Browser HTTP reader retirement failed."),
          { code: "stream_delivery_failed", reason: "reader_cleanup_failed" });
    } finally { reader.releaseLock(); }
  };
}

async function executeBrowserHttp({ window, session, args, signal, reportProgress, reportEvent,
  providerFetch, annotateResponse }, policy) {
  if (!policy || typeof policy.fetch !== "function" || !policy.origin ||
      !policy.pathPrefix?.startsWith("/"))
    throw new Error("Provider does not declare a valid browser HTTP policy.");
  const request = validateRequest(args, policy);
  signal?.throwIfAborted();
  reportProgress?.({ state: "preparing", detail: "Preparing browser HTTP request." });
  let nativeHeaders = {};
  if (request.hook) {
    try {
      nativeHeaders = checkedHeaders(await policy.nativeHooks[request.hook]({
        window, session, args: args.nativeArgs, endpoint: request.endpoint, signal,
        reportProgress, providerFetch, annotateResponse
      }));
    } catch (error) {
      if (signal?.aborted || error?.name === "AbortError") throw error;
      if (error?.code === "authorization_required") throw error;
      // The one-time HTTP request has not reached the provider fetch callback.
      throw classifyFailure(error, "request_not_submitted");
    }
  }

  // The provider's fetch callback owns account credentials/cookies and returns
  // the response without transferring secrets through the local C# protocol.
  const headers = {
    ...(request.body == null ? {} : { "Content-Type": "application/json" }),
    ...(request.accept == null ? {} : { Accept: request.accept }),
    ...nativeHeaders
  };
  signal?.throwIfAborted();
  let response;
  try {
    response = await policy.fetch({
      session, endpoint: request.endpoint, args: args.nativeArgs, providerFetch, options: {
        method: request.method, headers,
        ...(request.body == null ? {} : { body: request.body }),
        signal
      }
    });
  } catch (error) {
    // Fetch was invoked: its outcome may be uncertain even if an error reused the
    // preparation-only code. Never pass that code to the C# no-replay boundary.
    if (error?.code === "request_not_submitted")
      throw classifyFailure(error);
    // Preserve only whitelisted status/retry metadata, never a private response,
    // URL, signed query, bearer token, challenge or arbitrary provider exception.
    if (!Number.isInteger(error?.status) || error.status < 400 || error.status > 599)
      throw error;
    const safeCode = typeof error.providerCode === "string" &&
      /^[a-z0-9_-]{1,80}$/i.test(error.providerCode) ? error.providerCode : null;
    const retryAfterMs = Number.isSafeInteger(error.retryAfterMs) &&
      error.retryAfterMs >= 0 ? error.retryAfterMs : null;
    return { statusCode: error.status, contentType: null, body: "",
      providerCode: safeCode, retryAfterMs };
  }
  // Do not interpret an HTTP error body as provider protocol events. A provider
  // may return raw fetch responses instead of raising for non-success statuses.
  // Preserve the status for the typed C# caller and release the unread body.
  if (response.status < 200 || response.status >= 300) {
    try { await response.body?.cancel?.(); }
    catch { /* Keep the HTTP status authoritative on cleanup failure. */ }
    return { statusCode: response.status,
      contentType: response.headers.get("content-type"), body: "" };
  }
  reportProgress?.({ state: "retrieving", detail: "Receiving browser HTTP response." });

  // A continuation accessibility probe must not read a potentially unbounded
  // conversation body. Preserve HTTP status and provider error codes.
  if (request.headersOnly) {
    await response.body?.cancel?.();
    return { statusCode: response.status, contentType: response.headers.get("content-type"), body: "" };
  }

  if (request.stream) {
    if (typeof reportEvent !== "function")
      throw new Error("Streaming HTTP requires an ordered event consumer.");
    const framer = new StreamFramer(request.accept, value => reportEvent(value));
    if (response.body?.getReader) {
      const reader = response.body.getReader();
      const releaseReader = bindReaderAbort(reader, signal);
      let completed = false;
      try {
        while (true) {
          signal?.throwIfAborted();
          const { value, done } = await reader.read();
          signal?.throwIfAborted();
          if (done) { completed = true; break; }
          await framer.write(value);
        }
        await framer.write(new Uint8Array(0), true);
      } finally {
        await releaseReader(completed);
      }
    } else {
      // response.text() would buffer the entire response before any limit
      // could be enforced; streamed protocol events require a real reader.
      throw protocolFailure("Browser HTTP stream requires an incremental response body.", "missing_reader");
    }
    return { statusCode: response.status, contentType: response.headers.get("content-type"), body: "" };
  }

  const chunks = [];
  const decoder = new TextDecoder("utf-8", { fatal: true });
  let size = 0;
  if (response.body?.getReader) {
    const reader = response.body.getReader();
    const releaseReader = bindReaderAbort(reader, signal);
    let completed = false;
    try {
      while (true) {
        signal?.throwIfAborted();
        const { value, done } = await reader.read();
        signal?.throwIfAborted();
        if (done) { completed = true; break; }
        size += value.byteLength;
        if (size > MAX_RESPONSE_BYTES)
          throw new Error("Browser HTTP response exceeded the 16 MiB limit.");
        chunks.push(decoder.decode(value, { stream: true }));
        reportProgress?.({ state: "retrieving", detail: "Received " + size + " bytes." });
      }
      chunks.push(decoder.decode());
    } finally {
      await releaseReader(completed);
    }
  } else if (response.body != null) {
    // No bounded reader means response.text() would buffer unbounded data.
    throw protocolFailure("Browser HTTP response requires an incremental body.");
  }
  return {
    statusCode: response.status,
    contentType: response.headers.get("content-type"),
    body: chunks.join("")
  };
}

module.exports = { executeBrowserHttp, StreamFramer, validateRequest, checkedHeaders };
