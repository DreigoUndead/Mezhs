const { randomUUID } = require('node:crypto');
const ORIGIN = "https://chatgpt.com";
const profiles = new WeakMap();
const nativeLookupFailure = Symbol("nativeLookupFailure");
const API = Object.freeze({
  session: "/api/auth/session",
  conversation: "/backend-api/f/conversation",
  conversationPrepare: "/backend-api/f/conversation/prepare",
  conversationInit: "/backend-api/conversation/init"
});

async function webApiHeaders(session, endpoint, clientSessionId, extra = {}) {
  const headers = {
    "Oai-Language": "en-US",
    "Oai-Session-Id": clientSessionId,
    "x-openai-web-frontend": "core_web",
    "x-openai-target-path": endpoint,
    "x-openai-target-route": endpoint,
    ...extra
  };
  const deviceId = (
    await session.cookies.get({ url: ORIGIN, name: "oai-did" })
  )[0]?.value;
  if (deviceId) headers["Oai-Device-Id"] = deviceId;
  return headers;
}


async function nativeChatRequirementsHeaders(window, session, token,
  { signal, readyTimeoutMs = 10_000 } = {}) {
  signal?.throwIfAborted();
  const accountId = accountIdFor(session, token) || null;
  const timeoutMs = Number.isFinite(readyTimeoutMs) && readyTimeoutMs > 0 ? readyTimeoutMs : 0;
  const script = `
    (async () => {
      const providerCacheKey = Symbol.for("mezhs.chatgpt.nativeRequirementsProvider");
      // Resource Timing can be cleared or truncated without unloading the page.
      // Keep only the verified function for this renderer document, not credentials
      // or challenge results. A real page navigation resets globalThis.
      let provider = globalThis[providerCacheKey];
      let resources = [];
      let runtimeUrls = [];
      let lookupCounts;
      const readyDeadline = Date.now() + ${timeoutMs};
      while (true) {
        resources = performance.getEntriesByType("resource")
          .map(entry => String(entry.name || "")).filter(Boolean);
        // Discover only same-origin ChatGPT asset URLs.
        // Versioned asset paths may have directories with ordinary asset-name characters.
        runtimeUrls = [...new Set(resources)]
          .filter(url => /^https:\\/\\/chatgpt\\.com\\/cdn\\/assets\\/(?:[^/?#]+|(?:[a-z0-9_-][a-z0-9._-]*\\/)+[a-z0-9_-][a-z0-9._-]*)\\.js(?:[?#].*)?$/i.test(url));
        lookupCounts = {
          resourceEntries: resources.length, runtimeCandidates: runtimeUrls.length,
          importSuccesses: 0, importFailures: 0, inspectionFailures: 0,
          moduleCaches: 0, missingCaches: 0, unmatchedCaches: 0,
          rejectedExports: 0, ambiguousCaches: 0
        };
        if (typeof provider !== "function") {
          const preferred = runtimeUrls.filter(url =>
            /\\/(?:manifest|entry\\.client|root)-[^/?#]*\\.js(?:[?#]|$)/i.test(url));
          const candidates = [...new Set([...preferred, ...runtimeUrls.slice().reverse()])];
          for (const runtimeUrl of candidates) {
            let imported = false;
            try {
              const runtime = await import(runtimeUrl);
              imported = true;
              lookupCounts.importSuccesses++;
              const moduleCache = runtime?.__webpack_require__?.c;
              if (moduleCache == null) lookupCounts.missingCaches++;
              else lookupCounts.moduleCaches++;
              const knownCandidate =
                moduleCache?.lXEa?.exports?.f ?? moduleCache?.lXE?.exports?.f;
              if (typeof knownCandidate === "function" && knownCandidate.length === 1) {
                provider = knownCandidate;
              } else {
                const semanticCandidates = [...new Set(
                  Object.values(moduleCache || {})
                    .map(record => record?.exports?.f)
                    .filter(candidate => {
                      if (candidate == null) return false;
                      if (typeof candidate === "function" && candidate.length === 1) {
                        const source = Function.prototype.toString.call(candidate);
                        if (["chatRequirements", "proofToken", "requirementsKey", "turnstileToken"]
                            .every(marker => source.includes(marker))) return true;
                      }
                      lookupCounts.rejectedExports++;
                      return false;
                    })
                )];
                if (semanticCandidates.length === 1)
                  provider = semanticCandidates[0];
                else if (semanticCandidates.length > 1)
                  lookupCounts.ambiguousCaches++;
                else if (moduleCache != null)
                  lookupCounts.unmatchedCaches++;
              }
              if (typeof provider !== "function") continue;
              globalThis[providerCacheKey] = provider;
              break;
            } catch {
              if (imported) lookupCounts.inspectionFailures++;
              else lookupCounts.importFailures++;
            }
          }
        }
        const pathname = globalThis.location?.pathname || "";
        if ((typeof provider === "function" && provider.length === 1) ||
            globalThis.location?.origin !== "https://chatgpt.com" ||
            pathname.startsWith("/auth") || pathname.startsWith("/login") ||
            Date.now() >= readyDeadline)
          break;
        await new Promise(resolve => setTimeout(resolve, 100));
      }
      if (typeof provider !== "function" || provider.length !== 1) {
        // Fixed categories only: no asset URLs, page content, or credentials.
        // Inspect the failing conversation renderer, not the management window.
        const assetGroup = urls => {
          if (!urls.length) return "none";
          const paths = urls.map(value => {
            try {
              const url = new URL(value, "https://chatgpt.com/");
              return url.origin === "https://chatgpt.com" ? url.pathname : "";
            } catch { return ""; }
          });
          return paths.some(path => path.startsWith("/cdn/assets/")) ? "cdn_assets" :
            paths.some(path => path.startsWith("/unauth-mweb/")) ? "unauth_mweb" :
            paths.some(path => path.startsWith("/_next/")) ? "next" : "other";
        };
        const page = globalThis.location?.origin !== "https://chatgpt.com" ? "other" :
          globalThis.location?.pathname === "/" ? "root" :
          (globalThis.location?.pathname || "").startsWith("/auth") ||
          (globalThis.location?.pathname || "").startsWith("/login") ? "login" : "other";
        const resourceGroup = assetGroup(resources);
        // Three bounded bits classify JS paths without reporting script URLs:
        // 1=ChatGPT CDN assets, 2=other ChatGPT paths, 4=cross-origin.
        let jsMask = 0;
        for (const raw of resources) {
          let source;
          try { source = new URL(raw, "https://chatgpt.com/"); } catch { continue; }
          if (!source.pathname.toLowerCase().endsWith(".js")) continue;
          jsMask |= source.origin !== "https://chatgpt.com" ? 4
            : source.pathname.startsWith("/cdn/assets/") ? 1 : 2;
        }
        return { lookupFailure: { ...lookupCounts, page, resources: resourceGroup, jsMask } };
      }

      let authorizationRejected = false;
      const prepare = async requirementsKey => {
        const response = await fetch("/backend-api/sentinel/chat-requirements/prepare", {
          method: "POST",
          credentials: "include",
          headers: {
            "Authorization": "Bearer " + ${JSON.stringify(token)},
            ...(${JSON.stringify(accountId)} ? {
              "ChatGPT-Account-Id": ${JSON.stringify(accountId)}
            } : {}),
            "Content-Type": "application/json",
            "OAI-Language": "en-US"
          },
          body: JSON.stringify({ p: requirementsKey }),
          redirect: "error"
        });
        if (!response.ok) {
          if (response.status === 401) authorizationRejected = true;
          try { await response.body?.cancel?.(); } catch {}
          throw new Error("ChatGPT requirements prepare failed with HTTP " + response.status);
        }
        // Native page-side Sentinel response does not pass through the shared
        // transport reader. Apply a bounded incremental read before parsing.
        const reader = response.body?.getReader?.();
        if (!reader)
          throw new Error("ChatGPT requirements prepare requires an incremental body.");
        const decoder = new TextDecoder("utf-8", { fatal: true });
        let json = "";
        let bytes = 0;
        let completed = false;
        try {
          while (true) {
            const { value, done } = await reader.read();
            if (done) { completed = true; break; }
            bytes += value.byteLength;
            if (bytes > 1024 * 1024)
              throw new Error("ChatGPT requirements prepare response exceeded 1 MiB.");
            json += decoder.decode(value, { stream: true });
          }
          json += decoder.decode();
          return JSON.parse(json);
        } finally {
          if (!completed) {
            try { await reader.cancel(); } catch {}
          }
          reader.releaseLock();
        }
      };
      let prepared;
      try { prepared = await provider(prepare); }
      catch (error) { if (!authorizationRejected) throw error; }
      if (authorizationRejected) return { authorizationRejected: true };
      return {
        forceLogin: prepared?.chatRequirements?.force_login === true,
        headers: prepared?.headers || null
      };
    })()
  `;
  let onAbort;
  const execution = window.webContents.executeJavaScript(script, true);
  if (signal) execution.catch(() => {});
  const result = await (signal ? Promise.race([
    execution,
    new Promise((_, reject) => {
      onAbort = () => reject(Object.assign(new Error("Native requirements lookup aborted."), { name: "AbortError" }));
      if (signal.aborted) return onAbort();
      signal.addEventListener("abort", onAbort, { once: true });
    })
  ]).finally(() => {
    if (onAbort) signal.removeEventListener("abort", onAbort);
  }) : execution);
  signal?.throwIfAborted();
  if (result?.lookupFailure) {
    const lookup = result.lookupFailure;
    const fields = ["resourceEntries", "runtimeCandidates", "importSuccesses", "importFailures",
      "inspectionFailures", "moduleCaches", "missingCaches", "unmatchedCaches",
      "rejectedExports", "ambiguousCaches"];
    const counts = Object.fromEntries(fields.map(key => [
      key, Number.isSafeInteger(lookup[key]) && lookup[key] >= 0 ? lookup[key] : null
    ]));
    const page = ["root", "login", "other"].includes(lookup.page) ? lookup.page : "other";
    const resources = ["cdn_assets", "unauth_mweb", "next", "other", "none"].includes(lookup.resources)
      ? lookup.resources : "other";
    const jsMask = Number.isInteger(lookup.jsMask) && lookup.jsMask >= 0 && lookup.jsMask <= 7
      ? lookup.jsMask : null;
    const details = JSON.stringify({ ...counts, page, resources, jsMask });
    const unavailable = counts.runtimeCandidates > 0;
    const message = unavailable
      ? "ChatGPT native requirements provider export is unavailable."
      : "ChatGPT native requirements provider was not observed in this document.";
    const error = new Error(message + " Lookup: " + details);
    error[nativeLookupFailure] = {
      category: unavailable ? "provider_export_unavailable" : "runtime_not_observed", details
    };
    throw error;
  }
  if (result?.authorizationRejected === true) {
    forgetRejectedSession(session, token);
    throw authorizationRequired();
  }
  if (result?.forceLogin)
    throw new Error("ChatGPT native chat requirements require login.");

  const allowed = new Set([
    "openai-sentinel-chat-requirements-token",
    "openai-sentinel-chat-requirements-prepare-token",
    "openai-sentinel-proof-token",
    "openai-sentinel-turnstile-token"
  ]);
  const headers = {};
  for (const [name, value] of Object.entries(result?.headers || {})) {
    if (!allowed.has(name.toLowerCase())) continue;
    if (typeof value !== "string" || /[\r\n]/.test(value))
      throw new Error("ChatGPT native requirements returned an invalid header.");
    if (value) headers[name] = value;
  }
  if (!Object.keys(headers).some(name =>
    name.toLowerCase() === "openai-sentinel-chat-requirements-token" ||
    name.toLowerCase() === "openai-sentinel-chat-requirements-prepare-token")) {
    throw new Error("ChatGPT native chat requirements did not produce a requirements token.");
  }
  return headers;
}

