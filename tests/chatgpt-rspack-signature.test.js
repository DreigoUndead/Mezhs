const test = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");

const { accessToken, nativeChatRequirementsHeaders: getNativeHeaders } = require(
  path.resolve(__dirname, "../integrations/Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js")
);

function testBrowser({ requirements, returnedHeaders, status = 200, providerAvailable = true,
  resourceNames = ["https://chatgpt.com/cdn/assets/manifest-currentbuild.js"],
  providerResourceName = resourceNames[0], providerModuleId = "lXEa", importRuntime = null,
  prepareResponse = null, pageUrl = "https://chatgpt.com/" }) {
  const calls = [];
  const imports = [];
  let resourceVisible = true;
  const provider = async callback => {
    const requirementsKey = "gAAAAAC-browser-generated";
    const chatRequirements = await callback(requirementsKey);
    const proofToken = null;
    const turnstileToken = null;
    assert.deepEqual(JSON.parse(JSON.stringify(chatRequirements)), requirements);
    return { chatRequirements, headers: returnedHeaders, proofToken, requirementsKey, turnstileToken };
  };
  const loader = {
    c: { [providerModuleId]: { exports: providerAvailable ? { f: provider } : {} } }
  };
  // One context represents one renderer document. Consecutive script executions
  // must share the same global object even when Resource Timing entries disappear.
  const context = vm.createContext({
    TextDecoder, URL, setTimeout, location: new URL(pageUrl),
    performance: { getEntriesByType: () => resourceVisible
      ? resourceNames.map(name => ({ name }))
      : [] },
    __testImport: async url => {
      imports.push(url);
      if (importRuntime) return importRuntime(url);
      return url === providerResourceName ? { __webpack_require__: loader } : {};
    },
    fetch: async (url, options) => {
      calls.push({ url, ...options });
      return prepareResponse || new Response(JSON.stringify(requirements), {
        status, headers: { "content-type": "application/json" }
      });
    }
  });
  const window = { webContents: { executeJavaScript: async script => {
    assert.doesNotThrow(() => new Function(`return ${script};`));
    const runnable = script.replace("await import(runtimeUrl)", "await __testImport(runtimeUrl)");
    return vm.runInContext(runnable, context);
  } } };
  return { window, calls, imports, loader, resourceNames, setResourceVisible: value => { resourceVisible = value; } };
}

test("native requirements coordinator receives browser key and sends it to prepare", async () => {
  const expected = { token: "server-issued-token", proofofwork: { required: false } };
  const { window, calls } = testBrowser({
    requirements: expected,
    returnedHeaders: {
      "OpenAI-Sentinel-Chat-Requirements-Token": "server-issued-token",
      "OpenAI-Sentinel-Proof-Token": "server-issued-proof",
      "Other-Header": "should-not-be-forwarded"
    }
  });
  const headers = await getNativeHeaders(window, {}, "access-secret");
  assert.equal(headers["OpenAI-Sentinel-Chat-Requirements-Token"], "server-issued-token");
  assert.equal(headers["OpenAI-Sentinel-Proof-Token"], "server-issued-proof");
  assert.equal(headers["Other-Header"], undefined);
  assert.equal(calls.length, 1);
  assert.equal(calls[0].url, "/backend-api/sentinel/chat-requirements/prepare");
  assert.equal(calls[0].method, "POST");
  assert.equal(calls[0].credentials, "include");
  assert.equal(calls[0].headers.Authorization, "Bearer access-secret");
  assert.deepEqual(JSON.parse(calls[0].body), { p: "gAAAAAC-browser-generated" });
});

test("native requirements runtime discovery supports current ChatGPT asset names", async () => {
  const expected = { token: "issued" };
  const { window, imports } = testBrowser({
    requirements: expected,
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "issued" },
    resourceNames: [
      "https://chatgpt.com/cdn/assets/entry.client-currentbuild.js",
      "https://chatgpt.com/cdn/assets/4813494d-currentbuild.js"
    ],
    providerResourceName: "https://chatgpt.com/cdn/assets/4813494d-currentbuild.js"
  });
  const headers = await getNativeHeaders(window, {}, "access-secret");
  assert.equal(headers["OpenAI-Sentinel-Chat-Requirements-Token"], "issued");
  assert.deepEqual(imports, [
    "https://chatgpt.com/cdn/assets/entry.client-currentbuild.js",
    "https://chatgpt.com/cdn/assets/4813494d-currentbuild.js"
  ]);
});

