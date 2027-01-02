import { expect, test } from "@playwright/test";
import { directCall } from "./helpers/sdk";
import { installSession, json, modulePort, primary, fixtureCatalog } from "./helpers/session";

const packageOrigin = `http://127.0.0.1:${modulePort(5681)}`;

function appHtml(mode: "settings" | "plain") {
  const bootstrapReader = `
const raw = new URLSearchParams(location.hash.slice(1)).get("desktop");
const b64 = raw.replace(/-/g, "+").replace(/_/g, "/");
const boot = JSON.parse(atob(b64 + "=".repeat((4 - (b64.length % 4)) % 4)));
const base = {
  channel: "mistyberry.desktop.v1",
  instanceId: boot.instanceId,
  sessionId: boot.sessionId,
  generation: boot.generation,
};
const hostOrigin = boot.hostOrigin;
let seq = 0;
function send(method, params) {
  const requestId = String(++seq);
  window.parent.postMessage({ ...base, kind: "request", requestId, method, params }, hostOrigin);
  return requestId;
}`;
  const handshake = `
let handshaken = false;
const readyIds = new Set();
const retryReady = () => {
  if (!handshaken) readyIds.add(send("ready", { protocolVersion: 1 }));
};
const timer = setInterval(retryReady, 60);
window.addEventListener("load", retryReady);`;
  const script =
    mode === "settings"
      ? `${bootstrapReader}
${handshake}
let open = false;
window.addEventListener("message", (event) => {
  const msg = event.data;
  if (!msg || msg.channel !== "mistyberry.desktop.v1") return;
  if (!handshaken && msg.kind === "response" && readyIds.has(msg.requestId) && msg.ok) {
    handshaken = true;
    document.body.dataset.ready = "true";
    clearInterval(timer);
    send("window.setSettings", { enabled: true, active: false, label: "示例设置" });
  }
  if (msg.kind === "event" && msg.event === "window-settings") {
    open = !open;
    document.getElementById("state").textContent = open ? "settings-open" : "settings-closed";
    send("window.setSettings", { enabled: true, active: open, label: "示例设置" });
  }
});
document.getElementById("disable").addEventListener("click", () => {
  open = false;
  send("window.setSettings", { enabled: false, active: false });
});
`
      : `${bootstrapReader}
${handshake}
window.addEventListener("message", (event) => {
  const msg = event.data;
  if (!msg || msg.channel !== "mistyberry.desktop.v1") return;
  if (!handshaken && msg.kind === "response" && readyIds.has(msg.requestId) && msg.ok) {
    handshaken = true;
    document.body.dataset.ready = "true";
    clearInterval(timer);
  }
});
`;
  return `<!doctype html><html lang="zh-CN"><body><div id="state">settings-closed</div><button id="disable" type="button">禁用设置</button><script>${script}</script></body></html>`;
}

