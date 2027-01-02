import { readFileSync } from "node:fs";
import { extname } from "node:path";
import { expect, test, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./helpers/session";
import { directCall } from "./helpers/sdk";
import { createTestZip } from "./helpers/zip";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";

type PackageAction =
  | "read"
  | "install"
  | "upgrade"
  | "enable"
  | "disable"
  | "uninstall"
  | "rollback";

interface PackageRecord {
  appId: string;
  name: string;
  description: string;
  icon: string;
  packageName: string;
  version: string;
  permissions: string[];
  optionalPermissions: string[];
  enabled: boolean;
  installed: boolean;
  revision: number;
  installedAt: string;
  updatedAt: string;
  availableVersions: string[];
}

interface PackageVersion {
  version: string;
  sha256: string;
  sizeBytes: number;
  installedAt: string;
  active: boolean;
}

const now = "2026-10-06T06:00:00Z";
const packageZip = (appId: string, version: string, name: string) =>
  createTestZip({
    "desktop-package.json": JSON.stringify({
      id: appId,
      packageName: `@example/${appId}`,
      name,
      description: `${name}测试包`,
      icon: "Package",
      version,
      entry: "index.html",
      protocolVersion: 1,
      permissions: [],
      optionalPermissions: [],
      defaultSize: { width: 820, height: 560 },
      minSize: { width: 480, height: 320 },
    }),
    "index.html": "<!doctype html><html><body><div id=app></div></body></html>",
  });
const installZip = packageZip("new-module", "1.0.0", "新模块");
const upgradeAuditZip = packageZip("audit-log", "2.0.0", "审计日志");
const auditPackage = (): PackageRecord => ({
  appId: "audit-log",
  name: "审计日志",
  description: "查询平台审计和登录记录",
  icon: "ScrollText",
  packageName: "@mistyberry/desktop-audit",
  version: "1.0.0",
  permissions: ["audit.event/read"],
  optionalPermissions: [],
  enabled: true,
  installed: true,
  revision: 1,
  installedAt: now,
  updatedAt: now,
  availableVersions: ["1.0.0"],
});

async function grant(page: Page, actions: PackageAction[], catalogRead = false): Promise<void> {
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        ...(actions.length ? [{ resource: "desktop.package", actions }] : []),
        ...(catalogRead ? [{ resource: "identity.permission", actions: ["read"] }] : []),
      ],
    }),
  );
}

async function openManager(page: Page) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "模块管理" }).click();
  const window = page.locator(".desktop-window", { hasText: "模块管理" });
  await expect(window.getByTestId("package-manager")).toBeVisible();
  return window;
}

