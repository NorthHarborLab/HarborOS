import { test, expect } from "@playwright/test";
import { join } from "node:path";
import { fixtureCatalog, installSessionRoutes, json, primary } from "./helpers/session";

test.use({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true });

const stage = process.env.MISTYBERRY_BROWSER_STAGE;
const app = {
  ...fixtureCatalog.apps[0]!,
  id: "mistyberry-browser",
  name: "MistyBerry Browser",
  mbpkgBackend: true,
  intents: [{ id: "mobile-share", name: "分享到探索舱" }],
};

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => {
    if (window === window.top) sessionStorage.setItem("mistyberry-desktop-session", "browser-fixture");
  });
  await installSessionRoutes(page);
  await page.route(/\/api\/desktop\/(?:presence|companion\/snapshot)/, (route) =>
    json(route, { items: [] }),
  );
  await page.route(/\/api\/(?:desktop\/catalog|identity\/auth\/desktop-catalog)/, (route) =>
    json(route, { apps: [app] }),
  );
});

test("小屏未获浏览器权限的账号不能看到投递入口", async ({ page }) => {
  await page.route("**/api/auth/me", (route) =>
    json(route, { ...primary, isAdmin: false, allowSudo: false, allowedAppIds: [] }),
  );
  // The kernel filters the returned catalog by GrantedAppIds before synthesizing Shell permissions.
  await page.route(/\/api\/(?:desktop\/catalog|identity\/auth\/desktop-catalog)/, (route) =>
    json(route, { apps: [] }),
  );
  await page.goto("/");
  await expect(page.locator(".small-screen")).toBeVisible();
  await expect(page.getByRole("button", { name: "分享到探索舱" })).toHaveCount(0);
});

test("旧版浏览器未声明分享意图时仍保持小屏提示", async ({ page }) => {
  await page.route(/\/api\/(?:desktop\/catalog|identity\/auth\/desktop-catalog)/, (route) =>
    json(route, { apps: [{ ...app, intents: [] }] }),
  );
  await page.goto("/");
  await expect(page.locator(".small-screen")).toBeVisible();
  await expect(page.getByRole("button", { name: "分享到探索舱" })).toHaveCount(0);
});

test("手机视口从已登录的 Shell 主动投递，不读取历史消息或访问分享的链接", async ({ page }) => {
  test.skip(!stage, "Set MISTYBERRY_BROWSER_STAGE to a built Browser candidate");
  await page.route("**/api/auth/me", (route) =>
    json(route, { ...primary, isAdmin: false, allowSudo: false, allowedAppIds: [app.id] }),
  );
  const calls: string[] = [];
  const payloads: unknown[] = [];
  await page.route("**/api/apps/mistyberry-browser/**", async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    calls.push(request.method() + " " + url.pathname);
    payloads.push(request.postDataJSON());
    return json(route, { saved: true });
  });
  await page.route("https://public.test/**", (route) => {
    calls.push("unexpected navigation");
    return route.abort();
  });
  await page.route(new URL(app.entryUrl).origin + "/**", (route) => {
    const pathname = new URL(route.request().url()).pathname;
    if (pathname !== "/" && !/^\/assets\/[\w.-]+$/.test(pathname)) return route.abort();
    return route.fulfill({
      path: join(stage!, "web", pathname === "/" ? "index.html" : pathname),
      headers: {
        "Cross-Origin-Resource-Policy": "cross-origin",
        "Cross-Origin-Embedder-Policy": "require-corp",
      },
    });
  });
  await page.goto("/");
  const open = page.getByRole("button", { name: "分享到探索舱" });
  await open.tap();
  const frame = page.frameLocator(".mobile-share-window iframe");
  await frame.getByRole("combobox").selectOption("link");
  await frame.getByRole("textbox").fill("https://public.test/selected");
  expect(calls).toEqual([]);
  await frame.getByRole("button", { name: "保存到本机" }).tap();
  await expect(frame.getByRole("status")).toContainText("已保存到探索舱");
  await frame.getByRole("textbox").fill("只保存这条文字");
  await frame.getByRole("button", { name: "保存到本机" }).tap();
  await expect(frame.getByRole("status")).toContainText("已保存到探索舱");
  await frame.getByRole("combobox").selectOption("image");
  const chosen = await page.screenshot({ clip: { x: 10, y: 24, width: 220, height: 150 } });
  await frame
    .locator("input[type=file]")
    .setInputFiles({ name: "share.png", mimeType: "image/png", buffer: chosen });
  await expect(frame.locator("form img")).toBeVisible();
  expect(calls).toHaveLength(2);
  await frame.getByRole("button", { name: "保存到本机" }).tap();
  await expect(frame.getByRole("status")).toContainText("已保存到探索舱");
  expect(calls).toEqual(Array(3).fill("POST /api/apps/mistyberry-browser/scout/share"));
  expect(payloads).toEqual([
    { action: "share", kind: "link", text: "https://public.test/selected" },
    { action: "share", kind: "text", text: "只保存这条文字" },
    { action: "share", kind: "image", text: "", image: expect.stringMatching(/^\/9j\//) },
  ]);
  expect(
    await frame.locator(".share-only").evaluate((el) => el.scrollWidth <= el.clientWidth),
  ).toBeTruthy();
  await page.getByRole("button", { name: "退出分享" }).tap();
  await expect(open).toBeVisible();
  await expect(page.locator(".mobile-share-window")).toHaveCount(0);
});
