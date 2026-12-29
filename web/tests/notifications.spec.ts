import { minimizeAndRestore } from "./helpers/windowState";
import { directCall } from "./helpers/sdk";
import { expect, test, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json, modulePort, primary } from "./helpers/session";

async function fixture(page: Page, initialActions = ["read", "mark-read"]) {
  await installSession(page);
  const state = {
    actions: initialActions,
    denied: false,
    writes: [] as string[],
    account: primary.id,
    allowExample: true,
  };
  const messages = Array.from({ length: 32 }, (_, index) => ({
    id: `message-${index}`,
    severity: index % 2 ? "info" : "warning",
    source: index % 2 ? "reports" : "approvals",
    title: `工作通知 ${index + 1}`,
    body: index === 0 ? "" : `通知正文 ${index + 1}`,
    isRead: index === 31,
    createdAtMs: Date.UTC(2026, 9, 6, 12, 0, -index),
  }));
  const owned = () => (state.account === primary.id ? messages : []);
  const inboxPage = () => {
    const items = owned();
    return {
      items,
      unreadCount: items.filter((message) => !message.isRead).length,
    };
  };
  const filteredCatalog = () => ({
    apps: fixtureCatalog.apps.filter((app) => app.id !== "desktop-example" || state.allowExample),
  });
  await page.route("**/api/desktop/catalog**", (route) => json(route, filteredCatalog()));
  await page.route("**/api/identity/auth/desktop-catalog**", (route) =>
    json(route, filteredCatalog()),
  );
  await page.route("**/api/auth/me", (route) =>
    json(route, {
      ...primary,
      id: state.account,
      isAdmin: false,
      allowSudo: false,
      sudoActive: false,
      totpEnabled: false,
      allowedAppIds: fixtureCatalog.apps
        .filter((app) => app.id !== "desktop-example" || state.allowExample)
        .map((app) => app.id),
    }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["notification-center", "desktop-example"],
      version: 1,
    }),
  );
  await page.route("**/api/desktop/inbox", (route) => {
    if (state.denied || !state.actions.includes("read"))
      return json(route, { code: "forbidden", message: "通知查看权限已撤销" }, 403);
    return json(route, inboxPage());
  });
  await page.route("**/api/desktop/inbox/*/read", (route) => {
    const match = route.request().url().match(/\/api\/desktop\/inbox\/([^/?]+)\/read/);
    const messageId = match?.[1] ? decodeURIComponent(match[1]) : "";
    state.writes.push(messageId);
    if (!state.actions.includes("mark-read"))
      return json(route, { code: "forbidden", message: "没有已读权限" }, 403);
    const target = owned().find((message) => message.id === messageId);
    if (target) {
      target.isRead = true;
    }
    return json(route, inboxPage());
  });
  await page.route("**/api/desktop/inbox/read-all", (route) => {
    if (!state.actions.includes("mark-read"))
      return json(route, { code: "forbidden", message: "没有已读权限" }, 403);
    for (const message of owned()) {
      message.isRead = true;
    }
    return json(route, inboxPage());
  });
  return state;
}
async function openCenter(page: Page) {
  await page.goto("/");
  await page
    .locator(".desktop-grid")
    .getByRole("button", { name: "通知中心", exact: true })
    .dblclick();
  const frame = page.frameLocator('iframe[aria-label="通知中心"]');
  await expect(frame.getByRole("button", { name: /工作通知 1 / })).toBeVisible();
  return frame;
}

