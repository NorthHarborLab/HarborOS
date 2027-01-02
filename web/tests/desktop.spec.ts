import { expect, test, type Page } from "@playwright/test";

import { installSession, json, modulePort, primary } from "./helpers/session";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";
import { directCall } from "./helpers/sdk";

async function openExample(page: Page) {
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "桌面实验室" }).click();
  const window = page.locator(".desktop-window", { hasText: "桌面实验室" });
  await expect(window).toBeVisible();
  const frame = page.frameLocator('iframe[aria-label="桌面实验室"]');
  await expect(frame.getByText("已连接桌面", { exact: true })).toBeVisible({ timeout: 15_000 });
  await expect(window).not.toHaveAttribute("data-motion");
  return { window, frame };
}

test("HTTP desktop starts without overriding the browser's missing randomUUID", async ({
  page,
}) => {
  await installSession(page);
  await page.route("**/api/desktop/presence", (route) => route.fulfill({ status: 204 }));
  await page.route("**/api/desktop/companion/snapshot", (route) =>
    json(route, { state: null, proposals: [] }),
  );
  await page.addInitScript(() => {
    Object.defineProperty(globalThis.crypto, "randomUUID", {
      value: undefined,
      configurable: true,
      writable: true,
    });
  });
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  expect(await page.evaluate(() => typeof globalThis.crypto.randomUUID)).toBe("undefined");
});

test("loads the authenticated desktop, projects inbox fields, and captures the first visual", async ({
  page,
}) => {
  await installSession(page);
  let inboxReads = 0;
  await page.unroute("**/api/notification/desktop/summary");
  await page.unroute("**/api/notification/desktop/messages?**");
  const notificationSummary = {
    cursor: "8",
    inboxUnreadCount: 1,
    modules: [{ appId: "desktop-example", unreadCount: 1 }],
  };
  await page.route("**/api/notification/desktop/summary", (route) =>
    json(route, notificationSummary),
  );
  await page.route("**/api/notification/desktop/messages?**", async (route) => {
    inboxReads += 1;
    return json(route, {
      items: [
        {
          id: "30000000-0000-0000-0000-000000000001",
          appId: "desktop-example",
          type: "module",
          title: "部署结果",
          body: "<strong>成功</strong><script>window.__inboxScriptRan=true</script>",
          reference: null,
          showToast: false,
          showInInbox: true,
          countsTowardBadge: true,
          createdAt: "2026-10-06T08:30:00Z",
          expiresAt: null,
          readAt: null,
        },
        {
          id: "30000000-0000-0000-0000-000000000002",
          appId: "desktop-example",
          type: "module",
          title: "受字段权限保护的消息",
          body: null,
          reference: null,
          showToast: false,
          showInInbox: true,
          countsTowardBadge: false,
          createdAt: "2026-10-06T08:20:00Z",
          expiresAt: null,
          readAt: "2026-10-06T08:21:00Z",
        },
      ],
      nextCursor: null,
      summary: notificationSummary,
    });
  });

  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await expect(page.getByRole("button", { name: "桌面实验室", exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "站内信" })).toHaveCount(0);
  await expect(page.locator(".notification-badge")).toHaveText("1");
  await page.getByRole("button", { name: "桌面实验室", exact: true }).dblclick();
  const example = page.frameLocator('iframe[aria-label="桌面实验室"]');
  await expect(example.getByText("已连接桌面", { exact: true })).toBeVisible({ timeout: 15_000 });
  await page.screenshot({ path: "test-results/Desktop screenshot.png", fullPage: true });

  await page.getByRole("button", { name: "日期和时间" }).click();
  await expect(
    page.getByRole("dialog", { name: "日期和时间" }).getByRole("region", { name: "站内信" }),
  ).toBeVisible();
  await expect.poll(() => inboxReads).toBeGreaterThanOrEqual(1);
  await page.getByRole("button", { name: /部署结果/ }).click();
  await expect(page.getByRole("article")).toContainText("成功");
  await expect(page.getByRole("article")).not.toContainText("<strong>");
  await expect
    .poll(() => page.evaluate(() => Reflect.get(window, "__inboxScriptRan")))
    .toBeUndefined();
  await expect(page.getByText("受字段权限保护的消息")).toHaveCount(0);
  await page.getByRole("button", { name: "+1 个通知" }).click();
  await expect(page.getByText("受字段权限保护的消息")).toBeVisible();
  await expect(page.getByRole("button", { name: "清理站内信" })).toHaveCount(0);
});

