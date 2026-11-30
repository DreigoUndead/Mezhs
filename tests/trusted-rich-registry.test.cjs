"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const { spawnSync } = require("node:child_process");
const { test } = require("node:test");

const root = path.resolve(__dirname, "..");
const directory = path.join(root, "src/Mezhs.Web.Lib/src/rich-elements");
const generator = path.join(root, "src/Mezhs.Web.Lib/scripts/generate-rich-registry.cjs");
const manifest = path.join(directory, "Registry.generated.ts");

function runGenerator(...args) {
  const run = spawnSync(process.execPath, [generator, ...args], {
    cwd: root, encoding: "utf8",
  });
  assert.equal(run.status, 0, `${run.stdout}\n${run.stderr}`);
}

test("a new trusted TSX control is discovered without editing the renderer or import map", () => {
  const probe = path.join(directory, "RegistryDiscoveryProbe.tsx");
  assert.equal(fs.existsSync(probe), false, "reserved temporary probe name must be unused");
  const before = fs.readFileSync(manifest, "utf8");
  try {
    fs.writeFileSync(probe, [
      'import { elementControl } from "./Registration";',
      'export const richControl = elementControl("registry-discovery-probe", () => null);',
      "",
    ].join("\n"), "utf8");
    runGenerator();
    const generated = fs.readFileSync(manifest, "utf8");
    assert.match(generated, /from "\.\/RegistryDiscoveryProbe"/);
    assert.equal((generated.match(/import \{ richControl as control\d+ \}/g) || []).length,
      (before.match(/import \{ richControl as control\d+ \}/g) || []).length + 1);
    assert.notEqual(generated, before);
    runGenerator("--check");
  } finally {
    fs.rmSync(probe, { force: true });
    runGenerator();
    assert.equal(fs.readFileSync(manifest, "utf8"), before,
      "temporary discovery test must leave the committed registry unchanged");
  }
});
