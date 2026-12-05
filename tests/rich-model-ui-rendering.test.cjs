"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const Module = require("node:module");
const { performance } = require("node:perf_hooks");
const { test } = require("node:test");
const { canonicalDocument, canonicalDocuments } = require("./helpers/canonical-rich-document.cjs");

const root = path.resolve(__dirname, "..");
const frontend = path.join(root, "src/Mezhs.Agent.Web");
const requireFrontend = Module.createRequire(path.join(frontend, "package.json"));
const esbuild = requireFrontend("esbuild");
const React = requireFrontend("react");
const { renderToStaticMarkup } = requireFrontend("react-dom/server");
const output = esbuild.buildSync({
  entryPoints: [path.join(frontend, "node_modules/@mezhs/web-lib/src/MarkdownContent.tsx")],
  preserveSymlinks: true, bundle: true, platform: "node", format: "cjs",
  jsx: "automatic", write: false, loader: { ".css": "text" },
  external: ["react", "react/jsx-runtime", "react-dom"],
}).outputFiles[0].text;
const moduleFile = path.join(frontend, "rich-model-ui-tests.cjs");
const compiled = new Module(moduleFile);
compiled.filename = moduleFile;
compiled.paths = Module._nodeModulePaths(frontend);
compiled._compile(output, moduleFile);
const fixtures = name => fs.readFileSync(path.join(root, "tests/fixtures/rich-model-ui", name), "utf8");
const svg = fixtures("representative-svg.md");
const question = fixtures("representative-question.md");
const customQuestion = fixtures("custom-controls-question.md");
const actualTelemetry = fixtures("actual-telemetry-2026-11-05-sanitized.md");

function html(content, props = {}) {
  return renderToStaticMarkup(React.createElement(compiled.exports.MarkdownContent, {
    content, ...props,
    document: props.document === undefined ? canonicalDocument(content) : props.document,
  }));
}
const kinds = (nodes, kind) => nodes.flatMap(node =>
  [...(node.kind === kind ? [node] : []), ...kinds(node.children || [], kind)]);

test("the C# parser supplies rich UI nodes, not executable model-authored JSX", () => {
  const input = '<box border radius="lg"><text color="secondary">Label</text></box>';
  const parsed = canonicalDocument(input);
  assert.equal(parsed.version, 1);
  assert.equal(parsed.valid, true);
  assert.equal(kinds(parsed.nodes, "element").length, 2);
  assert.match(html(input, { document: parsed }), /class="rich-box/);
  assert.match(html(input, { document: parsed }), /Label/);
});


test("capture.png nested diagram renders UI, not accidentally indented code", () => {
  const input = fixtures("indented-layout-capture.md");
  const parsed = canonicalDocument(input);
  assert.equal(parsed.valid, true, parsed.diagnostics?.[0]?.code);
  assert.equal(kinds(parsed.nodes, "code").length, 0, "UI indentation cannot manufacture Markdown code");
  const output = html(input, { document: parsed });
  assert.match(output, /class="rich-grid"/);
  assert.match(output, /class="rich-row"/);
  assert.match(output, /class="rich-icon(?: |")/);
  assert.match(output, /<strong>Canonical tag parser<\/strong>/);
  assert.match(output, /Identify known tags, match boundaries/);
  assert.match(output, /Validated typed nodes and host commands/);
  assert.doesNotMatch(output, /<pre|&lt;(?:icon|text|grid-item)\b|\*\*Canonical tag parser\*\*/i);
});

test("invalid inline descendants render inert diagnostics without mounting invalid DOM", () => {
  const inputs = [
    '<text>Before <box>block</box> after</text>',
    '<title><row>block</row></title>',
    '<caption>Intro\\n\\n- one\\n- two</caption>',
    '<badge>Intro\\n\\n# Heading</badge>',
    '<text>Before <divider/> after</text>',
  ].map(value => value.replaceAll('\\n', '\n'));
  const docs = canonicalDocuments(inputs);
  for (let i = 0; i < inputs.length; i++) {
    assert.equal(docs[i].valid, true, inputs[i]);
    const output = html(inputs[i], { document: docs[i] });
    assert.match(output, /class="rich-unknown"/);
    assert.doesNotMatch(output, /<span[^>]*>[^]*<(?:div|ul|ol|h[1-6]|hr)[\s>]/i);
    assert.match(output, /rich-unknown/, "Invalid descendants must remain inert");
  }
});

