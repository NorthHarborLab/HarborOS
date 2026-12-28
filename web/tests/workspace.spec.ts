import { expect, test, type Page, type Locator } from "@playwright/test";
import {
  installSession,
  installSessionRoutes,
  json,
  primary,
  type MockDesktopStorage,
} from "./helpers/session";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";

async function prepare(page: Page) {
  const preferences = {
    themeMode: "light",
    accentColor: "#2674df",
    wallpaperId: "aurora",
    backgroundColor: "#12243b",
    shortcutAppIds: ["builtin-calculator", "builtin-calendar", "builtin-memos"],
    version: 1,
  };
  const key = "desktop-preferences:v1";
  const id = "__desktop__\u0000" + key;
  const storage: MockDesktopStorage = {
    rows: new Map([
      [id, { appId: "__desktop__", key, value: preferences, revision: 1, expiresAt: null }],
    ]),
    updatedAt: null,
  };
  await installSession(page, primary, storage);
  await page.route("**/api/auth/preferences", (route) => json(route, {}));
  await page.goto("/");
  await expect(page.locator(".desktop-shortcut")).toHaveCount(3);
  await expect(page.locator(".desktop-toast")).toHaveCount(0);
  return () => storage.rows.get(id)?.value as typeof preferences;
}
const shortcut = (page: Page, name: string) =>
  page.locator(".desktop-shortcut").getByText(name, { exact: true });
async function layout(win: Locator, name: string) {
  await win.getByRole("button", { name: "窗口布局", exact: true }).click();
  await win.getByRole("button", { name, exact: true }).click();
}

test("layout marquee, group drag, bulk folders and deletion support undo with persistent preferences", async ({
  page,
}) => {
  const preferences = await prepare(page);
  await expect(page.locator(".desktop-brand, .desktop-welcome, .desktop-bottom-note")).toHaveCount(
    0,
  );
  const emptyCell = page.locator('[data-cell="4:2"]');
  await emptyCell.hover();
  await expect(emptyCell).toHaveCSS("background-color", "rgba(0, 0, 0, 0)");
  const first = page.locator('[data-entry-id="app:builtin-calculator"]');
  const second = page.locator('[data-entry-id="app:builtin-calendar"]');
  const a = (await first.boundingBox())!,
    b = (await second.boundingBox())!;
  await page.mouse.move(a.x + 1, a.y + a.height + 8);
  await page.mouse.down();
  await page.mouse.move(b.x + b.width - 1, a.y + 2, { steps: 8 });
  await expect(page.locator(".desktop-selection")).toBeVisible();
  await page.mouse.up();
  await expect(page.locator(".shortcut-group.selected")).toHaveCount(2);
  await first.locator(".desktop-shortcut").dragTo(page.locator('[data-cell="4:2"]'));
  await expect(first).toHaveAttribute("data-col", "4");
  await expect(second).toHaveAttribute("data-col", "5");
  await expect(second).toHaveAttribute("data-row", "2");
  await first.locator(".desktop-shortcut").click({ button: "right" });
  await page.getByRole("menuitem", { name: "放入新文件夹" }).click();
  await expect(page.locator(".desktop-shortcut")).toHaveCount(2);
  await page.locator(".desktop-grid-scroll").focus();
  await page.keyboard.press("Control+z");
  await expect(page.locator(".desktop-shortcut")).toHaveCount(3);
  await shortcut(page, "计算器").click();
  await shortcut(page, "日历").click({ modifiers: ["Control"] });
  await shortcut(page, "计算器").click({ button: "right" });
  await page.getByRole("menuitem", { name: "删除", exact: true }).click();
  await chooseDesktopMessage(page, "删除", "删除桌面图标");
  await expect(page.locator(".desktop-shortcut")).toHaveCount(1);
  await expect.poll(() => preferences().shortcutAppIds).toEqual(["builtin-memos"]);
  await page.locator(".desktop-grid-scroll").focus();
  await page.keyboard.press("Control+z");
  await expect
    .poll(() => preferences().shortcutAppIds)
    .toEqual(["builtin-calculator", "builtin-calendar", "builtin-memos"]);
  await page.reload();
  await expect(first).toHaveAttribute("data-col", "4");
  await expect(second).toHaveAttribute("data-col", "5");
  await expect(page.locator(".desktop-shortcut")).toHaveCount(3);
});

