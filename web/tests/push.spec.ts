import { test, expect, type Route } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./helpers/session";

test.use({ timezoneId: "Asia/Shanghai" });

test("desktop inbox layout waits for the user's refresh choice after a pushed change", async ({
  page,
}) => {
  await installSession(page);
  const streams: Route[] = [];
  let reads = 0;
  await page.route("**/api/identity/desktop/events?**", (route) => {
    streams.push(route);
  });
  await page.route("**/api/notification/desktop/messages?**", (route) => {
    reads += 1;
    return json(route, {
      items: [],
      nextCursor: null,
      summary: { cursor: "1", inboxUnreadCount: 0, modules: [] },
    });
  });
  await page.goto("/");
  await expect(page.getByRole("button", { name: "日期和时间" })).toBeVisible();
  await expect.poll(() => streams.length).toBe(1);
  expect(reads).toBe(0);
  await page.getByRole("button", { name: "日期和时间" }).click();
  const panel = page
    .getByRole("dialog", { name: "日期和时间" })
    .getByRole("region", { name: "站内信" });
  await expect(panel.getByText("暂无站内信")).toBeVisible();
  expect(reads).toBe(1);
  await streams[0]!.fulfill({
    contentType: "text/event-stream",
    body: `data: ${JSON.stringify({ protocolVersion: 1, eventId: "external-2", cursor: "2", type: "reset", appId: null, summary: { cursor: "2", inboxUnreadCount: 0, modules: [] }, notification: null })}\n\n`,
  });
  const notice = page.getByRole("complementary", { name: "数据更新提示" });
  await expect(notice.getByText("数据已发生变化，是否重新加载？")).toBeVisible();
  await expect(panel.getByText("有新数据", { exact: false })).toBeVisible();
  expect(reads).toBe(1);
  await notice.getByRole("button", { name: "稍后", exact: true }).click();
  await expect(notice.getByRole("button", { name: "稍后", exact: true })).toHaveCount(0);
  expect(reads).toBe(1);
  await panel.getByRole("button", { name: "重新加载", exact: true }).click();
  await expect(panel.getByText("有新数据", { exact: false })).toHaveCount(0);
  expect(reads).toBe(2);
});

test("closed inbox performs no polling list request", async ({ page }) => {
  await installSession(page);
  let reads = 0;
  await page.route("**/api/notification/desktop/messages?**", (route) => {
    reads += 1;
    return json(route, {
      items: [],
      nextCursor: null,
      summary: { cursor: "1", inboxUnreadCount: 0, modules: [] },
    });
  });
  await page.clock.install();
  await page.goto("/");
  await expect(page.getByRole("button", { name: "日期和时间" })).toBeVisible();
  await page.clock.runFor(35_000);
  expect(reads).toBe(0);
});

test("catalog push immediately closes a removed package and discards its unfinished form", async ({
  page,
}) => {
  await installSession(page);
  const streams: Route[] = [];
  let available = true;
  await page.route("**/api/identity/desktop/events?**", (route) => {
    streams.push(route);
  });
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: fixtureCatalog.apps.filter((app) => available || app.id !== "desktop-example"),
    }),
  );
  await page.goto("/");
  await page.getByRole("button", { name: "桌面实验室", exact: true }).dblclick();
  const frame = page.frameLocator('iframe[aria-label="桌面实验室"]');
  await expect(frame.getByText("已连接桌面", { exact: true })).toBeVisible({ timeout: 15_000 });
  await frame.getByRole("button", { name: "标记未保存", exact: true }).click();
  await frame.getByRole("button", { name: "修改窗口标题", exact: true }).click();
  const draft = frame.getByRole("textbox");
  await draft.fill("正在处理的业务草稿");
  await expect.poll(() => streams.length).toBe(1);
  available = false;
  await streams[0]!.fulfill({
    contentType: "text/event-stream",
    body: `data: ${JSON.stringify({ version: 1, eventId: "catalog-1", cursor: "1", type: "control.changed", resource: "catalog", occurredAt: "2026-10-14T00:00:00Z" })}\n\n`,
  });
  await expect(
    page.getByText("桌面实验室已停用或卸载，窗口已关闭，未保存内容已丢弃"),
  ).toBeVisible();
  await expect(page.locator('iframe[aria-label="桌面实验室"]')).toHaveCount(0);
  await expect(page.locator(".desktop-window")).toHaveCount(0);
  await expect(page.getByRole("dialog", { name: "请确认", exact: true })).toHaveCount(0);
  await expect(page.locator(".task-app").filter({ hasText: "桌面实验室" })).toHaveCount(0);
  await expect(page.locator("[data-motion]")).toHaveCount(0);
  await page.screenshot({ path: "test-results/catalog-removal-closes-dirty-window.png" });
  await page.setViewportSize({ width: 390, height: 844 });
  const notice = page.getByText("桌面实验室已停用或卸载，窗口已关闭，未保存内容已丢弃");
  await expect(notice).toBeInViewport();
  expect(
    await notice.evaluate((element) => {
      const bounds = element.getBoundingClientRect();
      return bounds.left >= 0 && bounds.right <= innerWidth;
    }),
  ).toBe(true);
  await page.screenshot({ path: "test-results/catalog-removal-closes-dirty-window-390.png" });
});