test("start menu uses a filled pin only for desktop shortcuts", async ({ page }) => {
  await installSession(page);
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();

  const pinned = page.getByRole("button", { name: "桌面实验室 已在桌面", exact: true });
  const available = page.getByRole("button", { name: "固定 通知中心 到桌面", exact: true });
  await expect(pinned).toBeDisabled();
  await expect(pinned.locator('[data-icon="pin-filled"]')).toBeVisible();
  await expect(available.locator('[data-icon="pin-filled"]')).toHaveCount(0);
  await page
    .getByRole("region", { name: "开始菜单" })
    .screenshot({ path: "test-results/Start menu pin states.png" });

  await available.click();
  const newlyPinned = page.getByRole("button", { name: "通知中心 已在桌面", exact: true });
  await expect(newlyPinned).toBeDisabled();
  await expect(newlyPinned.locator('[data-icon="pin-filled"]')).toBeVisible();
});

test("login layout follows the system theme and fits narrow screens", async ({ page }) => {
  await page.emulateMedia({ colorScheme: "dark", reducedMotion: "reduce" });
  await page.route("**/api/identity/auth/capabilities", (route) => json(route, {}, 503));
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "登录你的 Linux 桌面" })).toBeVisible();
  await expect(page.getByText(new URL(page.url()).host, { exact: true })).toBeVisible();
  await expect(page.getByRole("group", { name: "登录方式" })).toHaveCount(0);
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await page.getByRole("button", { name: "切换到浅色模式" }).click();
  await expect(page.locator("html")).toHaveAttribute("data-theme", "light");
  await page.setViewportSize({ width: 320, height: 568 });
  await expect(page.getByRole("button", { name: "登录", exact: true })).toBeInViewport({
    ratio: 1,
  });
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320);
  const password = page.getByLabel("密码", { exact: true });
  await page.getByRole("button", { name: "显示密码" }).click();
  await expect(password).toHaveAttribute("type", "text");
  await page.getByRole("button", { name: "隐藏密码" }).click();
  await expect(password).toHaveAttribute("type", "password");
});

test("passwordless login keeps the account and cancels the pending device prompt", async ({
  page,
}) => {
  await page.route("**/api/identity/auth/capabilities", (route) =>
    json(route, {
      webPasswordlessEnabled: true,
      passwordLoginEnabled: false,
      cibaLoginEnabled: true,
      passkeyLoginEnabled: true,
      requirePasswordlessForAdmins: true,
      stepUpApprovalEnabled: false,
      sshCaEnabled: false,
    }),
  );
  await page.route("**/api/identity/auth/ciba/start", (route) =>
    json(route, {
      challengeId: crypto.randomUUID(),
      bindingCode: "1234",
      expiresAt: new Date(Date.now() + 120000).toISOString(),
      pollIntervalSeconds: 60,
    }),
  );
  await page.goto("/");
  await expect(page.getByRole("button", { name: "密码", exact: true })).toHaveCount(0);
  const identifier = page.getByLabel("用户名或邮箱", { exact: true });
  await identifier.fill("desktop-tester");
  await page.getByRole("button", { name: "发送登录请求" }).click();
  await expect(page.getByLabel("登录确认码")).toBeVisible();
  await page.getByRole("button", { name: "通行密钥", exact: true }).click();
  await expect(page.getByLabel("登录确认码")).toHaveCount(0);
  await expect(identifier).toHaveValue("desktop-tester");
  await expect(identifier).toHaveAttribute("autocomplete", "username webauthn");
  await expect(identifier).not.toHaveAttribute("required");
  await page.getByRole("button", { name: "设备确认" }).click();
  await expect(identifier).toHaveAttribute("required");
  await expect(page.getByRole("button", { name: "发送登录请求" })).toBeVisible();
});

test("a 401 clears the desktop session and never admits cached credentials", async ({ page }) => {
  await page.addInitScript(() => sessionStorage.setItem("mistyberry-desktop-session", "stale-token"));
  await page.route("**/api/identity/auth/me", (route) =>
    json(route, { code: "session_expired", message: "会话已失效" }, 401),
  );
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, { code: "session_expired", message: "会话已失效" }, 401),
  );

  await page.goto("/");
  await expect(page.getByRole("heading", { name: "登录你的 Linux 桌面" })).toBeVisible();
  await expect
    .poll(() => page.evaluate(() => sessionStorage.getItem("mistyberry-desktop-session")))
    .toBeNull();
});

test("collects device trust before MFA and replaces the password form with the challenge", async ({
  page,
}) => {
  let verification: Record<string, unknown> | undefined;
  await page.route("**/api/identity/auth/login", (route) =>
    json(route, {
      accessToken: "mfa-token",
      expiresAt: "2099-01-01T00:00:00Z",
      step: "verify-mfa",
    }),
  );
  await page.route("**/api/identity/auth/mfa/verify", async (route) => {
    verification = route.request().postDataJSON() as Record<string, unknown>;
    return json(route, { accessToken: null, expiresAt: null, step: "login" });
  });

  await page.goto("/");
  await page.getByLabel("用户名或邮箱", { exact: true }).fill("admin");
  await page.getByLabel("密码", { exact: true }).fill("not-a-real-secret");
  await page.getByText("信任此设备 7 天", { exact: true }).click();
  await expect(page.getByRole("checkbox", { name: /信任此设备 7 天/ })).toBeChecked();
  await page.getByRole("button", { name: "登录", exact: true }).click();

  await expect(page.getByRole("heading", { name: "验证动态码" })).toBeVisible();
  await expect(page.getByLabel("用户名或邮箱", { exact: true })).toHaveCount(0);
  await expect(page.getByRole("checkbox", { name: /信任此设备 7 天/ })).toHaveCount(0);
  await page.getByLabel("6 位动态码", { exact: true }).fill("123456");
  await page.getByRole("button", { name: "验证并登录" }).click();

  await expect
    .poll(() => verification)
    .toMatchObject({
      code: "123456",
      trustDevice: true,
      deviceName: "桌面端",
    });
});

