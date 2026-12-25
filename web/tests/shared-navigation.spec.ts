import { expect, test, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json, modulePort } from "./helpers/session";
import { directCall } from "./helpers/sdk";

function navigation(name = "共享实验室") {
  return {
    visible: true,
    menuKey: "laboratory",
    name,
    icon: "lucide:microscope",
    sort: 10,
    categories: [
      { key: "work", name: "共享工作", icon: "lucide:folder", sort: 10 },
      { key: "tools", name: "实验工具", icon: "lucide:flask-conical", sort: 20 },
    ],
  };
}

async function prepare(page: Page) {
  await installSession(page);
  const state = {
    apps: [{ ...fixtureCatalog.apps[0]!, navigation: navigation() }],
    reads: 0,
    catalogStatus: 200,
  };
  await page.route("**/api/identity/auth/desktop-catalog", (route) => {
    state.reads++;
    if (state.catalogStatus !== 200)
      return json(route, { message: "目录暂时不可用" }, state.catalogStatus);
    return json(route, { apps: state.apps });
  });
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  return state;
}

async function refresh(page: Page, state: { reads: number }) {
  const before = state.reads;
  await page.evaluate(() => document.dispatchEvent(new Event("visibilitychange")));
  await expect.poll(() => state.reads).toBeGreaterThan(before);
}

test("shared navigation drives names, categories and hidden search", async ({ page }) => {
  const state = await prepare(page);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "共享实验室" })).toBeVisible();
  await expect(page.getByRole("button", { name: "共享工作" })).toBeVisible();
  await expect(page.getByText("实验工具", { exact: true })).toBeVisible();
  state.apps[0]!.navigation.visible = false;
  await refresh(page, state);
  await expect(page.locator(".start-app").filter({ hasText: "共享实验室" })).toHaveCount(0);
  await expect(page.getByRole("button", { name: "共享工作" })).toHaveCount(0);
  await page.locator(".start-menu input").fill("实验室");
  await expect(page.locator(".start-app")).toHaveCount(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".desktop-shortcut").filter({ hasText: "共享实验室" })).toBeVisible();
});

test("start menu keeps categories on one row and selects overflow categories from more", async ({
  page,
}) => {
  await installSession(page);
  const categoryNames = [
    "基础工具",
    "组织与权限",
    "账号安全",
    "基础配置",
    "消息中心",
    "审计与运行",
    "AI 服务",
    "客户中心",
    "文件存储",
    "其他应用",
  ];
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: categoryNames.map((name, index) => ({
        ...fixtureCatalog.apps[0]!,
        id: `overflow-app-${index}`,
        name: `${name}应用`,
        navigation: {
          visible: true,
          menuKey: `overflow-app-${index}`,
          name: `${name}应用`,
          icon: "lucide:folder",
          sort: index,
          categories: [
            { key: `overflow-category-${index}`, name, icon: "lucide:folder", sort: index },
          ],
        },
      })),
    }),
  );
  await page.setViewportSize({ width: 1024, height: 720 });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  const categories = page.getByRole("navigation", { name: "应用分类" });
  const directButtons = categories.locator(":scope > button");
  await expect(page.getByTestId("category-overflow")).toBeVisible();
  const buttonBounds = await directButtons.evaluateAll((buttons) =>
    buttons.map((button) => button.getBoundingClientRect().top),
  );
  expect(new Set(buttonBounds.map((top) => Math.round(top))).size).toBe(1);
  await page.getByTestId("category-overflow").hover();
  const overflow = page.getByRole("menu", { name: "更多分类" });
  await expect(overflow).toBeVisible();
  const target = overflow.getByRole("menuitem").first();
  const selectedName = (await target.innerText()).trim();
  const triggerBounds = await page.getByTestId("category-overflow").boundingBox();
  const menuBounds = await overflow.boundingBox();
  expect(triggerBounds).not.toBeNull();
  expect(menuBounds).not.toBeNull();
  await page.mouse.move(
    triggerBounds!.x + triggerBounds!.width / 2,
    triggerBounds!.y + triggerBounds!.height,
  );
  await page.waitForTimeout(120);
  await page.mouse.move(menuBounds!.x + menuBounds!.width / 2, menuBounds!.y + 8);
  await expect(overflow).toBeVisible();
  await target.click();
  const trigger = page.getByTestId("category-overflow");
  await expect(trigger).toContainText(selectedName);
  await trigger.hover();
  await expect(overflow).toBeVisible();
});