test("native requirements discover versioned ChatGPT CDN runtime assets", async () => {
  const manifest = "https://chatgpt.com/cdn/assets/build-42/manifest-current.js";
  const runtime = "https://chatgpt.com/cdn/assets/build-42/chunks/runtime.01.js?cache=1";
  const { window, imports, calls } = testBrowser({
    requirements: { token: "issued" },
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "issued" },
    resourceNames: [runtime, manifest],
    providerResourceName: runtime
  });

  const headers = await getNativeHeaders(window, {}, "access-secret");

  assert.equal(headers["OpenAI-Sentinel-Chat-Requirements-Token"], "issued");
  assert.deepEqual(imports, [manifest, runtime]);
  assert.equal(calls.length, 1);
});

test("nested native runtime discovery rejects paths outside the asset allowlist", async () => {
  const { window, imports, calls } = testBrowser({
    resourceNames: [
      "https://untrusted.example/cdn/assets/build/runtime.js",
      "https://chatgpt.com@untrusted.example/cdn/assets/build/runtime.js",
      "https://chatgpt.com/other/build/runtime.js",
      "https://chatgpt.com/cdn/assets/build/../runtime.js",
      "https://chatgpt.com/cdn/assets/../build/runtime.js",
      "https://chatgpt.com/cdn/assets/%2e%2e/build/runtime.js",
      "https://chatgpt.com/cdn/assets/build%2Fstable/runtime.js",
      "https://chatgpt.com/cdn/assets/build/runtime%5Cother.js",
      "https://chatgpt.com/cdn/assets/build//runtime.js",
      "https://chatgpt.com/cdn/assets/build/theme.css"
    ]
  });

  await assert.rejects(getNativeHeaders(window, {}, "access-secret", { readyTimeoutMs: 0 }),
    /not observed in this document/);
  assert.deepEqual(imports, []);
  assert.equal(calls.length, 0);
});

test("Resource Timing supplies unique ChatGPT asset candidates without a DOM", async () => {
  const runtimeAsset = "https://chatgpt.com/cdn/assets/4813494d-currentbuild.js";
  const { window, imports, calls } = testBrowser({
    requirements: { token: "issued" },
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "issued" },
    resourceNames: [
      "https://attacker.example/cdn/assets/fake.js",
      "https://chatgpt.com/other/path/manifest.js",
      "https://chatgpt.com/cdn/assets/entry.client-currentbuild.js",
      runtimeAsset,
      runtimeAsset
    ],
    providerResourceName: runtimeAsset
  });
  const headers = await getNativeHeaders(window, {}, "access-secret");
  assert.equal(headers["OpenAI-Sentinel-Chat-Requirements-Token"], "issued");
  assert.deepEqual(imports, [
    "https://chatgpt.com/cdn/assets/entry.client-currentbuild.js",
    runtimeAsset
  ], "only unique ChatGPT runtime assets may be imported");
  assert.equal(calls.length, 1, "only one requirements prepare request");
});

test("failed discovery reports only fixed asset categories from the current renderer", async () => {
  const { window, calls, imports } = testBrowser({
    resourceNames: ["https://chatgpt.com/unauth-mweb/runtime.js",
      "https://chatgpt.com/cdn/assets/theme.css", "https://malicious.example/private-secret.js"]
  });
  await assert.rejects(
    getNativeHeaders(window, {}, "private-auth-secret", { readyTimeoutMs: 0 }),
    error => {
      assert.match(error.message, /not observed in this document/);
      const lookup = JSON.parse(error.message.split(" Lookup: ")[1]);
      assert.equal(lookup.page, "root");
      assert.equal(lookup.resources, "cdn_assets");
      assert.equal(lookup.jsMask, 6);
      assert.equal(lookup.runtimeCandidates, 0);
      assert.doesNotMatch(error.message, /private-secret|malicious\.example|private-auth-secret/);
      return true;
    }
  );
  assert.equal(imports.length, 0, "unrecognized assets are not imported");
  assert.equal(calls.length, 0, "no Sentinel request without verified provider");
});

test("native runtime diagnostics do not classify non-JavaScript suffixes as scripts", async () => {
  const { window, calls, imports } = testBrowser({
    resourceNames: [
      "https://chatgpt.com/cdn/assets/not-a-script-jsonjs",
      "https://chatgpt.com/other/not-a-script-xjs"
    ]
  });
  await assert.rejects(
    getNativeHeaders(window, {}, "synthetic-secret", { readyTimeoutMs: 0 }),
    error => {
      assert.match(error.message, /"jsMask":0/);
      assert.match(error.message, /not observed in this document/);
      assert.doesNotMatch(error.message, /synthetic-secret/);
      return true;
    }
  );
  assert.equal(imports.length, 0);
  assert.equal(calls.length, 0);
});