test("layout split windows and taskbar buttons restore across reload, with module minimums respected", async ({
  page,
}) => {
  await prepare(page);
  await shortcut(page, "计算器").dblclick();
  const calc = page.getByRole("region", { name: "计算器", exact: true });
  await expect(calc).not.toHaveAttribute("data-motion");
  await layout(calc, "靠左分屏");
  await expect.poll(async () => Math.round((await calc.boundingBox())!.width)).toBe(640);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "备忘列表" }).click();
  const memos = page.getByRole("region", { name: "备忘列表", exact: true });
  await expect(memos).not.toHaveAttribute("data-motion");
  await layout(memos, "靠右分屏");
  await expect.poll(async () => Math.round((await memos.boundingBox())!.x)).toBe(640);
  await memos.getByRole("button", { name: "最小化", exact: true }).click();
  await expect(memos).toBeHidden();
  await calc.getByRole("button", { name: "保持最前", exact: true }).click();
  await expect(calc.getByRole("button", { name: "取消保持最前" })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await expect(page.locator(".task-app")).toHaveCount(2);
  await page.reload();
  await expect(calc).toBeVisible();
  await expect(calc.getByRole("button", { name: "取消保持最前" })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await expect(memos).toBeHidden();
  await page.locator(".task-app").filter({ hasText: "备忘列表" }).click();
  await expect(memos).toBeVisible();
  await expect.poll(async () => Math.round((await memos.boundingBox())!.x)).toBe(640);
  await page.screenshot({ path: "test-results/Workspace split.png" });
  await calc.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await page.setViewportSize({ width: 1024, height: 768 });
  await memos.getByRole("button", { name: "窗口布局", exact: true }).click();
  await expect(memos.getByRole("button", { name: "靠左分屏" })).toBeDisabled();
});

test("workspace restore rechecks permissions and never recreates a removed package", async ({
  page,
}) => {
  await installSession(page);
  let allowed = true,
    installed = true;
  await page.route("**/api/desktop/catalog**", (route) =>
    json(route, { apps: allowed && installed ? [{ permissions: ["workspace-test/read"] }] : [] }),
  );
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: installed
        ? [
            {
              id: "desktop-example",
              name: "受限应用",
              description: "",
              icon: "Box",
              version: "1.0.0",
              entryUrl: "http://127.0.0.1:5681/",
              protocolVersion: 1,
              permissions: ["workspace-test/read"],
              defaultSize: { width: 800, height: 500 },
              minSize: { width: 400, height: 300 },
            },
          ]
        : [],
    }),
  );
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator('.start-app[data-app-id="desktop-example"]').click();
  await expect(
    page.frameLocator('iframe[aria-label="受限应用"]').getByText("已连接桌面", { exact: true }),
  ).toBeVisible({ timeout: 15000 });
  await page.reload();
  await expect(
    page.frameLocator('iframe[aria-label="受限应用"]').getByText("已连接桌面", { exact: true }),
  ).toBeVisible({ timeout: 15000 });
  allowed = false;
  await page.reload();
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await expect(page.locator(".desktop-window")).toHaveCount(0);
  allowed = true;
  await page.reload();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator('.start-app[data-app-id="desktop-example"]').click();
  await expect(
    page.frameLocator('iframe[aria-label="受限应用"]').getByText("已连接桌面", { exact: true }),
  ).toBeVisible({ timeout: 15000 });
  installed = false;
  await page.reload();
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await expect(page.locator(".desktop-window")).toHaveCount(0);
});