test("reload resumes an MFA challenge without requesting full access", async ({ page }) => {
  await page.addInitScript(() => sessionStorage.setItem("mistyberry-desktop-session", "mfa-token"));
  let accessRequests = 0;
  await page.route("**/api/identity/auth/me", (route) =>
    json(route, {
      ...primary,
      email: null,
      mfaEnabled: true,
      mfaRequired: true,
      mfaEmergencyDisabled: false,
      step: "verify-mfa",
      sessionId: crypto.randomUUID(),
      expiresAt: "2099-01-01T00:00:00Z",
    }),
  );
  await page.route("**/api/identity/admin/access**", (route) => {
    accessRequests += 1;
    return json(route, { code: "forbidden", message: "challenge token" }, 403);
  });
  await page.goto("/");
  await expect(page.getByRole("heading", { name: "验证动态码" })).toBeVisible();
  await expect(page.getByLabel("用户名或邮箱", { exact: true })).toHaveCount(0);
  await expect(page.getByRole("checkbox", { name: /信任此设备 7 天/ })).toHaveCount(0);
  expect(accessRequests).toBe(0);
});

test("temporary identity failure keeps the session and offers retry", async ({ page }) => {
  await installSession(page);
  await page.addInitScript(() => sessionStorage.setItem("mistyberry-desktop-session", "retry-token"));
  let attempts = 0;
  await page.unroute("**/api/identity/auth/me");
  await page.unroute("**/api/identity/admin/access**");
  await page.unroute("**/api/identity/auth/desktop-preferences");
  await page.route("**/api/identity/auth/me", (route) => {
    attempts += 1;
    if (attempts === 1)
      return json(route, { code: "unavailable", message: "身份服务暂不可用" }, 503);
    return json(route, {
      ...primary,
      email: null,
      mfaEnabled: true,
      mfaRequired: false,
      mfaEmergencyDisabled: false,
      step: "authenticated",
      sessionId: crypto.randomUUID(),
      expiresAt: "2099-01-01T00:00:00Z",
    });
  });
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, { isHighestAdministrator: false, permissions: [], menus: [] }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["desktop-example"],
      version: 1,
    }),
  );
  await page.goto("/");
  await expect(page.getByText("身份服务暂不可用")).toBeVisible();
  await expect(page.getByRole("button", { name: "重试" })).toBeVisible();
  await expect
    .poll(() => page.evaluate(() => sessionStorage.getItem("mistyberry-desktop-session")))
    .toBe("retry-token");
  await page.getByRole("button", { name: "重试" }).click();
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
});

test("SSE updates unopened app badges and toast opens the bound notification", async ({ page }) => {
  await installSession(page);
  const summary = {
    cursor: "12",
    inboxUnreadCount: 1,
    modules: [{ appId: "desktop-example", unreadCount: 1 }],
  };
  const notification = {
    id: "notification-live-1",
    appId: "desktop-example",
    type: "module",
    title: "实时任务完成",
    body: "点击查看结果",
    reference: { entityId: "job-1" },
    showToast: true,
    showInInbox: true,
    countsTowardBadge: true,
    createdAt: "2026-10-06T10:00:00Z",
    expiresAt: null,
    readAt: null,
  };
  await page.unroute("**/api/notification/desktop/events?**");
  await page.unroute("**/api/notification/desktop/messages?**");
  await page.route("**/api/notification/desktop/messages?**", (route) =>
    json(route, { items: [notification], nextCursor: null, summary }),
  );
  await page.route("**/api/notification/desktop/events?**", (route) =>
    route.fulfill({
      status: 200,
      contentType: "text/event-stream",
      body: `id: event-live-1\ndata: ${JSON.stringify({ protocolVersion: 1, eventId: "event-live-1", cursor: "12", type: "notification.created", appId: "desktop-example", notification, summary })}\n\n`,
    }),
  );
  await page.goto("/");
  await expect(page.locator(".desktop-shortcut .app-badge")).toHaveText("1");
  await page.getByRole("button", { name: /实时任务完成/ }).click();
  const frame = page.frameLocator('iframe[aria-label="桌面实验室"]');
  await expect(frame.locator('[data-action="notifications.onOpen"]')).toContainText(
    "notification-live-1",
    { timeout: 15_000 },
  );
  await expect(page.locator(".desktop-shortcut .app-badge")).toHaveText("1");
});