// Browser-native authenticated JSON is outside the shared typed HTTP reader.
// Bound it explicitly so a successful auth/prepare response cannot buffer
// arbitrary bytes before the one-time conversation POST.
const MAX_NATIVE_JSON_BYTES = 1024 * 1024;
function nativeJsonFailure(validation, message) {
  return Object.assign(new Error(message), { validation });
}

async function readBoundedNativeJson(response, maxBytes = MAX_NATIVE_JSON_BYTES) {
  const reader = response.body?.getReader?.();
  if (!reader)
    throw nativeJsonFailure("missing_body", "ChatGPT native JSON response requires an incremental body.");
  const decoder = new TextDecoder("utf-8", { fatal: true });
  let body = "";
  let size = 0;
  let completed = false;
  try {
    while (true) {
      let chunk;
      try { chunk = await reader.read(); }
      catch { throw nativeJsonFailure("unreadable_body", "Could not read the ChatGPT JSON response."); }
      const { value, done } = chunk;
      if (done) { completed = true; break; }
      size += value.byteLength;
      if (size > maxBytes)
        throw nativeJsonFailure("body_too_large", "ChatGPT JSON response exceeded " + maxBytes + " bytes.");
      try { body += decoder.decode(value, { stream: true }); }
      catch { throw nativeJsonFailure("invalid_utf8", "ChatGPT JSON response was not valid UTF-8."); }
    }
    try { body += decoder.decode(); }
    catch { throw nativeJsonFailure("invalid_utf8", "ChatGPT JSON response was not valid UTF-8."); }
    if (!body) return undefined;
    try { return JSON.parse(body); }
    catch { throw nativeJsonFailure("invalid_json", "ChatGPT response was not valid JSON."); }
  } finally {
    if (!completed) {
      try { await reader.cancel(); }
      catch { /* Preserve the original JSON or size error. */ }
    }
    reader.releaseLock();
  }
}

