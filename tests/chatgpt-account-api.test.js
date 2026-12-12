const test = require("node:test");
const assert = require("node:assert/strict");
const { executeBrowserHttp } = require("../electron/browser-http");
const chatgpt = require("../integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js");

function session(fetch) {
  return { fetch, cookies: { get: async () => [], set: async () => {} } };
}
function json(value, status = 200) {
  return new Response(JSON.stringify(value), {
    status, headers: { "content-type": "application/json" }
  });
}
const nativeWindow = { webContents: { executeJavaScript: async () => ({
  forceLogin: false, headers: {
    "openai-sentinel-chat-requirements-token": "native-requirements"
  }
}) } };
const turnArgs = {
  method: "POST", path: "/backend-api/f/conversation", accept: "text/event-stream",
  stream: true,
  body: JSON.stringify({ action: "next", messages: [{ id: "id" }], client_prepare_state: "success" }),
  nativeHook: "chatgptTurn",
  nativeArgs: {
    clientSessionId: "b534dc12-6ee8-4f33-886b-dc112c04801a",
    prepare: { action: "next", partial_query: { content: { parts: ["message"] } } }
  }
};

test("one native-prepared ChatGPT POST emits ordered stream events while active", async () => {
  let count = 0;
  let sessionReads = 0;
  const events = [];
  let posted;
  const actor = session(async (url, options = {}) => {
    const endpoint = new URL(String(url)).pathname;
    if (endpoint === "/api/auth/session") {
      sessionReads++;
      return json({ accessToken: "private-token" });
    }
    if (endpoint === "/backend-api/f/conversation/prepare")
      return json({ conduit_token: "prepared-token" });
    if (endpoint === "/backend-api/f/conversation") {
      count++;
      posted = { headers: options.headers, body: options.body, signal: options.signal };
      const bytes = new TextEncoder().encode(
        'data: {"conversation_id":"conv-native"}\n\n' +
        'data: {"type":"message_marker","marker":"cot_token"}\n\n' +
        'data: [DONE]\n\n');
      let offset = 0;
      const body = new ReadableStream({
        pull(controller) {
          if (offset >= bytes.length) return controller.close();
          controller.enqueue(bytes.slice(offset, offset + 7));
          offset += 7;
        }
      });
      return new Response(body, { status: 200,
        headers: { "content-type": "text/event-stream" } });
    }
    throw new Error("Unexpected network destination.");
  });
  const result = await executeBrowserHttp({
    window: nativeWindow, session: actor, args: turnArgs,
    reportEvent: event => events.push(JSON.parse(event))
  }, chatgpt.http);
  assert.equal(result.statusCode, 200);
  assert.equal(result.body, "");
  assert.equal(count, 1, "an uncertain POST must never be replayed");
  assert.equal(sessionReads, 1, "native preparation and submission share the session lookup");
  assert.equal(posted.headers.Authorization, "Bearer private-token");
  assert.equal(posted.headers["x-conduit-token"], "prepared-token");
  assert.equal(posted.headers["openai-sentinel-chat-requirements-token"],
    "native-requirements");
  assert.equal(posted.body, turnArgs.body);
  assert.deepEqual(events.map(value => value.conversation_id || value.marker),
    ["conv-native", "cot_token"]);
});

test("a failed session lookup stops the turn before submission", async () => {
  const requests = [];
  const actor = session(async url => {
    requests.push(new URL(String(url)).pathname);
    return new Response(null, { status: 503 });
  });
  await assert.rejects(executeBrowserHttp({ window: nativeWindow,
    session: actor, args: turnArgs, reportEvent: () => {} }, chatgpt.http),
    { code: "request_not_submitted" });
  assert.deepEqual(requests, ["/api/auth/session"]);
});