test("native requirements discovery supports semantic fallback after module renames", async () => {
  const { window } = testBrowser({
    requirements: { token: "issued" },
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "issued" },
    providerModuleId: "futureRenamedModule"
  });
  const headers = await getNativeHeaders(window, {}, "access-secret");
  assert.equal(headers["OpenAI-Sentinel-Chat-Requirements-Token"], "issued");
});

test("native requirements discovery retains the legacy module id", async () => {
  const { window } = testBrowser({
    requirements: { token: "issued" },
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "issued" },
    providerModuleId: "lXE"
  });
  const headers = await getNativeHeaders(window, {}, "access-secret");
  assert.equal(headers["OpenAI-Sentinel-Chat-Requirements-Token"], "issued");
});

test("cached provider survives Resource Timing loss in the same renderer document", async () => {
  const expected = { token: "issued" };
  const { window, calls, imports, setResourceVisible } = testBrowser({
    requirements: expected,
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "issued" }
  });
  const first = await getNativeHeaders(window, {}, "access-secret");
  assert.equal(first["OpenAI-Sentinel-Chat-Requirements-Token"], "issued");
  assert.equal(imports.length, 1);
  setResourceVisible(false);
  const second = await getNativeHeaders(window, {}, "access-secret");
  assert.equal(second["OpenAI-Sentinel-Chat-Requirements-Token"], "issued");
  assert.equal(imports.length, 1, "same-document cache must not import the bundle again");
  assert.equal(calls.length, 2, "each request must obtain fresh requirements");
  assert.equal(calls[0].body, calls[1].body);
});

test("missing runtime on a new renderer document still fails closed", async () => {
  const { window, calls, imports, setResourceVisible } = testBrowser({
    requirements: { token: "issued" },
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "issued" }
  });
  setResourceVisible(false);
  await assert.rejects(
    getNativeHeaders(window, {}, "access-secret", { readyTimeoutMs: 0 }),
    /not observed in this document\. Lookup: \{"resourceEntries":0,"runtimeCandidates":0/
  );
  assert.equal(imports.length, 0);
  assert.equal(calls.length, 0);
});

test("native requirements fail closed when frontend provider is unavailable", async () => {
  const { window, calls } = testBrowser({ requirements: {}, providerAvailable: false });
  await assert.rejects(
    getNativeHeaders(window, {}, "access-secret", { readyTimeoutMs: 0 }),
    /native requirements provider export is unavailable/
  );
  assert.equal(calls.length, 0);
});

test("failed lookup distinguishes imports, inspection failures, caches, and exports", async () => {
  const asset = name => "https://chatgpt.com/cdn/assets/" + name + ".js";
  const makeCandidate = () => callback =>
    callback({ chatRequirements: null, proofToken: null, requirementsKey: null, turnstileToken: null });
  const { window, calls } = testBrowser({
    resourceNames: ["import-error", "inspection-error", "no-cache", "no-export", "rejected", "ambiguous"].map(asset),
    importRuntime(url) {
      if (url === asset("import-error")) throw new Error("private import error");
      if (url === asset("inspection-error"))
        return { get __webpack_require__() { throw new Error("private inspection error"); } };
      if (url === asset("no-cache")) return {};
      const record = f => ({ exports: { f } });
      const cache = url === asset("no-export") ? { empty: { exports: {} } }
        : url === asset("rejected") ? { invalid: record(() => "private export") }
        : { first: record(makeCandidate()), second: record(makeCandidate()) };
      return { __webpack_require__: { c: cache } };
    }
  });
  await assert.rejects(getNativeHeaders(window, {}, "private-auth-secret", { readyTimeoutMs: 0 }), error => {
    assert.match(error.message, /native requirements provider export is unavailable/);
    assert.deepEqual(JSON.parse(error.message.split(" Lookup: ")[1]), {
      resourceEntries: 6, runtimeCandidates: 6, importSuccesses: 5, importFailures: 1,
      inspectionFailures: 1, moduleCaches: 3, missingCaches: 1, unmatchedCaches: 2,
      rejectedExports: 1, ambiguousCaches: 1,
      page: "root", resources: "cdn_assets", jsMask: 1
    });
    assert.doesNotMatch(error.message, /https:\/\/|private/);
    return true;
  });
  assert.equal(calls.length, 0);
});

test("native requirements preparation propagates HTTP failures without replay", async () => {
  const { window, calls } = testBrowser({ requirements: {}, status: 403 });
  await assert.rejects(
    getNativeHeaders(window, {}, "access-secret"),
    /requirements prepare failed with HTTP 403/
  );
  assert.equal(calls.length, 1);
});