test("layout quadrant preview, snap position and theme persist in a single desktop", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1440, height: 1000 });
  await prepare(page);
  await shortcut(page, "计算器").dblclick();
  const calc = page.locator('.desktop-window[aria-label="计算器"]');
  await expect(calc).toBeVisible();
  await expect(calc).not.toHaveAttribute("data-motion");
  await layout(calc, "左上分屏");
  await expect.poll(async () => Math.round((await calc.boundingBox())!.height)).toBe(480);
  await calc.locator(".window-title").hover();
  await page.mouse.down();
  await page.mouse.move(1420, 980, { steps: 6 });
  await expect(page.locator(".snap-preview")).toBeVisible();
  await page.mouse.up();
  await expect.poll(async () => Math.round((await calc.boundingBox())!.x)).toBe(720);
  await expect(page.getByLabel("切换虚拟桌面")).toHaveCount(0);
  await expect(page.getByRole("button", { name: "新建桌面" })).toHaveCount(0);
  await expect(page.locator(".task-app")).toHaveCount(1);
  await page.keyboard.press("Control+k");
  const search = page.getByRole("combobox", { name: "搜索应用与命令" });
  await search.fill("工作区");
  await expect(page.locator(".command-results [role=option]")).toHaveCount(0);
  await search.fill("虚拟桌面");
  await expect(page.locator(".command-results [role=option]")).toHaveCount(0);
  await search.fill("切换深浅色");
  await search.press("Enter");
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await page.reload();
  await expect(calc).toBeVisible();
  await expect.poll(async () => Math.round((await calc.boundingBox())!.y)).toBe(480);
});

test("layout opens an authenticated browser tab with independent windows across reloads", async ({
  page,
  context,
}) => {
  await installSessionRoutes(context);
  await prepare(page);
  await shortcut(page, "计算器").dblclick();
  const calc = page.getByRole("region", { name: "计算器", exact: true });
  await expect(calc).toBeVisible();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  const opened = context.waitForEvent("page");
  await page.getByRole("button", { name: "新建浏览器标签页" }).click();
  const other = await opened;
  await expect(other.getByRole("button", { name: "开始菜单" })).toBeEnabled();
  expect(await other.evaluate(() => window.opener === null)).toBe(true);
  expect(other.url()).toBe(page.url());
  await expect(other.locator(".task-app")).toHaveCount(0);
  await other.getByRole("button", { name: "开始菜单" }).click();
  await other.locator(".start-app").filter({ hasText: "日历" }).click();
  const calendar = other.getByRole("region", { name: "日历", exact: true });
  await expect(calendar).toBeVisible();
  await page.reload();
  await expect(calc).toBeVisible();
  await expect(page.locator(".task-app")).toHaveCount(1);
  await other.reload();
  await expect(calendar).toBeVisible();
  await expect(other.locator(".task-app")).toHaveCount(1);
  await other.close();
  await expect(calc).toBeVisible();
});

test("layout reports a blocked new tab without changing the current desktop", async ({ page }) => {
  await prepare(page);
  await shortcut(page, "计算器").dblclick();
  await page.evaluate(() => {
    window.open = () => null;
  });
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "新建浏览器标签页" }).click();
  await expect(page.locator(".desktop-toast")).toContainText("浏览器已拦截新标签页");
  await expect(page.getByRole("region", { name: "计算器", exact: true })).toBeVisible();
  await expect(page.locator(".task-app")).toHaveCount(1);
});

test("layout keeps only Start before the running applications", async ({ page }) => {
  await prepare(page);
  await shortcut(page, "计算器").dblclick();
  await expect(page.locator(".task-app")).toHaveCount(1);
  await expect(page.locator(".task-view-button, .window-switcher")).toHaveCount(0);
  await expect(page.locator(".taskbar").getByRole("button", { name: "搜索与命令" })).toHaveCount(0);
  await expect(page.locator(".start-button + .taskbar-divider + .task-apps")).toBeVisible();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(
    page.locator(".start-menu").getByRole("button", { name: "新建浏览器标签页" }),
  ).toBeInViewport();
});

test("layout filters and launches apps through Start search", async ({ page }) => {
  await prepare(page);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  const search = page.getByRole("textbox", { name: "搜索应用", exact: true });
  await expect(search).toBeFocused();
  await search.fill("计算器");
  const result = page.locator(".start-app");
  await expect(result).toHaveCount(1);
  await expect(result).toContainText("计算器");
  await result.click();
  await expect(page.getByRole("region", { name: "计算器", exact: true })).toBeVisible();
  await expect(page.locator(".start-menu")).toHaveCount(0);
});
