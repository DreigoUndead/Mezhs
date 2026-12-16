const { spawn } = require("node:child_process");
const { randomUUID } = require("node:crypto");
const fs = require("node:fs");
const path = require("node:path");
const readline = require("node:readline");

function resolveLogHostLaunch(serviceDir, configPath) {
  const explicit = process.env.ELECTRONHTTP_LOG_HOST;
  const candidates = [];
  if (explicit) candidates.push(path.resolve(explicit));
  candidates.push(
    path.join(serviceDir, "LogHost", "bin", "Release", "net10.0", "Mezhs.Http.Electron.LogHost.exe"),
    path.join(serviceDir, "LogHost", "bin", "Debug", "net10.0", "Mezhs.Http.Electron.LogHost.exe"),
    path.join(serviceDir, "LogHost", "bin", "Release", "net10.0", "Mezhs.Http.Electron.LogHost.dll"),
    path.join(serviceDir, "LogHost", "bin", "Debug", "net10.0", "Mezhs.Http.Electron.LogHost.dll")
  );

  for (const candidate of candidates) {
    if (!fs.existsSync(candidate)) continue;
    const args = [];
    if (candidate.endsWith(".dll")) {
      args.push(candidate);
      if (configPath) args.push("--config", configPath);
      return { command: "dotnet", args };
    }
    if (configPath) args.push("--config", configPath);
    return { command: candidate, args };
  }

  throw new Error("Mezhs.Http.Electron.LogHost executable was not found.");
}

function createLogBridge(serviceDir, config) {
  let child = null;
  let rl = null;
  let closed = false;
  const pending = new Map();

  function failAll(reason) {
    for (const [, entry] of pending) {
      entry.reject(new Error(reason));
    }
    pending.clear();
  }

  function ensureStarted() {
    if (closed) {
      throw new Error("SQLite log bridge is closed.");
    }
    if (child && !child.killed && child.exitCode === null) {
      return;
    }

    const launch = resolveLogHostLaunch(serviceDir, config.configPath);
    const env = { ...process.env };
    if (config.configPath) {
      env.ELECTRONHTTP_CONFIG = config.configPath;
    }

    child = spawn(launch.command, launch.args, {
      cwd: config.baseDir,
      env,
      stdio: ["pipe", "pipe", "pipe"],
      windowsHide: true
    });

    rl = readline.createInterface({ input: child.stdout, crlfDelay: Infinity });
    rl.on("line", (line) => {
      if (!line.trim()) return;
      let ack;
      try {
        ack = JSON.parse(line);
      } catch {
        return;
      }
      const entry = pending.get(ack.reqId);
      if (!entry) return;
      pending.delete(ack.reqId);
      if (ack.ok) {
        entry.resolve();
      } else {
        entry.reject(new Error(ack.error || "SQLite log operation failed."));
      }
    });

    child.on("exit", (code, signal) => {
      const msg = `LogHost exited unexpectedly (code=${code}, signal=${signal}).`;
      child = null;
      rl?.close();
      rl = null;
      failAll(msg);
    });

    child.on("error", (err) => {
      const msg = `LogHost process error: ${err.message}`;
      child = null;
      rl?.close();
      rl = null;
      failAll(msg);
    });
  }

  function send(cmd, payloadName, payload) {
    if (process.env.ELECTRONHTTP_TEST_FAIL_SQL === "1" && cmd === "begin") {
      return Promise.reject(new Error("Simulated pre-dispatch SQLite logging failure."));
    }
    if (process.env.ELECTRONHTTP_TEST_FAIL_SQL_COMPLETE === "1" && cmd === "complete") {
      return Promise.reject(new Error("Simulated post-response SQLite logging failure."));
    }

    try {
      ensureStarted();
    } catch (err) {
      return Promise.reject(err);
    }

    const reqId = randomUUID();
    const envelope = { reqId, cmd };
    if (payloadName && payload !== undefined) {
      envelope[payloadName] = payload;
    }

    const line = JSON.stringify(envelope) + "\n";
    return new Promise((resolve, reject) => {
      pending.set(reqId, { resolve, reject });
      try {
        child.stdin.write(line, "utf8", (err) => {
          if (err && pending.has(reqId)) {
            pending.delete(reqId);
            reject(err);
          }
        });
      } catch (err) {
        pending.delete(reqId);
        reject(err);
      }
    });
  }

  async function close() {
    if (closed) return;
    closed = true;
    const proc = child;
    if (!proc || proc.exitCode !== null) return;
    try {
      const reqId = randomUUID();
      await new Promise((resolve) => {
        const timer = setTimeout(resolve, 1500);
        pending.set(reqId, {
          resolve: () => { clearTimeout(timer); resolve(); },
          reject: () => { clearTimeout(timer); resolve(); }
        });
        proc.stdin.write(JSON.stringify({ reqId, cmd: "quit" }) + "\n", "utf8");
      });
      if (proc.exitCode === null) {
        await new Promise((resolve) => {
          const timer = setTimeout(resolve, 1500);
          proc.once("exit", () => { clearTimeout(timer); resolve(); });
        });
      }
    } catch {
      // ignore shutdown race
    }
    if (proc && proc.exitCode === null) {
      try { proc.kill(); } catch { }
    }
  }

  return {
    ping: () => send("ping"),
    begin: (record) => send("begin", "begin", record),
    headers: (record) => send("headers", "headers", record),
    complete: (record) => send("complete", "complete", record),
    close
  };
}

module.exports = { createLogBridge };