test("native preparation clears a rejected token for the next operation", async () => {
  const { window, calls } = testBrowser({ requirements: {}, status: 401 });
  let sessionReads = 0;
  const session = { fetch: async () => Response.json({ accessToken: String(++sessionReads) }) };
  const token = await accessToken(session);

  await assert.rejects(getNativeHeaders(window, session, token),
    { status: 401, code: "authorization_required" });
  assert.equal(calls.length, 1);
  assert.equal(sessionReads, 1);
  assert.equal(await accessToken(session), "2");
});

test("native requirements fail closed for missing final requirements headers", async () => {
  const { window, calls } = testBrowser({ requirements: { prepare_token: "server" }, returnedHeaders: {} });
  await assert.rejects(
    getNativeHeaders(window, {}, "access-secret"),
    /did not produce a requirements token/
  );
  assert.equal(calls.length, 1);
});

test("native Sentinel preparation rejects and cancels oversized successful response", async () => {
  let cancelled = false;
  let readCount = 0;
  const body = new ReadableStream({
    pull(controller) {
      readCount++;
      controller.enqueue(new Uint8Array(256 * 1024));
    },
    cancel() { cancelled = true; }
  });
  const { window, calls } = testBrowser({
    requirements: {},
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "not-used" },
    prepareResponse: new Response(body, { status: 200 })
  });
  await assert.rejects(
    getNativeHeaders(window, {}, "private-token"),
    /ChatGPT requirements prepare response exceeded 1 MiB/
  );
  assert.equal(cancelled, true, "unread source must be cancelled");
  assert.ok(readCount <= 8, "must stop reading near the 1 MiB limit");
  assert.equal(calls.length, 1, "native preparation must not be replayed");
});

test("native requirements wait for delayed async chunk population on a fresh document", async () => {
  const expected = { token: "delayed-issued" };
  const { window, calls, loader } = testBrowser({
    requirements: expected,
    returnedHeaders: { "OpenAI-Sentinel-Chat-Requirements-Token": "delayed-issued" },
    providerAvailable: false
  });
  for (let i = 0; i < 159; i++) loader.c["early_" + i] = { exports: { f: () => i } };
  setTimeout(() => {
    loader.c.lXEa = { exports: { f: async callback => ({
      chatRequirements: await callback("gAAAAAC-delayed"),
      headers: { "OpenAI-Sentinel-Chat-Requirements-Token": "delayed-issued" },
      proofToken: null, requirementsKey: "gAAAAAC-delayed", turnstileToken: null
    }) } };
  }, 50);

  const headers = await getNativeHeaders(window, {}, "access-secret", { readyTimeoutMs: 2000 });
  assert.equal(headers["OpenAI-Sentinel-Chat-Requirements-Token"], "delayed-issued");
  assert.equal(calls.length, 1);
});

test("native requirements readiness timeout reports final lookup counts without inflating across polls", async () => {
  const { window, calls, loader } = testBrowser({ requirements: {}, providerAvailable: false });
  for (let i = 0; i < 10; i++) loader.c["early_" + i] = { exports: { f: () => i } };
  await assert.rejects(
    getNativeHeaders(window, {}, "access-secret", { readyTimeoutMs: 120 }),
    error => {
      assert.match(error.message, /provider export is unavailable/);
      const lookup = JSON.parse(error.message.split(" Lookup: ")[1]);
      assert.equal(lookup.moduleCaches, 1);
      assert.equal(lookup.rejectedExports, 10);
      return true;
    }
  );
  assert.equal(calls.length, 0);
});

test("native requirements readiness wait stops immediately on login route and on AbortSignal", async () => {
  const login = testBrowser({ requirements: {}, providerAvailable: false, pageUrl: "https://chatgpt.com/login" });
  const t0 = Date.now();
  await assert.rejects(
    getNativeHeaders(login.window, {}, "access-secret", { readyTimeoutMs: 10_000 }),
    error => {
      const lookup = JSON.parse(error.message.split(" Lookup: ")[1]);
      assert.equal(lookup.page, "login");
      return true;
    }
  );
  assert.ok(Date.now() - t0 < 1000, "login route must fail fast without waiting for readiness timeout");

  const aborted = testBrowser({ requirements: {}, providerAvailable: false });
  const controller = new AbortController();
  setTimeout(() => controller.abort(), 30);
  const tAbort = Date.now();
  await assert.rejects(
    getNativeHeaders(aborted.window, {}, "access-secret", { signal: controller.signal, readyTimeoutMs: 500 }),
    error => error.name === "AbortError"
  );
  assert.ok(Date.now() - tAbort < 200, "aborted readiness wait must stop immediately");
  assert.equal(aborted.calls.length, 0);
});
