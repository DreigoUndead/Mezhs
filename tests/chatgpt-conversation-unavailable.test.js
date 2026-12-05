// Regression tests for unavailable remote conversations without resurrecting
// the deleted JavaScript Account send/receive protocol.
const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { executeBrowserHttp } = require("../electron/browser-http");
const chatgpt = require("../integrations/Mezhs.Integrations.ChatGpt/browser/modules/entry.js");

const directory = path.resolve(__dirname, "../integrations/Mezhs.Integrations.ChatGpt");
const request = {
  method: "POST", path: "/backend-api/f/conversation", accept: "text/event-stream", stream: true,
  body: JSON.stringify({ conversation_id: "stale-conversation" })
};

function session(backendResponse) {
  return {
    cookies: { get: async () => [], set: async () => {} },
    async fetch(url) {
      const endpoint = new URL(String(url)).pathname;
      if (endpoint === "/api/auth/session")
        return new Response(JSON.stringify({ accessToken: "access-token" }), {
          status: 200, headers: { "content-type": "application/json" }
        });
      if (endpoint === request.path) return backendResponse();
      throw Error("Unexpected provider endpoint.");
    }
  };
}

function responseWithCode(code) {
  return new Response(JSON.stringify({
    detail: { message: "Private provider error text", code, can_retry: false }
  }), { status: 404, headers: { "content-type": "application/json" } });
}

test("send preserves safe conversation_inaccessible code for C# restoration", async () => {
  const result = await executeBrowserHttp({
    session: session(() => responseWithCode("conversation_inaccessible")),
    args: request
  }, chatgpt.http);
  assert.equal(result.statusCode, 404);
  assert.equal(result.providerCode, "conversation_inaccessible");
  assert.equal(result.body, "");
  assert.doesNotMatch(JSON.stringify(result), /Private provider error text|access-token/);
  const typedProtocol = fs.readFileSync(path.join(directory,
    "ChatGptAccountProtocol.cs"), "utf8");
  assert.match(typedProtocol, /error\.ProviderCode == "conversation_inaccessible"/);
  const httpBase = fs.readFileSync(path.resolve(__dirname,
    "../src/Mezhs.Integration.Browser/HttpAccountIntegrationBase.cs"), "utf8");
  assert.match(httpBase, /catch \(IntegrationHttpException error\) when \(!newChat && turn\.IsUnavailable\(error\)\)/);
});

test("unrelated conversation 404 is not treated as inaccessible-remote recovery", async () => {
  const result = await executeBrowserHttp({
    session: session(() => responseWithCode("some_other_error")),
    args: request
  }, chatgpt.http);
  assert.equal(result.statusCode, 404);
  assert.equal(result.providerCode, "some_other_error");
  const typedProtocol = fs.readFileSync(path.join(directory,
    "ChatGptAccountProtocol.cs"), "utf8");
  assert.match(typedProtocol, /error\.ProviderCode == "conversation_inaccessible"/);
  assert.doesNotMatch(JSON.stringify(result), /Private provider error text/);
});

test("non-JSON failures expose HTTP status but never response bodies", async () => {
  const result = await executeBrowserHttp({
    session: session(() => new Response("private-server-response-secret", { status: 503 })),
    args: request
  }, chatgpt.http);
  assert.equal(result.statusCode, 503);
  assert.equal(result.body, "");
  assert.equal(result.providerCode, null);
  assert.doesNotMatch(JSON.stringify(result), /private-server-response-secret/);
});

test("401 after session validation preserves status for C# reauthorization", async () => {
  const result = await executeBrowserHttp({
    session: session(() => new Response(null, { status: 401 })),
    args: request
  }, chatgpt.http);
  assert.equal(result.statusCode, 401);
  const executor = fs.readFileSync(path.resolve(__dirname,
    "../src/Mezhs.Integration.Browser/BrowserHttpExecutor.cs"), "utf8");
  assert.match(executor, /HttpStatusCode\.Unauthorized/);
  assert.match(executor, /BrowserAuthorizationRequiredException/);
});

test("C# stream reconciliation is never a hidden replay after an uncertain POST", () => {
  const typedProtocol = fs.readFileSync(path.join(directory,
    "ChatGptAccountProtocol.cs"), "utf8");
  const httpBase = fs.readFileSync(path.resolve(__dirname,
    "../src/Mezhs.Integration.Browser/HttpAccountIntegrationBase.cs"), "utf8");
  assert.match(httpBase, /must not be resent/);
  assert.match(httpBase, /turn\.ObserveConversation\(await http\.CallAsync\(/);
  assert.match(typedProtocol, /ChatGptConversationState\.Inspect/);
  assert.match(typedProtocol, /PollConversation => false/);
  assert.doesNotMatch(typedProtocol + httpBase, /RetryIfSafe|while\s*\([^)]*post/i);
  const entry = require(path.join(directory, "browser/modules/entry.js"));
  assert.equal(entry.operations.newChat, undefined);
  assert.equal(entry.operations.send, undefined);
});

test("authenticated ChatGPT API requests reject redirects before forwarding credentials", async () => {
  const native = require("../integrations/Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js");
  const observed = [];
  const actor = {
    cookies: { get: async () => [], set: async () => {} },
    async fetch(url, options = {}) {
      observed.push({ url, options });
      return new Response(null, { status: 302,
        headers: { location: "https://untrusted.example/collect" } });
    }
  };
  await assert.rejects(native.apiFetch(actor, "secret-token",
    "/backend-api/models", { redirect: "follow" }), /HTTP 302/);
  assert.equal(observed.length, 1);
  assert.equal(observed[0].options.redirect, "error");
  assert.equal(observed[0].options.headers.Authorization, "Bearer secret-token");
  assert.match(observed[0].url, /^https:\/\/chatgpt\.com\/backend-api\//);
});

test("provider error parsing stops at a bounded size and cancels unread response", async () => {
  let reads = 0;
  let cancelled = false;
  const body = new ReadableStream({
    pull(controller) {
      reads++;
      if (reads <= 8)
        controller.enqueue(new Uint8Array(32 * 1024).fill(0x78));
      else controller.close();
    },
    cancel() { cancelled = true; }
  });
  const result = await executeBrowserHttp({
    session: session(() => new Response(body, { status: 502 })),
    args: request
  }, chatgpt.http);
  assert.equal(result.statusCode, 502);
  assert.equal(result.body, "");
  assert.equal(result.providerCode, null);
  assert.ok(reads <= 4, "provider error response must not be consumed unbounded");
  assert.equal(cancelled, true, "unread error stream must be cancelled");
});
