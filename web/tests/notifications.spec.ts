import { minimizeAndRestore } from "./helpers/windowState";
import { directCall } from "./helpers/sdk";
import { expect, test, type Page } from "@playwright/test";
import type { DesktopNotification, DesktopNotificationSummary } from "@desktop/contracts";
import { fixtureCatalog, installSession, json, modulePort, primary } from "./helpers/session";

async function fixture(page: Page, initialActions = ["read", "mark-read"]) {
  await installSession(page);
  const state = {
    actions: initialActions,
    denied: false,
    writes: [] as Array<{ appId: string; messageIds: string[] }>,
    account: primary.id,
  };
  const messages: DesktopNotification[] = Array.from({ length: 32 }, (_, index) => ({
    id: `message-${index}`,
    appId: index % 2 ? "reports" : "approvals",
    type: index % 2 ? "system" : "module",
    title: `工作通知 ${index + 1}`,
    body: index === 0 ? null : `通知正文 ${index + 1}`,
    reference: null,
    showToast: false,
    showInInbox: true,
    countsTowardBadge: true,
    createdAt: new Date(Date.UTC(2026, 9, 6, 12, 0, -index)).toISOString(),
    expiresAt: null,
    readAt: index === 31 ? "2026-10-06T12:00:00Z" : null,
  }));
  const owned = () => (state.account === primary.id ? messages : []);
  const summary = (): DesktopNotificationSummary => ({
    cursor: String(state.writes.length + 1),
    inboxUnreadCount: owned().filter((message) => !message.readAt).length,
    modules: [],
  });
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: fixtureCatalog.apps.map((app) =>
        app.id === "notification-center"
          ? {
              ...app,
              navigation: {
                visible: state.actions.includes("read"),
                menuKey: "notification.inbox",
                name: "通知中心",
                icon: "Bell",
                sort: 1,
                categories: [
                  { key: "catalog.notification", name: "消息中心", icon: "Bell", sort: 1 },
                  { key: "notification.inbox", name: "个人站内信", sort: 1 },
                ],
              },
            }
          : app,
      ),
    }),
  );
  await page.route("**/api/identity/auth/me", (route) =>
    json(route, {
      ...primary,
      id: state.account,
      email: "tester@example.test",
      mfaEnabled: true,
      mfaRequired: false,
      mfaEmergencyDisabled: false,
      step: "authenticated",
      sessionId: "fixture",
      expiresAt: "2099-01-01T00:00:00Z",
    }),
  );
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "notification.inbox", actions: state.actions }],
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
  await page.route("**/api/notification/desktop/summary", (route) => json(route, summary()));
  await page.route("**/api/notification/desktop/messages?**", (route) => {
    if (state.denied || !state.actions.includes("read"))
      return json(route, { code: "forbidden", message: "通知查看权限已撤销" }, 403);
    const query = new URL(route.request().url()).searchParams;
    const rows = owned().filter(
      (message) =>
        (!query.get("appId") || message.appId === query.get("appId")) &&
        (query.get("unreadOnly") !== "true" || message.readAt === null),
    );
    const offset = Number(query.get("cursor") ?? 0),
      limit = Number(query.get("limit") ?? 30);
    return json(route, {
      items: rows.slice(offset, offset + limit),
      nextCursor: offset + limit < rows.length ? String(offset + limit) : null,
      summary: summary(),
    });
  });
  await page.route("**/api/notification/desktop/read", (route) => {
    const body = route.request().postDataJSON() as { appId: string; messageIds: string[] };
    state.writes.push(body);
    if (!state.actions.includes("mark-read"))
      return json(route, { code: "forbidden", message: "没有已读权限" }, 403);
    let updated = 0;
    for (const message of owned())
      if (
        body.messageIds.includes(message.id) &&
        !message.readAt &&
        (!body.appId || body.appId === message.appId)
      ) {
        message.readAt = new Date().toISOString();
        updated++;
      }
    return json(route, { updated, summary: summary() });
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
  await expect(frame.getByRole("article")).toContainText("此内容未授权展示");
  expect(state.writes).toHaveLength(0);
  await frame.getByRole("button", { name: "标记已读", exact: true }).click();
  await expect.poll(() => state.writes.length).toBe(1);
  expect(state.writes[0]).toEqual({ appId: "", messageIds: ["message-0"] });
  await expect(frame.locator(".read-status")).toHaveText("已读");
  await expect(page.locator('[data-entry-id="app:notification-center"] .app-badge')).toHaveText(
    "30",
  );
  await frame.getByRole("button", { name: "下一页" }).click();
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
  await page.route("**/api/identity/auth/desktop-storage?**", (route) =>
    json(route, { entries: [], updatedAt: null }),
  );
  await page.reload();
  await page
    .locator(".desktop-grid")
    .getByRole("button", { name: "通知中心", exact: true })
    .dblclick();
  await expect(frame.getByText("暂无通知", { exact: true })).toBeVisible();
  await expect(frame.getByRole("button", { name: "全部通知", exact: true })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
});

test("permission read-only blocks forged writes and ordinary modules cannot request inbox scope", async ({
  page,
}) => {
  const state = await fixture(page, ["read"]);
  const frame = await openCenter(page);
  await frame.getByRole("button", { name: /工作通知 1 / }).click();
  await expect(frame.getByText("只读权限")).toBeVisible();
  await expect(frame.getByRole("button", { name: "标记已读", exact: true })).toHaveCount(0);
  const center = page.frames().find((item) => item.url().includes(`:${modulePort(5682)}`))!;
  expect((await directCall(center, "notifications.markRead", { ids: ["message-0"] })).ok).toBe(
    false,
  );
  expect(state.writes).toHaveLength(0);
  await page
    .locator('.desktop-window[aria-label="通知中心"]')
    .getByRole("button", { name: "最小化" })
    .click();
  await page.getByRole("button", { name: "桌面实验室", exact: true }).dblclick();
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
});

test("permission hides unauthorized entries and closes an open package after access revocation", async ({
  page,
}) => {
  const state = await fixture(page, []);
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await expect(page.getByRole("button", { name: "通知中心", exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-menu")).not.toContainText("通知中心");
  state.actions = ["read"];
  await page.reload();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(
    page.locator(".start-menu").getByRole("heading", { name: "消息中心", exact: true }),
  ).toBeVisible();
  await expect(
    page.locator(".start-menu").getByRole("heading", { name: "个人站内信", exact: true }),
  ).toBeVisible();
  await page.locator(".start-app").filter({ hasText: "通知中心" }).click();
  await expect(page.locator('iframe[aria-label="通知中心"]')).toBeVisible();
  state.actions = [];
  await page.evaluate(() => document.dispatchEvent(new Event("visibilitychange")));
  await expect(page.locator('iframe[aria-label="通知中心"]')).toHaveCount(0);
  await expect(page.getByRole("button", { name: "通知中心", exact: true })).toHaveCount(0);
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
    if (request.url().includes("/api/notification/desktop/messages?")) reads++;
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
  await frame.getByRole("button", { name: "下一页" }).click();
  await expect(frame.locator(".pager")).toContainText("第 2 页");
  await frame.getByRole("button", { name: /工作通知 31 / }).click();
  const secondPageReads = reads;
  await minimizeAndRestore(page, win, "通知中心", "start");
  await expect(frame.locator(".pager")).toContainText("第 2 页");
  await expect(frame.getByRole("button", { name: /工作通知 31 / })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  expect(reads).toBe(secondPageReads);
});