test("real iframe and OPFS keep drafts across reloads and isolate accounts", async ({ page }) => {
  let account = primary;
  await installSession(page, account);
  await page.unroute("**/api/identity/auth/me");
  await page.route("**/api/identity/auth/me", (route) =>
    json(route, {
      ...account,
      email: null,
      mfaEnabled: true,
      mfaRequired: false,
      mfaEmergencyDisabled: false,
      step: "authenticated",
      sessionId: crypto.randomUUID(),
      expiresAt: "2099-01-01T00:00:00Z",
    }),
  );
  await openExample(page);
  const draft = `persistent-${Date.now()}`;
  const firstApp = page.frames().find((item) => item.url().includes(`:${modulePort(5681)}/`))!;
  expect(
    await directCall(firstApp, "storage.set", {
      key: "draft",
      value: draft,
      options: { ttlMs: null },
    }),
  ).toMatchObject({ ok: true, result: { revision: 1 } });
  await page.reload();
  await openExample(page);
  const reloadedApp = page.frames().find((item) => item.url().includes(`:${modulePort(5681)}/`))!;
  expect(await directCall(reloadedApp, "storage.get", { key: "draft" })).toMatchObject({
    ok: true,
    result: { value: draft },
  });

  account = {
    displayName: "隔离账号",
    id: "10000000-0000-0000-0000-000000000002",
    username: "isolated-user",
  };
  await page.reload();
  const isolated = await openExample(page);
  const isolatedApp = page.frames().find((item) => item.url().includes(`:${modulePort(5681)}/`))!;
  expect(await directCall(isolatedApp, "storage.get", { key: "draft" })).toMatchObject({
    ok: true,
    result: null,
  });
  await expect(isolated.frame.getByText("已连接桌面", { exact: true })).toBeVisible();
});

test("preferences perform real PUT, retain a 409 draft, and reload the server version", async ({
  page,
}) => {
  await installSession(page);
  await page.unroute("**/api/identity/auth/desktop-preferences");
  let stored = {
    wallpaperId: "aurora",
    backgroundColor: "#12243b",
    shortcutAppIds: ["desktop-example"],
    version: 1,
  };
  let puts = 0;
  await page.route("**/api/identity/auth/desktop-preferences", async (route) => {
    if (route.request().method() === "GET") return json(route, stored);
    puts += 1;
    if (puts === 2) return json(route, { code: "conflict", message: "设置已在其他位置更新" }, 409);
    const submitted = route.request().postDataJSON() as typeof stored;
    stored = { ...submitted, version: 2 };
    return json(route, stored);
  });
  await page.goto("/");
  await page.locator('[data-cell="4:2"]').click({ button: "right" });
  await page.getByRole("menuitem", { name: "桌面设置", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "桌面个性化" });
  await dialog.getByRole("button", { name: "纯色" }).click();
  await dialog.getByLabel("背景颜色", { exact: true }).fill("#203050");
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(dialog).not.toBeVisible();
  expect(puts).toBe(1);

  await page.locator('[data-cell="4:2"]').click({ button: "right" });
  await page.getByRole("menuitem", { name: "桌面设置", exact: true }).click();
  await dialog.getByRole("button", { name: "暮色" }).click();
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(dialog.getByRole("alert")).toContainText("设置已在其他位置更新");
  stored = { ...stored, wallpaperId: "forest", version: 3 };
  await dialog.getByRole("button", { name: "重新加载服务端设置" }).click();
  await chooseDesktopMessage(page, "确认", "请确认");
  await expect(dialog).not.toBeVisible();
  await page.locator('[data-cell="4:2"]').click({ button: "right" });
  await page.getByRole("menuitem", { name: "桌面设置", exact: true }).click();
  await expect(dialog.getByRole("button", { name: "林间" })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
});

test("catalog refresh keeps a running old version until the user accepts the update", async ({
  page,
}) => {
  await installSession(page);
  let version = "1.0.0";
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: [
        {
          id: "desktop-example",
          name: "桌面实验室",
          description: "探索窗口与本地数据",
          icon: "FlaskConical",
          version,
          entryUrl: "http://127.0.0.1:5681/",
          protocolVersion: 1,
          permissions: [],
          defaultSize: { width: 820, height: 560 },
          minSize: { width: 480, height: 320 },
        },
      ],
    }),
  );
  const opened = await openExample(page);
  await expect(opened.window.locator(".version-label")).toHaveText("1.0.0");
  version = "2.0.0";
  await page.evaluate(() => document.dispatchEvent(new Event("visibilitychange")));
  await expect(opened.window.getByRole("button", { name: "更新可用" })).toBeVisible();
  await expect(opened.window.locator(".version-label")).toHaveText("1.0.0");
  await opened.window.getByRole("button", { name: "更新可用" }).click();
  await expect(page.locator(".desktop-window .version-label")).toHaveText(["2.0.0"]);
});