test("canonical inline content model converts nested anchors to inert diagnostics", () => {
  const invalid = [
    '<Link url="https://a.test">Before [inner](https://b.test)</Link>',
    '<Link url="https://a.test">Before <Link url="https://b.test">nested</Link></Link>',
    '[Before <Link url="https://b.test">nested</Link>](https://a.test)',
    '<Widget><Link url="https://a.test">Before <Link url="https://b.test">nested</Link></Link></Widget>',
  ];
  const docs = canonicalDocuments(invalid);
  for (let i = 0; i < invalid.length; i++) {
    assert.equal(docs[i].valid, true, invalid[i]);
    const output = html(invalid[i], { document: docs[i] });
    assert.match(output, /rich-unknown/, "Nested link must be inert");
    assert.doesNotMatch(output, /<a\b[^>]*>[^]*<a\b/i);
  }
  const valid = '<text>Before <badge>ready</badge> and <Link url="https://example.com">go</Link> after</text>';
  const doc = canonicalDocument(valid);
  assert.equal(doc.valid, true);
  const output = html(valid, { document: doc });
  assert.match(output, /<span[^>]*>Before/);
  assert.match(output, /class="rich-badge"/);
  assert.match(output, /<a href="https:\/\/example\.com"/);
  assert.doesNotMatch(output, /<a\b[^>]*>[^]*<a\b/i);
});

test("JSON-like object literal border is bounded data, not evaluated JS", () => {
  const input = '<box border={{size:2,color:"danger"}}>Warning</box>';
  const doc = canonicalDocument(input);
  assert.equal(doc.valid,true);
  const box = kinds(doc.nodes,"element").find(n=>n.name==="box");
  assert.ok(box?.attributes?.border?.startsWith("json:"));
  const output = html(input,{document:doc});
  assert.match(output,/class="rich-box rich-bordered"/);
  assert.match(output,/border:2px solid/);
});

test("unknown wrappers contain nested commands and display diagnostics", () => {
  const input = '<Widget>Before <SH>INERT</SH></Widget>';
  const doc = canonicalDocument(input);
  assert.equal(doc.valid,true);
  assert.equal(kinds(doc.nodes,"unknown").length,1);
  const out=html(input,{document:doc});
  assert.match(out,/rich-unknown/);
  assert.match(out,/Unsupported control: Widget/);
  assert.match(out,/&lt;SH&gt;INERT&lt;\/SH&gt;/);
});

test("MarkdownContent does not depend on deleted frontend grammar or extractors", () => {
  const source = fs.readFileSync(path.join(root, "src/Mezhs.Web.Lib/src/MarkdownContent.tsx"), "utf8");
  assert.match(source, /RichDocumentView/);
  for (const legacy of ["RichMarkup", "RichExpression", "RichQuestion", "RichRawBlocks", "RichMarkdownProtection"])
    assert.doesNotMatch(source, new RegExp(legacy));
});

test("raw editors retain nested command-shaped source as inert text", () => {
  const input = [
    '<box border radius="lg">',
    '<WritingBlock variant="document">',
    '~~~md',
    '<SH>',
    'echo NEVER_EXECUTE',
    '</SH>',
    '~~~',
    '</WritingBlock>',
    '<CodeBlock language="typescript" editable>',
    'const x = "<SH>INERT</SH>";',
    '</CodeBlock>',
    '<text>Sibling</text>',
    '</box>',
  ].join("\n");
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true);
  const output = html(input, { document: doc });
  assert.match(output, /rich-writing-block/);
  assert.match(output, /rich-code-block/);
  assert.match(output, /echo NEVER_EXECUTE/);
  assert.match(output, /&lt;SH&gt;INERT&lt;\/SH&gt;/);
  assert.match(output, /Sibling/);
});

test("same-line CodeBlock is a raw editor, never a malformed command", () => {
  const source = 'Before <CodeBlock language="text">raw <SH>INERT</SH></CodeBlock> after';
  const doc = canonicalDocument(source);
  assert.equal(doc.valid, true);
  const raw = kinds(doc.nodes, "raw");
  assert.equal(raw.length, 1);
  assert.equal(raw[0].text, "raw <SH>INERT</SH>");
  assert.match(html(source, { document: doc }), /rich-code-block/);
});

