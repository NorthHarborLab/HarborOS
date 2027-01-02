import { once } from "node:events";
import { readFileSync } from "node:fs";
import { createServer } from "node:http";
import { join } from "node:path";
import { test, expect } from "@playwright/test";
import { installSession, json, primary } from "./helpers/session";
import { directCall } from "./helpers/sdk";

// Exercise a packaged independent app in the real Shell. Only the kernel and remote stream are mocked.
const stage = process.env.MISTYBERRY_BROWSER_STAGE;
test.skip(!stage, "Set MISTYBERRY_BROWSER_STAGE to a built MistyBerry Browser package directory");
// Chromium sends downloads outside page.route. Serve the signed package on a separate origin.
const assets = createServer();
let origin: string;
test.beforeAll(async () => {
  const { id, version } = JSON.parse(readFileSync(join(stage!, "manifest.json"), "utf8"));
  const prefix = `/packages/${id}/${version}/`;
  assets.on("request", (request, response) => {
    const path = new URL(request.url!, origin).pathname;
    const file = path.slice(prefix.length);
    if (
      !path.startsWith(prefix) ||
      !/^(index\.html|mistyberry-connect\.zip|assets\/[\w.-]+)$/.test(file)
    )
      return response.writeHead(404).end();
    try {
      const data = readFileSync(join(stage!, "web", file));
      const mime = file.endsWith(".html")
        ? "text/html"
        : file.endsWith(".js")
          ? "text/javascript"
          : file.endsWith(".css")
            ? "text/css"
            : "application/octet-stream";
      response
        .writeHead(200, {
          "Content-Type": mime,
          "Cross-Origin-Resource-Policy": "cross-origin",
          "Cross-Origin-Embedder-Policy": "require-corp",
        })
        .end(data);
    } catch {
      response.writeHead(404).end();
    }
  });
  assets.listen(0, "127.0.0.1");
  await once(assets, "listening");
  const address = assets.address();
  if (!address || typeof address === "string") throw new Error("Missing package port");
  origin = `http://127.0.0.1:${address.port}`;
});
test.afterAll(() => {
  assets.close();
});
for (const engine of ["selkies", "native"]) {
  test(`Browser manager, floating controls and retained ${engine} sessions`, async ({ page }) => {
    const manifest = JSON.parse(readFileSync(join(stage!, "manifest.json"), "utf8"));
    const { id, version, name, defaultSize, minSize } = manifest;
    const entry = `/packages/${id}/${version}/`;
    const app = {
      id,
      name,
      version,
      defaultSize,
      minSize,
      packageName: "@mistyberry/mistyberry-browser",
      menuId: "test.browser",
      description: name,
      protocolVersion: 1,
      icon: "Globe",
      permissions: [],
      mbpkgBackend: true,
      entryUrl: origin + entry + "index.html",
    };
    const errors: string[] = [];
    page.setDefaultTimeout(7500);
    page.on("pageerror", (error) => errors.push(error.message));
    await page.emulateMedia({ reducedMotion: "reduce" });
    const key = "desktop-preferences:v1";
    const preferences = {
      themeMode: engine === "selkies" ? "dark" : "light",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: [],
      version: 1,
    };
    await installSession(page, primary, {
      rows: new Map([
        [
          "__desktop__\u0000" + key,
          { appId: "__desktop__", key, value: preferences, revision: 1, expiresAt: null },
        ],
      ]),
      updatedAt: null,
    });
    await page.route("**/api/auth/me", (route) => json(route, { ...primary, allowedAppIds: [id] }));
    const config = JSON.parse(
      readFileSync(new URL("../apps/shell/public/desktop-config.json", import.meta.url), "utf8"),
    );
    await page.route("**/desktop-config.json", (route) =>
      json(route, { ...config, allowedAppOrigins: [...config.allowedAppOrigins, origin] }),
    );
    for (const url of ["**/api/desktop/catalog**", "**/api/identity/auth/desktop-catalog**"])
      await page.route(url, (route) => route.fulfill({ json: { apps: [app] } }));
    const session = {
      id: "ses_abc0",
      mode: "personal",
      profileId: "p_abc0",
      profileName: "工作会话",
      engine,
      tabs: [{ id: "tab1", title: "示例页面", url: "https://example.org", active: true }],
    };
    let synced = 0;
    const choices: unknown[] = [];
    const picker = "/sessions/ses_abc0/picker/" + "a".repeat(32);
    const opened: {
      profileId: string;
      viewportWidth: number;
      viewportHeight: number;
      initialUrl?: string;
      mode: string;
    }[] = [];
    let running = false,
      ended = 0,
      navigated = "";
    await page.route("**/api/apps/mistyberry-browser/**", (route) => {
      const req = route.request();
      const path = new URL(req.url()).pathname.split("/mistyberry-browser")[1];
      switch (path) {
        case "/profiles/personal":
          return json(route, {
            id: "p_personal",
            kind: "authenticated",
            personalDefault: true,
            name: "个人浏览",
          });
        case "/state":
          return json(route, {
            profiles: [
              { id: "p_abc0", kind: "anonymous", name: "工作会话" },
              ...(opened.length
                ? [
                    {
                      id: "p_personal",
                      kind: "authenticated",
                      personalDefault: true,
                      name: "个人浏览",
                    },
                  ]
                : []),
            ],
            sessions: running ? [session] : [],
            engine,
          });
        case "/scout":
          return json(route, { journal: { sources: [], inbox: [] } });
        case "/sessions":
          opened.push(req.postDataJSON());
          session.mode = req.postDataJSON().mode;
          session.profileId = req.postDataJSON().profileId;
          running = true;
          return json(route, session);
        case "/sessions/ses_abc0/action":
          expect(req.postDataJSON().action).toBe("current-page");
          return json(route, {
            ...session,
            currentUrl: "https://example.org/selected",
            title: "新标签",
          });
        case "/bookmarks":
          if (req.method() === "GET") {
            synced++;
            return json(route, [{ id: "b1", url: "https://example.org/", title: "example" }]);
          }
          throw new Error("Ctrl+D must go through the native browser");
        case picker + "/device": {
          const query = new URL(req.url()).searchParams;
          const data = req.postDataBuffer();
          choices.push([query.get("offset"), query.get("key"), data?.byteLength]);

          return json(route, { sandboxPath: "opaque" });
        }
        case picker + "/finish":
          choices.push(req.postDataJSON());
          publish!({ type: "session", session });
          return json(route, session);
        case "/sessions/ses_abc0/downloads":
          return json(route, { items: [] });
        case "/sessions/ses_abc0/navigate":
          navigated = req.postDataJSON().url;
          return json(route, session);
        case "/sessions/ses_abc0":
          if (req.method() === "DELETE") {
            running = false;
            ended++;
          }
          return json(route, session);
        case "/engine/image":
          return json(route, { image: "mistyberry-browser-selkies:0.2.5", ready: true });
        case "/_stream-ticket":
          return json(route, { ticket: "test", expiresAtMs: Date.now() + 60000 });
        default:
          errors.push(req.method() + " " + path);
          return json(route, {}, 404);
      }
    });
    let streams = 0;
    let publish: ((payload: unknown) => void) | undefined;
    const requested: {
      type: string;
      width?: number;
      height?: number;
      text?: string;
      gesture?: number;
      key?: string;
      eventType?: string;
    }[] = [];
    await page.routeWebSocket("**/api/apps/mistyberry-browser/**", (ws) => {
      streams++;
      publish = (payload) => ws.send(JSON.stringify(payload));
      ws.onMessage((data) => {
        const message = JSON.parse(String(data));
        requested.push(message);
        if (message.type === "desktop-open") navigated = message.text;
        if (message.type === "desktop-address")
          ws.send(
            JSON.stringify({
              type: "desktop-copy",
              gesture: message.gesture,
              text: "https://example.org/selected",
            }),
          );
        if (message.type === "viewport")
          ws.send(
            JSON.stringify({
              type: "session",
              session: { ...session, viewportWidth: message.width, viewportHeight: message.height },
            }),
          );
      });
    });
    await page.goto("/");
    const win = page.locator(".desktop-window");
    const f = win.frameLocator("iframe");
    const manager = f.locator(".browser-manager");
    const tab = (name: string) => manager.getByRole("tab", { name });
    const launcher = f.locator(".browser-launcher");
    const desktop = engine === "selkies";
    const bar = desktop ? page.locator(".window-toolbar") : f.locator(".browser-bar");
    const command = (name: string) => bar.getByRole("button", { name, exact: true });
    const task = page.locator(".task-app", { hasText: name });
    const button = (label: string) => f.getByRole("button", { name: label, exact: true });
    const open = async () => {
      await page.getByRole("button", { name: "开始菜单", exact: true }).click();
      await page.locator(".start-app", { hasText: name }).click();
      await expect(launcher).toBeVisible();
      await expect(win.locator(".window-titlebar")).toHaveCount(0);
      await expect(win).toHaveCSS("height", "604px");
      await expect(win).toHaveCSS("width", "940px");
      await expect(launcher.locator(".launcher-open")).toBeEnabled();
    };
    await open();
    expect(opened).toHaveLength(0);
    const save = async (label: string) => {
      if (process.env.MISTYBERRY_BROWSER_QA_DIR)
        await win.screenshot({
          path: join(process.env.MISTYBERRY_BROWSER_QA_DIR, engine + "-" + label + ".png"),
        });
    };
    await expect(f.locator("html")).toHaveAttribute("data-theme", desktop ? "dark" : "light");
    await save("launcher");
    const navigation = manager.getByRole("tablist", { name: "浏览器功能导航" });
    const rail = manager.locator(".mistyberry-sidebar-layout__rail");
    await expect(navigation).toHaveAttribute("aria-orientation", "vertical");
    await expect(navigation.getByRole("tab")).toHaveCount(4);
    await expect(rail).toHaveCSS("width", "204px");
    expect((await launcher.boundingBox())!.x).toBeGreaterThan((await rail.boundingBox())!.x);
    await button("收起侧栏").click();
    await expect(rail).toHaveCSS("width", "52px");
    await expect(tab("会话仓与代理")).toHaveCount(0);
    await expect(tab("内网访问授权")).toHaveCount(0);
    await expect(tab("探索舱")).toHaveAttribute("title", /探索舱/);
    await save("icons");
    await tab("浏览器").press("End");
    await expect(tab("书签收藏")).toBeFocused();
    await tab("书签收藏").press("Home");
    await expect(tab("浏览器")).toBeFocused();
    await button("展开侧栏").click();
    await expect(rail).toHaveCSS("width", "204px");
    await tab("浏览器").press("ArrowDown");
    await expect(tab("探索舱")).toBeFocused();
    await tab("浏览器").click();
    const connect = launcher.getByText("连接扩展", { exact: true });
    await connect.click();
    await expect(launcher.getByLabel("粘贴扩展配对码")).toHaveAttribute("type", "password");
    const [download] = await Promise.all([
      page.waitForEvent("download"),
      launcher.getByRole("link", { name: "下载 Chrome 扩展" }).click(),
    ]);
    expect(download.suggestedFilename()).toBe("mistyberry-connect.zip");
    expect(readFileSync(await download.path())).toEqual(
      readFileSync(join(stage!, "web", "mistyberry-connect.zip")),
    );
    await connect.click();
    await launcher.getByText("会话仓与代理", { exact: true }).click();
    await expect(f.getByRole("combobox", { name: "新会话的浏览器引擎" })).toBeVisible();
    await save("profiles");
    await tab("探索舱").click();
    await expect(manager.locator(".scout")).toBeVisible();
    await save("scout");
    await tab("浏览器").click();
    await expect(launcher).toBeVisible();
    expect(opened).toHaveLength(0);
    await button("最大化窗口").click();
    await expect(win).toHaveClass(/is-maximized/);
    await button("还原窗口").click();
    await expect(win).toHaveCSS("width", "940px");
    const initial = await win.boundingBox();
    const handle = button("移动窗口");
    await handle.hover();
    await page.mouse.down();
    await page.mouse.move(initial!.x + 620, initial!.y + 75, { steps: 4 });
    await page.mouse.up();
    await expect.poll(async () => (await win.boundingBox())!.x).toBeGreaterThan(initial!.x + 30);
    await expect(manager.locator(".window-chrome-button")).toHaveCount(3);
    const personal = launcher.getByRole("button", { name: "个人浏览", exact: true });
    await expect(personal).toHaveAttribute("aria-pressed", "true");
    await launcher.getByRole("textbox", { name: "起始网址" }).fill("https://example.org/hello");
    await button("打开浏览器").click();
    await expect(f.locator(".viewport-stage")).toBeVisible();
    expect(opened).toHaveLength(1);
    await expect(manager).toBeHidden();
    expect(opened[0]!.mode).toBe("personal");
    expect(opened[0]!.profileId).toBe("p_personal");
    expect(opened[0]!.initialUrl).toBe("https://example.org/hello");
    expect(opened[0]!.viewportWidth).toBeGreaterThan(1000);
    expect(opened[0]!.viewportHeight).toBeGreaterThan(600);
    await expect(bar).toHaveCSS("opacity", "1");
    await page.mouse.move(680, 600);
    await expect(bar).toHaveCSS("opacity", "0");
    const normal = await win.boundingBox();
    await page.mouse.move(normal!.x + 500, normal!.y + (desktop ? 2 : 6));
    await expect(bar).toHaveCSS("opacity", "1");
    await command("固定菜单栏").click();
    await save("expanded");
    if (desktop) {
      await expect(f.locator(".browser-bar")).toHaveCount(0);
      await expect(command("展开管理窗口")).toBeVisible();
      expect((await bar.boundingBox())!.width).toBeLessThan(400);
      await expect(command("人工接管（开启隐私幕布）")).toHaveCount(0);
      const intranet = command("内网访问授权");
      const audio = command("开启会话声音");
      await expect(intranet).toBeVisible();
      const grantBox = (await intranet.boundingBox())!;
      const soundBox = (await audio.boundingBox())!;
      expect(grantBox.x + grantBox.width).toBeLessThanOrEqual(soundBox.x);
      expect(soundBox.x - grantBox.x - grantBox.width).toBeLessThan(10);
      await intranet.click();
      const grant = page.getByRole("dialog").filter({ hasText: "全部可用内网地址" });
      await expect(grant).toBeVisible();
      await expect(grant).toContainText("工作会话");
      if (process.env.MISTYBERRY_BROWSER_QA_DIR) {
        await grant.screenshot({
          path: join(process.env.MISTYBERRY_BROWSER_QA_DIR, "selkies-network.png"),
          animations: "disabled",
        });
      }
      await expect(grant.locator("select,input,textarea")).toHaveCount(0);
      await grant.getByRole("button", { name: "取消", exact: true }).click();
      await expect(grant).toBeHidden();
      await expect(manager).toBeHidden();
      await expect(command("更多工具")).toHaveCount(0);
      const ime = f.locator(".viewport-ime-input");
      await ime.focus();
      await page.keyboard.press("Control+d");
      await expect
        .poll(
          () =>
            requested.filter((m) => m.type === "key" && m.eventType === "keyDown" && m.key === "d")
              .length,
        )
        .toBe(1);
      expect(requested.some((m) => m.type === "desktop-address")).toBe(false);
      const before = synced;
      publish!({ type: "session", session: { ...session, bookmarkRevision: 1 } });
      await expect.poll(() => synced).toBeGreaterThan(before);
      for (const key of [3, 4])
        await f.locator(".viewport-stage").dispatchEvent("pointerdown", {
          button: key,
          pointerType: "mouse",
          isPrimary: true,
          bubbles: true,
        });
      await expect
        .poll(() => requested.filter((m) => m.type === "desktop-history").map((m) => m.text))
        .toEqual(["back", "forward"]);
      publish!({
        type: "session",
        session: { ...session, pickerId: "a".repeat(32), pickerMultiple: true },
      });
      const pickerDialog = f.getByRole("dialog").filter({ hasText: "选择上传文件" });
      await expect(pickerDialog.getByRole("button", { name: "MistyBerry 文件" })).toBeVisible();
      if (process.env.MISTYBERRY_BROWSER_QA_DIR) {
        await pickerDialog.screenshot({
          path: join(process.env.MISTYBERRY_BROWSER_QA_DIR, "selkies-picker.png"),
          animations: "disabled",
        });
      }
      const chooser = page.waitForEvent("filechooser");
      await pickerDialog.getByRole("button", { name: "此设备" }).click();
      await (
        await chooser
      ).setFiles({
        name: "test.txt",
        mimeType: "text/plain",
        buffer: Buffer.alloc(8 * 1024 * 1024 + 3, 1),
      });
      await expect
        .poll(() => choices)
        .toEqual([["0", null, 8 * 1024 * 1024], ["8388608", "opaque", 3], { keys: ["opaque"] }]);
      await expect(pickerDialog).toBeHidden();
      await ime.focus();
      await page.keyboard.press("Control+c");
      await expect.poll(() => requested.some((m) => m.type === "key" && "gesture" in m)).toBe(true);
      // A server message cannot move a window unless the corresponding pointer is captured.
      publish!({ type: "desktop-drag", gesture: 8000 });
      await expect(win).toHaveCSS("left", normal!.x + "px");
      // Finish the gesture outside the cross-origin iframe before the Chrome reply arrives.
      const x = normal!.x + 161,
        y = normal!.y + 22;
      const previous = requested.length;
      await page.mouse.move(x, y);
      await page.mouse.down();
      await page.mouse.move(x - 36, y - 31, { steps: 8 });
      await page.mouse.up();
      const press = () => requested.slice(previous).find((m) => m.type === "mouse" && m.gesture);
      await expect.poll(press).toBeTruthy();
      expect((await win.boundingBox())!.x).toBe(normal!.x);
      publish!({ type: "desktop-drag", gesture: press()!.gesture });
      await expect(win).toHaveCSS("left", normal!.x - 36 + "px");
      await expect(win).toHaveCSS("top", Math.max(0, normal!.y - 31) + "px");
      await page.mouse.move(x - 100, y + 5);
      await expect(win).toHaveCSS("left", normal!.x - 36 + "px");
      await expect(bar.locator(".toolbar-close")).toHaveCount(1);
      await expect(command("最小化窗口")).toHaveCount(0);
      await expect(command("最大化窗口")).toHaveCount(0);
      await expect
        .poll(() => requested.some((m) => m.type === "desktop-window" && m.text === "normal"))
        .toBe(true);
      publish!({ type: "desktop-window", action: "minimize" });
      await expect(win).toHaveClass(/is-minimized/);
      await expect(bar).toBeHidden();
      await task.click();
      await expect(bar).toBeVisible();
      publish!({ type: "desktop-window", action: "maximize" });
    } else await button("最大化窗口").click();
    await expect(win).toHaveClass(/is-maximized/);
    if (desktop) {
      await expect
        .poll(() => requested.some((m) => m.type === "desktop-window" && m.text === "maximized"))
        .toBe(true);
      publish!({ type: "desktop-window", action: "restore" });
    } else await button("还原窗口").click();
    await expect(win).not.toHaveClass(/is-maximized/);
    await expect(win).toHaveCSS("width", defaultSize.width + "px");
    await win.locator(".resize-e").hover();
    await page.mouse.down();
    await page.mouse.move(normal!.x + 720, normal!.y + 350, { steps: 4 });
    await page.mouse.up();
    await expect(win).toHaveCSS("width", minSize.width + "px");
    if (process.env.MISTYBERRY_BROWSER_QA_DIR)
      await bar.screenshot({
        path: join(process.env.MISTYBERRY_BROWSER_QA_DIR, engine + "-narrow.png"),
      });
    expect(
      await bar.evaluate(
        (el) => el.scrollWidth <= el.clientWidth && el.getBoundingClientRect().right <= innerWidth,
      ),
    ).toBeTruthy();
    if (desktop) {
      const resized = await win.boundingBox();
      await expect
        .poll(() => requested.some((m) => m.type === "viewport" && m.width! <= minSize.width))
        .toBe(true);
      const handle = bar.locator(".toolbar-grip");
      await handle.hover();
      await page.mouse.down();
      await page.mouse.move(1210, 470, { steps: 8 });
      await page.mouse.up();
      const moved = await bar.boundingBox();
      expect(moved!.y).toBeGreaterThan(360);
      expect(moved!.x + moved!.width).toBeGreaterThan(resized!.x + resized!.width);
      expect(await win.boundingBox()).toEqual(resized);
      await expect(command("关闭浏览器")).toBeInViewport({ ratio: 1 });
      await handle.dblclick();
      await expect.poll(async () => (await bar.boundingBox())!.y).toBeLessThan(140);
      await expect(bar.locator(".toolbar-pin")).toHaveAttribute("aria-pressed", "true");
    } else await expect(button("关闭窗口，保留会话")).toBeInViewport({ ratio: 1 });
    if (engine === "native") {
      const url = await f.getByRole("textbox", { name: "网址地址栏" }).boundingBox();
      expect(url!.width).toBeGreaterThanOrEqual(90);
    }
    const manage = async () => {
      await command("展开管理窗口").click();
      await expect(manager).toBeVisible();
      await expect(f.locator(".live-workspace")).toHaveAttribute("inert", "");
      await expect(f.locator(".viewport-stage")).toHaveCount(1);
      await expect(bar).toBeHidden();
    };
    const beforeManage = streams;
    await manage();
    await expect(launcher).toBeVisible();
    await expect(launcher.getByRole("textbox", { name: "起始网址" })).toHaveValue("");
    expect(await launcher.evaluate((root) => root.scrollWidth <= root.clientWidth)).toBe(true);
    await save("manage-narrow");
    if (desktop) {
      await tab("探索舱").click();
      const draft = manager.locator(".scout input[type=url]");
      await draft.fill("https://example.org/feed");
      await button("收起侧栏").click();
      await button("返回浏览器").click();
      await expect(manager).toBeHidden();
      await manage();
      await expect(draft).toHaveValue("https://example.org/feed");
      await expect(rail).toHaveCSS("width", "52px");
      await button("展开侧栏").click();
      await draft.press("Escape");
      await expect(manager).toBeHidden();
      await manage();
      await tab("浏览器").click();
    }
    await button("继续浏览").click();
    await expect(manager).toBeHidden();
    await expect(f.locator(".viewport-stage")).toBeVisible();
    await expect(bar).toBeVisible();
    expect(streams).toBe(beforeManage);
    expect(opened).toHaveLength(1);
    if (desktop) {
      await expect(bar.locator(".toolbar-pin")).toHaveAttribute("aria-pressed", "true");
      await task.click({ button: "right" });
      await win.locator(".window-titlebar .window-chrome-close").click();
    } else await button("关闭窗口，保留会话").click();
    await expect(win).toHaveCount(0);
    expect(ended).toBe(0);
    await open();
    await expect(button("继续浏览")).toBeVisible();
    const frame = page.frames().find((frame) => frame.url().includes(entry))!;
    expect(
      (
        await directCall(frame, "window.open", {
          appId: id,
          params: { intent: "open-url", url: "https://example.org/resume" },
        })
      ).ok,
    ).toBeTruthy();
    await expect.poll(() => navigated).toContain("example.org/resume");
    await expect(f.locator(".viewport-stage")).toBeVisible();
    expect(opened).toHaveLength(1);
    if (desktop) await command("关闭浏览器").click();
    else await button("销毁当前会话").click();
    await page.getByRole("button", { name: "销毁当前会话", exact: true }).click();
    await expect(launcher).toBeVisible();
    expect(ended).toBe(1);
    if (desktop) {
      publish = undefined;
      await expect(personal).toHaveAttribute("aria-pressed", "true");
      await launcher.getByRole("button", { name: "主脑协作", exact: true }).click();
      await expect(personal).toHaveAttribute("aria-pressed", "false");
      await button("打开浏览器").click();
      await expect.poll(() => opened.at(-1)?.mode).toBe("collaboration");
      expect(opened.at(-1)?.profileId).toBe("p_abc0");
      await expect(command("人工接管（开启隐私幕布）")).toBeVisible();
      await expect(bar).toBeVisible();
      await expect.poll(() => !!publish).toBe(true);
      running = false;
      publish!({ type: "session", session: { ...session, status: "closed" } });
      await expect(launcher).toBeVisible();
      await expect(bar).toHaveCount(0);
      expect(ended).toBe(1);
    }
    await task.click({ button: "right" });
    await expect(win.locator(".window-titlebar")).toBeVisible();
    await expect(launcher).toBeVisible();
    await expect(bar.locator(".window-chrome-controls")).toHaveCount(0);
    await expect(f.locator(".window-chrome-controls:visible")).toHaveCount(0);
    expect(errors).toEqual([]);
  });
}
