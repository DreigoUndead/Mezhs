const test = require("node:test");
const assert = require("node:assert/strict");
const { TextDecoder, TextEncoder } = require("node:util");
const modulePath = "../integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js";
const chatgpt = require(modulePath);
const { executeBrowserHttp } = require("../electron/browser-http");
const typedHttp = context => executeBrowserHttp(context, chatgpt.http);

const modelsPath = "/backend-api/models?history_and_training_disabled=false";

function session(fetcher) {
  return {
    fetch: fetcher,
    cookies: {
      get: async () => [],
      set: async () => {}
    }
  };
}

function json(value, status = 200) {
  return new Response(JSON.stringify(value), {
    status,
    headers: { "content-type": "application/json" }
  });
}

test("typed feasibility endpoint reuses authenticated ChatGPT Electron session and reports streamed JSON progress", async () => {
  const calls = [];
  const progress = [];
  const token = "simulated-auth-token";
  const encoded = new TextEncoder();
  const pieces = [
    '{"versions":[{"id":"proof",',
    '"display_text_for_intelligence":"Proof"}],"models":[{"slug":"m1","title":"Model 1"}]}'
  ];
  const authenticated = session(async (url, options = {}) => {
    calls.push({ url: String(url), options });
    if (String(url).endsWith("/api/auth/session"))
      return json({ accessToken: token });
    assert.equal(options.headers.Authorization, "Bearer " + token);
    assert.equal(options.headers["X-OAI-IS-Client-Observation"], "v1.r.m");
    assert.equal(options.method, "GET");
    assert.ok(String(url).endsWith(modelsPath));

    let next = 0;
    const body = new ReadableStream({
      pull(controller) {
        if (next < pieces.length) controller.enqueue(encoded.encode(pieces[next++]));
        else controller.close();
      }
    });
    return new Response(body, { status: 200 });
  });

  const output = await typedHttp({
    session: authenticated,
    args: { method: "GET", path: modelsPath, body: null },
    signal: new AbortController().signal,
    reportProgress: value => progress.push(value)
  });
  assert.equal(output.statusCode, 200);
  const payload = JSON.parse(output.body);
  assert.equal(payload.versions[0].id, "proof");
  assert.equal(payload.models[0].slug, "m1");
  assert.equal(calls.length, 2);
  assert.ok(progress.some(value => value.state === "preparing"));
  assert.ok(progress.some(value => value.state === "retrieving" && /bytes/.test(value.detail)));
});

test("typed HTTP rejects unsupported methods, origin escapes and invalid request bodies before authentication", async () => {
  let contacted = false;
  const authenticated = session(async () => {
    contacted = true;
    throw new Error("Unauthorized request was dispatched.");
  });
  await assert.rejects(typedHttp({
    session: authenticated, args: { method: "DELETE", path: modelsPath }
  }), /not allowed/);
  await assert.rejects(typedHttp({
    session: authenticated, args: { method: "GET", path: "https://example.org/" }
  }), /not allowed/);
  await assert.rejects(typedHttp({
    session: authenticated, args: { method: "GET", path: modelsPath, body: {} }
  }), /not allowed/);
  await assert.rejects(typedHttp({
    session: authenticated, args: { method: "GET", path: "/backend-api/../api/auth/session" }
  }), /not allowed/);
  await assert.rejects(typedHttp({
    session: authenticated, args: { method: "POST", path: modelsPath, body: { message: "raw-object" } }
  }), /not allowed/);
  await assert.rejects(typedHttp({
    session: authenticated, args: { method: "POST", path: modelsPath, body: "{}", accept: "Authorization: Bearer leaked" }
  }), /not allowed/);
  assert.equal(contacted, false);
});

test("opaque account markers survive token renewal and guard model reads after switching accounts", async () => {
  let account = "first";
  let authReads = 0;
  let modelReads = 0;
  let changed;
  const authenticated = session(async (url, options) => {
    const endpoint = new URL(url).pathname;
    if (endpoint === "/api/auth/session") {
      authReads++;
      return json({ account: { id: account }, accessToken: String(authReads) });
    }
    if (endpoint === "/backend-api/models") {
      assert.equal(options.headers["ChatGPT-Account-Id"], account);
      return json({ models: [{ slug: account, title: String(++modelReads) }] });
    }
    return json({}, 401);
  });
  authenticated.cookies.on = (_event, listener) => { changed = listener; };
  const window = { webContents: { session: authenticated } };
  const models = accountMarker => typedHttp({
    session: authenticated, args: { method: "GET", path: modelsPath, nativeArgs: { accountMarker } }
  });
  assert.equal(await chatgpt.isAuthorized(window), true);
  const marker = chatgpt.authorizedAccountMarker(window);
  assert.match(marker, /^[0-9a-f-]{36}$/);
  assert.equal((await models(marker)).statusCode, 200);
  assert.equal(authReads, 1);

  const rejected = await typedHttp({
    session: authenticated, args: { method: "GET", path: "/backend-api/conversation/example" }
  });
  assert.equal(rejected.statusCode, 401);
  assert.equal(authReads, 1, "the failing operation must not refresh and retry");
  assert.equal(await chatgpt.isAuthorized(window), true);
  assert.equal(chatgpt.authorizedAccountMarker(window), marker);
  assert.equal(authReads, 2);

  account = "second";
  changed(null, { domain: ".chatgpt.com", name: "__Secure-next-auth.session-token" });
  assert.equal((await models(marker)).statusCode, 401);
  assert.equal(modelReads, 1, "a stale marker must not dispatch a catalog request");
  const nextMarker = chatgpt.authorizedAccountMarker(window);
  assert.notEqual(nextMarker, marker);
  assert.deepEqual(JSON.parse((await models(nextMarker)).body).models,
    [{ slug: "second", title: "2" }]);
  assert.equal(authReads, 3);
});

