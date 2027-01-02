// Isolated Linux integration test. Use a disposable directory and the packaged native server.
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { existsSync, mkdtempSync, mkdirSync, rmSync } from "node:fs";
import { createServer, request } from "node:http";
import { createServer as unixServer } from "node:net";
import { tmpdir } from "node:os";
import { randomUUID } from "node:crypto";
import { join, resolve } from "node:path";
import { setTimeout as pause } from "node:timers/promises";

const dir = mkdtempSync(join(tmpdir(), "hv-"));
const socket = join(dir, "b.sock"),
  kernel = join(dir, "k.sock");
const sample =
  '<!doctype html><html><body><input id="note"><input id="password" type="password"><button id="go">OK</button><button id="swap" onmouseenter="this.replaceWith(this.cloneNode(true))">Change on hover</button><output id="result">Empty</output><img src="https://outside.invalid/blocked"><script>document.querySelector("#go").onclick=()=>{document.querySelector("#result").textContent=document.querySelector("#note").value;console.warn("sample");fetch("/write",{method:"POST"}).catch(()=>{})}</script></body></html>';
const site = createServer((req, res) => {
  if (req.url === "/_mistyberry/preview/bootstrap?ticket=test") {
    res.writeHead(204, { "Set-Cookie": "__mistyberry_preview=isolated; HttpOnly; Path=/" }).end();
    return;
  }
  assert.equal(req.headers.cookie, "__mistyberry_preview=isolated");
  assert.equal(req.method, "GET");
  if (req.url === "/") res.writeHead(200, { "Content-Type": "text/html" }).end(sample);
  else res.writeHead(404).end();
});
site.listen(0, "127.0.0.1");
await once(site, "listening");
const units = new Map();
const browserExits = [];
const sdk = createServer(async (req, res) => {
  assert.equal(req.headers.authorization, "Bearer fixture");
  let text = "";
  for await (const part of req) text += part;
  const data = JSON.parse(text || "{}");
  const path = req.url.slice("/sdk/v1".length);
  const send = (value) =>
    res.writeHead(200, { "Content-Type": "application/json" }).end(JSON.stringify(value));
  if (path === "/workspaces")
    return send({
      items: [
        {
          id: "w",
          name: "sandbox",
          rootPath: dir,
          ownerAccountId: "1",
          createdAtMs: 1,
          updatedAtMs: 1,
        },
      ],
    });
  if (path === "/audit") return send({});
  if (path === "/preview/tickets") {
    assert.equal(data.port, 5173);
    return send({
      port: 5173,
      ticket: "test",
      previewOrigin: "http://127.0.0.1:" + site.address().port,
      bootstrapUrl: "",
      expiresInSeconds: 60,
    });
  }
  const unitId = data.unitId ?? path.split("/").at(-1);
  const bridgeHostPath = join(dir, unitId);
  const reply = {
    unitId,
    bridgeHostPath,
    sandboxMountPath: "/sandbox",
    readOnlyMountPath: "/sandbox-ro",
  };
  if (path.endsWith("/prepare-bridge")) {
    assert.match(unitId, /^[0-9a-f]{24}$/);
    mkdirSync(bridgeHostPath);
    return send(reply);
  }
  if (path.endsWith("/start")) {
    assert.equal(data.privateNetwork, true);
    assert.equal(data.arguments.at(-1), "about:blank");
    assert.equal(existsSync(join(bridgeHostPath, "egress-proxy.sock")), false);
    const chrome = spawn(
      process.env.CHROME_BIN || "/usr/bin/google-chrome",
      [
        "--headless",
        "--remote-debugging-pipe",
        "--no-first-run",
        "--disable-dev-shm-usage",
        "--disable-background-networking",
        "--disable-gpu",
        "--proxy-server=http://127.0.0.1:1",
        "--user-data-dir=" + join(bridgeHostPath, "profile"),
        "about:blank",
      ],
      { stdio: ["ignore", "ignore", "inherit", "pipe", "pipe"] },
    );
    // Chrome may still be flushing its profile after the unit has been removed.
    browserExits.push(once(chrome, "exit"));
    const bridge = unixServer((socket) => {
      socket.on("error", () => {});
      chrome.stdio[3].on("error", () => {});
      chrome.stdio[4].pipe(socket).pipe(chrome.stdio[3]);
    }).listen(join(bridgeHostPath, "cdp.sock"));
    units.set(unitId, { bridge, chrome });
    return send({ ...reply, systemdUnitName: "fixture", status: "running" });
  }
  if (req.method === "DELETE" && units.has(unitId)) {
    const { bridge, chrome } = units.get(unitId);
    bridge.close();
    chrome.kill();
    units.delete(unitId);
    return send({});
  }
  res.writeHead(404).end();
});
sdk.listen(kernel);
await once(sdk, "listening");
const server = spawn(resolve(process.argv[2]), [], {
  cwd: dir,
  stdio: "inherit",
  env: {
    ...process.env,
    MISTYBERRY_APP_SOCKET: socket,
    MISTYBERRY_APP_DATA_DIR: dir,
    MISTYBERRY_KERNEL_SDK_SOCKET: kernel,
    MISTYBERRY_APP_INSTANCE_TOKEN: "fixture",
  },
});
async function post(action, plan, status = 200, account = "1") {
  const out = request({
    socketPath: socket,
    path: "/dev-verify/" + action,
    method: "POST",
    headers: {
      "X-MistyBerry-Account-Id": account,
      "X-MistyBerry-Trace-Id": "preview",
      "Content-Type": "application/json",
    },
  });
  const received = once(out, "response");
  out.end(JSON.stringify(plan));
  const [res] = await received;
  let text = "";
  for await (const data of res) text += data;
  assert.equal(res.statusCode, status, text.slice(0, 256));
  assert.equal(units.size, 0);
  return JSON.parse(text);
}
const page = { workspaceId: "w", port: 5173, path: "/", screenshot: true, steps: [] };
async function run(steps, status = 200, extra = {}) {
  const plan = { ...page, steps, ...extra };
  const review = await post("review", plan, status);
  if (status !== 200) return review;
  assert.ok(review.expires > Date.now());
  const approved = { ...plan, runId: review.runId };
  const report = await post("run", approved);
  await post("run", approved, 409);
  return report;
}
try {
  for (let i = 0; i < 160 && !existsSync(socket); i++) await pause(50);
  await post("run", { ...page, runId: randomUUID().replaceAll("-", "") }, 409);
  const old = await post("review", page);
  const current = await post("review", page);
  const approved = { ...page, runId: current.runId };
  await post("review", approved, 400);
  await post("run", { ...approved, runId: old.runId }, 409);
  await post("run", approved, 409, "2");
  await post("run", { ...approved, port: 5174 }, 409);
  await post("run", { ...approved, path: "/other" }, 409);
  await post("run", { ...approved, sessionId: "different" }, 409);
  await post("run", { ...approved, screenshot: false }, 409);
  await post("run", { ...approved, steps: [{ kind: "click", target: "#go" }] }, 409);
  await run([], 404, { workspaceId: "unknown" });
  await run([], 400, { path: "//other" });
  await run([{ kind: "click", target: "body *" }], 400);
  const result = await run([
    { kind: "visible", target: "#note" },
    { kind: "fill", target: "#note", value: "Hello" },
    { kind: "click", target: "#go" },
    { kind: "expect", target: "#result", value: "Hello" },
  ]);
  assert.equal(result.code, "ok", JSON.stringify({ ...result, before: null, after: null }));
  assert.equal(result.results.length, 4);
  assert.match(result.before, /^\/9j\//);
  assert.match(result.after, /^\/9j\//);
  assert.notEqual(result.before, result.after);
  assert.ok(result.network.blocked >= 2);
  assert.equal(result.console.warnings, 1);
  const failed = await run(
    [
      { kind: "expect", target: "#result", value: "Empty" },
      { kind: "fill", target: "#password", value: "refused" },
      { kind: "click", target: "#go" },
    ],
    200,
    { screenshot: false },
  );
  assert.equal(failed.code, "restricted");
  assert.equal(failed.results.length, 2);
  assert.equal(failed.after, null);
  assert.equal(
    (await run([{ kind: "expect", target: "#result", value: "not there" }])).code,
    "mismatch",
  );
  assert.equal((await run([{ kind: "click", target: "#swap" }])).code, "changed");
  console.log(
    "Development page verified with real Chrome, isolated profiles, screenshots, assertions and denied requests",
  );
} finally {
  for (const { bridge, chrome } of units.values()) {
    bridge.close();
    chrome.kill();
  }
  if (server.exitCode === null) {
    server.kill();
    await once(server, "exit");
  }
  sdk.close();
  site.close();
  await Promise.all(browserExits);
  rmSync(dir, { recursive: true, force: true, maxRetries: 5 });
}