test("same-line WritingBlock stays opaque while escape runs direct commands", () => {
  const writingSource = 'Before <WritingBlock variant="document">raw <SH>INERT</SH></WritingBlock> after';
  const writingDoc = canonicalDocument(writingSource);
  assert.equal(writingDoc.valid, true);
  const writing = kinds(writingDoc.nodes, "raw");
  assert.equal(writing.length, 1);
  assert.equal(writing[0].name, "WritingBlock");
  assert.equal(writing[0].text, "raw <SH>INERT</SH>");
  assert.match(html(writingSource, { document: writingDoc }), /rich-writing-block/);

  const escapeSource = 'Before <escape>raw <SH>INERT</SH></escape> after';
  const escapeDoc = canonicalDocument(escapeSource);
  assert.equal(escapeDoc.valid, true);
  const escaped = kinds(escapeDoc.nodes, "literal");
  assert.equal(escaped.length, 1);
  assert.equal(escaped[0].name, "escape");
  assert.equal(escaped[0].text, "raw ");
  const escapedHtml = html(escapeSource, { document: escapeDoc });
  assert.match(escapedHtml, /class="rich-escape">raw <\/span>/);
  assert.doesNotMatch(escapedHtml, /INERT/);

  const inertNested = '<escape>before <box><SH>INERT</SH></box> <text strong>literal</text> after</escape>';
  const nestedDoc = canonicalDocument(inertNested);
  assert.equal(nestedDoc.valid, true);
  assert.equal(kinds(nestedDoc.nodes, "literal").find(n => n.name === "escape")?.text,
    'before <box><SH>INERT</SH></box> <text strong>literal</text> after');
  const nestedHtml = html(inertNested, { document: nestedDoc });
  assert.match(nestedHtml, /class="rich-escape"/);
  assert.match(nestedHtml, /&lt;box&gt;&lt;SH&gt;INERT&lt;\/SH&gt;&lt;\/box&gt;/);
  assert.doesNotMatch(nestedHtml, /rich-box|<strong>/);
  const css = fs.readFileSync(path.join(root, "src/Mezhs.Web.Lib/src/markdown.css"), "utf8");
  assert.match(css, /\.rich-escape\s*\{[^}]*color:[^;}]*#[0-9a-f]+/i);
});


test("raw editors preserve inert commands inside nested escape scopes", () => {
  const source = '<CodeBlock>before <escape>raw <SH>RUN</SH> after</escape> end</CodeBlock>';
  const doc = canonicalDocument(source);
  assert.equal(doc.valid, true);
  const raw = kinds(doc.nodes, "raw").find(n => n.name === "CodeBlock");
  assert.equal(raw?.text, 'before <escape>raw <SH>RUN</SH> after</escape> end');
  const markup = html(source, { document: doc });
  assert.match(markup, /&lt;SH&gt;RUN&lt;\/SH&gt;/);
  assert.match(markup, /&lt;escape&gt;/);
});

test("inline rich tags remain visible when embedded in Markdown code", () => {
  const inputs = [
    '`pre <text strong>inside</text> post`',
    '~~~mdx\n<text strong>inside</text>\n~~~',
  ];
  const documents = canonicalDocuments(inputs);
  for (const doc of documents) {
    assert.equal(doc.valid, true);
    assert.ok(kinds(doc.nodes, "element").some(node => node.name === "text"));
  }
});

test("paired raw editor matches even inside fenced Markdown", () => {
  const source = '~~~mdx\n<CodeBlock language="js">\nunsafe()\n</CodeBlock>\n~~~';
  assert.equal(kinds(canonicalDocument(source).nodes, "raw").length, 1);
  assert.match(html(source), /class="rich-code-block"/);
});