async function installPackageRoutes(
  page: Page,
  state: {
    items: PackageRecord[];
    versions: Record<string, PackageVersion[]>;
    writes: string[];
    failure?: { action: string; status: number; message: string };
    upgradeZip?: Buffer;
    upgradeVersion?: string;
    listLimits?: number[];
  },
): Promise<void> {
  await page.route("**/api/packages/desktop-packages**", async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const action = path.split("/").at(-1) ?? "";
    if (state.failure && (state.failure.action === action || state.failure.action === "list")) {
      return json(
        route,
        {
          code: state.failure.status === 409 ? "version_conflict" : "permission_denied",
          message: state.failure.message,
        },
        state.failure.status,
      );
    }
    if (request.method() === "GET" && path.endsWith("/versions")) {
      const appId = decodeURIComponent(path.split("/").at(-2) ?? "");
      const items = state.versions[appId] ?? [];
      return json(route, { items, total: items.length });
    }
    if (request.method() === "GET") {
      const query = (url.searchParams.get("query") ?? "").toLocaleLowerCase();
      const offset = Number(url.searchParams.get("offset") ?? 0);
      const limit = Number(url.searchParams.get("limit") ?? 12);
      state.listLimits?.push(limit);
      const matches = state.items.filter((item) =>
        `${item.name} ${item.packageName}`.toLocaleLowerCase().includes(query),
      );
      return json(route, { items: matches.slice(offset, offset + limit), total: matches.length });
    }
    if (path.endsWith("/install")) {
      expect(request.headers()["content-type"]).toBe("application/zip");
      expect(request.postDataBuffer()?.equals(installZip)).toBe(true);
      state.writes.push("install");
      const installed: PackageRecord = {
        ...auditPackage(),
        appId: "new-module",
        name: "新模块",
        packageName: "@example/new-module",
      };
      state.items.push(installed);
      state.versions[installed.appId] = [
        {
          version: installed.version,
          sha256: "new-sha",
          sizeBytes: 17,
          installedAt: now,
          active: true,
        },
      ];
      return json(route, installed);
    }
    const appId = decodeURIComponent(path.split("/").at(-2) ?? "");
    const item = state.items.find((entry) => entry.appId === appId);
    if (!item) return json(route, { code: "not_found", message: "模块不存在" }, 404);
    state.writes.push(action);
    if (action === "upgrade") {
      expect(request.headers()["content-type"]).toBe("application/zip");
      expect(request.postDataBuffer()?.equals(state.upgradeZip ?? upgradeAuditZip)).toBe(true);
      expect(url.searchParams.get("revision")).toBe(String(item.revision));
      const nextVersion = state.upgradeVersion ?? "2.0.0";
      item.version = nextVersion;
      item.availableVersions = [nextVersion, "1.0.0"];
      state.versions[appId] = [
        {
          version: nextVersion,
          sha256: "sha-v2",
          sizeBytes: 2048,
          installedAt: now,
          active: true,
        },
        ...(state.versions[appId] ?? []).map((version) => ({ ...version, active: false })),
      ];
    } else {
      const body = request.postDataJSON() as { revision: number; version?: string };
      expect(body.revision).toBe(item.revision);
      if (action === "rollback") {
        item.version = body.version!;
        state.versions[appId] = (state.versions[appId] ?? []).map((version) => ({
          ...version,
          active: version.version === body.version,
        }));
      } else if (action === "disable") item.enabled = false;
      else if (action === "enable") item.enabled = true;
      else if (action === "uninstall") {
        item.installed = false;
        item.enabled = false;
      }
    }
    item.revision += 1;
    item.updatedAt = new Date(Date.parse(item.updatedAt) + 1000).toISOString();
    return json(route, item);
  });
}

async function prepare(
  page: Page,
  actions: PackageAction[],
  state?: Parameters<typeof installPackageRoutes>[1],
  catalogRead = false,
) {
  await installSession(page);
  await grant(page, actions, catalogRead);
  if (state) await installPackageRoutes(page, state);
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
}

test("module manager is hidden without read and read-only access exposes no mutations", async ({
  page,
}) => {
  let permissionCatalogReads = 0;
  await page.route("**/api/identity/admin/permissions", (route) => {
    permissionCatalogReads += 1;
    return json(route, { items: [] });
  });
  await prepare(page, []);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "模块管理" })).toHaveCount(0);

  const state = { items: [auditPackage()], versions: { "audit-log": [] }, writes: [] as string[] };
  await grant(page, ["read"]);
  await installPackageRoutes(page, state);
  await page.reload();
  const window = await openManager(page);
  await expect(window.getByText("审计日志", { exact: true })).toBeVisible();
  await expect(window.getByTestId("package-install")).toHaveCount(0);
  await window.locator('[data-package-id="audit-log"]').click();
  await expect(window.getByTestId("package-details")).toBeVisible();
  await expect(window.getByTestId("package-upgrade")).toHaveCount(0);
  await expect(window.getByTestId("package-disable")).toHaveCount(0);
  await expect(window.getByTestId("package-uninstall")).toHaveCount(0);
  await expect(window.getByRole("heading", { name: "后台资源依赖" })).toBeVisible();
  await expect(window.getByText("audit.event", { exact: true })).toBeVisible();
  await expect(
    window.getByText("仅显示权限标识。获得权限目录查看权限后，可显示资源名称、来源服务和状态。"),
  ).toBeVisible();
  expect(permissionCatalogReads).toBe(0);
});