async function accessToken(session) {
  let profile = profiles.get(session);
  if (!profile) {
    profile = { auth: null, account: null };
    profiles.set(session, profile);
    session.cookies?.on?.("changed", (_event, cookie, cause, removed) => {
      // A session lookup can renew its own cookie before returning credentials.
      if (removed ? cause === "overwrite" : !profile.auth?.token) return;
      if (cookie.domain?.replace(/^\./, "") === "chatgpt.com" &&
          /(?:^|[.-])session-token(?:\.\d+)?$/i.test(cookie.name))
        profile.auth = null;
    });
  }
  if (profile.auth?.expiresAt > Date.now()) return profile.auth.result;

  const state = { expiresAt: Infinity };
  profile.auth = state;
  state.result = fetchSession(session).then(auth => {
    if (profile.auth !== state) return null;
    const expiresAt = Date.parse(auth?.expires);
    state.expiresAt = Number.isFinite(expiresAt) ? expiresAt : Infinity;
    state.token = state.expiresAt > Date.now() ? auth?.accessToken : null;
    state.accountId = auth?.accountId;
    if (state.token) {
      if (!auth.identity || profile.account?.identity !== auth.identity)
        profile.account = { identity: auth.identity, marker: randomUUID() };
      state.accountMarker = profile.account.marker;
    }
    return state.token ?? null;
  });
  try {
    return await state.result;
  } finally {
    if (!state.token && profile.auth === state) profile.auth = null;
  }
}