test("preferences push preserves the draft in an open settings form", async ({ page }) => {
  await installSession(page);
  const streams: Route[] = [];
  let reads = 0;
  await page.route("**/api/identity/desktop/events?**", (route) => {
    streams.push(route);
  });
  await page.route("**/api/identity/auth/desktop-preferences", (route) => {
    reads += 1;
    return json(route, {
      themeMode: "light",
      accentColor: "#2674df",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["desktop-example"],
      version: reads,
    });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "个性化", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "桌面个性化" });
  await dialog.getByRole("radio", { name: "暗色", exact: true }).check();
  await dialog.getByLabel("自定义主题色").fill("#abcdef");
  await expect.poll(() => streams.length).toBe(1);
  await streams[0]!.fulfill({
    contentType: "text/event-stream",
    body: `data: ${JSON.stringify({ version: 1, eventId: "preferences-1", cursor: "1", type: "control.changed", resource: "preferences", occurredAt: "2026-10-14T00:00:00Z" })}\n\n`,
  });
  await expect(dialog.getByRole("alert")).toContainText("桌面设置已在其他会话发生变化");
  await expect(dialog.getByRole("radio", { name: "暗色", exact: true })).toBeChecked();
  await expect(dialog.getByLabel("自定义主题色")).toHaveValue("#abcdef");
  expect(reads).toBe(1);
});