test("module details group and enrich required and optional backend resources", async ({
  page,
}) => {
  const item = auditPackage();
  item.optionalPermissions = ["audit.event/export", "identity.person/read"];
  const state = {
    items: [item],
    versions: {
      "audit-log": [
        { version: "1.0.0", sha256: "sha-v1", sizeBytes: 1024, installedAt: now, active: true },
      ],
    },
    writes: [] as string[],
  };
  await page.route("**/api/identity/admin/permissions", (route) =>
    json(route, {
      items: [
        {
          resource: "audit.event",
          name: "审计事件",
          targetService: "mistyberry-audit",
          type: "resource",
          parentResource: "module.audit",
          sort: 10,
          actions: ["read", "export"],
          actionDefinitions: [
            {
              name: "read",
              label: "查询",
              endpoints: [],
              isMutation: false,
              isExport: false,
            },
            {
              name: "export",
              label: "导出",
              endpoints: [],
              isMutation: false,
              isExport: true,
            },
          ],
          fields: [],
          mutationActions: [],
          exportActions: ["export"],
          lifecycle: "active",
        },
        {
          resource: "identity.person",
          name: "人员管理",
          targetService: "mistyberry-identity",
          type: "resource",
          parentResource: "module.identity",
          sort: 20,
          actions: ["read"],
          actionDefinitions: [
            {
              name: "read",
              label: "查询",
              endpoints: [],
              isMutation: false,
              isExport: false,
            },
          ],
          fields: [],
          mutationActions: [],
          exportActions: [],
          lifecycle: "active",
        },
      ],
    }),
  );
  await prepare(page, ["read"], state, true);
  const window = await openManager(page);
  await window.locator('[data-package-id="audit-log"]').click();

  const auditDependency = window.locator('[data-resource="audit.event"]');
  await expect(auditDependency.getByText("审计事件", { exact: true })).toBeVisible();
  await expect(auditDependency.getByText("来源服务：mistyberry-audit")).toBeVisible();
  await expect(auditDependency.getByText("已注册", { exact: true })).toBeVisible();
  await expect(auditDependency.getByText("必需", { exact: true })).toBeVisible();
  await expect(auditDependency.getByText("查询", { exact: false })).toBeVisible();
  await expect(auditDependency.getByText("可选", { exact: true })).toBeVisible();
  await expect(auditDependency.getByText("导出", { exact: false })).toBeVisible();
  await expect(
    window.locator('[data-resource="identity.person"]').getByText("人员管理", { exact: true }),
  ).toBeVisible();
  await expect(window.getByRole("button", { name: /编辑|授权|配置权限/ })).toHaveCount(0);
});

test("permission catalog failure stays local and does not block module versions", async ({
  page,
}) => {
  const state = {
    items: [auditPackage()],
    versions: {
      "audit-log": [
        { version: "1.0.0", sha256: "sha-v1", sizeBytes: 1024, installedAt: now, active: true },
      ],
    },
    writes: [] as string[],
  };
  await page.route("**/api/identity/admin/permissions", (route) =>
    json(route, { code: "catalog_unavailable", message: "权限目录暂不可用" }, 503),
  );
  await prepare(page, ["read"], state, true);
  const window = await openManager(page);
  await window.locator('[data-package-id="audit-log"]').click();

  await expect(window.locator('[data-resource="audit.event"]')).toBeVisible();
  await expect(window.locator('[data-version="1.0.0"]')).toBeVisible();
  await expect(window.getByRole("alert")).toContainText("权限目录暂不可用");
  await expect(window.getByRole("button", { name: "重试" })).toBeVisible();
});

