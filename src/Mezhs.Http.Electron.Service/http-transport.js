const { randomUUID } = require("node:crypto");
const { once } = require("node:events");
const { PassThrough, Readable } = require("node:stream");

const STRIP_OUTBOUND_HEADERS = new Set([
  "host",
  "connection",
  "keep-alive",
  "transfer-encoding",
  "content-length",
  "x-electronhttp-marker",
  "x-electronhttp-request"
]);

const HOP_BY_HOP_RESPONSE_HEADERS = new Set([
  "connection",
  "keep-alive",
  "transfer-encoding",
  "proxy-authenticate",
  "proxy-authorization",
  "te",
  "trailer",
  "upgrade"
]);

function encodeBase64UrlJson(obj) {
  return Buffer.from(JSON.stringify(obj), "utf8").toString("base64url");
}

function decodeBase64UrlJson(headerValue, maxBytes) {
  if (typeof headerValue !== "string" || headerValue.length === 0) {
    throw Object.assign(new Error("Missing X-ElectronHttp-Request metadata header."), { statusCode: 400, code: "invalid_request" });
  }
  const raw = Buffer.from(headerValue, "base64url");
  if (raw.length > maxBytes) {
    throw Object.assign(new Error("X-ElectronHttp-Request metadata header exceeds maximum size."), { statusCode: 400, code: "metadata_too_large" });
  }
  try {
    return JSON.parse(raw.toString("utf8"));
  } catch {
    throw Object.assign(new Error("Invalid JSON in X-ElectronHttp-Request metadata header."), { statusCode: 400, code: "invalid_request" });
  }
}

function sendJsonError(res, statusCode, code, message) {
  if (res.headersSent) {
    res.destroy(new Error(message));
    return;
  }
  const body = JSON.stringify({ code, message });
  res.writeHead(statusCode, {
    "Content-Type": "application/json; charset=utf-8",
    "Content-Length": Buffer.byteLength(body, "utf8")
  });
  res.end(body);
}

function hasRequestBody(req, method) {
  if (method === "GET" || method === "HEAD") return false;
  if (req.headers["transfer-encoding"]) return true;
  const contentLength = req.headers["content-length"];
  if (contentLength != null) {
    const parsed = Number(contentLength);
    return Number.isFinite(parsed) && parsed > 0;
  }
  return false;
}

function extractResponseHeaders(fetchHeaders) {
  const result = {};
  const hasContentEncoding = fetchHeaders.has("content-encoding");

  if (typeof fetchHeaders.getSetCookie === "function") {
    const cookies = fetchHeaders.getSetCookie();
    if (cookies && cookies.length > 0) {
      result["set-cookie"] = cookies.slice();
    }
  }

  for (const [key, value] of fetchHeaders.entries()) {
    const lower = key.toLowerCase();
    if (lower === "set-cookie" && result["set-cookie"]) continue;
    if (HOP_BY_HOP_RESPONSE_HEADERS.has(lower)) continue;
    // session.fetch transparently decodes gzip/deflate/br/zstd.
    // Remove content-encoding and stale compressed content-length.
    if (hasContentEncoding && (lower === "content-encoding" || lower === "content-length")) {
      continue;
    }
    if (!result[lower]) {
      result[lower] = [value];
    } else {
      result[lower].push(value);
    }
  }

  return result;
}