test("layout remains bounded at 1024, 1366 and 1920 with maximize restore and drag", async ({
  page,
}) => {
  await installSession(page);
  for (const width of [1024, 1366, 1920]) {
    await page.setViewportSize({ width, height: 800 });
    const opened = await openExample(page);
    const initial = await opened.window.boundingBox();
    expect(initial).not.toBeNull();
    await opened.window.getByRole("button", { name: "最大化" }).click();
    await expect(opened.window.getByRole("button", { name: "还原" })).toBeVisible();
    await expect.poll(async () => (await opened.window.boundingBox())?.width).toBe(width);
    await expect.poll(async () => (await opened.window.boundingBox())?.height).toBe(760);
    await opened.window.getByRole("button", { name: "还原" }).click();
    await expect.poll(async () => (await opened.window.boundingBox())?.width).toBe(initial?.width);
    const titlebar = opened.window.locator(".window-titlebar");
    const before = await opened.window.boundingBox();
    const bar = await titlebar.boundingBox();
    expect(bar).not.toBeNull();
    await page.mouse.move((bar?.x ?? 0) + 180, (bar?.y ?? 0) + 15);
    await page.mouse.down();
    await page.mouse.move(Math.min(width - 200, (bar?.x ?? 0) + 280), 120, { steps: 8 });
    await page.mouse.up();
    const after = await opened.window.boundingBox();
    expect(after?.x).not.toBe(before?.x);
    expect((after?.x ?? -1) + (after?.width ?? width + 1)).toBeLessThanOrEqual(width);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width);
    await page.reload();
  }
});

async function installWorkspaceApps(page: Page) {
  await installSession(page);
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      apps: [
        {
          id: "desktop-example",
          name: "桌面实验室",
          menuId: "laboratory",
          packageName: "@mistyberry/laboratory",
          icon: "FlaskConical",
        },
        {
          id: "desktop-reports",
          name: "报表中心",
          menuId: "reports",
          packageName: "@mistyberry/reports",
          icon: "ChartColumn",
        },
      ].map((app) => ({
        ...app,
        navigation: {
          visible: true,
          menuKey: app.menuId,
          name: app.name,
          icon: app.icon,
          sort: app.menuId === "laboratory" ? 1 : 2,
          categories: [
            { key: "work", name: "工作管理", icon: "Folder", sort: 1 },
            {
              key: app.menuId,
              name: app.menuId === "laboratory" ? "实验工具" : "统计分析",
              sort: app.menuId === "laboratory" ? 1 : 2,
            },
          ],
        },
        description: "桌面测试模块",
        version: "1.0.0",
        entryUrl: "http://127.0.0.1:5681/",
        protocolVersion: 1,
        permissions: [],
        defaultSize: { width: 820, height: 560 },
        minSize: { width: 480, height: 320 },
      })),
    }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["desktop-example", "desktop-reports"],
      version: 1,
    }),
  );
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: true,
      permissions: [],
    }),
  );
}

test("layout grid folders persist across reload, rename, launch and dissolve", async ({ page }) => {
  await installWorkspaceApps(page);
  await page.goto("/");
  const first = page
    .locator(".desktop-grid")
    .getByRole("button", { name: "桌面实验室", exact: true });
  const second = page.getByRole("button", { name: "报表中心", exact: true });
  await first.dragTo(page.locator('[data-cell="4:2"]'));
  await expect(page.locator('[data-entry-id="app:desktop-example"]')).toHaveAttribute(
    "data-col",
    "4",
  );
  await first.dragTo(second);
  const folder = page.getByRole("button", { name: "新建文件夹", exact: true }).last();
  await expect(page.locator(".folder-preview")).toBeVisible();
  await folder.dblclick();
  const collection = page.getByRole("dialog", { name: "图标文件夹" });
  await collection.getByRole("button", { name: "重命名文件夹", exact: true }).click();
  const rename = page.getByRole("dialog", { name: "重命名文件夹", exact: true });
  await rename.getByLabel("文件夹名称").fill("日常工作");
  await rename.getByRole("button", { name: "保存", exact: true }).click();
  await expect(rename).not.toBeVisible();
  await expect(collection.getByRole("heading", { name: "日常工作" })).toBeVisible();
  await page.screenshot({ path: "test-results/Desktop folder.png" });
  await collection.getByRole("button", { name: "桌面实验室", exact: true }).click();
  await expect(page.locator(".desktop-window")).toBeVisible();
  await expect(
    page.frameLocator('iframe[aria-label="桌面实验室"]').getByText("已连接桌面", { exact: true }),
  ).toBeVisible();
  await page.reload();
  await expect(page.locator(".desktop-window")).toBeVisible();
  await page.getByRole("button", { name: "显示桌面", exact: true }).click();
  await expect(page.locator(".desktop-window")).toBeHidden();
  await page.getByRole("button", { name: "日常工作", exact: true }).dblclick();
  await expect(collection.locator(".folder-app")).toHaveCount(2);
  await collection.getByRole("button", { name: "将 报表中心 移出文件夹" }).click();
  await expect(collection.locator(".folder-app")).toHaveCount(1);
  await collection.getByRole("button", { name: "解散文件夹" }).click();
  await expect(collection).not.toBeVisible();
  await expect(first).toBeVisible();
  await expect(second).toBeVisible();
  await first.press("Alt+ArrowDown");
  await expect(page.locator('[data-entry-id="app:desktop-example"]')).toHaveAttribute(
    "data-row",
    "1",
  );
});