for (const themeMode of ["light", "dark"]) {
  test(`clock and inbox layout keeps time above a collapsible calendar in ${themeMode} mode`, async ({
    page,
  }, testInfo) => {
    await installSession(page);
    await page.route("**/api/identity/admin/access**", (route) =>
      json(route, {
        isHighestAdministrator: false,
        permissions: [{ resource: "notification.inbox", actions: ["read", "mark-read", "clear"] }],
      }),
    );
    await page.setViewportSize(
      themeMode === "dark" ? { width: 1024, height: 640 } : { width: 1280, height: 720 },
    );
    await page.route("**/api/identity/auth/desktop-preferences", (route) =>
      json(route, {
        themeMode,
        wallpaperId: "aurora",
        backgroundColor: "#12243b",
        shortcutAppIds: ["builtin-calendar"],
        version: 1,
      }),
    );
    const items = Array.from({ length: 12 }, (_, index) => ({
      id: String(index + 1),
      appId: "desktop-example",
      type: "module",
      title: ["工作空间同步完成", "部署结果", "备份完成"][index % 3],
      body: [
        "已保存桌面布局和个人偏好。",
        "应用已更新，请重新打开窗口。",
        "本次备份包含 12 条记录。",
      ][index % 3],
      reference: null,
      showToast: false,
      showInInbox: true,
      countsTowardBadge: true,
      createdAt: new Date(Date.UTC(2026, 11, 22, 8, 30 - index)).toISOString(),
      expiresAt: null,
      readAt: null as string | null,
    }));
    const summary = { cursor: "2", inboxUnreadCount: items.length, modules: [] };
    let clears = 0;
    await page.route("**/api/notification/desktop/clear", (route) => {
      const all = clears === 1;
      expect(route.request().postDataJSON()).toEqual({
        scope: all ? "all" : "read",
        cursor: summary.cursor,
      });
      const updated = all ? items.length : 1;
      items.splice(0, updated);
      summary.inboxUnreadCount = items.length;
      summary.cursor = String(3 + clears++);
      return json(route, { updated, summary });
    });
    await page.route("**/api/notification/desktop/messages?**", (route) =>
      json(route, { items, nextCursor: null, summary }),
    );
    await page.route("**/api/notification/desktop/read", (route) => {
      expect(route.request().postDataJSON()).toEqual({
        appId: "desktop-example",
        messageIds: ["1"],
      });
      items[0]!.readAt = "2026-12-22T09:00:00Z";
      summary.inboxUnreadCount--;
      return json(route, { updated: 1, summary });
    });
    await page.goto("/");
    const clock = page.getByRole("button", { name: "日期和时间", exact: true });

    await clock.click();
    const panel = page.getByRole("dialog", { name: "日期和时间" });
    const inbox = panel.getByRole("region", { name: "站内信" });
    const list = inbox.getByRole("list");
    await expect(list.getByRole("listitem")).toHaveCount(1);
    await expect(list.getByText("桌面实验室")).toBeVisible();
    await expect(panel.locator(".day.today small")).toHaveCSS("font-size", "12px");
    await expect(panel.locator(".clock-panel-time")).toHaveCSS("font-size", "20px");
    await list.getByRole("button", { name: "+11 个通知" }).click();
    await expect(list.locator(".message")).toHaveCount(12);
    await expect(panel).not.toHaveAttribute("data-motion");
    const day = panel
      .getByRole("button", { name: /月14日/ })
      .and(panel.locator(".day:not(.outside)"));
    await day.click();
    const calendar = panel.locator("#clock-calendar");
    const footer = panel.locator(".clock-panel-footer");
    const footerTop = await footer.evaluate((element) => element.getBoundingClientRect().top);
    const calendarBox = (await calendar.boundingBox())!;
    const inboxBox = (await inbox.boundingBox())!;
    const clockBox = (await panel.locator(".clock-heading").boundingBox())!;
    expect(inboxBox.y + inboxBox.height).toBeLessThan(clockBox.y);
    expect(clockBox.y + clockBox.height).toBeCloseTo(calendarBox.y, 0);
    expect(inboxBox.width).toBe(420);
    expect(calendarBox.y + calendarBox.height).toBeCloseTo(footerTop, 0);
    const initialHeight = await list.evaluate((element) => element.clientHeight);
    await panel.screenshot({ path: testInfo.outputPath("expanded.png") });
    await panel.getByRole("button", { name: "折叠日历" }).click();
    await expect(panel.getByRole("grid")).toBeHidden();
    expect(await list.evaluate((element) => element.clientHeight)).toBeGreaterThan(
      initialHeight + 200,
    );
    await list.locator(".message").last().scrollIntoViewIfNeeded();
    expect(await list.evaluate((element) => element.scrollTop)).toBeGreaterThan(0);
    expect(await footer.evaluate((element) => element.getBoundingClientRect().top)).toBeCloseTo(
      footerTop,
      0,
    );
    await expect(inbox.getByText("未读 12 条")).toBeVisible();
    await list.getByRole("button").first().click();
    await expect(inbox.getByRole("article")).toHaveText("已保存桌面布局和个人偏好。");
    await expect(inbox.getByText("未读 11 条")).toBeVisible();
    await expect(page.locator(".notification-badge")).toHaveText("11");
    await panel.screenshot({ path: testInfo.outputPath("collapsed.png") });
    await panel.getByRole("button", { name: "展开日历" }).click();
    await expect(day).toHaveAttribute("aria-pressed", "true");
    await expect(inbox.getByRole("article")).toBeVisible();
    await panel.press("Escape");
    await expect(clock).toBeFocused();
    await clock.locator(".notification-badge").click();
    await expect(panel.getByRole("button", { name: "折叠日历" })).toBeVisible();
    await expect(list.getByRole("listitem")).toHaveCount(1);
    await expect(list.getByText("桌面实验室")).toBeVisible();
    await expect(panel.locator(".day.today small")).toHaveCSS("font-size", "12px");
    await expect(panel.locator(".clock-panel-time")).toHaveCSS("font-size", "20px");
    await list.getByRole("button", { name: "+11 个通知" }).click();
    await expect(list.locator(".message")).toHaveCount(12);
    await expect(list.getByRole("button").first().locator(".unread-dot")).toHaveCount(0);
    const clear = inbox.getByRole("button", { name: "清理站内信" });
    await clear.click();
    await expect(inbox.getByRole("checkbox")).not.toBeChecked();
    await inbox.getByRole("button", { name: "取消" }).click();
    expect(clears).toBe(0);
    await clear.click();
    await panel.screenshot({ path: testInfo.outputPath("cleanup.png") });
    await inbox.getByRole("button", { name: "清理已读" }).click();
    await expect(list.locator(".message")).toHaveCount(11);
    await expect(clock.locator(".notification-badge")).toHaveText("11");
    await clear.click();
    await inbox.getByRole("checkbox").check();
    await inbox.getByRole("button", { name: "清空全部" }).click();
    await expect(inbox.getByText("已清理 11 条站内信")).toBeVisible();
    await expect(clock.locator(".notification-badge")).toHaveCount(0);
    await expect(clear).toBeDisabled();
    expect(clears).toBe(2);
    await panel.press("Escape");
    await expect(clock).toBeFocused();
  });
}