test("UI tag matching is independent of Markdown literal context", () => {
  const inputs = [
    '`<box><text>Inline</text></box>`',
    '<!-- <box><text>Comment</text></box> -->',
    '~~~mdx\n<box><text>Fenced</text></box>\n~~~',
  ];
  const documents = canonicalDocuments(inputs);
  for (const [i, input] of inputs.entries()) {
    const doc = documents[i];
    assert.equal(doc.valid, true, input);
    assert.ok(kinds(doc.nodes, "element").length >= 2, input);
    assert.match(html(input, { document: doc }), /class="rich-box/);
  }
});

test("Markdown bullets and tables remain typed, without a second React Markdown parser", () => {
  const input = '- **One**\n- Two\n\n| A | B |\n|---|---|\n| 1 | 2 |';
  const doc = canonicalDocument(input);
  assert.ok(kinds(doc.nodes, "list").length > 0);
  assert.ok(kinds(doc.nodes, "table").length > 0);
  assert.match(html(input, { document: doc }), /<table/);
  assert.match(html(input, { document: doc }), /<ul/);
});

test("canonical Markdown images render safely, not as links or executable sources", () => {
  const source = '![Architecture diagram](https://example.com/architecture.png)';
  const doc = canonicalDocument(source);
  assert.equal(doc.valid, true);
  assert.equal(kinds(doc.nodes, "image").length, 1);
  const output = html(source, { document: doc });
  assert.match(output, /<img[^>]+src="https:\/\/example.com\/architecture.png"/);
  assert.match(output, /alt="Architecture diagram"/);
  assert.match(output, /referrerPolicy="no-referrer"|referrerpolicy="no-referrer"/i);
  assert.doesNotMatch(output, /<a[^>]+architecture\.png/);
  for (const unsafe of ["![bad](javascript:alert(1))", "![bad](data:image/svg+xml;base64,PHN2Zz4=)"]) {
    const rendered = html(unsafe);
    assert.doesNotMatch(rendered, /<img|src="javascript:|src="data:/);
  }
});

test("canonical autolinks retain safe navigable destinations and visible labels", () => {
  const inputs = [
    "<https://example.com/docs?q=one>",
    "<user@example.com>",
    "<javascript:alert(1)>",
  ];
  const documents = canonicalDocuments(inputs);
  assert.equal(documents[0].valid, true);
  assert.equal(documents[1].valid, true);
  assert.equal(kinds(documents[0].nodes, "link").length, 1);
  assert.equal(kinds(documents[1].nodes, "link").length, 1);
  assert.match(html(inputs[0], { document: documents[0] }), /<a[^>]*href="https:\/\/example.com\/docs\?q=one"[^>]*>https:\/\/example.com\/docs\?q=one<\/a>/);
  assert.match(html(inputs[1], { document: documents[1] }), /<a[^>]*href="mailto:user@example.com"[^>]*>user@example.com<\/a>/);
  assert.doesNotMatch(html(inputs[2], { document: documents[2] }), /href="javascript:|href="data:/);
});

test("provisional source never invokes a separate Markdown parser", () => {
  const source = "**Emphasis** [link](https://example.com) <SH>echo NEVER</SH>";
  const view = html(source, { document: null });
  assert.match(view, /\*\*Emphasis\*\*/);
  assert.match(view, /&lt;SH&gt;echo NEVER&lt;\/SH&gt;/);
  assert.doesNotMatch(view, /<strong>|<a\b|<SH>|<p>/);
  const implementation = fs.readFileSync(path.join(root, "src/Mezhs.Web.Lib/src/MarkdownContent.tsx"), "utf8");
  assert.doesNotMatch(implementation, /react-markdown|remark-gfm/);
});

test("canonical Markdown code excludes Markdown fences and keeps code literal", () => {
  for (const input of [
    '~~~csharp\nConsole.WriteLine("ok");\n~~~',
    '~~~csharp\r\nConsole.WriteLine("ok");\r\n~~~',
    '    if (true) return;\n    // indented block',
  ]) {
    const doc = canonicalDocument(input);
    assert.equal(doc.valid, true);
    assert.equal(kinds(doc.nodes, "code").length, 1);
    const rendered = html(input, { document: doc });
    assert.match(rendered, /<pre><code>/);
    assert.doesNotMatch(rendered, /~~~csharp|~~~<\/code>|<code> {4}if/);
    assert.match(rendered, /Console\.WriteLine|if \(true\)/);
  }
});

test("typed GFM task lists and semantic table headers remain accessible", () => {
  const input = "- [x] Completed\n- [ ] Pending\n\n| Name | Status |\n|---|---|\n| Ada | Ready |";
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true);
  const checks = kinds(doc.nodes, "taskCheckbox");
  assert.deepEqual(checks.map(node => node.attributes?.checked), ["true", "false"]);
  const output = html(input, { document: doc });
  assert.match(output, /<input[^>]*type="checkbox"[^>]*checked=""/);
  assert.match(output, /<input[^>]*type="checkbox"[^>]*disabled=""/);
  assert.match(output, /type="checkbox"[^>]*disabled=""/);
  assert.match(output, /<thead><tr><th scope="col">(?:<p>)?Name(?:<\/p>)?<\/th><th scope="col">(?:<p>)?Status(?:<\/p>)?<\/th><\/tr><\/thead>/);
  assert.match(output, /<tbody><tr><td>(?:<p>)?Ada(?:<\/p>)?<\/td><td>(?:<p>)?Ready(?:<\/p>)?<\/td><\/tr><\/tbody>/);
});

test("the documented one-state radio example is accepted by the canonical grammar", () => {
  const documented = fs.readFileSync(path.join(root, ".docs/reference/supported-rich-ui.md"), "utf8").replace(/\r\n/g, "\n");
  const questionSection = documented.split("## Radio question")[1]?.split("## Raw editors")[0];
  assert.ok(questionSection, "Model instructions must contain the radio question section");
  const sample = questionSection.match(/```mdx\n([\s\S]*?)\n```/)?.[1];
  assert.ok(sample, "Radio question must include a runnable mdx example");
  const doc = canonicalDocument(sample);
  assert.equal(doc.valid, true, doc.diagnostics?.[0]?.code || "invalid");
  assert.equal(kinds(doc.nodes, "question").length, 1);
  const output = html(sample, { document: doc });
  assert.match(output, /class="rich-question"/);
  assert.match(output, /class="rich-box rich-bordered"/);
  assert.equal(kinds(doc.nodes, "question")[0].attributes?.box, "true");
});

test("the original wrapped question works from the canonical C# document", () => {
  const input = fixtures("wrapped-question.md");
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true, doc.diagnostics?.[0]?.code || "invalid");
  const options = kinds(doc.nodes, "questionOption");
  assert.deepEqual(options.map(x => x.attributes.message), ["Choice: A", "Choice: B"]);
  const output = html(input, { document: doc, onIssueNewTurn() { throw new Error("Should only send on click"); } });
  assert.match(output, /class="rich-box rich-bordered"/);
  assert.match(output, /class="rich-question"/);
  assert.doesNotMatch(output, /<button[^>]*disabled/);
});