test("layout framework windows keep pinned order, obey minimum sizes and show package metadata", async ({
  page,
}) => {
  await installWorkspaceApps(page);
  const opened = await openExample(page);
  await opened.window.getByRole("button", { name: "保持最前", exact: true }).click();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  const start = page.locator(".start-menu");
  await expect(start.getByRole("heading", { name: "工作管理", exact: true })).toBeVisible();
  await expect(start.getByText("统计分析", { exact: true })).toBeVisible();
  await expect(start.getByText(primary.displayName, { exact: true })).toBeVisible();
  await page.screenshot({ path: "test-results/Desktop start menu.png" });
  await start
    .getByRole("button", { name: /报表中心/ })
    .first()
    .click();
  const reports = page.locator('.desktop-window[aria-label="报表中心"]');
  await expect(reports).toBeVisible();
  expect(
    Number(await opened.window.evaluate((element) => getComputedStyle(element).zIndex)),
  ).toBeGreaterThan(Number(await reports.evaluate((element) => getComputedStyle(element).zIndex)));
  await opened.window.getByRole("button", { name: "模块信息", exact: true }).click();
  await expect(opened.window.getByText("@mistyberry/laboratory", { exact: true })).toBeVisible();
  await opened.window.getByRole("button", { name: "模块信息", exact: true }).click();
  const handle = await opened.window.locator(".resize-se").boundingBox();
  if (!handle) throw new Error("Missing resize handle");
  await page.mouse.move(handle.x + handle.width / 2, handle.y + handle.height / 2);
  await page.mouse.down();
  await page.mouse.move(0, 0, { steps: 10 });
  await page.mouse.up();
  await expect.poll(async () => (await opened.window.boundingBox())?.width).toBe(480);
  await expect.poll(async () => (await opened.window.boundingBox())?.height).toBe(320);
  await expect.poll(async () => (await page.locator(".taskbar").boundingBox())?.height).toBe(40);
  await reports.getByRole("button", { name: "保持最前", exact: true }).click();
  expect(
    Number(await reports.evaluate((element) => getComputedStyle(element).zIndex)),
  ).toBeGreaterThan(
    Number(await opened.window.evaluate((element) => getComputedStyle(element).zIndex)),
  );
});