test("titlebar settings button appears only for apps that enable it and dispatches window-settings events", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  await installSession(page);

  const apps = [
    {
      id: "with-settings",
      packageName: "@mistyberry/with-settings",
      menuId: "system.settings-test",
      name: "带设置应用",
      description: "测试标题栏设置",
      icon: "Settings",
      version: "1.0.0",
      entryUrl: `http://127.0.0.1:5681/packages/with-settings/1.0.0/index.html`,
      protocolVersion: 1,
      permissions: [],
      defaultSize: { width: 640, height: 420 },
      minSize: { width: 400, height: 300 },
    },
    {
      id: "without-settings",
      packageName: "@mistyberry/without-settings",
      menuId: "system.plain-test",
      name: "无设置应用",
      description: "不应显示标题栏设置按钮",
      icon: "FileText",
      version: "1.0.0",
      entryUrl: `http://127.0.0.1:5681/packages/without-settings/1.0.0/index.html`,
      protocolVersion: 1,
      permissions: [],
      defaultSize: { width: 640, height: 420 },
      minSize: { width: 400, height: 300 },
    },
  ];

  await page.route("**/api/desktop/catalog**", (route) => json(route, { apps }));
  await page.route("**/api/identity/auth/desktop-catalog**", (route) => json(route, { apps }));
  const iframeHeaders = {
    "Cross-Origin-Resource-Policy": "cross-origin",
    "Cross-Origin-Embedder-Policy": "require-corp",
  };
  await page.route(`${packageOrigin}/packages/with-settings/1.0.0/index.html`, (route) =>
    route.fulfill({
      status: 200,
      contentType: "text/html; charset=utf-8",
      headers: iframeHeaders,
      body: appHtml("settings"),
    }),
  );
  await page.route(`${packageOrigin}/packages/without-settings/1.0.0/index.html`, (route) =>
    route.fulfill({
      status: 200,
      contentType: "text/html; charset=utf-8",
      headers: iframeHeaders,
      body: appHtml("plain"),
    }),
  );

  await page.goto("/");

  // Open app WITHOUT settings first -> must show zero settings button in WindowFrame.
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "无设置应用" }).click();
  const plainWin = page.locator('.desktop-window[aria-label="无设置应用"]');
  await expect(plainWin).toBeVisible();
  await expect(plainWin.getByText("正在打开")).toBeHidden();
  await expect(plainWin.getByTestId("window-settings-button")).toHaveCount(0);

  // Open Ctrl+K command palette while plain app is active -> must not offer app settings.
  await page.keyboard.press("Control+k");
  await expect(page.getByText("打开当前应用设置")).toHaveCount(0);
  await page.keyboard.press("Escape");

  // Open app WITH settings -> shows titlebar settings button before 窗口布局.
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "带设置应用" }).click();
  const settingsWin = page.locator('.desktop-window[aria-label="带设置应用"]');
  const settingsBtn = settingsWin.getByTestId("window-settings-button");
  await expect(settingsBtn).toBeVisible();
  await expect(settingsBtn).not.toHaveAttribute("title");
  await expect(settingsBtn).toHaveAttribute("aria-label", "示例设置");
  await expect(settingsBtn).toHaveAttribute("aria-pressed", "false");

  const order = await settingsWin
    .locator(".window-controls > button")
    .evaluateAll((buttons) => buttons.map((b) => b.getAttribute("aria-label")));
  expect(order.indexOf("示例设置")).toBeGreaterThanOrEqual(0);
  expect(order.indexOf("示例设置")).toBeLessThan(order.indexOf("窗口布局"));

  // Click titlebar settings button -> toggles iframe settings state and aria-pressed.
  const frame = page.frameLocator('iframe[aria-label="带设置应用"]');
  await settingsBtn.click();
  await expect(frame.locator("#state")).toHaveText("settings-open");
  await expect(settingsBtn).toHaveAttribute("aria-pressed", "true");

  // Ctrl+K command palette offers app settings label when active window enables settings.
  await page.keyboard.press("Control+k");
  await expect(page.getByText("打开示例设置")).toBeVisible();
  await page.getByText("打开示例设置").click();
  await expect(frame.locator("#state")).toHaveText("settings-closed");
  await expect(settingsBtn).toHaveAttribute("aria-pressed", "false");

  // Disabling settings dynamically hides the titlebar settings button.
  await frame.locator("#disable").click();
  await expect(settingsBtn).toHaveCount(0);
});