test("session reuse honors a provider-supplied expiry", async t => {
  let now = Date.now();
  t.mock.method(Date, "now", () => now);
  let authReads = 0;
  const authenticated = session(async () => json({
    accessToken: String(++authReads), expires: new Date(now + 120_000).toISOString()
  }));
  const window = { webContents: { session: authenticated } };
  assert.equal(await chatgpt.isAuthorized(window), true);
  now += 60_000;
  assert.equal(await chatgpt.isAuthorized(window), true);
  assert.equal(authReads, 1);
  now += 60_000;
  assert.equal(await chatgpt.isAuthorized(window), true);
  assert.equal(authReads, 2);
});

test("an auth cookie renewed by the session lookup does not reopen login", async () => {
  const cookie = { domain: ".chatgpt.com", name: "__Secure-next-auth.session-token" };
  let changed;
  let authReads = 0;
  const authenticated = session(async () => {
    authReads++;
    changed(null, cookie, "overwrite", true);
    changed(null, cookie, "explicit", false);
    return json({ accessToken: "current-session" });
  });
  authenticated.cookies.on = (_event, listener) => { changed = listener; };
  const window = { webContents: { session: authenticated } };
  assert.equal(await chatgpt.isAuthorized(window), true);
  assert.equal(await chatgpt.isAuthorized(window), true);
  assert.equal(authReads, 1);
});

test("explicit logout discards credentials from an in-flight session lookup", async () => {
  const cookie = { domain: ".chatgpt.com", name: "__Secure-next-auth.session-token" };
  let changed;
  const authenticated = session(async () => {
    changed(null, cookie, "explicit", true);
    return json({ accessToken: "stale-session" });
  });
  authenticated.cookies.on = (_event, listener) => { changed = listener; };
  assert.equal(await chatgpt.isAuthorized({ webContents: { session: authenticated } }), false);
});

test("typed feasibility endpoint propagates HTTP authorization errors without replay", async () => {
  let count = 0;
  const authenticated = session(async url => {
    if (String(url).endsWith("/api/auth/session"))
      return json({ accessToken: "expired" });
    count++;
    return json({ code: "unauthorized" }, 401);
  });

  const response = await typedHttp({
    session: authenticated,
    args: { method: "GET", path: modelsPath, body: null }
  });
  // Electron returns only validated status information to the typed C# client.
  // The C# IntegrationHttpClient raises IntegrationHttpException without exposing
  // provider response bodies or authentication materials.
  assert.equal(response.statusCode, 401);
  assert.equal(response.body, "");
  assert.equal(response.providerCode, "unauthorized");
  assert.equal(count, 1);
});

test("typed feasibility endpoint aborts an in-flight native fetch when its operation is cancelled", async () => {
  let unblock;
  const started = new Promise(resolve => { unblock = resolve; });
  const authenticated = session(async (url, options = {}) => {
    if (String(url).endsWith("/api/auth/session"))
      return json({ accessToken: "token" });
    unblock();
    return await new Promise((_, reject) => {
      if (options.signal.aborted)
        return reject(new DOMException("Aborted", "AbortError"));
      options.signal.addEventListener("abort",
        () => reject(new DOMException("Aborted", "AbortError")), { once: true });
    });
  });
  const controller = new AbortController();
  const pending = typedHttp({
    session: authenticated,
    args: { method: "GET", path: modelsPath, body: null },
    signal: controller.signal
  });
  await started;
  controller.abort();
  await assert.rejects(pending, error => error.name === "AbortError");
});

test("typed POST/PATCH send exact serialized JSON once and stream remains raw for C# interpretation", async () => {
  const calls = [];
  const progress = [];
  const authenticated = session(async (url, options = {}) => {
    if (String(url).endsWith("/api/auth/session"))
      return json({ accessToken: "test" });
    calls.push({ url, options });
    return new Response("data: {\"part\":1}\n\ndata: [DONE]\n\n", {
      status: 200, headers: { "content-type": "text/event-stream" }
    });
  });
  for (const method of ["POST", "PATCH"]) {
    const body = JSON.stringify({ messageId: "id-1", value: 42 });
    const result = await typedHttp({
      session: authenticated,
      args: { method, path: "/backend-api/test/typed", body, accept: "text/event-stream" },
      reportProgress: value => progress.push(value)
    });
    assert.equal(result.statusCode, 200);
    assert.equal(result.contentType, "text/event-stream");
    assert.equal(result.body, "data: {\"part\":1}\n\ndata: [DONE]\n\n");
  }
  assert.equal(calls.length, 2, "one native fetch per mutation; never replay");
  assert.deepEqual(calls.map(call => call.options.method), ["POST", "PATCH"]);
  for (const call of calls) {
    assert.equal(call.options.body, JSON.stringify({ messageId: "id-1", value: 42 }));
    assert.equal(call.options.headers.Accept, "text/event-stream");
    assert.equal(call.options.headers.Authorization, "Bearer test");
  }
  assert.ok(progress.some(x => x.state === "retrieving"));
});

test("typed HTTP ambiguous POST failure is surfaced without replay", async () => {
  let submitted = 0;
  const authenticated = session(async url => {
    if (String(url).endsWith("/api/auth/session"))
      return json({ accessToken: "test" });
    submitted++;
    throw new Error("connection interrupted after submission");
  });
  await assert.rejects(typedHttp({
    session: authenticated,
    args: { method: "POST", path: "/backend-api/test/typed", body: "{}" }
  }), /connection interrupted/);
  assert.equal(submitted, 1);
});