test("layout desktop context menu creates folders and icon actions persist names without uninstalling apps", async ({
  page,
}) => {
  await installWorkspaceApps(page);
  let preferences = {
    wallpaperId: "aurora",
    backgroundColor: "#12243b",
    shortcutAppIds: ["desktop-example", "desktop-reports"],
    version: 1,
  };
  await page.route("**/api/identity/auth/desktop-preferences", (route) => {
    if (route.request().method() === "PUT")
      preferences = route.request().postDataJSON() as typeof preferences;
    return json(route, preferences);
  });
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await expect(page.locator(".desktop-arrange-tools")).toHaveCount(0);
  const menu = page.getByRole("menu", { name: "桌面菜单" });
  const desktop = page.locator("main.desktop");
  await page.mouse.click(1274, 674, { button: "right" });
  await expect(menu).toBeVisible();
  await expect(menu).not.toHaveAttribute("data-motion");
  const bounds = await menu.boundingBox();
  expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(1280);
  expect(bounds!.y + bounds!.height).toBeLessThanOrEqual(680);
  await page.screenshot({ path: "test-results/Desktop context menu.png" });
  await menu.press("Escape");
  await expect(menu).toHaveCount(0);
  await expect(desktop).toBeFocused();
  await desktop.press("Shift+F10");
  await menu.getByRole("menuitem", { name: "新建文件夹" }).click();
  const create = page.getByRole("dialog", { name: "新建文件夹", exact: true });
  const nameInput = create.getByLabel("文件夹名称");
  await expect(nameInput).toHaveClass(/desktop-text-input/);
  await expect(nameInput).toHaveCSS("border-radius", "4px");
  await nameInput.fill("右键创建");
  await create.getByRole("button", { name: "保存", exact: true }).click();
  await expect(create).not.toBeVisible();
  await page.reload();
  const folder = page.getByRole("button", { name: "右键创建", exact: true });
  await expect(folder).toBeVisible();
  await folder.click({ button: "right" });
  await expect(menu.getByRole("menuitem", { name: "打开", exact: true })).toBeEnabled();
  await expect(menu.getByRole("menuitem", { name: /^撤销/ })).toBeDisabled();
  await menu.getByRole("menuitem", { name: "打开", exact: true }).click();
  const collection = page.getByRole("dialog", { name: "图标文件夹" });
  await expect(collection).toBeVisible();
  await collection.getByRole("button", { name: "关闭文件夹" }).click();
  await expect(collection).not.toBeVisible();
  const app = page.getByRole("button", { name: "桌面实验室", exact: true });
  await app.click({ button: "right" });
  await menu.getByRole("menuitem", { name: "重命名", exact: true }).click();
  const rename = page.getByRole("dialog", { name: "重命名图标" });
  await rename.getByLabel("图标名称").fill("我的工具");
  await rename.getByRole("button", { name: "保存", exact: true }).click();
  await expect(rename).not.toBeVisible();
  await page.reload();
  const renamed = page.getByRole("button", { name: "我的工具", exact: true });
  await renamed.click({ button: "right" });
  await menu.getByRole("menuitem", { name: "属性", exact: true }).click();
  const properties = page.getByRole("dialog", { name: "图标属性" });
  await expect(properties.getByText("@mistyberry/laboratory", { exact: true })).toBeVisible();
  await expect(properties.getByText("1.0.0", { exact: true })).toBeVisible();
  await properties.getByRole("button", { name: "关闭", exact: true }).last().click();
  await expect(properties).not.toBeVisible();
  await renamed.click({ button: "right" });
  await menu.getByRole("menuitem", { name: "打开", exact: true }).click();
  const win = page.getByRole("region", { name: "桌面实验室", exact: true });
  await expect(win).toBeVisible();
  await expect(win).not.toHaveAttribute("data-motion");
  await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await expect(win).toHaveCount(0);
  await renamed.dragTo(folder);
  await folder.click({ button: "right" });
  await menu.getByRole("menuitem", { name: "删除", exact: true }).click();
  await chooseDesktopMessage(page, "删除", "删除文件夹");
  await expect(folder).toHaveCount(0);
  await expect(renamed).toBeVisible();
  await renamed.click({ button: "right" });
  await menu.getByRole("menuitem", { name: "删除", exact: true }).click();
  await chooseDesktopMessage(page, "取消", "删除快捷方式");
  await expect(renamed).toBeVisible();
  await renamed.click({ button: "right" });
  await menu.getByRole("menuitem", { name: "删除", exact: true }).click();
  await chooseDesktopMessage(page, "删除", "删除快捷方式");
  await expect(renamed).toHaveCount(0);
  await page.reload();
  await expect(renamed).toHaveCount(0);
  await expect(folder).toHaveCount(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "桌面实验室" })).toBeVisible();
});

test("clock layout provides a single inbox entry without a taskbar bell", async ({ page }) => {
  await installSession(page);
  await page.goto("/");
  const clock = page.getByRole("button", { name: "日期和时间", exact: true });
  await expect(clock).toBeVisible();
  await expect(page.getByRole("button", { name: "站内信", exact: true })).toHaveCount(0);
  await clock.click();
  await expect(page.getByRole("region", { name: "站内信" })).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(clock).toBeFocused();
});