test("menu refresh preserves a running draft but package removal immediately closes it", async ({
  page,
}) => {
  const state = await prepare(page);
  let notificationReads = 0;
  await page.route("**/api/notification/desktop/messages?**", (route) => {
    notificationReads += 1;
    return json(route, {
      items: [],
      nextCursor: null,
      summary: { cursor: "1", inboxUnreadCount: 0, modules: [] },
    });
  });
  await page.locator(".desktop-shortcut").filter({ hasText: "共享实验室" }).dblclick();
  const win = page.locator(".desktop-window");
  const frame = page.frameLocator(".desktop-window iframe");
  await expect(frame.getByText("已连接桌面", { exact: true })).toBeVisible();
  const app = page.frames().find((entry) => entry.url().includes(`:${modulePort(5681)}/`))!;
  const originalDocument = await app.evaluateHandle(() => document);
  const draft = Array.from({ length: 100 }, (_, index) => `保留草稿 ${index}`).join("\n");
  expect(
    await directCall(app, "storage.set", {
      key: "navigation-draft",
      value: draft,
      options: { ttlMs: null },
    }),
  ).toMatchObject({ ok: true, result: { revision: 1 } });
  await directCall(app, "window.setDirty", { dirty: true });
  const scrollTop = await frame.locator(".experiments").evaluate((element) => {
    element.scrollTop = 180;
    return element.scrollTop;
  });
  expect(scrollTop).toBeGreaterThan(0);
  await win.getByRole("button", { name: "最小化", exact: true }).click();
  await expect(win).toBeHidden();
  state.apps[0]!.navigation = { ...navigation("重命名实验室"), visible: false };
  await refresh(page, state);
  await expect(page.locator(".task-app")).toContainText("重命名实验室");
  await page.locator(".task-app").click();
  await expect(win).toBeVisible();
  expect(await originalDocument.evaluate((original) => original === document)).toBe(true);
  expect(await directCall(app, "storage.get", { key: "navigation-draft" })).toMatchObject({
    ok: true,
    result: { value: draft },
  });
  expect(await directCall(app, "notifications.list", {})).toMatchObject({ ok: true });
  expect(notificationReads).toBe(1);
  expect(await frame.locator(".experiments").evaluate((element) => element.scrollTop)).toBe(
    scrollTop,
  );
  await expect(win.getByLabel("有未保存内容")).toBeVisible();
  state.catalogStatus = 503;
  await refresh(page, state);
  await expect(page.getByText("目录暂时不可用", { exact: true })).toBeVisible();
  await expect(win).toHaveCount(1);
  expect(await originalDocument.evaluate((original) => original === document)).toBe(true);
  await expect(win.getByLabel("有未保存内容")).toBeVisible();
  expect(await directCall(app, "notifications.list", {})).toMatchObject({ ok: true });
  expect(notificationReads).toBe(2);
  state.catalogStatus = 200;
  state.apps = [];
  await refresh(page, state);
  await expect(win).toHaveCount(0);
  await expect(page.locator(".desktop-window iframe")).toHaveCount(0);
  await expect(page.getByRole("dialog", { name: "请确认", exact: true })).toHaveCount(0);
  await expect(page.locator(".task-app").filter({ hasText: "重命名实验室" })).toHaveCount(0);
  await expect(page.locator(".desktop-shortcut").filter({ hasText: "重命名实验室" })).toHaveCount(
    0,
  );
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "重命名实验室" })).toHaveCount(0);
  expect(notificationReads).toBe(2);
});

test("shared names preserve a module supplied custom window title", async ({ page }) => {
  const state = await prepare(page);
  await page.locator(".desktop-shortcut").filter({ hasText: "共享实验室" }).dblclick();
  const frame = page.frameLocator(".desktop-window iframe");
  await expect(frame.getByText("已连接桌面", { exact: true })).toBeVisible();
  await frame.getByTestId("window.setTitle").click();
  await frame.getByLabel("窗口标题", { exact: true }).fill("尚未提交的审批单");
  await frame.getByRole("button", { name: "执行", exact: true }).click();
  await expect(page.locator(".task-app")).toContainText("尚未提交的审批单");
  state.apps[0]!.navigation.name = "新的共享名称";
  await refresh(page, state);
  await expect(page.locator(".desktop-shortcut").filter({ hasText: "新的共享名称" })).toBeVisible();
  await expect(page.locator(".task-app")).toContainText("尚未提交的审批单");
});