test("module grid expands its page size when the window is maximized", async ({ page }) => {
  const items = Array.from({ length: 48 }, (_, index) => ({
    ...auditPackage(),
    appId: `audit-log-${index + 1}`,
    name: `审计模块 ${index + 1}`,
    packageName: `@mistyberry/desktop-audit-${index + 1}`,
  }));
  const state = {
    items,
    versions: {} as Record<string, PackageVersion[]>,
    writes: [] as string[],
    listLimits: [] as number[],
  };
  await page.setViewportSize({ width: 1920, height: 1080 });
  await prepare(page, ["read"], state);
  const window = await openManager(page);
  await window.getByRole("button", { name: "最大化", exact: true }).click();

  await expect.poll(() => Math.max(...state.listLimits)).toBeGreaterThan(12);
  await expect.poll(() => window.locator("[data-package-id]").count()).toBeGreaterThan(12);
});

test("authorized administrator installs, upgrades, rolls back, toggles and uninstalls persisted packages", async ({
  page,
}) => {
  const initial = auditPackage();
  const state = {
    items: [initial],
    versions: {
      "audit-log": [
        { version: "1.0.0", sha256: "sha-v1", sizeBytes: 1024, installedAt: now, active: true },
      ],
    },
    writes: [] as string[],
  };
  await installSession(page);
  await grant(page, ["read", "install", "upgrade", "rollback", "disable", "enable", "uninstall"]);
  await installPackageRoutes(page, state);
  let catalogReads = 0;
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) => {
    catalogReads += 1;
    const catalog = structuredClone(fixtureCatalog);
    if (initial.installed && initial.enabled)
      catalog.apps.push({
        id: initial.appId,
        packageName: initial.packageName,
        name: initial.name,
        description: initial.description,
        icon: initial.icon,
        version: initial.version,
        entryUrl: `http://127.0.0.1:5681/packages/${initial.appId}/${initial.version}/index.html`,
        protocolVersion: 1,
        permissions: [],
        defaultSize: { width: 820, height: 560 },
        minSize: { width: 480, height: 320 },
      });
    return json(route, catalog);
  });
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  let window = await openManager(page);
  await page.screenshot({ path: "test-results/Light module manager.png" });

  const readsBeforeInstall = catalogReads;
  await window.getByTestId("package-install").click();
  await page.getByTestId("package-file").setInputFiles({
    name: "new-module.zip",
    mimeType: "application/zip",
    buffer: installZip,
  });
  await page
    .getByRole("dialog", { name: "安装模块包" })
    .getByRole("button", { name: "安装", exact: true })
    .click();
  await expect(window.getByText("新模块", { exact: true })).toBeVisible();
  await expect.poll(() => catalogReads).toBeGreaterThan(readsBeforeInstall);
  await page.reload();
  window = await openManager(page);
  await expect(window.getByText("新模块", { exact: true })).toBeVisible();

  await window.locator('[data-package-id="audit-log"]').click();
  await window.getByTestId("package-upgrade").click();
  await page.getByTestId("package-file").setInputFiles({
    name: "audit-v2.zip",
    mimeType: "application/zip",
    buffer: upgradeAuditZip,
  });
  await page
    .getByRole("dialog", { name: /升级“审计日志”/ })
    .getByRole("button", { name: "升级", exact: true })
    .click();
  await expect(window.getByText("@mistyberry/desktop-audit · 2.0.0")).toBeVisible();
  await expect(window.locator('[data-version="1.0.0"]')).toBeVisible();

  await window.locator('[data-version="1.0.0"]').getByTestId("package-rollback").click();
  await chooseDesktopMessage(page, "回滚", "回滚模块版本");
  await expect(window.getByText("@mistyberry/desktop-audit · 1.0.0")).toBeVisible();
  await window.getByTestId("package-disable").click();
  await chooseDesktopMessage(page, "停用", "停用模块");
  await expect(window.getByText("已停用", { exact: true }).first()).toBeVisible();
  await window.getByTestId("package-enable").click();
  await chooseDesktopMessage(page, "启用", "启用模块");
  await expect(window.getByText("已启用", { exact: true }).first()).toBeVisible();
  await window.getByTestId("package-uninstall").click();
  await chooseDesktopMessage(page, "卸载", "卸载模块");
  await expect(window.getByText("已卸载", { exact: true }).first()).toBeVisible();
  expect(state.items.find((item) => item.appId === "audit-log")).toMatchObject({
    installed: false,
    enabled: false,
  });
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "审计日志" })).toHaveCount(0);
  expect(state.writes).toEqual([
    "install",
    "upgrade",
    "rollback",
    "disable",
    "enable",
    "uninstall",
  ]);
});