async function handleSessionHttp(req, res, sessionRecord, config, logBridge) {
  let metadata;
  try {
    metadata = decodeBase64UrlJson(req.headers["x-electronhttp-request"], config.maxHeaderMetadataBytes);
  } catch (err) {
    sendJsonError(res, err.statusCode || 400, err.code || "invalid_request", err.message);
    return;
  }

  const url = typeof metadata.url === "string" ? metadata.url : "";
  const method = typeof metadata.method === "string" ? metadata.method.trim().toUpperCase() : "";

  let parsedUrl;
  try {
    parsedUrl = new URL(url);
  } catch {
    sendJsonError(res, 400, "invalid_url", "Destination URL must be a valid absolute URL.");
    return;
  }
  if (parsedUrl.protocol !== "http:" && parsedUrl.protocol !== "https:") {
    sendJsonError(res, 400, "invalid_url", "Only http and https destination URLs are allowed.");
    return;
  }
  if (!/^[A-Z!#$%&'*+\-.^_`|~]+$/.test(method)) {
    sendJsonError(res, 400, "invalid_method", "Invalid HTTP method.");
    return;
  }

  const contextId = typeof metadata.contextId === "string" && metadata.contextId.length > 0 ? metadata.contextId : null;
  const correlationId = typeof metadata.correlationId === "string" && metadata.correlationId.length > 0 ? metadata.correlationId : null;
  const suppliedHeaders = metadata.headers && typeof metadata.headers === "object" ? metadata.headers : {};

  const outboundHeaders = new Headers();
  const logRequestHeaders = {};
  let requestContentType = null;

  for (const [name, rawValues] of Object.entries(suppliedHeaders)) {
    const lower = name.toLowerCase();
    if (STRIP_OUTBOUND_HEADERS.has(lower)) continue;
    const values = Array.isArray(rawValues) ? rawValues.map(String) : [String(rawValues)];
    if (lower === "content-type" && values.length > 0) {
      requestContentType = values[0];
    }
    logRequestHeaders[name] = values;
    for (const v of values) {
      try {
        outboundHeaders.append(name, v);
      } catch (err) {
        sendJsonError(res, 400, "invalid_header", `Unsupported or invalid header '${name}': ${err.message}`);
        return;
      }
    }
  }

  const opLogId = randomUUID();
  const startedAtIso = new Date().toISOString();
  const startedPerf = performance.now();

  // Fail-closed pre-dispatch SQLite logging before touching destination network.
  try {
    await logBridge.begin({
      id: opLogId,
      source: "ElectronHttp",
      sessionId: sessionRecord.id,
      contextId,
      correlationId,
      requestKey: opLogId,
      hop: 0,
      method,
      url: parsedUrl.toString(),
      requestHeaders: logRequestHeaders,
      requestContentType,
      startedAt: startedAtIso,
      captureFlags: null
    });
  } catch (err) {
    sendJsonError(res, 500, "logging_failed", `Failed to persist pre-dispatch network log: ${err.message}`);
    return;
  }

  const opAbort = new AbortController();
  let clientCancelled = false;
  let timedOut = false;

  const releaseOp = sessionRecord.beginOperation(() => {
    opAbort.abort(new Error("Session closed."));
  });

  const timeoutMs = config.defaultRequestTimeoutSeconds * 1000;
  const timeoutTimer = setTimeout(() => {
    timedOut = true;
    opAbort.abort(new Error("Operation timed out."));
  }, timeoutMs);

  const onReqAborted = () => {
    clientCancelled = true;
    opAbort.abort(new Error("Client request aborted."));
  };
  const onResClose = () => {
    if (!res.writableFinished) {
      clientCancelled = true;
      opAbort.abort(new Error("Client closed connection."));
    }
  };
  req.on("aborted", onReqAborted);
  res.on("close", onResClose);

  let reqBodyBytes = 0;
  let reqBodyTruncated = false;
  const reqPreviewChunks = [];
  let reqPreviewLen = 0;

  let fetchBody;
  if (hasRequestBody(req, method)) {
    const pass = new PassThrough();
    req.on("data", (chunk) => {
      reqBodyBytes += chunk.length;
      const remaining = config.maxCapturedRequestBodyBytes - reqPreviewLen;
      if (remaining > 0) {
        const slice = chunk.length > remaining ? chunk.subarray(0, remaining) : chunk;
        reqPreviewChunks.push(slice);
        reqPreviewLen += slice.length;
        if (chunk.length > remaining) reqBodyTruncated = true;
      } else if (chunk.length > 0) {
        reqBodyTruncated = true;
      }
    });
    req.on("error", (err) => {
      pass.destroy(err);
      opAbort.abort(err);
    });
    req.pipe(pass);
    fetchBody = Readable.toWeb(pass);
  }

  const markerReg = sessionRecord.networkObserver.registerExplicitRequest(opLogId, contextId, correlationId);
  outboundHeaders.set(markerReg.markerHeaderName, markerReg.markerId);

  let fetchResponse;
  try {
    const fetchOptions = {
      method,
      headers: outboundHeaders,
      signal: opAbort.signal
    };
    if (fetchBody !== undefined) {
      fetchOptions.body = fetchBody;
      fetchOptions.duplex = "half";
    }
    fetchResponse = await sessionRecord.nativeSession.fetch(parsedUrl.toString(), fetchOptions);
  } catch (err) {
    markerReg.cleanup();
    clearTimeout(timeoutTimer);
    req.off("aborted", onReqAborted);
    res.off("close", onResClose);
    releaseOp(false);

    const activeLogId = markerReg.getActiveLogId();
    const durationMs = Math.max(0, Math.round(performance.now() - startedPerf));
    const status = clientCancelled ? "Cancelled" : "Failed";
    const errorCode = clientCancelled ? "cancelled" : timedOut ? "timeout" : "transport_error";

    try {
      await logBridge.complete({
        id: activeLogId,
        status,
        statusCode: null,
        responseHeaders: null,
        responseContentType: null,
        requestBodyBytes: reqBodyBytes,
        requestBodyTruncated: reqBodyTruncated,
        requestBodyPreviewBase64: reqPreviewLen > 0 ? Buffer.concat(reqPreviewChunks).toString("base64") : null,
        requestContentType,
        responseBodyBytes: 0,
        responseBodyTruncated: false,
        responseBodyPreviewBase64: null,
        completedAt: new Date().toISOString(),
        durationMs,
        captureFlags: null,
        errorCode,
        errorMessage: err.message
      });
    } catch {
      // Transport failure takes precedence.
    }

    if (timedOut) {
      sendJsonError(res, 504, "operation_timeout", "Destination HTTP request timed out.");
    } else if (clientCancelled) {
      if (!res.writableEnded) res.destroy();
    } else {
      sendJsonError(res, 502, "transport_error", `Destination HTTP request failed: ${err.message}`);
    }
    return;
  }

  markerReg.cleanup();
  const activeLogId = markerReg.getActiveLogId();
  const responseHeaders = extractResponseHeaders(fetchResponse.headers);
  const responseContentType = fetchResponse.headers.get("content-type");

  try {
    await logBridge.headers({
      id: activeLogId,
      statusCode: fetchResponse.status,
      responseHeaders,
      responseContentType,
      status: null,
      captureFlags: null
    });
  } catch (err) {
    clearTimeout(timeoutTimer);
    req.off("aborted", onReqAborted);
    res.off("close", onResClose);
    releaseOp(false);
    try { await fetchResponse.body?.cancel(); } catch { }
    sendJsonError(res, 500, "logging_failed", `Failed to persist response headers log: ${err.message}`);
    return;
  }

  const responseMeta = {
    statusCode: fetchResponse.status,
    headers: responseHeaders
  };
  const encodedMeta = encodeBase64UrlJson(responseMeta);
  if (Buffer.byteLength(encodedMeta, "utf8") > config.maxHeaderMetadataBytes) {
    clearTimeout(timeoutTimer);
    req.off("aborted", onReqAborted);
    res.off("close", onResClose);
    releaseOp(false);
    try { await fetchResponse.body?.cancel(); } catch { }
    sendJsonError(res, 502, "response_metadata_too_large", "Destination response headers exceed metadata limit.");
    return;
  }

  res.writeHead(200, {
    "Content-Type": "application/octet-stream",
    "X-ElectronHttp-Response": encodedMeta
  });
  res.flushHeaders();

  let resBodyBytes = 0;
  let resBodyTruncated = false;
  const resPreviewChunks = [];
  let resPreviewLen = 0;
  let streamError = null;

  try {
    if (fetchResponse.body) {
      const reader = fetchResponse.body.getReader();
      while (true) {
        const { done, value } = await reader.read();
        if (done) break;
        if (!value || value.byteLength === 0) continue;

        const buf = Buffer.from(value.buffer, value.byteOffset, value.byteLength);
        resBodyBytes += buf.length;

        const remaining = config.maxCapturedResponseBodyBytes - resPreviewLen;
        if (remaining > 0) {
          const slice = buf.length > remaining ? buf.subarray(0, remaining) : buf;
          resPreviewChunks.push(Buffer.from(slice));
          resPreviewLen += slice.length;
          if (buf.length > remaining) resBodyTruncated = true;
        } else {
          resBodyTruncated = true;
        }

        if (!res.writable || res.destroyed) {
          throw new Error("Downstream client stream closed.");
        }
        if (!res.write(buf)) {
          await once(res, "drain");
        }
      }
    }
  } catch (err) {
    streamError = err;
  }

  clearTimeout(timeoutTimer);
  req.off("aborted", onReqAborted);
  res.off("close", onResClose);

  const durationMs = Math.max(0, Math.round(performance.now() - startedPerf));
  const terminalStatus = clientCancelled ? "Cancelled" : streamError ? "Failed" : "Completed";
  const errorCode = clientCancelled ? "cancelled" : timedOut ? "timeout" : streamError ? "stream_error" : null;

  try {
    await logBridge.complete({
      id: activeLogId,
      status: terminalStatus,
      statusCode: fetchResponse.status,
      responseHeaders,
      responseContentType,
      requestBodyBytes: reqBodyBytes,
      requestBodyTruncated: reqBodyTruncated,
      requestBodyPreviewBase64: reqPreviewLen > 0 ? Buffer.concat(reqPreviewChunks).toString("base64") : null,
      requestContentType,
      responseBodyBytes: resBodyBytes,
      responseBodyTruncated: resBodyTruncated,
      responseBodyPreviewBase64: resPreviewLen > 0 ? Buffer.concat(resPreviewChunks).toString("base64") : null,
      completedAt: new Date().toISOString(),
      durationMs,
      captureFlags: null,
      errorCode,
      errorMessage: streamError?.message ?? null
    });
  } catch (logErr) {
    // Spec §7.1: If post-headers persistence fails, surface failure on stream; never replay.
    releaseOp(false);
    if (!res.destroyed) {
      res.destroy(logErr);
    }
    return;
  }

  releaseOp(!streamError && !clientCancelled);
  if (streamError || clientCancelled) {
    if (!res.destroyed) {
      res.destroy(streamError || new Error("Aborted"));
    }
  } else if (!res.writableEnded) {
    res.end();
  }
}

module.exports = { handleSessionHttp };