test("notification center layout reads pages, preserves filter, writes listed ID and synchronizes badge", async ({
  page,
}) => {
  const state = await fixture(page);
  const frame = await openCenter(page);
  await frame.getByRole("button", { name: /工作通知 1 / }).click();
  await expect(frame.getByRole("article")).toContainText("工作通知 1");
  expect(state.writes).toHaveLength(0);
  await frame.getByRole("button", { name: "标记已读", exact: true }).click();
  await expect.poll(() => state.writes.length).toBe(1);
  expect(state.writes[0]).toBe("message-0");
  await expect(frame.locator(".read-status")).toHaveText("已读");
  await expect(page.locator('[data-entry-id="app:notification-center"] .app-badge')).toHaveText(
    "30",
  );
  await expect(frame.getByRole("button", { name: /工作通知 32 / })).toBeVisible();
  await frame.getByRole("button", { name: "未读通知", exact: true }).click();
  await expect(frame.getByRole("button", { name: /工作通知 1 / })).toHaveCount(0);
  await expect(frame.getByRole("button", { name: "下一页" })).toBeDisabled();
  await frame.getByRole("button", { name: /工作通知 2 / }).click();
  await page.screenshot({ path: "test-results/Notification center.png" });
  for (const size of [
    { width: 1024, height: 768 },
    { width: 1366, height: 900 },
  ]) {
    await page.setViewportSize(size);
    expect(
      await page
        .frames()
        .find((item) => item.url().includes(`:${modulePort(5682)}`))!
        .evaluate(() => document.documentElement.scrollWidth === innerWidth),
    ).toBe(true);
  }
  await page.reload();
  await expect(page.locator('iframe[aria-label="通知中心"]')).toBeVisible();
  await expect(frame.getByRole("button", { name: "未读通知", exact: true })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await expect(frame.getByRole("button", { name: /工作通知 1 / })).toHaveCount(0);
  state.account = "10000000-0000-0000-0000-000000000002";
  // The second account has no saved filters or windows.
  await page.route(/\/api\/desktop\/storage(?:\?|$)/, (route) =>
    json(route, { entries: [], updatedAt: null }),
  );
  await page.reload();
  const secondFrame = page.frameLocator('iframe[aria-label="通知中心"]');
  if (!(await secondFrame.getByText("暂无通知", { exact: true }).isVisible().catch(() => false))) {
    await page
      .locator(".desktop-grid")
      .getByRole("button", { name: "通知中心", exact: true })
      .dblclick();
  }
  await expect(secondFrame.getByText("暂无通知", { exact: true })).toBeVisible();
  await expect(secondFrame.getByRole("button", { name: "全部通知", exact: true })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
});

test("ordinary modules cannot request global inbox scope and cross-account read stays isolated", async ({
  page,
}) => {
  const state = await fixture(page, ["read"]);
  await openCenter(page);
  await page
    .locator('.desktop-window[aria-label="通知中心"]')
    .getByRole("button", { name: "最小化" })
    .click();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "桌面实验室" }).click();
  await expect(
    page.frameLocator('iframe[aria-label="桌面实验室"]').getByText("已连接桌面", { exact: true }),
  ).toBeVisible();
  const example = page.frames().find((item) => item.url().includes(`:${modulePort(5681)}`))!;
  const response = await directCall(example, "notifications.list", {
    appId: "",
    accountId: "other",
    limit: 30,
  });
  expect(response).toMatchObject({ ok: true, result: { items: [] } });
  expect(state.writes).toHaveLength(0);
});

test("permission hides unauthorized entries and closes an open package after access revocation", async ({
  page,
}) => {
  const state = await fixture(page, ["read"]);
  state.allowExample = false;
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-menu")).not.toContainText("桌面实验室");
  state.allowExample = true;
  await page.reload();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "桌面实验室" }).click();
  await expect(page.locator('iframe[aria-label="桌面实验室"]')).toBeVisible();
  state.allowExample = false;
  await page.evaluate(() => document.dispatchEvent(new Event("visibilitychange")));
  await expect(page.locator('iframe[aria-label="桌面实验室"]')).toHaveCount(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-menu")).not.toContainText("桌面实验室");
});

test("permission server denial clears loaded content and preserves a visible error", async ({
  page,
}) => {
  const state = await fixture(page);
  const frame = await openCenter(page);
  await frame.getByRole("button", { name: /工作通知 1 / }).click();
  state.denied = true;
  await frame.getByRole("button", { name: "刷新通知" }).click();
  await expect(frame.getByRole("alert")).toContainText("通知查看权限已撤销");
  await expect(frame.getByRole("heading", { name: "工作通知 1", exact: true })).toHaveCount(0);
  await expect(frame.locator(".message-row")).toHaveCount(0);
});

test("minimize retains notification page, filter, selection and scroll without reloading the list", async ({
  page,
}) => {
  await fixture(page);
  let reads = 0;
  page.on("request", (request) => {
    if (request.url().endsWith("/api/desktop/inbox")) reads++;
  });
  const frame = await openCenter(page);
  const win = page.locator('.desktop-window[aria-label="通知中心"]');
  await frame.getByRole("button", { name: "未读通知", exact: true }).click();
  await frame.getByRole("button", { name: /工作通知 20 / }).click();
  const scroll = frame.locator(".list-scroll");
  const top = await scroll.evaluate((element) => {
    element.scrollTop = 420;
    return element.scrollTop;
  });
  const before = reads;
  await minimizeAndRestore(page, win, "通知中心");
  expect(await scroll.evaluate((element) => element.scrollTop)).toBe(top);
  await expect(frame.getByRole("button", { name: /工作通知 20 / })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await expect(frame.getByRole("button", { name: "未读通知", exact: true })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  expect(reads).toBe(before);
  await frame.getByRole("button", { name: /工作通知 31 / }).click();
  const secondPageReads = reads;
  await minimizeAndRestore(page, win, "通知中心", "start");
  await expect(frame.getByRole("button", { name: /工作通知 31 / })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  expect(reads).toBe(secondPageReads);
});
