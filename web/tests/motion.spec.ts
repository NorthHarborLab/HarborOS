import { expect, test, type Page } from "@playwright/test";
import { installSession, json, primary } from "./helpers/session";

async function prepare(page: Page) {
  await installSession(page);
  await page.addInitScript(() => {
    const events: string[] = [];
    Object.defineProperty(window, "motionEvents", { value: events });
    new MutationObserver((records) => {
      for (const record of records) {
        if (record.target instanceof HTMLElement && record.target.dataset.motion)
          events.push(`${record.target.className}:${record.target.dataset.motion}`);
      }
    }).observe(document, { subtree: true, attributes: true, attributeFilter: ["data-motion"] });
  });
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["notification-center", "user-management", "desktop-example"],
      version: 1,
    }),
  );
  await page.route("**/api/identity/auth/profile", (route) =>
    json(route, { ...primary, email: "tester@example.test", hasAvatar: false }),
  );
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
}

test("GSAP interactions settle after rapid toggles and window minimize restore close", async ({
  page,
}) => {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await prepare(page);
  const start = page.getByRole("button", { name: "开始菜单", exact: true });
  const point = await start.boundingBox();
  for (let i = 0; i < 6; i++) await page.mouse.click(point!.x + 20, point!.y + 20, { delay: 20 });
  await expect(start).toHaveAttribute("aria-expanded", "false");
  await expect(page.locator(".start-menu")).toHaveCount(0);
  await start.click();
  await expect(page.locator(".start-menu")).not.toHaveAttribute("data-motion");
  await page.screenshot({ path: "test-results/DSM start menu.png" });
  await page.getByRole("button", { name: "关闭开始菜单", exact: true }).click();
  await expect(page.locator(".start-menu")).toHaveCount(0);
  await page.getByRole("button", { name: "个人中心", exact: true }).dblclick();
  const win = page.getByRole("region", { name: "个人中心", exact: true });
  await expect(win).not.toHaveAttribute("data-motion");
  await expect(
    page.frameLocator('iframe[aria-label="个人中心"]').getByRole("button", { name: "编辑资料" }),
  ).toBeVisible();
  await win.getByRole("button", { name: "最小化", exact: true }).click();
  await expect(win).not.toBeVisible();
  await page.locator(".task-app").filter({ hasText: "个人中心" }).click();
  await expect(win).toBeVisible();
  await expect(win).not.toHaveAttribute("data-motion");
  await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await expect(win).toHaveCount(0);
  await expect(page.locator("[data-motion]")).toHaveCount(0);
  const events = await page.evaluate(
    () => (window as typeof window & { motionEvents: string[] }).motionEvents,
  );
  expect(events.some((event) => event.includes("start-menu:enter"))).toBe(true);
  expect(events.some((event) => event.includes("desktop-window") && event.endsWith(":leave"))).toBe(
    true,
  );
  expect(errors).toEqual([]);
  await page.screenshot({ path: "test-results/DSM desktop.png" });
});

test("reduced motion skips transitions and switching preference clears hover transforms", async ({
  page,
}) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await prepare(page);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-menu")).toBeVisible();
  await page.getByRole("button", { name: "我的资料", exact: true }).click();
  const frame = page.frameLocator('iframe[aria-label="个人中心"]');
  await frame.getByRole("button", { name: "编辑资料", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "编辑个人资料" });
  await expect(dialog).toBeVisible();
  await expect(dialog).not.toHaveAttribute("data-motion");
  await dialog.getByRole("button", { name: "取消", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  expect(
    await page.evaluate(() => (window as typeof window & { motionEvents: string[] }).motionEvents),
  ).toEqual([]);
  await page
    .getByRole("region", { name: "个人中心" })
    .getByRole("button", { name: "关闭窗口" })
    .click();
  await page.emulateMedia({ reducedMotion: "no-preference" });
  const shortcut = page.locator('.desktop-grid .desktop-shortcut[aria-label="通知中心"]');
  await shortcut.hover();
  const icon = shortcut.locator(".shortcut-icon");
  await expect
    .poll(() => icon.evaluate((element) => getComputedStyle(element).transform))
    .not.toBe("none");
  await page.emulateMedia({ reducedMotion: "reduce" });
  await expect(icon).toHaveCSS("transform", "none");
  await expect(page.locator("[data-motion]")).toHaveCount(0);
});