async function fetchSession(session) {
  const response = await session.fetch(ORIGIN + API.session, {
    credentials: "include",
    cache: "no-store"
  });
  if (!response.ok) {
    // Release the unread error body before reporting the failure.
    try { await response.body?.cancel?.(); }
    catch { /* Status remains authoritative; do not expose private auth data. */ }
    if (response.status === 401 || response.status === 403) return null;
    const error = new Error("ChatGPT session lookup failed with HTTP " + response.status);
    throw Object.assign(error, { status: response.status });
  }

  const auth = await readBoundedNativeJson(response);
  if (!auth?.accessToken) return null;
  const identity = String(auth.account?.id || auth.accountId || auth.account_id || "").trim();
  const accountId = identity || String(auth.user?.id || "").trim();
  return { accessToken: auth.accessToken, accountId, identity, expires: auth.expires };
}

async function requireToken(session, expectedAccountMarker) {
  const token = await accessToken(session);
  const auth = profiles.get(session)?.auth;
  if (!token || (expectedAccountMarker &&
      (auth?.token !== token || auth.accountMarker !== expectedAccountMarker)))
    throw authorizationRequired();
  return token;
}

function authorizationRequired() {
  return Object.assign(new Error("ChatGPT authorization is required."), {
    status: 401, code: "authorization_required"
  });
}

