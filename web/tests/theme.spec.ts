import { resolveAccentColor } from "../packages/ui/src/theme";
import { expect, test, type Page } from "@playwright/test";
import type { DesktopPreferences } from "@desktop/core";
import { installSession, json, primary } from "./helpers/session";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";

async function prepare(page: Page) {
  await installSession(page);
  const state = {
    saved: {
      themeMode: "light",
      accentColor: "#2674df",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["desktop-example", "user-management", "notification-center"],
      version: 1,
    } as DesktopPreferences,
    writes: [] as DesktopPreferences[],
    conflict: false,
  };
  await page.route("**/api/identity/auth/desktop-preferences", (route) => {
    if (route.request().method() === "PUT") {
      const value = route.request().postDataJSON() as DesktopPreferences;
      state.writes.push(value);
      if (state.conflict) return json(route, { message: "设置已更新，请重新加载" }, 409);
      state.saved = { ...value, version: value.version + 1 };
    }
    return json(route, state.saved);
  });
  await page.route("**/api/identity/auth/profile", (route) =>
    json(route, { ...primary, email: "tester@example.test", hasAvatar: false }),
  );
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  return state;
}

async function settings(page: Page) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "个性化", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "桌面个性化" });
  await expect(dialog).toBeVisible();
  return dialog;
}

async function openApp(page: Page, name: string) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: name }).click();
  const frame = page.frameLocator(`iframe[aria-label="${name}"]`);
  await expect(frame.locator("html")).toHaveAttribute("data-theme");
  return frame;
}

test("theme layout persists settings, resets drafts and synchronizes open and newly opened packages", async ({
  page,
}) => {
  const state = await prepare(page);
  let dialog = await settings(page);
  await dialog.getByRole("radio", { name: "暗色", exact: true }).check();
  await dialog.getByRole("button", { name: "紫罗兰", exact: true }).click();
  await dialog.getByRole("button", { name: "重置", exact: true }).click();
  await expect(dialog.getByRole("radio", { name: "浅色", exact: true })).toBeChecked();
  await expect(dialog.getByRole("button", { name: "Windows 蓝", exact: true })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await dialog.getByRole("radio", { name: "暗色", exact: true }).check();
  await dialog.getByRole("button", { name: "取消", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("data-theme", "light");
  expect(state.writes).toHaveLength(0);
  const profile = await openApp(page, "个人中心");
  dialog = await settings(page);
  await dialog.getByRole("radio", { name: "暗色", exact: true }).check();
  await dialog.getByRole("button", { name: "紫罗兰", exact: true }).click();
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  expect(state.saved).toMatchObject({ themeMode: "dark", accentColor: "#7c3aed", version: 2 });
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(profile.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(profile.locator("html")).toHaveCSS(
    "--accent",
    resolveAccentColor(state.saved.accentColor, "dark"),
  );
  await expect(profile.getByRole("button", { name: "编辑资料" })).toBeVisible();
  await page.screenshot({ path: "test-results/Dark personal center.png" });
  const notifications = await openApp(page, "通知中心");
  await expect(notifications.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(notifications.locator("html")).toHaveCSS(
    "--accent",
    resolveAccentColor(state.saved.accentColor, "dark"),
  );
  const example = await openApp(page, "桌面实验室");
  await expect(example.locator("html")).toHaveAttribute("data-theme", "dark");
  await page.reload();
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(page.locator("html")).toHaveCSS(
    "--accent",
    resolveAccentColor(state.saved.accentColor, "dark"),
  );
  for (const width of [1024, 1366]) {
    await page.setViewportSize({ width, height: 768 });
    dialog = await settings(page);
    await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeInViewport();
    await expect(dialog).not.toHaveAttribute("data-motion");
    await page.screenshot({ path: `test-results/Dark preferences ${width}.png` });
    await dialog.getByRole("button", { name: "取消", exact: true }).click();
    await expect(dialog).not.toBeVisible();
  }
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-menu")).not.toHaveAttribute("data-motion");
  await page.screenshot({ path: "test-results/Dark start menu.png" });
});

test("login artwork is available as synchronized desktop wallpaper", async ({ page }) => {
  const state = await prepare(page);
  const dialog = await settings(page);
  for (const name of ["深港灯塔", "石墨门户", "静谧控制台"])
    await expect(dialog.getByRole("button", { name, exact: true })).toBeVisible();

  for (const path of ["deep-mistyberry.png", "graphite-gateway.png", "quiet-console.png"])
    expect((await page.request.get(`/login-assets/${path}`)).ok()).toBe(true);

  await dialog.getByRole("button", { name: "深港灯塔", exact: true }).click();
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  expect(state.saved.wallpaperId).toBe("deep-mistyberry");
  await expect(page.locator("main.desktop")).toHaveCSS("background-image", /deep-mistyberry\.png/);

  await page.reload();
  await expect(page.locator("main.desktop")).toHaveCSS("background-image", /deep-mistyberry\.png/);
});

test("system appearance updates live, fixed mode overrides it, and conflicts can reload the authoritative theme", async ({
  page,
}) => {
  await page.emulateMedia({ colorScheme: "dark" });
  const state = await prepare(page);
  const profile = await openApp(page, "个人中心");
  let dialog = await settings(page);
  await dialog.getByRole("radio", { name: "跟随系统", exact: true }).check();
  await dialog.getByLabel("自定义主题色").fill("#ffeeaa");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  await expect(profile.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(profile.locator("html")).toHaveCSS("--on-accent", "#000000");
  await page.emulateMedia({ colorScheme: "light" });
  await expect(page.locator("html")).toHaveAttribute("data-theme", "light");
  await expect(profile.locator("html")).toHaveAttribute("data-theme", "light");
  expect(state.saved.themeMode).toBe("system");
  dialog = await settings(page);
  state.conflict = true;
  await dialog.getByRole("radio", { name: "暗色", exact: true }).check();
  await dialog.getByRole("button", { name: "松石绿", exact: true }).click();
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog.getByRole("alert")).toBeVisible();
  await expect(dialog.getByRole("radio", { name: "暗色", exact: true })).toBeChecked();
  expect(state.saved.themeMode).toBe("system");
  await dialog.getByRole("button", { name: "重新加载服务端设置" }).click();
  await chooseDesktopMessage(page, "确认", "请确认");
  await expect(dialog).not.toBeVisible();
  await expect(page.locator("html")).toHaveAttribute("data-theme", "light");
  await expect(profile.locator("html")).toHaveCSS("--accent", "#ffeeaa");
  state.conflict = false;
  dialog = await settings(page);
  await dialog.getByRole("radio", { name: "浅色", exact: true }).check();
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  await page.emulateMedia({ colorScheme: "dark" });
  await expect(profile.locator("html")).toHaveAttribute("data-theme", "light");
});