test("an explicit ok response without a conduit submits once with native account requirements", async () => {
  const calls = [];
  const annotations = [];
  const actor = session(async (url, options) => {
    const endpoint = new URL(url).pathname;
    calls.push(endpoint);
    if (endpoint === "/api/auth/session") return json({ accessToken: "mock-account" });
    if (endpoint === "/backend-api/f/conversation/prepare") return json({ status: "ok", conduit_token: null });
    assert.equal(endpoint, "/backend-api/f/conversation");
    assert.equal(options.headers.Authorization, "Bearer mock-account");
    assert.equal(options.headers["openai-sentinel-chat-requirements-token"], "native-requirements");
    assert.ok(!Object.hasOwn(options.headers, "x-conduit-token"));
    assert.deepEqual(JSON.parse(options.body), { ...JSON.parse(turnArgs.body), client_prepare_state: "sent" });
    return new Response('data: {"conversation_id":"continued"}\n\n', {
      headers: { "content-type": "text/event-stream" }
    });
  });
  const events = [];
  await executeBrowserHttp({ window: nativeWindow, session: actor, args: turnArgs,
    annotateResponse: (_response, ...data) => annotations.push(data),
    reportEvent: data => events.push(JSON.parse(data)) }, chatgpt.http);
  assert.deepEqual(calls, ["/api/auth/session", "/backend-api/f/conversation/prepare", "/backend-api/f/conversation"]);
  assert.deepEqual(annotations, [["no_conduit", "field_null", "status ok"]]);
  assert.deepEqual(events, [{ conversation_id: "continued" }]);
});

test("prepare response diagnostics distinguish invalid fields without sending a conversation", async () => {
  const cases = [
    [() => json({}), "token_missing", "field_absent"],
    [() => json({ conduit_token: 7 }), "token_wrong_type", "field_number"],
    [() => json({ conduit_token: { privateValue: "hidden" } }), "token_wrong_type", "field_object"],
    [() => json({ conduit_token: null, status: "ok", error: { code: "access_denied" } }),
      "token_wrong_type", "field_null", "status ok / error object / error.code access_denied"],
    [() => json({ conduit_token: null, status: "skipped", unrelated: "private response value",
      detail: { code: "prepare_not_ready", reason: "some private response text", message: "private_message" } }),
    "token_wrong_type", "field_null",
    "status skipped / detail object / detail.code prepare_not_ready / detail.reason string / detail.message string / other fields 1"],
    [() => json({ conduit_token: "  " }), "token_blank", "field_string"],
    [() => json({ conduit_token: "x\n" }), "token_line_break", "field_string"],
    [() => json({ conduit_token: "x".repeat(8193) }), "token_too_long", "field_string"],
    [() => new Response("broken private body"), "invalid_json", "unparsed"],
    [() => new Response(new Uint8Array([0xff])), "invalid_utf8", "unparsed"],
    [() => new Response(null, { status: 204 }), "missing_body", "unparsed"]
  ];
  for (const [prepare, reason, shape, summary = shape === "unparsed" ? undefined : "No diagnostic fields"] of cases) {
    let submits = 0;
    const observed = [];
    const actor = session(async url => {
      switch (new URL(url).pathname) {
        case "/api/auth/session": return json({ accessToken: "mock-account" });
        case "/backend-api/f/conversation/prepare": return prepare();
        default: submits++; throw new Error("unexpected conversation POST");
      }
    });
    await assert.rejects(executeBrowserHttp({ window: nativeWindow, session: actor, args: turnArgs,
      annotateResponse: (_response, ...detail) => observed.push(detail), reportEvent() {} }, chatgpt.http),
    error => error.code === "request_not_submitted" && !error.message.includes("private"));
    assert.deepEqual(observed, [shape === "unparsed" ? [reason, shape] : [reason, shape, summary]]);
    assert.equal(submits, 0);
  }
});

