import { expect, test } from "@playwright/test";
import { installSession, json, modulePort } from "./helpers/session";

const packageOrigin = `http://127.0.0.1:${modulePort(5681)}`;

const eighteenApps = [
  {
    id: "code-studio",
    name: "MistyBerry Code",
    icon: "lucide:file-code-2",
    expected: "mistyberry:code-studio",
  },
  {
    id: "dev-workbench",
    name: "MistyBerry Agent",
    icon: "lucide:code-xml",
    expected: "mistyberry:dev-workbench",
  },
  {
    id: "host-packages",
    name: "MistyBerry Apt",
    icon: "lucide:package-check",
    expected: "mistyberry:host-packages",
  },
  { id: "local-files", name: "MistyBerry File", icon: "HardDrive", expected: "mistyberry:local-files" },
  {
    id: "host-monitor",
    name: "MistyBerry Resources",
    icon: "lucide:activity",
    expected: "mistyberry:host-monitor",
  },
  {
    id: "host-services",
    name: "MistyBerry Services",
    icon: "lucide:server-cog",
    expected: "mistyberry:host-services",
  },
  {
    id: "host-docker",
    name: "MistyBerry Container",
    icon: "lucide:container",
    expected: "mistyberry:host-docker",
  },
  {
    id: "host-backup",
    name: "MistyBerry Backup",
    icon: "lucide:archive-restore",
    expected: "mistyberry:host-backup",
  },
  {
    id: "task-management",
    name: "任务管理",
    icon: "CalendarClock",
    expected: "mistyberry:task-management",
  },
  { id: "host-logs", name: "系统日志", icon: "lucide:scroll-text", expected: "mistyberry:host-logs" },
  {
    id: "host-terminal",
    name: "MistyBerry Terminal",
    icon: "lucide:terminal",
    expected: "mistyberry:host-terminal",
  },
  { id: "db-studio", name: "MistyBerry DB", icon: "lucide:database", expected: "mistyberry:db-studio" },
  {
    id: "mistyberry-chat",
    name: "MistyBerry Chat",
    icon: "MessagesSquare",
    expected: "mistyberry:mistyberry-chat",
  },
  {
    id: "host-firewall",
    name: "MistyBerry FW",
    icon: "lucide:shield-alert",
    expected: "mistyberry:host-firewall",
  },
  {
    id: "host-ports",
    name: "MistyBerry Net",
    icon: "lucide:globe-lock",
    expected: "mistyberry:host-ports",
  },
  {
    id: "host-network",
    name: "网卡管理",
    icon: "mistyberry:host-network",
    expected: "mistyberry:host-network",
  },
  { id: "api-client", name: "MistyBerry ApiMan", icon: "lucide:send", expected: "mistyberry:api-client" },
  {
    id: "host-gateway",
    name: "MistyBerry Gateway",
    icon: "lucide:network",
    expected: "mistyberry:host-gateway",
  },
  {
    id: "host-ladder",
    name: "MistyBerry Ladder",
    icon: "lucide:network",
    expected: "mistyberry:host-ladder",
  },
  {
    id: "secret-management",
    name: "密钥管理",
    icon: "KeyRound",
    expected: "mistyberry:secret-management",
  },
  {
    id: "system-audit",
    name: "系统审计",
    icon: "mistyberry:system-audit",
    expected: "mistyberry:system-audit",
  },
  {
    id: "ai-settings",
    name: "AI 配置",
    icon: "mistyberry:ai-settings",
    expected: "mistyberry:ai-settings",
  },
  {
    id: "ai-invocations",
    name: "调用与用量",
    icon: "mistyberry:ai-invocations",
    expected: "mistyberry:ai-invocations",
  },
  {
    id: "ai-playground",
    name: "模型调试",
    icon: "mistyberry:ai-playground",
    expected: "mistyberry:ai-playground",
  },
  {
    id: "user-management",
    name: "用户管理",
    icon: "mistyberry:user-management",
    expected: "mistyberry:user-management",
  },
  {
    id: "notification-channels",
    name: "通知渠道",
    icon: "mistyberry:notification-channels",
    expected: "mistyberry:notification-channels",
  },
  {
    id: "object-storage",
    name: "对象存储",
    icon: "mistyberry:object-storage",
    expected: "mistyberry:object-storage",
  },
  {
    id: "mistyberry-browser",
    name: "MistyBerry Browser",
    icon: "mistyberry:mistyberry-browser",
    expected: "mistyberry:mistyberry-browser",
  },
  {
    id: "notification-center",
    name: "通知中心",
    icon: "mistyberry:notification-center",
    expected: "mistyberry:notification-center",
  },
  {
    id: "mistyberry-devkit",
    name: "MistyBerry DevKit",
    icon: "mistyberry:mistyberry-devkit",
    expected: "mistyberry:mistyberry-devkit",
  },
] as const;