function forgetRejectedSession(session, token) {
  const profile = profiles.get(session);
  if (profile?.auth && profile.auth.token === token) profile.auth = null;
}

function accountIdFor(session, token) {
  const state = profiles.get(session)?.auth;
  return state && state.token === token ? state.accountId : null;
}

function authorizedAccountMarker(session) {
  return profiles.get(session)?.auth?.accountMarker;
}

const INTEGRITY_STATE_COOKIE = "__Secure-oai-is";
const INTEGRITY_STATE_PATTERN =
  /^ois1\.[A-Za-z0-9_-]+\.([A-Za-z0-9_-]{16})\.[A-Za-z0-9_-]+$/;
const INTEGRITY_STATE_MAX_AGE_SECONDS = 30 * 24 * 60 * 60;

// Error bodies are untrusted and can be arbitrarily large. Only a small,
// explicitly validated provider code is needed for recovery decisions.
const MAX_ERROR_BODY_BYTES = 64 * 1024;
async function safeProviderErrorCode(response) {
  try {
    const parsed = await readBoundedNativeJson(response, MAX_ERROR_BODY_BYTES);
    const code = parsed?.detail?.code ?? parsed?.code;
    return typeof code === "string" && /^[a-z0-9_-]{1,80}$/i.test(code)
      ? code : null;
  } catch {
    // Invalid, oversized or malformed error bodies preserve HTTP status without
    // exposing data. The bounded reader cancels incomplete response bodies.
    return null;
  }
}

async function apiFetch(session, token, endpoint, options = {},
  providerFetch = (url, fetchOptions) => session.fetch(url, fetchOptions), trackResponse = false) {
  const accountId = accountIdFor(session, token);
  const headers = {
    Authorization: `Bearer ${token}`,
    ...(accountId ? { "ChatGPT-Account-Id": accountId } : {}),
    ...(options["headers"] || {})
  };
  headers["X-OAI-IS-Client-Observation"] =
    await integrityStateObservation(session);

  const response = await providerFetch(ORIGIN + endpoint, {
    ...options,
    headers,
    credentials: "include",
    cache: "no-store",
    // Never forward Bearer/account/integrity headers to a redirect target.
    redirect: "error"
  }, trackResponse);
  if (response.status === 401) forgetRejectedSession(session, token);
  await applyIntegrityStateUpdate(session, response.headers);

  if (response.ok) return response;

  const providerCode = await safeProviderErrorCode(response);
  throw Object.assign(
    new Error(`ChatGPT ${endpoint} failed with HTTP ${response.status}`),
    {
      code: response.status === 401 ? "authorization_required" : null,
      status: response.status,
      endpoint,
      providerCode,
      retryAfterMs: parseRetryAfterMs(response.headers.get("retry-after"))
    }
  );
}

async function integrityStateObservation(session) {
  try {
    const cookies = await session.cookies.get({
      url: ORIGIN,
      name: INTEGRITY_STATE_COOKIE
    });
    const value = String(cookies?.[0]?.value || "").trim();
    if (!value) return "v1.r.m";
    const match = INTEGRITY_STATE_PATTERN.exec(value);
    return match
      ? `v1.r.p.${match[1]}`
      : "v1.r.i";
  } catch {
    return "v1.r.r";
  }
}