test("title drag restores only beyond six pixels and shields the iframe until release", async ({
  page,
}) => {
  await installSession(page);
  await page.setViewportSize({ width: 1600, height: 1000 });
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "桌面实验室" }).click();
  const win = page.locator(".desktop-window");
  const bar = win.locator(".window-titlebar");
  const iframe = win.locator("iframe");
  await expect(iframe).toHaveAttribute("aria-label", "桌面实验室");
  await expect(iframe).not.toHaveAttribute("title");
  const initial = await win.boundingBox();
  await bar.dblclick({ position: { x: 110, y: 20 } });
  await expect(win).toHaveClass(/is-maximized/);
  await page.mouse.move(520, 20);
  await page.mouse.down();
  await page.mouse.move(526, 20);
  await expect(win).toHaveClass(/is-maximized/);
  await page.mouse.move(544, 80);
  await expect(win).not.toHaveClass(/is-maximized/);
  await expect(iframe).toHaveCSS("pointer-events", "none");
  await expect(page.locator("html")).toHaveAttribute("data-desktop-dragging", "move");
  const left = await win.evaluate((element) => element.style.left);
  await page.mouse.move(614, 135, { steps: 5 });
  await expect
    .poll(() => win.evaluate((element) => element.style.transform))
    .toContain("translate3d(70px, 55px");
  expect(await win.evaluate((element) => element.style.left)).toBe(left);
  await page.mouse.up();
  await expect(page.locator("html")).not.toHaveAttribute("data-desktop-dragging");
  await expect(iframe).toHaveCSS("pointer-events", "auto");
  await expect(win).toHaveCSS("transform", "none");
  expect((await win.boundingBox())?.width).toBe(initial?.width);
  const grip = win.locator(".resize-se");
  await grip.hover();
  await page.mouse.down();
  await page.mouse.move(1400, 890);
  await expect(page.locator("html")).toHaveAttribute("data-desktop-dragging", "resize-se");
  await expect(page.locator("body")).toHaveCSS("cursor", "nwse-resize");
  await page.mouse.up();
  await expect(page.locator("html")).not.toHaveAttribute("data-desktop-dragging");
  await bar.dblclick({ position: { x: 110, y: 20 } });
  await expect(win).toHaveClass(/is-maximized/);
  await bar.dblclick({ position: { x: 110, y: 20 } });
  await expect(win).not.toHaveClass(/is-maximized/);
});

test("package chrome paints before the iframe and snapped title drag keeps the pointer anchor", async ({
  page,
}) => {
  await installSession(page);
  await page.setViewportSize({ width: 1920, height: 1000 });
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.evaluate(() => {
    const observer = new MutationObserver(() => {
      const win = document.querySelector<HTMLElement>(".desktop-window");
      if (!win) return;
      observer.disconnect();
      requestAnimationFrame(() => {
        win.dataset.chromeFirst = String(
          Boolean(win.querySelector(".window-titlebar") && win.querySelector(".window-overlay")) &&
            !win.querySelector("iframe"),
        );
      });
    });
    observer.observe(document.body, { childList: true, subtree: true });
  });
  await page.locator(".start-app").filter({ hasText: "桌面实验室" }).click();
  const win = page.locator(".desktop-window");
  await expect(win).toHaveAttribute("data-chrome-first", "true");
  await expect(win.locator("iframe")).toHaveCount(1);
  const original = await win.boundingBox();
  for (const [edge, cursor] of Object.entries({
    n: "ns",
    s: "ns",
    e: "ew",
    w: "ew",
    se: "nwse",
    nw: "nwse",
    sw: "nesw",
    ne: "nesw",
  })) {
    const grip = win.locator(".resize-" + edge);
    await grip.hover();
    await page.mouse.down();
    await expect(page.locator("body")).toHaveCSS("cursor", cursor + "-resize");
    await page.mouse.up();
    await expect(page.locator("html")).not.toHaveAttribute("data-desktop-dragging");
  }
  await win.getByRole("button", { name: "窗口布局", exact: true }).click();
  await win.getByRole("button", { name: "靠右分屏" }).click();
  await expect(win).toHaveCSS("left", "960px");
  await page.mouse.move(1200, 15);
  await page.mouse.down();
  await page.mouse.move(1200, 21);
  await expect(win).toHaveCSS("left", "960px");
  await page.mouse.move(1200, 95);
  await expect(win).toHaveCSS("top", "80px");
  await page.mouse.up();
  const restored = await win.boundingBox();
  expect(restored?.width).toBe(original?.width);
  expect(restored?.x).toBe(Math.round(1200 - original!.width / 4));
});

