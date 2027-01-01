// AOT loopback service and real packaged UI. Shell IPC and the remote viewport are synthetic.
import { strict as assert } from "node:assert";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { mkdtemp, rm } from "node:fs/promises";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { join, resolve } from "node:path";
import { createInterface } from "node:readline";

const { chromium, expect } = createRequire(new URL("../../../web/package.json", import.meta.url))(
  "@playwright/test",
);
const root = resolve(process.argv[2] || "stage");
const data = await mkdtemp(join(tmpdir(), "hb-ui-"));
const server = spawn(join(root, "server/linux-x64/harbor-browser-server"), [], {
  cwd: data,
  env: {
    PATH: process.env.PATH,
    HOME: data,
    HARBOR_APP_DATA_DIR: data,
    HARBOR_DEV_LISTEN_HTTP: "http://127.0.0.1:0",
  },
  stdio: ["ignore", "pipe", "inherit"],
});
const exited = once(server, "exit");
let browser;
try {
  const base = await new Promise((accept, reject) => {
    const timeout = setTimeout(() => reject(Error("Loopback startup timeout")), 15000);
    createInterface({ input: server.stdout }).on("line", (line) => {
      const address = line.match(/Now listening on: (http:\/\/127\.0\.0\.1:\d+)/)?.[1];
      if (address) {
        clearTimeout(timeout);
        accept(address);
      }
    });
    exited.then(() => {
      clearTimeout(timeout);
      reject(Error("Service stopped"));
    });
  });
  browser = await chromium.launch({
    executablePath: process.env.CHROME_EXECUTABLE_PATH || "/usr/bin/google-chrome",
  });
  const page = await browser.newPage({
    viewport: { width: 980, height: 710 },
    serviceWorkers: "block",
  });
  page.setDefaultTimeout(8000);
  const errors = [];
  const calls = [];
  const launches = [];
  let elevations = 0;
  let elevated = false;
  await page.exposeFunction("elevate", () => {
    elevations++;
    elevated = elevations > 1;
    return { elevated };
  });
  page.on("pageerror", (error) => errors.push(error.message));
  await page.exposeFunction("bridge", async ({ path, body, method = "GET" }) => {
    assert.ok(path === "/state" || path === "/engine" || path === "/sessions" || path === "/scout" || /^\/sessions\/ses_[a-f0-9]+$/.test(path));
    if (path === "/scout" && body) {
      assert.ok(["share", "allow", "open", "collect", "revoke", "forget"].includes(body.action));
      if (body.action === "allow") assert.equal(body.kind, "page");
      calls.push(body.action);
    }
    const started = performance.now();
    const response = await fetch(base + path, {
      method,
      headers: {
        "content-type": "application/json",
        "X-Harbor-Account-Id": "17",
        "X-Harbor-Username": "alice",
        "X-Harbor-Trace-Id": "scout-ui",
        "X-Harbor-Sudo-Active": elevated ? "1" : "0",
      },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const bodyText = await response.text();
    if (path === "/engine") elevated = false;
    if (path === "/scout" && body) {
      console.log("scout", body.action, body.kind ?? "-", response.status, Math.round(performance.now() - started), "ms");
    }
    if (path === "/sessions") launches.push([response.status, JSON.parse(bodyText).code]);
    else if (!response.ok) errors.push([path, response.status]);
    return {
      status: response.status,
      headers: { "content-type": "application/json" },
      bodyText,
    };
  });
  await page.route("**/*", (route) => {
    const url = new URL(route.request().url());
    if (url.origin === "http://shell.test" && url.pathname === "/")
      return route.fulfill({
        contentType: "text/html",
        body: "<style>body{margin:0}iframe{width:100%;height:100%;border:0}</style><body></body>",
      });
    if (
      url.origin !== "http://browser.test" ||
      !/^\/(index\.html|assets\/[\w.-]+)$/.test(url.pathname)
    )
      return route.abort();
    return route.fulfill({ path: join(root, "web", url.pathname) });
  });
  await page.routeWebSocket("**/*", (socket) => socket.onMessage(() => {}));
  await page.goto("http://shell.test/");
  await page.evaluate(() => {
    const context = {
      hostOrigin: location.origin,
      instanceId: "app",
      sessionId: "session",
      generation: 1,
      locale: "zh-CN",
      theme: "dark",
      timeZone: "UTC",
    };
    const frame = document.createElement("iframe");
    addEventListener("message", async ({ source, origin, data: m }) => {
      if (
        source !== frame.contentWindow ||
        origin !== "http://browser.test" ||
        m.kind !== "request"
      )
        return;
      let result = [];
      if (m.method === "sudo.requestElevation") result = await window.elevate();
      if (m.method === "ready") result = context;
      if (m.method === "appBackend.request") result = await window.bridge(m.params);
      if (m.method === "appBackend.createStreamTicket")
        result = { wsUrl: "ws://browser.test/stream", directUrl: "http://browser.test/stream" };
      if (m.method === "feedback.message") result = { buttonId: "confirm" };
      source.postMessage({ ...m, kind: "response", ok: true, result }, origin);
    });
    frame.src =
      "http://browser.test/index.html#desktop=" + encodeURIComponent(btoa(JSON.stringify(context)));
    document.body.appendChild(frame);
  });
  const f = page.frameLocator("iframe");
  const click = async (label) => {
    try {
      await f.getByRole("button", { name: label }).click();
    } catch (error) {
      console.log((await f.locator("body").ariaSnapshot()).slice(0, 1800), errors);
      throw error;
    }
  };
  const settings = f.getByRole("tab", { name: "会话仓与代理" });
  const engine = f.getByRole("combobox", { name: "新会话的浏览器引擎" });
  await settings.click();
  await expect(engine).toHaveValue("native");
  await engine.selectOption("selkies");
  await expect(engine).toBeEnabled();
  await expect(engine).toHaveValue("native");
  await engine.selectOption("selkies");
  await expect(engine).toBeEnabled();
  assert.equal(elevations, 2);
  await Promise.all([
    page.waitForEvent("framenavigated", (frame) => frame.url().startsWith("http://browser.test/")),
    page.locator("iframe").evaluate((frame) => { frame.src = frame.src; }),
  ]);
  await settings.click();
  await expect(engine).toHaveValue("selkies");
  await click("启动会话");
  await expect.poll(() => launches).toEqual([[503, "selkies_unavailable"]]);
  assert.equal(elevated, false);
  assert.equal(elevations, 2);
  await click("重新授权 Docker + Selkies");
  await expect(engine).toBeEnabled();
  assert.equal(elevations, 3);
  await f.getByRole("tab", { name: "探索舱" }).click();
  await click("主动分享");
  const text = f.locator(".scout textarea");
  await text.fill("<strong>只保留文字</strong>");
  await click("保存到本机");
  await expect(f.locator(".scout article pre")).toHaveText("<strong>只保留文字</strong>");
  await f.locator(".scout select").selectOption("link");
  await text.fill("https://public.test/selected");
  await click("保存到本机");
  await expect(f.locator(".scout article pre").first()).toHaveText("https://public.test/selected");
  await f.locator(".scout select").selectOption("image");
  const png = await page.screenshot({ clip: { x: 20, y: 20, width: 240, height: 160 } });
  await f
    .locator("input[type=file]")
    .setInputFiles({ name: "chosen.png", mimeType: "image/png", buffer: png });
  await expect(f.locator(".scout form img")).toHaveAttribute("src", /^data:image\/jpeg;base64,/);
  await click("保存到本机");
  await expect(f.locator(".scout article img")).toBeVisible();
  await Promise.all([
    page.waitForEvent("framenavigated", (frame) => frame.url().startsWith("http://browser.test/")),
    page.locator("iframe").evaluate((frame) => { frame.src = frame.src; }),
  ]);
  await f.getByRole("tab", { name: "探索舱" }).click();
  await click("主动分享");
  await expect(f.locator(".scout article img")).toBeVisible();
  await expect(f.locator(".scout article")).toHaveCount(3);
  await click("来源与复核");
  await f.locator(".scout input[type=url]").fill("https://public.test/selected");
  await f.locator(".scout select").selectOption("page");
  await click("授权 24 小时");
  await click("开启人工浏览");
  await click("返回探索舱");
  await click("交还并提取文字");
  await expect(f.locator(".scout article pre")).toHaveText("Harbor Isolated Workspace");
  await click("撤权并清除");
  await expect(f.locator(".scout article")).toHaveCount(0);
  await page.setViewportSize({ width: 760, height: 520 });
  await click("主动分享");
  await expect(f.locator(".scout article")).toHaveCount(3);
  const panel = f.locator(".scout");
  assert.ok(await panel.evaluate((node) => node.scrollWidth <= node.clientWidth));
  await f.getByRole("button", { name: "删除资料" }).first().click();
  await expect(f.locator(".scout article")).toHaveCount(2);
  await settings.click();
  await engine.selectOption("native");
  await expect(engine).toBeEnabled();
  await expect(engine).toHaveValue("native");
  assert.equal(elevations, 3);
  assert.deepEqual(calls, [
    "share",
    "share",
    "share",
    "allow",
    "open",
    "collect",
    "revoke",
    "forget",
  ]);
  assert.deepEqual(errors, []);
  console.log(
    "Scout UI passed — three explicit shares, manual session, verified return, revocation, narrow layout and deletion",
  );
} finally {
  await browser?.close();
  if (server.exitCode === null) server.kill("SIGTERM");
  await exited;
  await rm(data, { force: true, recursive: true });
}
