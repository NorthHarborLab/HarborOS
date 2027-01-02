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
const server = spawn(join(root, "server/linux-x64/mistyberry-browser-server"), [], {
  cwd: data,
  env: {
    PATH: process.env.PATH,
    HOME: data,
    MISTYBERRY_APP_DATA_DIR: data,
    MISTYBERRY_DEV_LISTEN_HTTP: "http://127.0.0.1:0",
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
  const retryRequests = [];
  const prompts = [];
  const picked = [];
  const pickerPath = "/sessions/ses_abc0/picker/" + "a".repeat(32);
  let desktop;
  let emitSession;
  let simulate = "";
  let buildPrompts = 0;
  let builds = 0;
  await page.exposeFunction("answerDialog", (params) => {
    if (JSON.stringify(params).includes("构建并授权")) {
      buildPrompts++;
      return { buttonId: buildPrompts === 1 ? "cancel" : "build" };
    }
    if (JSON.stringify(params).includes("一键授权并重试")) {
      prompts.push(params);
      return { buttonId: prompts.length === 1 ? "cancel" : "confirm" };
    }
    return { buttonId: "confirm" };
  });
  let elevations = 0;
  let elevated = false;
  await page.exposeFunction("elevate", () => {
    elevations++;
    elevated = elevations > 1;
    return { elevated };
  });
  page.on("pageerror", (error) => errors.push(error.message));
  await page.exposeFunction("bridge", async ({ path, body, method = "GET" }) => {
    if (simulate === "toolbar") {
      const sessions = ["工作会话", "匿名会话"].map((profileName, i) => ({
        id: "ses_abc" + i, profileName, profileId: "profile_" + i, engine: i ? "native" : "selkies",
        tabs: [{id: "tab1", title: "远行 · 多洛米蒂", url: "https://yuanxing.example/journal/dolomites", active: true}],
        viewportWidth: 1487, viewportHeight: 1058,
      }));
      desktop = sessions[0];
      const reply = data => ({status:200,headers:{"content-type":"application/json"},bodyText:JSON.stringify(data)});
      if (path === "/sessions/ses_abc0/diagnostics") {
        return reply({
          network: {route:"host", rule:"public", connected:19, connectMs:7, systemDns:20,
            fallbackDns:2, literals:1, dnsErrors:1, blocked:0, timeouts:1, connectErrors:0},
          resources:{usageBytes:3840*1048576,limitBytes:4096*1048576,throttled:6},
          desktop:{cpuMilli:4000,shmMiB:1024},
        });
      }
      if (path.startsWith(pickerPath + "/")) {
        assert.equal(method, "POST");
        picked.push([path.slice(pickerPath.length), typeof body === "string" ? JSON.parse(body) : body]);
        if(path.endsWith("/finish")){
          emitSession(desktop);
          return reply(desktop);
        }
        return reply({sandboxPath:"chosen-"+picked.length});
      }
      if(path==="/sessions/ses_abc0/intranet") {
        return reply({...desktop,intranetAllowed:method==="POST"});
      }
      assert.ok(["/state", "/bookmarks", "/sessions/ses_abc0/downloads", "/sessions/ses_abc1/downloads"].includes(path));
      return {
        status: 200,
        headers: { "content-type": "application/json" },
        bodyText: JSON.stringify(path === "/state" ? { sessions, engine: "selkies" } : path === "/bookmarks" ? [] : { items: [] }),
      };
    }
    if (path === "/engine/image") {
      assert.equal(method, "GET");
      return {
        status: 200,
        headers: { "content-type": "application/json" },
        bodyText: JSON.stringify({ image: "mistyberry-browser-selkies:0.2.5", ready: simulate !== "selkies_image_missing" }),
      };
    }
    if (path === "/engine/build") {
      assert.equal(method, "POST");
      assert.equal(body.engine, "selkies");
      assert.equal(body.desktop.cpuMilli, 4000);
      assert.ok(elevated);
      builds++;
      elevated = false;
      return { status: 200, headers: { "content-type": "application/json" }, bodyText: '{"engine":"selkies"}' };
    }
    assert.ok(path === "/profiles/personal" || path === "/state" || path === "/engine" || path === "/sessions" || path === "/scout" || /^\/sessions\/ses_[a-f0-9]+$/.test(path));
    if (path === "/scout" && body) {
      assert.ok(["share", "allow", "open", "collect", "revoke", "forget"].includes(body.action));
      if (body.action === "allow") assert.equal(body.kind, "page");
      calls.push(body.action);
    }
    if (path === "/sessions" && simulate) {
      retryRequests.push(body);
      return {
        status: simulate === "selkies_approval_required" ? 409 : 503,
        headers: { "content-type": "application/json" },
        bodyText: JSON.stringify({ code: simulate, message: "test" }),
      };
    }
    const started = performance.now();
    const response = await fetch(base + path, {
      method,
      headers: {
        "content-type": "application/json",
        "X-MistyBerry-Account-Id": "17",
        "X-MistyBerry-Username": "alice",
        "X-MistyBerry-Trace-Id": "scout-ui",
        "X-MistyBerry-Sudo-Active": elevated ? "1" : "0",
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
  await page.routeWebSocket("**/*", (socket) => {
    emitSession = session => socket.send(JSON.stringify({type:"session",session}));
    socket.onMessage(() => {});
  });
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
      if (m.method === "dialogs.openFiles") result = [{grantToken:"file-1"},{grantToken:"file-2"}];
      if (m.method === "appBackend.request") result = await window.bridge(m.params);
      if (m.method === "appBackend.createStreamTicket")
        result = { wsUrl: "ws://browser.test/stream", directUrl: "http://browser.test/stream" };
      if (m.method === "feedback.message") result = await window.answerDialog(m.params);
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
  const navigate = async (name) => {
    const tab = f.locator(".browser-manager").getByRole("tab", { name });
    if (await f.locator(".browser-bar").isVisible()) await click("展开管理窗口");
    await tab.click();
  };
  const engine = f.getByRole("combobox", { name: "新会话的浏览器引擎" });
  const launcher = f.locator(".browser-launcher");
  await expect(launcher).toBeVisible();
  const profileSelector = launcher.locator(".launch-fields select");
  await expect(profileSelector).toHaveValue("@personal");
  await profileSelector.selectOption("");
  await expect(launcher.locator(".launch-note")).toContainText("匿名会话");
  await click("主脑协作");
  await expect(profileSelector).toHaveValue("");
  await click("个人浏览");
  await expect(profileSelector).toHaveValue("@personal");
  const rail = f.locator(".browser-manager .mistyberry-sidebar-layout__rail");
  for (const width of [320, 480, 760]) {
    await page.setViewportSize({width, height:520});
    await expect(rail).toHaveCSS("width", width < 640 ? "52px" : "204px");
    await expect.poll(() => launcher.evaluate(node => node.scrollWidth <= node.clientWidth)).toBe(true);
    if (process.env.MISTYBERRY_BROWSER_QA_DIR) {
      await page.screenshot({path: join(process.env.MISTYBERRY_BROWSER_QA_DIR, "manager-" + width + ".png")});
    }
  }
  await page.setViewportSize({width: 320, height: 520});
  await click("展开侧栏");
  await expect(rail).toHaveCSS("width", "204px");
  await navigate("探索舱");
  await expect(rail).toHaveCSS("width", "52px");
  await expect(f.locator(".scout input[type=url]")).toBeVisible();
  await expect.poll(() => f.locator(".scout").evaluate(node => node.scrollWidth <= node.clientWidth)).toBe(true);
  await page.setViewportSize({width: 1040, height:730});
  await expect(rail).toHaveCSS("width", "204px");
  await navigate("浏览器");
  const connect = f.locator(".connect-box");
  await connect.locator("summary").click();
  await expect(connect.getByRole("link")).toHaveAttribute("href","./mistyberry-connect.zip");
  await expect(connect.locator('input[type="password"]')).toBeVisible();
  if (process.env.MISTYBERRY_BROWSER_QA_DIR)
    await connect.screenshot({path:join(process.env.MISTYBERRY_BROWSER_QA_DIR,"connect.png")});
  await connect.locator("summary").click();
  await f.locator(".launch-settings summary").click();
  await expect(engine).toHaveValue("native");
  await engine.selectOption("selkies");
  await expect(engine).toBeEnabled();
  await expect(engine).toHaveValue("native");
  await engine.selectOption("selkies");
  await expect(engine).toBeEnabled();
  assert.equal(elevations, 2);
  await Promise.all([
    page.waitForEvent("framenavigated", (frame) => frame.url().startsWith("http://browser.test/")),
    page.locator("iframe").evaluate((frame) => { const url = new URL(frame.src);
      url.searchParams.set("reload", String(Date.now()));
      frame.src = url.href; }),
  ]);
  await navigate("浏览器");
  await f.locator(".launch-settings summary").click();
  await expect(engine).toHaveValue("selkies");
  const settings = f.locator(".desktop-limits");
  await expect(settings).toBeVisible();
  const extensions = settings.getByRole("checkbox", {name:/其他 Chrome 扩展/});
  await expect(extensions).not.toBeChecked();
  await extensions.check();
  await expect(settings.getByText(/应用商店安装多个扩展/)).toBeVisible();
  await settings.getByRole("button", {name:"取消"}).click();
  await expect(extensions).not.toBeChecked();
  await expect(settings.getByRole("combobox", {name:"时区"})).toHaveValue("UTC");
  if (process.env.MISTYBERRY_BROWSER_QA_DIR)
    await f.locator(".security-card").screenshot({path:join(process.env.MISTYBERRY_BROWSER_QA_DIR,"settings.png")});
  await settings.getByRole("combobox", {name:"共享内存"}).selectOption("2048");
  await settings.getByRole("combobox", {name:"内存", exact:true}).selectOption("2048");
  await expect(settings.getByRole("combobox", {name:"共享内存"})).toHaveValue("1024");
  await settings.getByRole("button", {name:"取消"}).click();
  await expect(settings.getByRole("combobox", {name:"内存", exact:true})).toHaveValue("4096");
  await click("启动会话");
  await expect.poll(() => launches).toEqual([[503, "selkies_unavailable"]]);
  assert.equal(elevated, false);
  assert.equal(elevations, 2);
  simulate = "selkies_image_missing";
  await click("启动会话");
  await expect.poll(() => retryRequests.length).toBe(1);
  await expect.poll(() => buildPrompts).toBe(1);
  assert.equal(builds, 0);
  simulate = "selkies_approval_required";
  await click("启动会话");
  await expect.poll(() => prompts.length).toBe(1);
  assert.equal(elevations, 2);
  assert.equal(retryRequests.length, 2);
  await click("启动会话");
  await expect.poll(() => retryRequests.length).toBe(4);
  assert.deepEqual(retryRequests[2], retryRequests[3]);
  assert.equal(elevations, 3);
  assert.equal(elevated, false);
  simulate = "";
  await click("重新授权 Docker + Selkies");
  await expect(engine).toBeEnabled();
  assert.equal(elevations, 4);
  await navigate("探索舱");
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
    page.locator("iframe").evaluate((frame) => { const url = new URL(frame.src);
      url.searchParams.set("reload", String(Date.now()));
      frame.src = url.href; }),
  ]);
  await navigate("探索舱");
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
  await expect(f.locator(".scout article pre")).toHaveText("MistyBerry Isolated Workspace");
  await click("撤权并清除");
  await expect(f.locator(".scout article")).toHaveCount(0);
  await page.setViewportSize({ width: 760, height: 520 });
  await click("主动分享");
  await expect(f.locator(".scout article")).toHaveCount(3);
  const panel = f.locator(".scout");
  assert.ok(await panel.evaluate((node) => node.scrollWidth <= node.clientWidth));
  await f.getByRole("button", { name: "删除资料" }).first().click();
  await expect(f.locator(".scout article")).toHaveCount(2);
  await navigate("浏览器");
  await f.locator(".launch-settings summary").click();
  await engine.selectOption("native");
  await expect(engine).toBeEnabled();
  await expect(engine).toHaveValue("native");
  assert.equal(elevations, 4);
  simulate = "selkies_image_missing";
  await f.getByRole("button", { name: "检查容器镜像" }).click();
  await f.getByRole("button", { name: "构建并授权" }).click();
  await expect(engine).toHaveValue("selkies");
  await expect(f.getByText(/镜像已就绪/)).toBeVisible();
  assert.equal(buildPrompts, 2);
  assert.equal(builds, 1);
  assert.equal(elevations, 5);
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
  assert.equal(prompts.length, 2);
  assert.equal(retryRequests.length, 4);
  simulate = "toolbar";
  const reloadApp = async () => {
    await Promise.all([
      page.waitForEvent("framenavigated", (frame) => frame.url().startsWith("http://browser.test/")),
      page.locator("iframe").evaluate((frame) => { const url = new URL(frame.src);
      url.searchParams.set("reload", String(Date.now()));
      frame.src = url.href; }),
    ]);
    await f.getByRole("button", { name: "继续浏览", exact: true }).first().click();
    await expect(f.locator(".viewport-stage")).toBeVisible().catch(async error => {console.log(errors, await f.locator("body").ariaSnapshot()); throw error;});
  };
  await page.setViewportSize({ width: 1487, height: 1058 });
  await reloadApp();
  const bar = f.locator(".browser-bar");
  const stage = f.locator(".viewport-stage");
  const full = {x: 0, y: 0, width: 1487, height: 1058};
  await expect.poll(() => stage.boundingBox()).toEqual(full);
  await page.mouse.move(50, 400);
  await expect(bar).toHaveCSS("opacity", "0");
  await page.mouse.move(50, 1);
  await expect(bar).toHaveCSS("opacity", "1");
  await expect(bar.getByRole("button",{name:"复制当前网址"})).toBeVisible();
  await expect(bar.getByRole("button",{name:"内网访问授权"})).toBeVisible();
  if (process.env.MISTYBERRY_BROWSER_QA_DIR) {
    await page.screenshot({ path: join(process.env.MISTYBERRY_BROWSER_QA_DIR, "browser.png") });
    await bar.screenshot({ path: join(process.env.MISTYBERRY_BROWSER_QA_DIR, "toolbar.png") });
  }
  await click("固定菜单栏");
  await page.mouse.move(70, 300);
  await reloadApp();
  await expect(f.getByRole("button", { name: "取消固定，自动隐藏" })).toHaveAttribute("aria-pressed", "true");
  await expect.poll(() => stage.boundingBox()).toEqual(full);
  const grip = await f.locator(".bar-handle").boundingBox();
  await page.mouse.move(grip.x + 10, grip.y + 10);
  await page.mouse.down();
  await page.mouse.move(90, grip.y + 10);
  await page.mouse.up();
  await expect.poll(async () => (await bar.boundingBox()).x).toBeLessThan(110);
  await click("取消固定，自动隐藏");
  await expect(f.getByRole("button", {name:"更多工具",exact:true})).toHaveCount(0);
  await click("收起菜单栏并自动隐藏");
  await expect(bar).toHaveCSS("opacity", "0");
  await page.mouse.move(120, 2);
  await expect(bar).toHaveCSS("opacity", "1");
  await click("固定菜单栏");
  await click("实时性能");
  await expect(f.locator(".stream-metrics")).toBeVisible();
  await expect(f.locator(".session-diagnostics")).toContainText("宿主机分流");
  await expect(f.locator(".session-diagnostics")).toContainText("85%");
  await click("刷新会话快照");
  if (process.env.MISTYBERRY_BROWSER_QA_DIR)
    await f.locator(".stream-metrics").screenshot({path:join(process.env.MISTYBERRY_BROWSER_QA_DIR,"diagnostics.png")});
  await click("实时性能");
  await click("内网访问授权");
  await expect(bar.getByRole("button",{name:"撤销内网访问"})).toHaveAttribute("aria-pressed","true");
  await click("撤销内网访问");
  await expect(bar.getByRole("button",{name:"内网访问授权"})).toHaveAttribute("aria-pressed","false");
  emitSession({...desktop,pickerId:"a".repeat(32),pickerMultiple:true});
  const chooser = f.getByRole("dialog").filter({hasText:"选择上传文件"});
  await chooser.getByRole("button",{name:"MistyBerry 文件"}).click();
  await expect.poll(()=>picked.length).toBe(3);
  assert.deepEqual(picked,[
    ["/grant",{fileGrantToken:"file-1"}],
    ["/grant",{fileGrantToken:"file-2"}],
    ["/finish",{keys:["chosen-1","chosen-2"]}],
  ]);
  await expect(chooser).toBeHidden();
  await expect(bar.getByRole("button",{name:"取消固定，自动隐藏"})).toBeVisible();
  for (const width of [760, 480, 320]) {
    await page.setViewportSize({ width, height: 480 });
    await expect.poll(() => stage.boundingBox()).toEqual({x: 0, y: 0, width, height: 480});
    assert.ok(await bar.evaluate(el => el.scrollWidth <= el.clientWidth && el.getBoundingClientRect().right <= innerWidth));
  }
  await page.setViewportSize({ width: 980, height: 710 });
  await navigate("浏览器");
  await f.locator(".session-row").filter({hasText:"匿名会话"}).getByRole("button",{name:"继续浏览"}).click();
  await expect(f.getByRole("tablist")).toBeVisible();
  await expect(f.getByRole("textbox", {name: "网址地址栏"})).toBeVisible();
  await expect.poll(() => stage.boundingBox()).toEqual({x:0,y:0,width:980,height:710});
  await navigate("书签收藏");
  await expect(f.getByRole("tab",{name:"内网访问授权"})).toHaveCount(0);
  await navigate("下载检疫区");
  await click("返回浏览器");
  await expect(f.getByRole("tablist")).toBeVisible();
  await page.setViewportSize({width: 760, height: 520});
  const urlField = f.getByRole("textbox", { name:"网址地址栏" });
  assert.ok((await urlField.boundingBox()).width >= 90);
  await urlField.focus();
  await page.mouse.move(100,300);
  await expect(urlField).toBeFocused();
  if (process.env.MISTYBERRY_BROWSER_QA_DIR) {
    await bar.screenshot({ path: join(process.env.MISTYBERRY_BROWSER_QA_DIR, "native.png") });
  }
  console.log("Toolbar passed — full viewport, edge reveal, pin, drag, collapse, performance, menu and engine switch");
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