test("text and title preserve previously supported static alignment and numerals", () => {
  const input = '<text textAlign="center" tabularNums>42</text>\n<title textAlign="center" tabularNums>Score</title>';
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true);
  const output = html(input, { document: doc });
  assert.match(output, /text-align:center/);
  assert.match(output, /font-variant-numeric:tabular-nums/);
  assert.match(output, /Score/);
});

test("recursive inline rich elements share one Markdown paragraph", () => {
  const source = "Before <text strong>inside</text> after";
  const parsed = canonicalDocument(source);
  assert.equal(parsed.valid, true, parsed.diagnostics?.[0]?.code);
  assert.equal(parsed.nodes.length, 1);
  assert.equal(parsed.nodes[0].kind, "paragraph");
  const output = html(source, { document: parsed });
  assert.match(output, /<p>Before <span[^>]*>inside<\/span> after<\/p>/);
  assert.doesNotMatch(output, /<span[^>]*><p>/);
});

test("emphasis and list-item formatting span nested inline rich elements", () => {
  const sources = [
    "**Before <text strong>inside</text> after**",
    "- Before <text strong>inside</text> after",
    "<box>hello <text strong>world</text></box>",
    "<text strong>standalone</text>",
  ];
  const documents = canonicalDocuments(sources);
  for (const [i, source] of sources.entries()) {
    const doc = documents[i];
    assert.equal(doc.valid, true, source + ": " + doc.diagnostics?.[0]?.code);
    const output = html(source, { document: doc });
    assert.match(output, /<span[^>]*>(?:inside|world|standalone)<\/span>/, source);
    assert.doesNotMatch(output, /<span[^>]*><p>/, source);
    if (i === 0) assert.match(output, /<p><strong>Before <span[^>]*>inside<\/span> after<\/strong><\/p>/);
    if (i === 1) assert.match(output, /<li><p>Before <span[^>]*>inside<\/span> after<\/p><\/li>/);
    if (i === 2) assert.match(output, /class="rich-box"[\s\S]*<p>hello <span[^>]*>world<\/span><\/p>/);
  }
});

test("valid bounded SVG is mounted as native accessible geometry", () => {
  const doc = canonicalDocument(svg);
  assert.equal(doc.valid, true);
  assert.equal(kinds(doc.nodes, "raw").filter(n=>n.name==="svg").length, 1);
  assert.match(kinds(doc.nodes, "raw")[0].text, /<rect/);
  const result = html(svg, { document: doc });
  assert.match(result, /<svg/);
  assert.match(result, /<rect/);
  assert.match(result, /<path/);
  assert.match(result, /Application/);
  assert.match(result, /Collector/);
});

test("SVG text nodes are not interpreted as outer rich text", () => {
  const input = '<svg viewBox="0 0 100 80"><text x="4" y="6">Literal text</text></svg>';
  const parsed = canonicalDocument(input);
  assert.equal(parsed.valid, true);
  assert.match(html(input, { document: parsed }), /<text/);
});

test("SVG script-capable subtrees degrade to visible inert diagnostics", () => {
  const cases = [
    '<svg viewBox="0 0 20 20"><script>execute()</script></svg>',
    '<svg viewBox="0 0 20 20"><image href="https://evil.example/a.svg"/></svg>',
    '<svg viewBox="0 0 20 20"><foreignObject>evil</foreignObject></svg>',
    '<svg viewBox="0 0 20 20" onload="alert(1)"><rect width="2" height="3"/></svg>',
    '<svg viewBox="0 0 20 20"><rect fill="url(#x)" width="2" height="3"/></svg>',
    '<svg viewBox="0 0 20 20"><rect style="display:none" width="2" height="3"/></svg>',
    '<svg viewBox="0 0 20 20"><use href="#anything"/></svg>',
  ];
  for (const [input, doc] of cases.map((s,i)=>[s,canonicalDocuments(cases)[i]])) {
    assert.equal(doc.valid, true, input);
    const output = html(input, { document: doc });
    assert.match(output, /rich-unknown/);
    assert.doesNotMatch(output, /<svg|<script\b|<foreignObject\b|<image\b|<use\b/i);
  }
});

test("SVG numeric resource bounds fall back without mounting geometry", () => {
  const input = '<svg viewBox="0 0 400000000 300"><rect x="1" y="1" width="20" height="20"/></svg>';
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true);
  assert.match(html(input, { document: doc }), /rich-unknown/);
});

test("SVG nested inside layout is validated by the TSX control", () => {
  const input = '<box border>\n<svg viewBox="0 0 20 20">\n<rect width="10" height="10" />\n</svg>\n</box>';
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true);
  assert.match(html(input), /<svg/);
});