test("Sudo uses one taskbar shield to authorize, count down and revoke", async ({ page }) => {
  const account = {
    ...primary,
    isAdmin: false,
    allowSudo: true,
    allowedAppIds: ["desktop-example"],
    sudoActive: false,
    sudoExpiresAtMs: null as number | null,
  };
  const requests: string[] = [];
  await installSession(page);
  await page.route("**/api/auth/me", (route) => json(route, account));
  await page.route("**/api/auth/sudo", (route) => {
    const method = route.request().method();
    requests.push(method);
    account.sudoActive = method === "POST";
    account.sudoExpiresAtMs = account.sudoActive ? Date.now() + 900_000 : null;
    return account.sudoActive ? json(route, account) : route.fulfill({ status: 204 });
  });
  await page.goto("/");
  const taskbar = page.locator(".taskbar");
  const shield = taskbar.getByTestId("sudo-taskbar-button");
  const indicator = shield.getByTestId("sudo-taskbar-indicator");
  const prompt = page.getByTestId("sudo-elevation-modal");
  await expect(shield).toBeEnabled();
  await expect(shield).toHaveAccessibleName("申请 Sudo 提权");
  await expect(shield).toHaveText("");
  await expect(taskbar.locator(".lucide-shield-check")).toHaveCount(1);
  const shortcut = page.locator(".desktop-shortcut").first();
  await expect(shortcut).toBeVisible();
  const top = (await shortcut.boundingBox())!.y;
  await shield.press("Enter");
  await expect(prompt).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(prompt).toBeHidden();
  await expect(shield).toBeFocused();
  await expect(indicator).toHaveCount(0);
  expect(requests).toEqual([]);

  await shield.click();
  await prompt.locator('input[name="sudoPassword"]').fill("fixture");
  await page.keyboard.press("Enter");
  await expect(prompt).toBeHidden();
  await expect(shield).toHaveAccessibleName("取消 Sudo 提权");
  await expect(indicator).toHaveText(/^Sudo \d{2}:\d{2}$/);
  await expect(taskbar.locator(".lucide-shield-check")).toHaveCount(1);
  await expect(shield).toBeFocused();
  expect(requests).toEqual(["POST"]);
  const start = page.getByRole("button", { name: "开始菜单", exact: true });
  await start.click();
  await expect(page.locator(".start-menu")).toBeVisible();
  await expect(page.getByRole("button").filter({ hasText: /Sudo/ })).toHaveCount(1);
  await expect(page.getByTestId("sudo-top-indicator")).toHaveCount(0);
  await start.click();
  await page.route(
    "**/api/auth/sudo",
    (route) => json(route, { code: "revoke_failed", message: "撤销未完成" }, 503),
    { times: 1 },
  );
  await shield.press("Enter");
  await expect(page.getByRole("alert").filter({ hasText: "撤销未完成" })).toBeVisible();
  await expect(indicator).toBeVisible();
  await expect(shield).toBeFocused();
  await shield.click();
  await expect(indicator).toHaveCount(0);
  await expect(shield).toHaveAccessibleName("申请 Sudo 提权");
  await expect(shield).toBeFocused();
  await expect(prompt).toBeHidden();
  expect(requests).toEqual(["POST", "DELETE"]);
  await expect.poll(async () => (await shortcut.boundingBox())!.y).toBe(top);
  await page.reload();
  await expect(start).toBeEnabled();
  await expect(shield).toHaveText("");
  await expect(indicator).toHaveCount(0);
});

test("Sudo returns to a single shield when an existing session expires", async ({ page }) => {
  await page.clock.install();
  await installSession(page);
  await page.route("**/api/auth/me", (route) =>
    json(route, {
      ...primary,
      preferredLocale: "en-US",
      allowSudo: true,
      sudoActive: true,
      sudoExpiresAtMs: Date.now() + 60_000,
    }),
  );
  await page.goto("/");
  const shield = page.getByTestId("sudo-taskbar-button");
  await expect(shield).toHaveAccessibleName("Revoke Sudo elevation");
  await expect(shield).toHaveText(/^Sudo \d{2}:\d{2}$/);
  await page.clock.fastForward(61_000);
  await expect(shield).toHaveAccessibleName("Request Sudo elevation");
  await expect(shield).toHaveText("");
  await expect(shield.locator("svg")).toHaveCount(1);
});

test("layout custom grid keeps folder previews and drop targets aligned at size limits", async ({
  page,
}) => {
  await installWorkspaceApps(page);
  await page.goto("/");
  const grid = page.locator(".desktop-grid");
  const dialog = page.getByRole("dialog", { name: "图标和网格" });
  const first = grid.getByRole("button", { name: "桌面实验室", exact: true });
  const second = grid.getByRole("button", { name: "报表中心", exact: true });
  await grid.locator('[data-cell="3:1"]').click({ button: "right" });
  await page.getByRole("menuitem", { name: "图标和网格" }).click();
  await dialog.getByRole("slider", { name: "图标大小" }).press("End");
  await dialog.getByRole("slider", { name: "网格宽度" }).press("Home");
  await dialog.getByRole("slider", { name: "网格高度" }).press("Home");
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(first.locator(".shortcut-icon")).toHaveCSS("width", "88px");
  await first.dragTo(grid.locator('[data-cell="4:2"]'));
  await expect(grid.locator('[data-entry-id="app:desktop-example"]')).toHaveAttribute(
    "data-col",
    "4",
  );
  await first.dragTo(second);
  const folder = grid.locator(".folder-preview");
  await expect(folder).toHaveCSS("width", "88px");
  await grid.locator('[data-cell="3:1"]').click({ button: "right" });
  await page.getByRole("menuitem", { name: "图标和网格" }).click();
  await dialog.getByRole("slider", { name: "图标大小" }).press("Home");
  await dialog.getByRole("button", { name: "保存" }).click();
  await expect(folder).toHaveCSS("width", "32px");
  await expect(folder.locator("svg")).toHaveCount(2);
  expect(
    await folder.evaluate(
      (element) =>
        element.scrollWidth <= element.clientWidth && element.scrollHeight <= element.clientHeight,
    ),
  ).toBe(true);
  await page.reload();
  await expect(folder).toHaveCSS("width", "32px");
});