for (const locale of ["zh-CN", "en-US"]) {
  test(
    "desktop portal isolates notices, overlay and choreography in " + locale,
    async ({ page }) => {
      const appId = "desktop-example";
      const app = fixtureCatalog.apps.find((item) => item.id === appId)!;
      const english = locale === "en-US";
      await page.setViewportSize({ width: 1024, height: 768 });
      await page.emulateMedia({ reducedMotion: english ? "reduce" : "no-preference" });
      await installSession(page);
      await page.route("**/api/auth/me", (route) =>
        json(route, { ...primary, preferredLocale: locale, allowedAppIds: [app.id] }),
      );
      for (const path of ["**/api/identity/auth/desktop-catalog**", "**/api/desktop/catalog**"])
        await page.route(path, (route) => json(route, { apps: [app] }));
      await page.route(packageOrigin + "/", (route) =>
        route.fulfill({
          status: 200,
          contentType: "text/html; charset=utf-8",
          body: appHtml("plain"),
          headers: {
            "Cross-Origin-Resource-Policy": "cross-origin",
            "Cross-Origin-Embedder-Policy": "require-corp",
          },
        }),
      );
      const read: string[] = [];
      await page.route("**/api/desktop/inbox", (route) =>
        json(route, {
          unreadCount: 2 - read.length,
          items: [appId, "other"].map((source, i) => ({
            id: String(i + 1),
            source,
            isRead: read.includes(String(i + 1)),
            title: "Notice " + source,
            createdAtMs: Date.now(),
            severity: "info",
            body: "Notice",
          })),
        }),
      );
      await page.route("**/api/desktop/inbox/*/read", (route) => {
        read.push(new URL(route.request().url()).pathname.split("/").at(-2)!);
        return json(route, {});
      });
      await page.goto("/");
      await page.getByRole("button", { name: "开始菜单", exact: true }).click();
      await page.locator('.start-app[data-app-id="desktop-example"]').click();
      const caller = page.locator(".desktop-window").filter({ has: page.locator("iframe") });
      const frame = page.frameLocator("iframe");
      await expect(frame.locator("body")).toHaveAttribute("data-ready", "true");
      const bridge = page.frames().find((item) => item.url().startsWith(packageOrigin + "/"))!;
      const call = (method: string, params: unknown = {}) => directCall(bridge, method, params);
      const topology = await call("desktop.getTopology");
      expect(topology).toMatchObject({ ok: true, result: [{ appId, status: "ready" }] });
      const page1 = await call("notifications.list");
      expect(page1).toMatchObject({
        ok: true,
        result: {
          summary: { inboxUnreadCount: 1, modules: [{ appId, unreadCount: 1 }] },
          items: [{ appId, id: "1" }],
        },
      });
      expect((await call("notifications.markRead", { ids: ["1", "2"] })).ok).toBe(false);
      expect(read).toEqual([]);
      expect((await call("notifications.markRead", { ids: ["1"] })).ok).toBe(true);
      expect(read).toEqual(["1"]);
      expect(
        (
          await call("companion.setState", {
            state: { status: "working", summary: "Indexing", updatedAt: new Date().toISOString() },
          })
        ).ok,
      ).toBe(true);
      const capsule = page.getByTestId("companion-capsule");
      await expect(capsule).toHaveAccessibleName(
        english ? "Assistant status Working" : "助手状态 执行中",
      );
      await capsule.click();
      const overlay = page.getByRole("dialog", { name: english ? "Quick panel" : "快捷浮层" });
      await expect(overlay).toContainText("Indexing");
      await expect(capsule).toHaveAttribute("aria-expanded", "true");
      await page.keyboard.press("Escape");
      await expect(overlay).not.toBeVisible();
      await page.keyboard.press("Alt+Space");
      await expect(overlay).toBeVisible();
      const pin = overlay.getByRole("button", {
        name: english ? "Pin to right sidebar" : "固定到右侧栏",
      });
      await pin.press("Enter");
      await expect(overlay).toHaveAttribute("data-mode", "dock");
      await page.keyboard.press("Escape");
      await expect(overlay).toBeVisible();
      await overlay
        .getByRole("button", { name: english ? "Close panel" : "关闭浮层" })
        .press("Enter");
      await expect(overlay).not.toBeVisible();
      const plan = {
        rollbackOnFailure: true,
        fallbackToStack: false,
        steps: [
          { appId: "builtin-calculator", slot: "left" },
          { appId: "builtin-memos", slot: "right" },
        ],
      };
      expect(
        await call("desktop.choreograph", {
          plan: {
            ...plan,
            steps: [plan.steps[0], { appId: "unavailable-app", slot: "right" }],
          },
        }),
      ).toMatchObject({
        ok: true,
        result: { ok: false, rejectedAppIds: ["unavailable-app"], topology: [{ appId }] },
      });
      await expect(page.locator(".desktop-window")).toHaveCount(1);
      expect(await call("desktop.choreograph", { plan })).toMatchObject({
        ok: true,
        result: {
          ok: false,
          rolledBack: true,
          outcomes: [{ status: "placed" }, { status: "failed", reason: "viewport_too_small" }],
          topology: [{ appId }],
        },
      });
      await expect(page.locator(".desktop-window")).toHaveCount(1);
      expect(
        await call("desktop.choreograph", { plan: { ...plan, fallbackToStack: true } }),
      ).toMatchObject({
        ok: true,
        result: {
          ok: true,
          usedStackFallback: true,
          outcomes: [{ status: "placed" }, { status: "stacked" }],
        },
      });
      await expect(page.locator(".desktop-window")).toHaveCount(3);
      await page.locator(".task-app").filter({ hasText: app.name }).click();
      await caller.getByRole("button", { name: "关闭窗口", exact: true }).click();
      await expect(capsule).not.toBeVisible();
      await installSession(page, { ...primary, id: "second-account", username: "other" });
      await page.reload();
      await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeVisible();
      await expect(page.locator(".desktop-window")).toHaveCount(0);
      await expect(capsule).not.toBeVisible();
    },
  );
}