test("native requirements failure after a null conduit stops conversation submission", async () => {
  let submitted = 0;
  const actor = session(async url => {
    const endpoint = new URL(String(url)).pathname;
    if (endpoint === "/api/auth/session") return json({ accessToken: "token" });
    if (endpoint === "/backend-api/f/conversation/prepare")
      return json({ status: "ok", conduit_token: null });
    if (endpoint === "/backend-api/f/conversation") submitted++;
    throw Error("Unexpected endpoint");
  });
  const nativeError = new TypeError("private native challenge detail");
  const failedWindow = { webContents: {
    executeJavaScript: async () => { throw nativeError; }
  } };
  const progress = [];
  await assert.rejects(executeBrowserHttp({
    window: failedWindow, session: actor, args: turnArgs, reportEvent: () => {},
    reportProgress: value => progress.push(value)
  }, chatgpt.http), error => {
    assert.equal(error.code, "request_not_submitted");
    assert.equal(error.message, nativeError.message);
    assert.equal(error.stack, nativeError.stack);
    return true;
  });
  assert.equal(submitted, 0, "failed preparation must not submit the conversation");
  assert.ok(progress.some(value => value.detail === "Preparing ChatGPT conduit token."));
  assert.ok(progress.some(value => value.detail === "Preparing ChatGPT native requirements."));
  assert.equal(progress.at(-1)?.detail, "ChatGPT native requirements failed (other).");
  assert.ok(progress.every(value => !JSON.stringify(value).includes("private native challenge detail")),
    "native failure progress must not include arbitrary error text or challenge data");
});

test("native requirements failures preserve their messages and report safe progress", async () => {
  const scenarios = [
    ["ChatGPT requirements prepare failed with HTTP 403",
      "ChatGPT native requirements failed (requirements_prepare_http_failure)."],
    ["ChatGPT native chat requirements require login.",
      "ChatGPT native requirements failed (login_required)."]
  ];
  let submitted = 0;
  const actor = session(async url => {
    const endpoint = new URL(String(url)).pathname;
    if (endpoint === "/api/auth/session") return json({ accessToken: "secret-not-for-progress" });
    if (endpoint === "/backend-api/f/conversation/prepare")
      return json({ conduit_token: "private-conduit" });
    if (endpoint === "/backend-api/f/conversation") submitted++;
    throw Error("Unexpected endpoint");
  });
  for (const [message, detail] of scenarios) {
    const progress = [];
    const window = { webContents: {
      executeJavaScript: async () => { throw Error(message); }
    } };
    await assert.rejects(executeBrowserHttp({
      window, session: actor, args: turnArgs, reportEvent: () => {},
      reportProgress: value => progress.push(value)
    }, chatgpt.http), error => {
      assert.equal(error.code, "request_not_submitted");
      assert.equal(error.message, message);
      return true;
    });
    assert.equal(progress.at(-1)?.detail, detail);
    assert.ok(progress.every(value => !JSON.stringify(value).includes(message)),
      'progress must not include private browser exception text');
  }
  const progress = [];
  const window = { webContents: { executeJavaScript: async () => ({
    lookupFailure: {
      runtimeCandidates: 2, importSuccesses: 1, importFailures: 1, moduleCaches: 0,
      page: "root", resources: "cdn_assets", jsMask: 1,
      rejectedExports: "private diagnostic marker", assetUrl: "https://private.example/module.js"
    }
  }) } };
  await assert.rejects(executeBrowserHttp({
    window, session: actor, args: turnArgs, reportEvent: () => {},
    reportProgress: value => progress.push(value)
  }, chatgpt.http), error => {
    assert.equal(error.code, "request_not_submitted");
    const lookup = error.message.split(" Lookup: ")[1];
    assert.equal(progress.at(-1)?.detail,
      "ChatGPT native requirements failed (provider_export_unavailable). Lookup: " + lookup);
    assert.equal(JSON.parse(lookup).importFailures, 1);
    assert.equal(JSON.parse(lookup).rejectedExports, null);
    assert.doesNotMatch(lookup, /private|secret/);
    return true;
  });
  assert.equal(submitted, 0);
});

test("native preparation cancellation is not converted into a normal failure", async () => {
  for (const mode of ["signal", "abort-error"]) {
    let submitted = 0;
    const controller = new AbortController();
    const actor = session(async url => {
      const endpoint = new URL(String(url)).pathname;
      if (endpoint === "/api/auth/session") return json({ accessToken: "token" });
      if (endpoint === "/backend-api/f/conversation/prepare")
        return json({ conduit_token: "conduit" });
      if (endpoint === "/backend-api/f/conversation") submitted++;
      throw Error("Unexpected endpoint");
    });
    const cancelledWindow = { webContents: {
      executeJavaScript: async () => {
        if (mode === "signal") controller.abort();
        throw new DOMException("Cancelled native preparation", "AbortError");
      }
    } };
    await assert.rejects(executeBrowserHttp({
      window: cancelledWindow, session: actor, args: turnArgs, signal: controller.signal,
      reportEvent: () => {}
    }, chatgpt.http), error => {
      assert.equal(error.name, "AbortError");
      assert.notEqual(error.code, "request_not_submitted");
      return true;
    });
    assert.equal(submitted, 0);
  }
});