test("inbox layout disables cleanup on an empty inbox", async ({ page }) => {
  await installSession(page);
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "notification.inbox", actions: ["read", "clear"] }],
    }),
  );
  await page.goto("/");
  await page.getByRole("button", { name: "日期和时间" }).click();
  await expect(page.getByText("暂无站内信")).toBeVisible();
  await expect(page.getByRole("button", { name: "清理站内信" })).toBeDisabled();
});

test("clock layout groups notifications and keeps focus active across panel openings", async ({
  page,
}, testInfo) => {
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await installSession(page);
  await page.setViewportSize({ width: 1440, height: 1405 });
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.clock.setFixedTime(new Date("2026-12-22T17:54:49+08:00"));
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "notification.inbox", actions: ["read", "clear", "mark-read"] }],
    }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode: "dark",
      accentColor: "#ff60ff",
      wallpaperId: "solid",
      backgroundColor: "#212121",
      shortcutAppIds: ["builtin-calendar"],
      version: 1,
    }),
  );
  const sources = ["desktop-example", "builtin-calendar", "notification-center", "builtin-memos"];
  const items = Array.from({ length: 11 }, (_, i) => {
    const source = i > 3 ? 1 : i;
    return {
      id: String(i + 1),
      appId: sources[source],
      type: "module",
      title: ["工作空间同步完成", "备忘提醒", "通知设置已更新", "周会记录"][source],
      body: [
        "已保存桌面布局和个人偏好。",
        "项目周会即将开始。",
        "你可以在通知中心查看最新的消息。",
        "已保存到备忘列表。",
      ][source],
      reference: null,
      showToast: false,
      showInInbox: true,
      countsTowardBadge: true,
      createdAt: new Date(Date.UTC(2026, 11, 22, 9, 54 - i * 8)).toISOString(),
      expiresAt: null,
      readAt: "2026-12-22T09:54:15Z",
    };
  });
  await page.route("**/api/notification/desktop/messages?**", (route) =>
    json(route, {
      items,
      nextCursor: null,
      summary: { cursor: "1", inboxUnreadCount: 0, modules: [] },
    }),
  );
  await page.goto("/");
  const clock = page.getByRole("button", { name: "日期和时间", exact: true });
  await clock.click();
  const panel = page.getByRole("dialog", { name: "日期和时间" });
  await expect(panel.locator(".day.today small")).toHaveText("冬至");
  await expect(panel.locator(".clock-panel-time")).toHaveText("17:54:49");
  await expect(panel.getByRole("listitem")).toHaveCount(4);
  await expect(panel.getByText("+7 个通知")).toBeVisible();
  await expect(panel).not.toHaveAttribute("data-motion");
  await panel.locator(".message").first().hover();
  await panel.screenshot({ path: testInfo.outputPath("clock-dark.png") });
  const firstNotice = panel.getByRole("listitem").first();
  await firstNotice.getByRole("button", { name: "更多操作" }).click();
  await expect(firstNotice.getByText("2026-12-22 17:54:00 北京时间")).toBeVisible();
  await firstNotice.getByRole("button", { name: "隐藏本条通知" }).click();
  await expect(panel.getByRole("listitem")).toHaveCount(3);
  await panel.getByRole("button", { name: "重新加载" }).click();
  await expect(panel.getByRole("listitem")).toHaveCount(4);
  await expect(panel.getByText("2026-12-22 17:54:00 北京时间")).toHaveCount(0);
  await panel.getByRole("button", { name: "开启勿扰" }).click();
  await panel.getByRole("button", { name: "减少专注时间" }).click();
  await panel.getByRole("button", { name: "开始专注" }).click();
  await panel.press("Escape");
  await clock.click();
  await page.clock.setFixedTime(new Date("2026-12-22T17:55:49+08:00"));
  await expect(panel.getByRole("timer")).toContainText("24:00");
  await panel.getByRole("button", { name: "结束专注" }).click();
  await panel.getByRole("button", { name: "关闭勿扰" }).click();
  await page.setViewportSize({ width: 1024, height: 640 });
  await expect(page.getByText("请使用电脑浏览器")).toBeHidden();
  await expect(panel.getByRole("button", { name: "开始专注" })).toBeInViewport();
  await expect(panel.getByRole("button", { name: "清理站内信" })).toBeInViewport();
  await expect(panel.locator(".day").last()).toBeInViewport({ ratio: 1 });
  await expect(panel.locator(".message").first()).toBeInViewport({ ratio: 1 });
  await panel.screenshot({ path: testInfo.outputPath("clock-short.png") });
  expect(errors).toEqual([]);
});