const customIconSvg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64"><defs><linearGradient id="g" x1="0" y1="0" x2="64" y2="64" gradientUnits="userSpaceOnUse"><stop stop-color="#f97316"/><stop offset="1" stop-color="#ec4899"/></linearGradient></defs><rect width="64" height="64" rx="14" fill="url(#g)"/><polygon points="32,12 49,46 15,46" fill="#fff"/></svg>`;

test("renders 18 unique graphic app icons and custom package iconUrl across desktop surfaces", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  const shortcutIds = [
    "builtin-package-manager",
    ...eighteenApps.map((app) => app.id),
    "custom-svg-app",
  ];
  await installSession(page);
  await page.unroute("**/api/auth/me");
  await page.route("**/api/auth/me", (route) =>
    json(route, {
      displayName: "桌面测试员",
      id: "10000000-0000-0000-0000-000000000001",
      username: "desktop-tester",
      isAdmin: true,
      allowSudo: false,
      sudoActive: false,
      totpEnabled: false,
      allowedAppIds: shortcutIds,
    }),
  );
  await page.unroute(/\/api\/desktop\/storage(?:\?|$)/);
  await page.route(/\/api\/desktop\/storage(?:\?|$)/, (route) =>
    json(route, {
      entries: [
        {
          appId: "__desktop__",
          key: "desktop-preferences:v1",
          valueJson: JSON.stringify({
            themeMode: "dark",
            accentColor: "#0067c0",
            wallpaperId: "aurora",
            backgroundColor: "#12243b",
            timeZoneId: "Asia/Shanghai",
            shortcutAppIds: shortcutIds,
            version: 1,
          }),
          revision: 1,
          expiresAt: null,
        },
      ],
    }),
  );

  await page.route(`${packageOrigin}/packages/custom-svg-app/1.0.0/icon.svg`, (route) =>
    route.fulfill({ status: 200, contentType: "image/svg+xml", body: customIconSvg }),
  );
  await page.route(`${packageOrigin}/packages/*/1.0.0/index.html`, (route) =>
    route.fulfill({
      status: 200,
      contentType: "text/html",
      body: "<!doctype html><body>ok</body>",
    }),
  );

  const mockCatalog = {
    apps: [
      ...eighteenApps.map((app, index) => ({
        id: app.id,
        name: app.name,
        description: `${app.name} 桌面应用`,
        icon: app.expected,
        version: "1.0.0",
        entryUrl: `${packageOrigin}/packages/${app.id}/1.0.0/index.html`,
        protocolVersion: 1,
        permissions: [],
        defaultSize: { width: 800, height: 540 },
        minSize: { width: 420, height: 320 },
        navigation: {
          visible: true,
          menuKey: `menu.${app.id}`,
          name: app.name,
          icon: app.expected,
          sort: (index + 1) * 10,
          categories: [
            { key: "catalog.apps", name: "全部应用", icon: "lucide:layout-grid", sort: 10 },
          ],
        },
      })),
      {
        id: "custom-svg-app",
        name: "Custom SVG",
        description: "包内自定义 SVG 图标应用",
        icon: "icon.svg",
        iconUrl: `${packageOrigin}/packages/custom-svg-app/1.0.0/icon.svg`,
        version: "1.0.0",
        entryUrl: `${packageOrigin}/packages/custom-svg-app/1.0.0/index.html`,
        protocolVersion: 1,
        permissions: [],
        defaultSize: { width: 800, height: 540 },
        minSize: { width: 420, height: 320 },
        navigation: {
          visible: true,
          menuKey: "menu.custom-svg-app",
          name: "Custom SVG",
          icon: "icon.svg",
          sort: 200,
          categories: [
            { key: "catalog.apps", name: "全部应用", icon: "lucide:layout-grid", sort: 10 },
          ],
        },
      },
    ],
  };

  await page.unroute("**/api/desktop/catalog**");
  await page.route("**/api/desktop/catalog**", (route) => json(route, mockCatalog));
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) => json(route, mockCatalog));

  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();

  await expect(
    page.locator(
      '.shortcut-group[data-entry-id="app:builtin-package-manager"] svg[data-mistyberry-icon="mistyberry:builtin-package-manager"]',
    ),
  ).toBeVisible();

  const renderedIcons: string[] = [];
  for (const app of eighteenApps) {
    const shortcut = page.locator(`.shortcut-group[data-entry-id="app:${app.id}"]`);
    const iconSvg = shortcut.locator(`svg[data-mistyberry-icon="${app.expected}"]`);
    await expect(iconSvg).toBeVisible();
    renderedIcons.push(app.expected);
  }
  expect(new Set(renderedIcons).size).toBe(30);

  const customShortcut = page.locator(
    '.shortcut-group[data-entry-id="app:custom-svg-app"] img.mistyberry-app-icon--img',
  );
  await expect(customShortcut).toBeVisible();
  await expect
    .poll(() => customShortcut.evaluate((el: HTMLImageElement) => el.naturalWidth))
    .toBeGreaterThan(0);

  await page.evaluate(() => {
    document.documentElement.dataset.theme = "dark";
  });
  await page.screenshot({ path: "test-results/app-icons-dark.png" });

  // Verify Start Menu graphic icons (apps + all 5 built-in utilities)
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  for (const builtinId of [
    "builtin-calculator",
    "builtin-calendar",
    "builtin-memos",
    "builtin-package-manager",
    "builtin-lock",
  ]) {
    await expect(
      page.locator(
        `.start-app[data-app-id="${builtinId}"] svg[data-mistyberry-icon="mistyberry:${builtinId}"]`,
      ),
    ).toBeVisible();
  }
  await expect(
    page.locator(
      '.start-app[data-app-id="host-gateway"] svg[data-mistyberry-icon="mistyberry:host-gateway"]',
    ),
  ).toBeVisible();
  await expect(
    page.locator(
      '.start-app[data-app-id="host-ladder"] svg[data-mistyberry-icon="mistyberry:host-ladder"]',
    ),
  ).toBeVisible();
  await expect(
    page.locator('.start-app[data-app-id="custom-svg-app"] img.mistyberry-app-icon--img'),
  ).toBeVisible();
  await page
    .getByRole("region", { name: "开始菜单" })
    .screenshot({ path: "test-results/app-icons-start-menu.png" });
  await page.getByRole("button", { name: "关闭开始菜单", exact: true }).click();

  // Verify Taskbar and Window Titlebar icons
  await page
    .locator('.shortcut-group[data-entry-id="app:code-studio"] .desktop-shortcut')
    .dblclick();
  await expect(
    page.locator('.desktop-window .window-titlebar svg[data-mistyberry-icon="mistyberry:code-studio"]'),
  ).toBeVisible();
  await expect(page.locator('.task-app svg[data-mistyberry-icon="mistyberry:code-studio"]')).toBeVisible();
  await page
    .locator(".desktop-window")
    .getByRole("button", { name: "关闭窗口", exact: true })
    .click();
  await expect(page.locator(".desktop-window")).toHaveCount(0);

  // Light theme screenshot
  await page.evaluate(() => {
    document.documentElement.dataset.theme = "light";
  });
  await page.screenshot({ path: "test-results/app-icons-light.png" });
});