test("SVG finite decoder rejects unknown children, nested SVG and oversize syntax", () => {
  const malicious = [
    '<svg><svg><circle r="2"/></svg></svg>',
    '<svg><box>not an SVG tag</box></svg>',
    '<svg><text onclick="alert(1)">x</text></svg>',
    '<svg><rect width="3" href="https://evil.example/x"/></svg>',
    '<svg><circle r="100000000"/></svg>',
    '<svg><path d="M0 0; stroke:url(evil)"/></svg>',
    '<svg><text>&missing;</text></svg>',
    '<svg><text><script>alert(1)</script></text></svg>',
    '<svg>' + '<circle r="2"/>'.repeat(251) + '</svg>',
    '<svg>' + '<g>'.repeat(13) + '<rect width="1"/>' + '</g>'.repeat(13) + '</svg>',
  ];
  for (const input of malicious) {
    const doc = canonicalDocument(input);
    assert.equal(doc.valid, true, input);
    const output = html(input, { document: doc });
    assert.match(output, /rich-unknown/, input);
    assert.doesNotMatch(output, /<svg|<script\b|href="https?:|onclick=/i, input);
  }
});

test("SVG text entities are decoded as inert React text", () => {
  const input = '<svg><text x="1" y="2">A &amp; B &lt;tag&gt; &#x1F642;</text></svg>';
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true);
  assert.equal(kinds(doc.nodes, "raw").filter(n => n.name === "svg").length, 1);
  const output = html(input, { document: doc });
  assert.match(output, /<svg/);
  assert.match(output, /A &amp; B &lt;tag&gt;/);
  assert.doesNotMatch(output, /<tag>/);
});

test("SVG opaque body never yields commands or executable event handlers", () => {
  const input = '<svg><text><SH>echo inert</SH></text></svg><SH>echo root</SH>';
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true);
  assert.equal(kinds(doc.nodes, "raw").filter(n => n.name === "svg").length, 1);
  const output = html(input, { document: doc });
  assert.match(output, /rich-unknown/);
  assert.doesNotMatch(output, /<svg|<SH>|onClick=/);
});

test("representative radio question lowers to inert precomputed selection data", () => {
  const doc = canonicalDocument(question);
  assert.equal(doc.valid, true);
  const qs = kinds(doc.nodes, "question");
  assert.equal(qs.length, 1);
  assert.equal(qs[0].attributes.initial, "B");
  assert.deepEqual(kinds(qs, "questionOption").map(x=>x.attributes.value), ["A", "B"]);
  const output = html(question, { document: doc });
  assert.match(output, /class="rich-question"/);
  assert.match(output, /disabled=""/);
});

test("host callback is required and never called during SSR", () => {
  let calls=0;
  const output = html(question, { onIssueNewTurn() { calls++; } });
  assert.equal(calls, 0);
  assert.match(output, /class="rich-question"/);
  assert.doesNotMatch(output, /disabled=""/);
});

test("four-answer real fixture contains four literal precomputed messages", () => {
  const doc = canonicalDocument(customQuestion);
  assert.equal(doc.valid, true);
  const qs = kinds(doc.nodes, "question");
  assert.equal(qs.length, 1);
  const options = kinds(qs, "questionOption");
  assert.equal(options.length, 4);
  assert.deepEqual(options.map(x=>x.attributes.value), ["A","B","C","D"]);
  assert.ok(options.every(x=>x.attributes.message.startsWith("Grill Me Q1: ")));
  assert.ok(options[0].attributes.message.includes("minimum interval"));
  assert.match(html(customQuestion, { document: doc }), /Different semantics/);
});

test("invalid question grammar cannot manufacture new-turn callbacks", () => {
  const cases = [
    '{@body const [choice,setChoice] = DIL.useState("A")}\n<button onClick={()=>globalThis.alert(1)}>Bad</button>',
    '{@body const [choice,setChoice] = DIL.useState("A")}\n<radio-group value={choice} onChange={setChoice}><radio value="A">A</radio></radio-group>',
    '{@body const [choice,setChoice] = DIL.useState("A")}\n<radio-group value={choice} onChange={setChoice}>\n  <radio value="A" onClick="alert(1)">A</radio>\n</radio-group>',
  ];
  for (const input of cases) {
    const doc=canonicalDocument(input);
    assert.equal(kinds(doc.nodes,"question").length,0);
    assert.doesNotMatch(html(input,{document:doc}),/class="rich-question"/);
  }
});

test("a fenced question stays inert even with an adjacent enabled host callback", () => {
  const input='~~~mdx\n'+question.trim()+'\n~~~';
  let calls=0;
  assert.equal(kinds(canonicalDocument(input).nodes,"question").length,0);
  assert.doesNotMatch(html(input,{onIssueNewTurn(){calls++;}}),/class="rich-question"/);
  assert.equal(calls,0);
});

test("unclosed paired UI opener remains ordinary text without blocking prior controls", () => {
  const input='<badge>Safe</badge>\n<box><text>Unclosed</text>';
  const doc=canonicalDocument(input);
  assert.equal(doc.valid,true);
  assert.match(html(input,{document:doc}),/class="rich-badge"/);
});