test.describe("clock typography at 125% display scaling", () => {
  test.use({
    deviceScaleFactor: 1.25,
    viewport: { width: 1536, height: 1080 },
    reducedMotion: "reduce",
  });
  for (const themeMode of ["dark", "light"]) {
    test(`clock layout uses compact text and distinct calendar labels in ${themeMode} mode`, async ({
      page,
    }, testInfo) => {
      await installSession(page);
      await page.clock.setFixedTime(new Date("2026-12-22T18:36:07+08:00"));
      await page.route("**/api/identity/admin/access**", (route) =>
        json(route, {
          isHighestAdministrator: false,
          permissions: [
            { resource: "notification.inbox", actions: ["read", "clear", "mark-read"] },
          ],
        }),
      );
      await page.route("**/api/identity/auth/desktop-preferences", (route) =>
        json(route, {
          themeMode,
          wallpaperId: "aurora",
          backgroundColor: "#12243b",
          shortcutAppIds: ["builtin-calendar"],
          version: 1,
        }),
      );
      await page.route("**/api/notification/desktop/messages?**", (route) =>
        json(route, {
          items: Array.from({ length: 6 }, (_, i) => ({
            id: String(i + 1),
            appId: "desktop-example",
            type: "module",
            title: "工作空间同步完成",
            body: "已保存桌面布局和个人偏好，可在其他设备上恢复。",
            reference: null,
            showToast: false,
            showInInbox: true,
            countsTowardBadge: true,
            createdAt: new Date(Date.UTC(2026, 11, 22, 9, 51 - i)).toISOString(),
            expiresAt: null,
            readAt: "2026-12-22T09:52:00Z",
          })),
          nextCursor: null,
          summary: { cursor: "1", inboxUnreadCount: 0, modules: [] },
        }),
      );
      await page.goto("/");
      await page.getByRole("button", { name: "日期和时间", exact: true }).click();
      const panel = page.getByRole("dialog", { name: "日期和时间" });
      await expect(panel.getByText("+5 个通知")).toBeVisible();
      await expect(panel.locator(".today small")).toHaveText("冬至");
      await expect(panel).not.toHaveAttribute("data-motion");
      for (const [selector, size, weight] of [
        [".clock-panel-time", 20, 600],
        [".inbox-panel h2", 16, 600],
        [".message strong", 14, 600],
        [".message-time", 12, 400],
        [".preview", 13, 400],
        [".clock-button", 13, 400],
        [".picker-title", 14, 600],
        [".day:not(.outside,.today)", 14, 400],
        [".today small", 12, 400],
      ] as const) {
        const text = panel.locator(selector).first();
        await expect(text).toHaveCSS("font-size", size + "px");
        await expect(text).toHaveCSS("font-weight", String(weight));
      }
      const textColor = (selector: string) =>
        panel
          .locator(selector)
          .first()
          .evaluate((node) => getComputedStyle(node).color);
      expect(await textColor(".day.today small")).toBe(await textColor(".day.today"));
      expect(await textColor(".day:not(.today,.outside) small")).toBe(
        await textColor(".message-time"),
      );
      expect(await textColor(".preview")).not.toBe(await textColor(".message strong"));
      await expect(panel.locator(".day").last()).toBeInViewport({ ratio: 1 });
      await panel.screenshot({ path: testInfo.outputPath("compact-" + themeMode + ".png") });
    });
  }
});