async function applyIntegrityStateUpdate(session, headers) {
  const update = String(headers?.get?.("x-oai-is-update") || "").trim();
  if (!INTEGRITY_STATE_PATTERN.test(update) || !session.cookies?.set)
    return;

  await session.cookies.set({
    url: ORIGIN,
    name: INTEGRITY_STATE_COOKIE,
    value: update,
    path: "/",
    secure: true,
    sameSite: "lax",
    expirationDate: Date.now() / 1000 + INTEGRITY_STATE_MAX_AGE_SECONDS
  });
}

function parseRetryAfterMs(value) {
  if (!value) return null;
  const seconds = Number(value);
  if (Number.isFinite(seconds) && seconds >= 0)
    return Math.ceil(seconds * 1000);
  const date = Date.parse(value);
  return Number.isNaN(date) ? null : Math.max(0, date - Date.now());
}


// Diagnostic codes and field types are safe to carry into history. Message text
// and all values in unrecognized response fields stay in the browser process.
function prepareResponseSummary(body, validation) {
  if (!body || typeof body !== "object" || Array.isArray(body)) return;
  const fields = ["code", "error_code", "reason", "failure_reason", "skip_reason", "status", "type", "retryable",
    "message", "error", "detail"];
  const parts = [];
  for (const [prefix, object] of [["", body], ["error.", body.error], ["detail.", body.detail]]) {
    if (!object || typeof object !== "object" || Array.isArray(object)) continue;
    for (const field of fields) {
      if (!Object.hasOwn(object, field)) continue;
      const value = object[field];
      let label = value === null ? "null" : Array.isArray(value) ? "array" : typeof value;
      if (typeof value === "boolean" && field === "retryable") label = String(value);
      if (typeof value === "string" && !["message", "error", "detail"].includes(field) &&
          value.length <= 48 && /^(?:[a-z]{2,20}(?:_[a-z]{1,20}){1,5}|ok|success|failed|skipped|rejected|pending|blocked|unavailable)$/.test(value))
        label = value;
      parts.push(prefix + field + " " + label);
    }
  }
  const extraFields = Object.keys(body).filter(key => key !== "conduit_token" && !fields.includes(key)).length;
  if (extraFields) parts.push("other fields " + extraFields);
  if (parts.length === 0) return validation === "valid" ? undefined : "No diagnostic fields";
  return parts.join(" / ").slice(0, 384);
}