test("aborting during pending native requirements readiness wait stops without submission", async () => {
  let submitted = 0;
  const controller = new AbortController();
  const actor = session(async url => {
    const endpoint = new URL(String(url)).pathname;
    if (endpoint === "/api/auth/session") return json({ accessToken: "token" });
    if (endpoint === "/backend-api/f/conversation/prepare") return json({ conduit_token: "conduit" });
    if (endpoint === "/backend-api/f/conversation") submitted++;
    throw Error("Unexpected endpoint");
  });
  const pendingWindow = { webContents: { executeJavaScript: () => new Promise(() => {}) } };
  setTimeout(() => controller.abort(), 20);
  await assert.rejects(executeBrowserHttp({
    window: pendingWindow, session: actor, args: turnArgs, signal: controller.signal,
    reportEvent: () => {}
  }, chatgpt.http), error => {
    assert.equal(error.name, "AbortError");
    assert.notEqual(error.code, "request_not_submitted");
    return true;
  });
  assert.equal(submitted, 0);
});

test("ambiguous native POST failure is surfaced without replay", async () => {
  let posted = 0;
  const actor = session(async (url) => {
    const endpoint = new URL(String(url)).pathname;
    if (endpoint === "/api/auth/session") return json({ accessToken: "token" });
    if (endpoint === "/backend-api/f/conversation/prepare")
      return json({ conduit_token: "conduit" });
    if (endpoint === "/backend-api/f/conversation") {
      posted++;
      throw Error("connection interrupted after submission");
    }
    throw Error("unexpected endpoint");
  });
  await assert.rejects(executeBrowserHttp({
    window: nativeWindow, session: actor, args: turnArgs,
    reportEvent: () => {}
  }, chatgpt.http), /connection interrupted/);
  assert.equal(posted, 1);
});

test("fetch-stage errors cannot masquerade as unsubmitted requests", async () => {
  let submitted = 0;
  const actor = session(async url => {
    const endpoint = new URL(String(url)).pathname;
    if (endpoint === "/api/auth/session") return json({ accessToken: "token" });
    if (endpoint === "/backend-api/f/conversation/prepare")
      return json({ conduit_token: "conduit" });
    if (endpoint === "/backend-api/f/conversation") {
      submitted++;
      const error = new Error("private provider fetch error");
      error.code = "request_not_submitted";
      throw error;
    }
    throw new Error("Unexpected endpoint");
  });
  await assert.rejects(executeBrowserHttp({
    window: nativeWindow, session: actor, args: turnArgs, reportEvent: () => {}
  }, chatgpt.http), error => {
    assert.notEqual(error.code, "request_not_submitted");
    assert.equal(error.message, "private provider fetch error");
    return true;
  });
  assert.equal(submitted, 1, "uncertain conversation fetch must not be replayed");
});

test("provider streaming HTTP errors expose only bounded safe status fields", async () => {
  const actor = session(async (url) => {
    const endpoint = new URL(String(url)).pathname;
    if (endpoint === "/api/auth/session") return json({ accessToken: "token" });
    if (endpoint === "/backend-api/f/conversation/prepare")
      return json({ conduit_token: "conduit" });
    if (endpoint === "/backend-api/f/conversation")
      return json({ detail: { code: "conversation_inaccessible",
        message: "private-provider-detail" } }, 404);
    throw Error("unexpected endpoint");
  });
  const response = await executeBrowserHttp({
    window: nativeWindow, session: actor, args: turnArgs,
    reportEvent: () => {}
  }, chatgpt.http);
  assert.equal(response.statusCode, 404);
  assert.equal(response.providerCode, "conversation_inaccessible");
  assert.equal(response.body, "");
  assert.doesNotMatch(JSON.stringify(response), /private-provider-detail|conduit/);
});