test("unknown presentation attributes remain inert data for their owning controls", () => {
  const input = '<box futureTheme="violet" border><text futureTone="bright" strong>Visible</text></box>';
  const doc = canonicalDocument(input);
  assert.equal(doc.valid, true);
  const nodes = kinds(doc.nodes, "element");
  assert.equal(nodes.find(n => n.name === "box")?.attributes?.futureTheme, "violet");
  assert.equal(nodes.find(n => n.name === "text")?.attributes?.futureTone, "bright");
  const output = html(input, { document: doc });
  assert.match(output, /class="rich-box/);
  assert.match(output, /Visible/);
  assert.doesNotMatch(output, /(?:futureTheme|futureTone|data-mezhs-future)/);
});

test("invalid SVG/editor/event attributes render diagnostics instead of host components", () => {
  for (const source of [
    '<svg futureTheme="violet"><rect width="2" height="2" /></svg>',
    '<CodeBlock unexpected="value">\nraw\n</CodeBlock>',
    '<WritingBlock variant="document" unexpected="value">\nraw\n</WritingBlock>',
    '<box style="color:red">no</box>',
    '<box onClick="alert(1)">no</box>',
  ]) {
    assert.equal(canonicalDocument(source).valid, true, source);
    assert.match(html(source), /rich-unknown/);
  }
});

test("unknown tags and event handlers cannot reach the host renderer", () => {
  const inputs=[
    '<text onClick="alert(1)">Unsafe</text>',
    '<constructor>Unsafe</constructor>',
    '<row><__proto__>Unsafe</__proto__></row>',
    '<Link url="javascript:alert(1)">Unsafe</Link>',
  ];
  for(const input of inputs){
    const out=html(input);
    assert.doesNotMatch(out, /<script\b|<[a-z][^>]*\bonClick=|href="javascript:/i);
  }
});

test("partial unsupported template constructs remain inert, not evaluated", () => {
  const input = '<box>\n{#each [{name:"Unsafe"}] as item}\n<text>{item.name}</text>\n{/each}\n</box>';
  const output = html(input);
  assert.doesNotMatch(output, />Unsafe</);
  assert.match(output,/item\.name/);
});

test("legacy SVG loops do not become executable React callbacks or elements", () => {
  const doc=canonicalDocument(actualTelemetry);
  const out=html(actualTelemetry,{document:doc});
  assert.doesNotMatch(out, /<script\b|onClick="|<foreignObject\b/);
});

test("citation references without message data remain inert", () => {
  const input='<Cite ref="turn0search0"/>';
  const doc=canonicalDocument(input);
  assert.equal(doc.valid,true);
  assert.equal(kinds(doc.nodes,"element").filter(n=>n.name==="Cite").length,1);
  assert.doesNotMatch(html(input,{document:doc}),/href="javascript:/);
});

const sourceEntry = (index, url = "https://example.test/source", title = "Fixture", turn = 0, type = "search") => ({
  ref_id: {turn_index: turn, ref_type: type, ref_index: index}, url, title,
});
const sourceData = (...entries) => ({search_result_groups: [{entries}]});
const slots = output => Array.from(output.matchAll(/class="rich-citation-(link|unavailable)"/g), match => match[1]);
const cite = '<Cite ref="turn0search0"/>';

test("Cite resolves native IDs, preserves order and duplicates, and isolates unavailable slots", () => {
  const data = sourceData(sourceEntry(0), sourceEntry(1, "https://second.test/path", "Second"), sourceEntry(0));
  const input = '<Cite refs={["turn0search1","turn0search0",null,"turn0search0","turn0SEARCH0","turn0search9",4]}/>';
  const output = html(input, {data});
  assert.deepEqual(slots(output), ["link","link","unavailable","link","unavailable","unavailable","unavailable"]);
  assert.deepEqual(Array.from(output.matchAll(/href="([^"]+)"/g), m => m[1]),
    ["https://second.test/path","https://example.test/source","https://example.test/source"]);
  assert.match(output, /target="_blank" rel="noopener noreferrer">Second/);
});

test("Cite rejects malformed matching records, conflicts and unsafe URL authorities independently", () => {
  const urls = ["javascript:alert(1)", "//example.test", "https:///example.test", "https://",
    "https://user:pass@example.test", "https://@example.test", "https://example.test\\bad",
    "https://example.test/a b", "https://example.test/\u0001", "https://example.test/"+"x".repeat(2048)];
  const invalid = urls.map(url => sourceEntry(0, url));
  invalid.push(sourceEntry(0, "https://example.test", 7), sourceEntry(0, "https://example.test", "x".repeat(513)),
    sourceEntry(0, "https://example.test", null), sourceEntry(-1), sourceEntry(0, undefined, undefined, 0, "SEARCH"),
    sourceEntry(0, undefined, undefined, Number.MAX_SAFE_INTEGER+1));
  const document = canonicalDocument(cite);
  for (const entry of invalid) {
    const output = html(cite, {document, data: sourceData(entry)});
    assert.deepEqual(slots(output), ["unavailable"], JSON.stringify(entry));
    assert.doesNotMatch(output, /href=/);
  }
  for (const duplicate of [sourceEntry(0, "https://other.test"), sourceEntry(0, "https://example.test/source", "Other title"),
    sourceEntry(0, "javascript:alert(1)")]) {
    const output = html(cite, {document, data: sourceData(sourceEntry(0), duplicate, sourceEntry(0))});
    assert.deepEqual(slots(output), ["unavailable"]);
  }
  for (const data of [null, [], {}, {search_result_groups: {}}, {search_result_groups: [null, {entries: [null, {}]}]}]) {
    assert.deepEqual(slots(html(cite, {document, data})), ["unavailable"]);
  }
  const longType = "a".repeat(129);
  const longRef = '<Cite ref="turn0'+longType+'0"/>';
  assert.deepEqual(slots(html(longRef, {data: sourceData(sourceEntry(0, undefined, undefined, 0, longType))})), ["unavailable"]);
});

test("Cite uses host fallback, escaped title and only message-scoped data", () => {
  const noTitle = sourceEntry(0, "https://example.test/path", "");
  const missingTitle = {...noTitle}; delete missingTitle.title;
  const document = canonicalDocument(cite);
  for (const entry of [noTitle, missingTitle]) {
    assert.match(html(cite, {document, data: sourceData(entry)}), />example\.test<\/a>/);
  }
  const data = sourceData(sourceEntry(0, "https://example.test", "<img src=x onerror=bad>"));
  const rendered = html(cite, {document, data});
  assert.match(rendered, /&lt;img src=x onerror=bad&gt;/);
  assert.doesNotMatch(rendered, /<img/);
  const adjacent = renderToStaticMarkup(React.createElement(React.Fragment, null,
    React.createElement(compiled.exports.MarkdownContent, {content: cite, document, data}),
    React.createElement(compiled.exports.MarkdownContent, {content: cite, document}),
    React.createElement(compiled.exports.MarkdownContent, {content: cite, document, data: sourceData(sourceEntry(0, undefined, undefined, 1))})));
  assert.deepEqual(slots(adjacent), ["link","unavailable","unavailable"]);
  assert.deepEqual(slots(html(cite, {document})), ["unavailable"]);
  const spoofed = '<Cite ref="turn0search0" data="https://evil.test"/>';
  assert.doesNotMatch(html(spoofed, {data}), /href=/);
  for (const input of ['<Cite/>','<Cite refs={[]}/>','<Cite ref="" refs={["turn0search0"]}/>','<Cite ref="turn0search0" refs={[]}/>']) {
    assert.deepEqual(slots(html(input, {data})), ["unavailable"], input);
  }
});

test("both Web hosts forward message data independently of document attributes", () => {
  for (const pathName of ["src/Mezhs.Web.Lib/src/ChatSurface.tsx", "src/Mezhs.Web.Lib/src/MezhsChatApp.tsx"]) {
    assert.match(fs.readFileSync(path.join(root,pathName),"utf8"), /<MarkdownContent[^>]*data=\{message\.data\}/);
  }
  assert.match(fs.readFileSync(path.join(root,"src/Mezhs.Agent.Web/src/App.tsx"),"utf8"), /data: message\.data/);
});

test("editor bodies may contain HTML, shell delimiters and JSX without activation", () => {
  const input='<CodeBlock language="tsx">\n<div onClick={() => alert(1)}><SH>raw</SH></div>\n</CodeBlock>';
  const doc=canonicalDocument(input);
  assert.equal(doc.valid,true);
  const out=html(input,{document:doc});
  assert.match(out,/rich-code-block/);
  assert.match(out,/&lt;div/);
  assert.doesNotMatch(out,/<div onClick/);
});

test("unsupported executable attributes degrade to safe diagnostics", () => {
  for(const source of [
    '<row onClick="alert(1)">x</row>',
    '<box gap={eval("bad")}>x</box>',
    '<badge className="surprise">x</badge>',
  ]) {
    assert.equal(canonicalDocument(source).valid,true);
    const output=html(source);
    assert.match(output,/rich-unknown/);
    assert.doesNotMatch(output,/class="rich-row|class="rich-box|class="rich-badge"/);
  }
});

test("parsing many protected inline code spans stays bounded", { timeout: 15000 }, () => {
  const source=Array.from({length:500},(_,i)=>'`literal '+i+' <SH>NO</SH>`').join(" ");
  const start=performance.now();
  const doc=canonicalDocument(source);
  assert.equal(doc.valid,true);
  assert.equal(kinds(doc.nodes,"question").length,0);
  assert.ok(performance.now()-start<12000);
});