// Browser-native requirements are created for this one POST only. The logical
// prepare payload is built by C#; credentials and Sentinel remain in Electron.
async function nativeAccountTurnHeaders({ window, session, args, endpoint, signal, reportProgress,
  providerFetch, annotateResponse, body, replaceBody }) {
  if (endpoint !== API.conversation || !args || typeof args !== "object" ||
      !args.prepare || typeof args.clientSessionId !== "string" ||
      !/^[0-9a-f-]{36}$/i.test(args.clientSessionId))
    throw new Error("Invalid ChatGPT native turn preparation.");
  signal?.throwIfAborted();
  if (args.temporaryChat === true) {
    const temporaryUrl = ORIGIN + "/?temporary-chat=true";
    if (window.webContents.getURL() !== temporaryUrl)
      await window.loadURL(temporaryUrl);
    signal?.throwIfAborted();
  }
  const token = await requireToken(session, args.accountMarker);
  const traceId = randomUUID();
  const prepareHeaders = await webApiHeaders(session, API.conversationPrepare,
    args.clientSessionId, {
      "Accept": "*/*",
      "Content-Type": "application/json",
      "x-oai-turn-trace-id": traceId
    });
  reportProgress?.({ state: "preparing", detail: "Preparing ChatGPT conduit token." });
  const prepareResponse = await apiFetch(session, token, API.conversationPrepare, {
    method: "POST", headers: prepareHeaders,
    body: JSON.stringify(args.prepare), signal
  }, providerFetch, true);
  let prepared;
  try { prepared = await readBoundedNativeJson(prepareResponse); }
  catch (error) {
    annotateResponse?.(prepareResponse, error.validation ?? "unreadable_body", "unparsed");
    if (signal?.aborted) signal.throwIfAborted();
    throw error;
  }
  const field = prepared?.conduit_token;
  const shape = prepared === undefined ? "empty" : prepared === null ? "null" :
    Array.isArray(prepared) ? "array" : typeof prepared !== "object" ? typeof prepared :
    field === undefined ? "field_absent" : field === null ? "field_null" :
    Array.isArray(field) ? "field_array" : "field_" + typeof field;
  const conduit = typeof field === "string" ? field.trim() : null;
  const noConduit = prepareResponse.status === 200 && prepared?.status === "ok" && field === null &&
    Object.keys(prepared).length === 2;
  let validation = "valid";
  if (noConduit) validation = "no_conduit";
  else if (prepared === undefined) validation = "empty_body";
  else if (field === undefined) validation = "token_missing";
  else if (conduit === null) validation = "token_wrong_type";
  else if (/[\r\n]/.test(field)) validation = "token_line_break";
  else if (!conduit) validation = "token_blank";
  else if (conduit.length > 8192) validation = "token_too_long";
  annotateResponse?.(prepareResponse, validation, shape, prepareResponseSummary(prepared, validation));
  if (validation !== "valid" && !noConduit) {
    const reason = prepared == null ? "empty_response" : {
      token_missing: "missing_field",
      token_blank: "empty_value",
      token_too_long: "excessive_length",
      token_line_break: "invalid_line_break"
    }[validation] ?? validation;
    reportProgress?.({ state: "preparing",
      detail: "ChatGPT conversation prepare returned an invalid token (" + reason + ")." });
    throw new Error("ChatGPT conversation prepare did not return a valid conduit token.");
  }
  if (noConduit) {
    let submission;
    try { submission = JSON.parse(body); }
    catch { /* Keep malformed payload text out of the error. */ }
    if (!submission || typeof submission !== "object" || Array.isArray(submission))
      throw new Error("Invalid ChatGPT conversation submission body.");
    // The browser uses sent when it submits before a conduit is available.
    submission.client_prepare_state = "sent";
    replaceBody(JSON.stringify(submission));
  }

  signal?.throwIfAborted();
  reportProgress?.({ state: "preparing", detail: "Preparing ChatGPT native requirements." });
  let requirements;
  try {
    requirements = await nativeChatRequirementsHeaders(window, session, token, { signal });
  } catch (error) {
    if (signal?.aborted || error?.name === "AbortError") throw error;
    if (error?.code === "authorization_required") throw error;
    // Only fixed categories and counts cross the progress boundary. Never forward browser
    // exceptions, signed destinations, Sentinel values, headers or challenge data.
    const message = typeof error?.message === "string" ? error.message : "";
    const lookup = error?.[nativeLookupFailure];
    const category = lookup?.category ?? (message.includes("requirements prepare failed with HTTP")
      ? "requirements_prepare_http_failure"
      : message.includes("native chat requirements require login") ? "login_required" : "other");
    reportProgress?.({ state: 'preparing',
      detail: 'ChatGPT native requirements failed (' + category + ').' +
        (lookup ? ' Lookup: ' + lookup.details : '') });
    throw error;
  }
  const headers = await webApiHeaders(session, endpoint, args.clientSessionId, {
    ...requirements,
    ...(conduit === null ? {} : { "x-conduit-token": conduit }),
    "x-oai-turn-trace-id": traceId
  });
  signal?.throwIfAborted();
  return headers;
}

module.exports = { ORIGIN, API, accessToken, requireToken, webApiHeaders, nativeChatRequirementsHeaders,
  apiFetch, nativeAccountTurnHeaders, authorizedAccountMarker, forgetRejectedSession };
