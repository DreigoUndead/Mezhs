const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const integrations = path.resolve(__dirname, "../integrations");
const rendererFetch = new Map([
  ["Mezhs.Integrations.Grok/browser/grok.ts", "fetch(MODES_ENDPOINT,"],
  ["Mezhs.Integrations.ChatGpt/browser/modules/account-transport.js",
    'fetch("/backend-api/sentinel/chat-requirements/prepare",']
]);

function* files(directory) {
  for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
    const target = path.join(directory, entry.name);
    if (entry.isDirectory() && !["bin", "obj", "node_modules"].includes(entry.name))
      yield* files(target);
    if (entry.isFile() && /\.(?:[cm]?js|ts|cs|csproj)$/.test(entry.name)) yield target;
  }
}

function egressFinding(file, content) {
  if (file.endsWith(".csproj")) {
    if (/<PackageReference\b/.test(content)) return "Review provider SDK egress before allowing a package dependency";
    for (const reference of content.matchAll(/<ProjectReference\s+Include="([^"]+)"/g)) {
      if (!/Mezhs\.Integration\.(?:Browser|Abstractions)\.csproj$/.test(reference[1]))
        return "Review additional provider project dependencies for unobserved egress";
    }
    return null;
  }
  if (file.endsWith(".cs")) {
    if (/\b(?:HttpClient|HttpClientHandler|SocketsHttpHandler|HttpWebRequest|WebClient|IHttpClientFactory|TcpClient|UdpClient|Socket|ForHttpClient)\b/.test(content))
      return "Use the host's provider HTTP factory";
    return null;
  }
  if (/["'](?:node:)?(?:http|https|http2|net|tls|undici|axios|node-fetch)["']/.test(content))
    return "Raw Node egress bypasses Electron's observed sessions";
  if (/\.webRequest\s*\.|\b(?:fromPartition|fromPath)\s*\(/.test(content))
    return "Only the host can create sessions or own its network listeners";
  const allowed = rendererFetch.get(file);
  const source = allowed ? content.replace(allowed, "rendererFetch(") : content;
  if (/(?:^|[^\w.$])(?:globalThis\.|global\.)?fetch\s*\(/m.test(source.replace(/\basync fetch\s*\(/g, "async providerFetch(")))
    return "Use an Electron session or a verified renderer call";
  return null;
}

test("managed provider entry points use observed outbound transports", () => {
  for (const file of files(integrations)) {
    const relative = path.relative(integrations, file).split(path.sep).join("/");
    assert.equal(egressFinding(relative, fs.readFileSync(file, "utf8")), null, relative);
  }
  const probe = path.join(__dirname, "AgentAdmissionProbe.cs");
  assert.equal(egressFinding(probe, fs.readFileSync(probe, "utf8")), null, probe);
  const project = path.join(__dirname, "Mezhs.Integrations.AdmissionProbe/Mezhs.Integrations.AdmissionProbe.csproj");
  assert.equal(egressFinding(project, fs.readFileSync(project, "utf8")), null, project);
});

test("egress guard identifies unobserved clients and replacement listeners", () => {
  for (const [file, sample] of [
    ["provider.js", 'require("node:https");'],
    ["provider.js", 'globalThis.fetch("https://example.test")'],
    ["provider.ts", 'import { request } from "undici";'],
    ["provider.js", "attachedSession.webRequest.onBeforeRequest(handler)"],
    ["provider.js", "electron.session.fromPartition(partition)"],
    ["Example.cs", "new System.Net.Http.HttpClient()"]
  ]) assert.ok(egressFinding(file, sample), sample);
});