test("permission revocation clears stale rows and revision conflicts remain visible in details", async ({
  page,
}) => {
  const state = {
    items: [auditPackage()],
    versions: { "audit-log": [] },
    writes: [] as string[],
    failure: undefined as { action: string; status: number; message: string } | undefined,
  };
  await prepare(page, ["read", "disable"], state);
  let window = await openManager(page);
  await expect(window.getByText("审计日志", { exact: true })).toBeVisible();
  state.failure = { action: "list", status: 403, message: "模块列表权限已撤销" };
  await window.getByRole("button", { name: "刷新模块" }).click();
  await expect(window.getByRole("alert")).toContainText("模块列表权限已撤销");
  await expect(window.locator('[data-package-id="audit-log"]')).toHaveCount(0);

  state.failure = undefined;
  await page.reload();
  window = await openManager(page);
  await window.locator('[data-package-id="audit-log"]').click();
  state.failure = { action: "disable", status: 409, message: "模块版本已变化" };
  await window.getByTestId("package-disable").click();
  await chooseDesktopMessage(page, "停用", "停用模块");
  await expect(window.getByRole("alert")).toContainText("模块已被其他管理员更新，请刷新后重试");
  await expect(window.getByTestId("package-details")).toBeVisible();
});

test("revoking module read access closes the running manager immediately on access refresh", async ({
  page,
}) => {
  await installSession(page);
  let actions: PackageAction[] = ["read"];
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: actions.length ? [{ resource: "desktop.package", actions }] : [],
    }),
  );
  await installPackageRoutes(page, {
    items: [auditPackage()],
    versions: { "audit-log": [] },
    writes: [],
  });
  await page.goto("/");
  await openManager(page);
  actions = [];
  await page.evaluate(() => document.dispatchEvent(new Event("visibilitychange")));
  await expect(page.locator(".desktop-window", { hasText: "模块管理" })).toHaveCount(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "模块管理" })).toHaveCount(0);
});

