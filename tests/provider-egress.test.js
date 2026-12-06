const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");

const integrations = path.resolve(__dirname, "../integrations");
const root = path.dirname(integrations);
const approvedProbe = path.resolve(__dirname, "Mezhs.Integrations.AdmissionProbe/Mezhs.Integrations.AdmissionProbe.csproj");
const preload = "electron/browser-preload.js";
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
    if (!/<Project\s+Sdk\s*=\s*["']Microsoft\.NET\.Sdk["']/i.test(content) ||
        /<(?:PackageReference|Reference|Analyzer|Import|UsingTask|Target)\b/i.test(content))
      return "Review provider build inputs before allowing dependencies outside the provider source";
    for (const reference of content.matchAll(/<(Compile|EmbeddedResource)\b[^>]*\bInclude\s*=\s*["']([^"']+)["']/gi)) {
      const [, kind, include] = reference;
      if (path.resolve(file) === approvedProbe && kind === "Compile" && include === "../AgentAdmissionProbe.cs")
        continue;
      if (!/^[\w.*/\\-]+$/.test(include) || /(^|[/\\])(?:\.\.|bin|obj|node_modules)($|[/\\])/i.test(include) || path.isAbsolute(include) ||
          !(kind.toLowerCase() === "compile" ? /\.cs$/i : /\.(?:[cm]?js|ts)$/i).test(include))
        return "Provider compiler and browser resources must stay in the reviewed source tree";
    }
    for (const reference of content.matchAll(/<ProjectReference\b[^>]*\bInclude\s*=\s*["']([^"']+)["']/gi)) {
      if (!/^(?:\.\.[/\\]){2}src[/\\]Mezhs\.Integration\.(Browser|Abstractions)[/\\]Mezhs\.Integration\.\1\.csproj$/.test(reference[1]))
        return "Review additional provider project dependencies for unobserved egress";
    }
    return null;
  }
  if (file.endsWith(".cs")) {
    if (/\b(?:HttpClient|HttpClientHandler|SocketsHttpHandler|HttpWebRequest|WebClient|IHttpClientFactory|TcpClient|UdpClient|Socket|ForHttpClient)\b|\bProcess\s*\.\s*Start\s*\(/.test(content))
      return "Use the host's provider HTTP factory";
    return null;
  }
  const allowedNative = file === preload ? ["electron", "node:path"] : ["node:crypto"];
  const imports = /\b(?:(?:require|import)\s*\(\s*|(?:from|import)\s+)(["'])([^"']+)\1/g;
  for (const match of content.matchAll(imports)) {
    const dependency = match[2];
    if (allowedNative.includes(dependency)) continue;
    if (!dependency.startsWith("./") || dependency.includes("..") || /\.(?:node|json)$/.test(dependency))
      return "Review provider imports before allowing a dependency outside the observed transport";
    const electronSource = file.startsWith("electron/");
    const base = electronSource ? root : integrations;
    const sourceTree = fs.realpathSync(path.join(base, file.split("/", 1)[0])) + path.sep;
    const target = path.resolve(base, path.dirname(file), dependency);
    if (![target, target + ".js", target + ".ts"].some(candidate =>
      fs.statSync(candidate, { throwIfNoEntry: false })?.isFile() && fs.realpathSync(candidate).startsWith(sourceTree)))
      return "Provider imports must resolve to reviewed source";
  }
  if (/\.webRequest\s*\.|\b(?:fromPartition|fromPath)\s*\(/.test(content))
    return "Only the host can create sessions or own its network listeners";
  const allowed = rendererFetch.get(file);
  let source = allowed ? content.replace(allowed, "rendererFetch(") : content;
  if (file === preload) source = source.replace("require(path.resolve(modulePath))", "loadVerifiedModule()");
  if (file.endsWith("/modules/account-transport.js")) source = source.replace("import(runtimeUrl)", "loadRuntimeAsset()");
  if (/\b(?:import|require)\s*\(\s*(?!\s*["'])/.test(source)) return "Unverified dynamic provider dependency";
  if (/\b(?:globalThis|global)\s*(?:\.\s*fetch\b|\[\s*["']fetch["']\s*\])/.test(source) ||
      /(?:^|[^\w.$])fetch\s*\(/m.test(source.replace(/\basync fetch\s*\(/g, "async providerFetch(")))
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
  for (const file of [preload, "electron/browser-identity.js"])
    assert.equal(egressFinding(file === preload ? preload : "electron/browser-identity.js",
      fs.readFileSync(path.join(root, file), "utf8")), null, file);
});

if (process.env.MEZHS_VERIFY_PROVIDER_INPUTS) {
  test("packaged provider binaries originate in checked provider projects", () => {
    const allowed = new Set([...files(integrations)].filter(file => file.endsWith(".csproj")).map(file => fs.realpathSync(file)));
    allowed.add(fs.realpathSync(approvedProbe));
    const list = fs.readFileSync(process.env.MEZHS_VERIFY_PROVIDER_INPUTS, "utf8").replace(/^\uFEFF/, "").trim();
    assert.ok(list, "No provider component sources were verified");
    for (const project of list.split(/\r?\n/))
      assert.ok(allowed.has(fs.realpathSync(project)), "Provider assembly must come from a reviewed project: " + project);
  });
}

test("egress guard identifies unobserved clients and replacement listeners", () => {
  const project = item => `<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>${item}</ItemGroup></Project>`;
  for (const [file, sample] of [
    ["provider.js", 'require("node:https");'],
    ["provider.js", 'globalThis.fetch("https://example.test")'],
    ["provider.js", 'globalThis["fetch"]("https://example.test")'],
    ["provider.js", 'require("node:child_process")'],
    ["provider.js", "require(connection.setting('networkModule'))"],
    ["provider.ts", 'import { request } from "undici";'],
    ["provider.js", "attachedSession.webRequest.onBeforeRequest(handler)"],
    ["provider.js", "electron.session.fromPartition(partition)"],
    ["Example.cs", "new System.Net.Http.HttpClient()"],
    ["Example.csproj", project('<Compile Include="../Shared/ExternalEgress.cs" />')],
    ["Example.csproj", project('<EmbeddedResource Include="../Shared/network.js" />')],
    ["Example.csproj", project('<Reference Include="UnreviewedSdk" />')]
  ]) assert.ok(egressFinding(file, sample), sample);
});