test("an app can own its frame without losing the iframe or the user's recovery path", async ({
  page,
}) => {
  await installSession(page);
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.route(packageOrigin + "/", (route) =>
    route.fulfill({
      contentType: "text/html; charset=utf-8",
      body: appHtml("plain"),
      headers: {
        "Cross-Origin-Resource-Policy": "cross-origin",
        "Cross-Origin-Embedder-Policy": "require-corp",
      },
    }),
  );
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "桌面实验室" }).click();
  const win = page.locator('.desktop-window[aria-label="桌面实验室"]');
  const title = win.locator(".window-titlebar");
  const task = page.locator('.task-app[aria-label="桌面实验室"]');
  await expect(win.frameLocator("iframe").locator("body")).toHaveAttribute("data-ready", "true");
  const frame = page.frames().find((f) => f.url().startsWith(packageOrigin))!;
  const request = (method: string, params: unknown = {}) =>
    directCall(frame, "window." + method, params);
  const normal = await win.boundingBox();
  const compact = { header: false, compactSize: { width: 612, height: 54 } };
  expect(await request("setFrame", compact)).toMatchObject({
    ok: true,
    result: { header: false, compact: true, maximized: false },
  });
  await expect(title).toHaveCount(0);
  await expect(win.locator(".resize-handle")).toHaveCount(0);
  await expect(win).toHaveCSS("height", "54px");
  expect((await request("moveBy", { dx: 9999, dy: -9999 })).ok).toBeTruthy();
  await expect(win).toHaveCSS("top", "0px");
  await expect(win).toHaveCSS("left", page.viewportSize()!.width - 612 + "px");
  expect((await request("minimize")).ok).toBeTruthy();
  await expect(win).toHaveClass(/is-minimized/);
  await task.click();
  await expect(win).not.toHaveClass(/is-minimized/);
  expect((await request("setFrame", { header: false })).ok).toBeTruthy();
  expect(await win.boundingBox()).toEqual(normal);
  await expect(win.locator(".resize-se")).toBeVisible();
  for (let i = 0; i < 2; i++) expect((await request("maximize")).ok).toBeTruthy();
  await expect(win).toHaveClass(/is-maximized/);
  expect((await request("snap", { side: "restore" })).ok).toBeTruthy();
  expect(await win.boundingBox()).toEqual(normal);
  expect((await request("setFrame", compact)).ok).toBeTruthy();
  await expect(win).toHaveCSS("top", "0px");
  await task.click({ button: "right" });
  await expect(title).toBeVisible();
  expect(await request("setFrame", compact)).toMatchObject({
    ok: true,
    result: { header: true, compact: false },
  });
  expect(await win.boundingBox()).toEqual(normal);
  expect(frame.isDetached()).toBe(false);
});