test("versioned package assets load the real example build and disabling immediately closes its dirty window", async ({
  page,
}) => {
  const item: PackageRecord = {
    ...auditPackage(),
    appId: "desktop-example",
    name: "桌面实验室",
    packageName: "@mistyberry/desktop-example",
    description: "探索窗口与本地数据",
    icon: "FlaskConical",
  };
  const upgradeZip = packageZip(item.appId, "2.0.0", item.name);
  const state = {
    items: [item],
    versions: {
      "desktop-example": [
        { version: "1.0.0", sha256: "sha-v1", sizeBytes: 1024, installedAt: now, active: true },
      ],
    },
    writes: [] as string[],
    upgradeZip,
    upgradeVersion: "2.0.0",
  };
  await installSession(page);
  await grant(page, ["read", "upgrade", "disable"]);
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [
        { resource: "desktop.package", actions: ["read", "upgrade", "disable"] },
        { resource: "notification.inbox", actions: ["read"] },
      ],
    }),
  );
  await installPackageRoutes(page, state);
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) => {
    const catalog = structuredClone(fixtureCatalog);
    catalog.apps = catalog.apps.filter((app) => app.id !== item.appId);
    if (item.installed && item.enabled)
      catalog.apps.push({
        id: item.appId,
        packageName: item.packageName,
        name: item.name,
        description: item.description,
        icon: item.icon,
        version: item.version,
        entryUrl: `http://127.0.0.1:5681/packages/${item.appId}/${item.version}/index.html`,
        protocolVersion: 1,
        permissions: [],
        defaultSize: { width: 820, height: 560 },
        minSize: { width: 480, height: 320 },
      });
    return json(route, catalog);
  });
  const assetVersions: string[] = [];
  let notificationReads = 0;
  await page.route("**/api/notification/desktop/messages?**", (route) => {
    notificationReads += 1;
    return json(route, {
      items: [],
      nextCursor: null,
      summary: { cursor: "1", inboxUnreadCount: 0, modules: [] },
    });
  });
  const buildRoot = new URL("../applications/example/dist/", import.meta.url);
  await page.route("**/packages/desktop-example/**", async (route) => {
    const parts = new URL(route.request().url()).pathname.split("/").filter(Boolean);
    const version = parts[2] ?? "";
    const relativePath = parts.slice(3).join("/");
    assetVersions.push(version);
    if (!relativePath || relativePath.includes("..")) return route.abort("blockedbyclient");
    const content = readFileSync(new URL(relativePath, buildRoot));
    const contentType =
      extname(relativePath) === ".html"
        ? "text/html"
        : extname(relativePath) === ".js"
          ? "text/javascript"
          : "text/css";
    return route.fulfill({
      status: 200,
      contentType,
      body: content,
      headers: {
        "Cross-Origin-Resource-Policy": "cross-origin",
        "Cross-Origin-Embedder-Policy": "require-corp",
      },
    });
  });
  await page.goto("/");
  await page.getByRole("button", { name: "桌面实验室", exact: true }).dblclick();
  await expect(
    page.frameLocator('iframe[aria-label="桌面实验室"]').getByText("已连接桌面", { exact: true }),
  ).toBeVisible({ timeout: 15_000 });
  expect(assetVersions).toContain("1.0.0");

  const manager = await openManager(page);
  await manager.locator('[data-package-id="desktop-example"]').click();
  await manager.getByTestId("package-upgrade").click();
  await page.getByTestId("package-file").setInputFiles({
    name: "desktop-example-v2.zip",
    mimeType: "application/zip",
    buffer: upgradeZip,
  });
  await page
    .getByRole("dialog", { name: /升级“桌面实验室”/ })
    .getByRole("button", { name: "升级", exact: true })
    .click();
  const exampleWindow = page.locator(".desktop-window").filter({
    has: page.locator('iframe[aria-label="桌面实验室"]'),
  });
  await expect(exampleWindow.locator(".version-label")).toHaveText("1.0.0");
  await page.locator(".task-app").filter({ hasText: "桌面实验室" }).click();
  await exampleWindow.getByRole("button", { name: "关闭窗口" }).click();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "桌面实验室" }).click();
  await expect(
    page.frameLocator('iframe[aria-label="桌面实验室"]').getByText("已连接桌面", { exact: true }),
  ).toBeVisible({ timeout: 15_000 });
  expect(assetVersions).toContain("2.0.0");
  const exampleFrame = page
    .frames()
    .find((entry) => entry.url().includes("/packages/desktop-example/"))!;
  expect(
    await directCall(exampleFrame, "storage.set", {
      key: "package-draft",
      value: "未完成的软件包草稿",
      options: { ttlMs: null },
    }),
  ).toMatchObject({ ok: true });
  await directCall(exampleFrame, "window.setDirty", { dirty: true });
  expect(await directCall(exampleFrame, "notifications.list", {})).toMatchObject({ ok: true });
  expect(notificationReads).toBe(1);

  await page.locator(".task-app").filter({ hasText: "模块管理" }).click();
  await manager.getByTestId("package-disable").click();
  await chooseDesktopMessage(page, "停用", "停用模块");
  await expect(page.locator('iframe[aria-label="桌面实验室"]')).toHaveCount(0);
  await expect(exampleWindow).toHaveCount(0);
  await expect(page.getByRole("dialog", { name: "请确认", exact: true })).toHaveCount(0);
  await expect(page.locator(".task-app").filter({ hasText: "桌面实验室" })).toHaveCount(0);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "桌面实验室" })).toHaveCount(0);
  expect(notificationReads).toBe(1);
});