test("oversized provider error JSON is bounded and releases the unread stream", async () => {
  let cancelled = false;
  let submitted = 0;
  const actor = session(async url => {
    const endpoint = new URL(String(url)).pathname;
    if (endpoint === "/api/auth/session") return json({ accessToken: "token" });
    if (endpoint === "/backend-api/f/conversation/prepare")
      return json({ conduit_token: "conduit" });
    if (endpoint === "/backend-api/f/conversation") {
      submitted++;
      return new Response(new ReadableStream({
        start(controller) {
          controller.enqueue(new Uint8Array(64 * 1024 + 1).fill(65));
        },
        cancel() { cancelled = true; }
      }), { status: 429, headers: { "content-type": "application/json" } });
    }
    throw new Error("Unexpected endpoint.");
  });
  const response = await executeBrowserHttp({
    window: nativeWindow, session: actor, args: turnArgs, reportEvent: () => {}
  }, chatgpt.http);
  assert.equal(submitted, 1, "the failed conversation POST must not be replayed");
  assert.equal(response.statusCode, 429);
  assert.equal(response.providerCode, null);
  assert.equal(response.body, "");
  assert.equal(cancelled, true, "oversized provider error must cancel the unread body");
});

test("native auth and prepare JSON reject oversized success bodies before submission", async () => {
  for (const oversizedAt of ["/api/auth/session", "/backend-api/f/conversation/prepare"]) {
    let cancelled = false;
    let submissions = 0;
    const actor = session(async url => {
      const endpoint = new URL(String(url)).pathname;
      if (endpoint === oversizedAt) {
        return new Response(new ReadableStream({
          start(controller) {
            controller.enqueue(new Uint8Array(1024 * 1024 + 1));
          },
          cancel() { cancelled = true; }
        }), { status: 200, headers: { "content-type": "application/json" } });
      }
      if (endpoint === "/api/auth/session") return json({ accessToken: "private-token" });
      if (endpoint === "/backend-api/f/conversation/prepare")
        return json({ conduit_token: "conduit" });
      if (endpoint === "/backend-api/f/conversation") {
        submissions++;
        return new Response(null, { status: 200 });
      }
      throw new Error("Unexpected endpoint.");
    });
    await assert.rejects(executeBrowserHttp({
      window: nativeWindow, session: actor, args: turnArgs,
      reportEvent: () => {}
    }, chatgpt.http), error => {
      assert.equal(error.code, 'request_not_submitted');
      assert.match(error.message, /1 MiB|1048576|too large|exceed/i);
      return true;
    });
    assert.equal(cancelled, true, "oversized native response must cancel its source");
    assert.equal(submissions, 0, "must not send a turn after a failed prepare or auth read");
  }
});

test("invalid prepare responses report only safe diagnostic categories and never submit", async () => {
  for (const [prepared, reason] of [
    [null, "empty_response"],
    [{ other: "private-response-detail" }, "missing_field"],
    [{ conduit_token: " " }, "empty_value"],
    [{ conduit_token: "x".repeat(8193) }, "excessive_length"],
    [{ conduit_token: "private-token\nprivate-response-detail" }, "invalid_line_break"]
  ]) {
    const progress = [];
    let submitted = 0;
    const actor = session(async url => {
      const endpoint = new URL(String(url)).pathname;
      if (endpoint === "/api/auth/session") return json({ accessToken: "private-token" });
      if (endpoint === "/backend-api/f/conversation/prepare") return json(prepared);
      if (endpoint === "/backend-api/f/conversation") submitted++;
      throw Error("Unexpected endpoint.");
    });
    await assert.rejects(executeBrowserHttp({
      window: nativeWindow, session: actor, args: turnArgs, reportEvent: () => {},
      reportProgress: value => progress.push(value)
    }, chatgpt.http), {
      code: "request_not_submitted",
      message: "ChatGPT conversation prepare did not return a valid conduit token."
    });
    assert.equal(submitted, 0);
    assert.equal(progress.at(-1)?.detail,
      "ChatGPT conversation prepare returned an invalid token (" + reason + ").");
    assert.ok(!JSON.stringify(progress).includes("private-response-detail"));
    assert.ok(!JSON.stringify(progress).includes("private-token"));
  }
});