test("module manager layout remains usable in a narrow dark window", async ({ page }) => {
  const state = {
    items: [auditPackage()],
    versions: {
      "audit-log": [
        { version: "1.0.0", sha256: "sha-v1", sizeBytes: 1024, installedAt: now, active: true },
      ],
    },
    writes: [] as string[],
  };
  await installSession(page);
  await grant(page, ["read", "install"]);
  await installPackageRoutes(page, state);
  await page.unroute("**/api/identity/auth/desktop-preferences");
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode: "dark",
      accentColor: "#7c3aed",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: [],
      version: 1,
    }),
  );
  await page.setViewportSize({ width: 1024, height: 900 });
  await page.emulateMedia({ reducedMotion: "reduce" });
  await page.goto("/");
  const window = await openManager(page);
  await page.emulateMedia({ reducedMotion: "reduce" });
  const initialBounds = await window.boundingBox();
  const resizeHandle = await window.locator(".resize-se").boundingBox();
  expect(initialBounds).not.toBeNull();
  expect(resizeHandle).not.toBeNull();
  await page.mouse.move(
    resizeHandle!.x + resizeHandle!.width / 2,
    resizeHandle!.y + resizeHandle!.height / 2,
  );
  await page.mouse.down();
  await page.mouse.move(
    resizeHandle!.x + resizeHandle!.width / 2 + 680 - initialBounds!.width,
    resizeHandle!.y + resizeHandle!.height / 2 + 500 - initialBounds!.height,
  );
  await page.mouse.up();
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(window.getByTestId("package-install")).toBeInViewport();
  await expect(window.locator('[data-package-id="audit-log"]')).toBeInViewport();
  const bounds = await window.boundingBox();
  expect(bounds).not.toBeNull();
  expect(bounds!.x).toBeGreaterThanOrEqual(0);
  await expect.poll(async () => (await window.boundingBox())!.width).toBeLessThanOrEqual(681);
  expect(
    await window
      .getByTestId("package-manager")
      .evaluate((element) => element.scrollWidth <= element.clientWidth),
  ).toBe(true);
  await expect(window.getByRole("button", { name: "打开角色权限", exact: true })).toHaveCount(0);
  await window.locator('[data-package-id="audit-log"]').click();
  const details = window.getByTestId("package-details");
  await expect(details).toBeVisible();
  await expect(details.getByRole("button", { name: "配置菜单", exact: true })).toHaveCount(0);
  await expect(details.getByRole("button", { name: "打开角色权限", exact: true })).toHaveCount(0);
  const versionExplanation = details.getByText("历史版本不可修改，回滚会创建新的当前状态。");
  const firstVersion = details.locator('[data-version="1.0.0"]');
  await expect(firstVersion).toBeVisible();
  const explanationBounds = await versionExplanation.boundingBox();
  const versionBounds = await firstVersion.boundingBox();
  expect(explanationBounds).not.toBeNull();
  expect(versionBounds).not.toBeNull();
  expect(
    versionBounds!.y - (explanationBounds!.y + explanationBounds!.height),
  ).toBeGreaterThanOrEqual(12);
  await page.screenshot({ path: "test-results/Dark module manager narrow.png" });
});
