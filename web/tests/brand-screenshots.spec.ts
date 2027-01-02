import { expect, test, type Page } from "@playwright/test";
import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { installSession, json, primary } from "./helpers/session";
import { sampleSnapshot } from "./helpers/monitorSample";
import { openStagedPackage } from "./helpers/stagedPackage";

const stage = process.env.MISTYBERRY_STAGE_PARENT;
test.skip(!process.env.MISTYBERRY_BRAND_SCREENSHOTS || !stage, "Explicit screenshot fixture run");

const demo = { ...primary, displayName: "雾莓演示用户", username: "demo" };

function manifests() {
  return readdirSync(stage!, { withFileTypes: true })
    .filter((entry) => entry.isDirectory())
    .map((entry) => JSON.parse(readFileSync(join(stage!, entry.name, "manifest.json"), "utf8")));
}

async function desktopFixture(page: Page, dark: boolean) {
  await page.route("**/api/**", (route) => json(route, { items: [] }));
  await installSession(page, demo);
  const all = manifests();
  const origin = "http://127.0.0.1:18082";
  const apps = all
    .filter((app) => app.webEntry && !app.backend?.headless)
    .map((app) => ({
      ...app,
      name: app.locales?.["zh-CN"]?.name ?? app.name,
      kind: app.id.startsWith("mistyberry-") && app.id !== "mistyberry-store" ? "package" : "system",
      packageName: "@mistyberry/" + app.id,
      menuId: "demo." + app.id,
      protocolVersion: 1,
      mbpkgBackend: !!app.backend,
      entryUrl: origin + "/packages/" + app.id + "/" + app.version + "/index.html",
      permissions: [],
      optionalPermissions: [],
      showOnDesktopByDefault: true,
    }));
  await page.route("**/desktop-config.json", (route) =>
    json(route, { osName: "MistyBerry", packageOrigin: origin, devPreviewOrigin: "http://127.0.0.1:18083" }),
  );
  for (const path of ["**/api/desktop/catalog**", "**/api/identity/auth/desktop-catalog**"])
    await page.route(path, (route) => json(route, { apps }));
  await page.route("**/api/auth/me", (route) =>
    json(route, {
      ...demo,
      isAdmin: false,
      allowSudo: false,
      sudoActive: false,
      totpEnabled: false,
      allowedAppIds: [...apps.map((app) => app.id), "builtin-package-manager"],
    }),
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode: dark ? "dark" : "light",
      accentColor: "#414B70",
      wallpaperId: "aurora",
      backgroundColor: "#12243b",
      shortcutAppIds: ["mistyberry-agent", "mistyberry-code", "mistyberry-browser", "mistyberry-photos"],
      version: 1,
      timeZoneId: "Asia/Shanghai",
    }),
  );
  const valueJson = JSON.stringify({
    themeMode: dark ? "dark" : "light",
    accentColor: "#414B70",
    timeZoneId: "Asia/Shanghai",
    wallpaperId: "aurora",
    backgroundColor: "#12243b",
    shortcutAppIds: ["mistyberry-agent", "mistyberry-code", "mistyberry-browser", "mistyberry-photos"],
    version: 1,
  });
  await page.route(/\/api\/desktop\/storage(?:\?|$)/, (route) =>
    json(route, { entries: [{ appId: "__desktop__", key: "desktop-preferences:v1", valueJson, revision: 1 }] }),
  );
  await page.route("**/api/desktop/presence", (route) => json(route, {}));
  await page.route("**/api/desktop/companion/snapshot", (route) => json(route, {}));
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
}

test("deployed public login screen", async ({ page }, info) => {
  const url = process.env.MISTYBERRY_LIVE_URL;
  test.skip(!url);
  await page.goto(url!);
  await expect(page).toHaveTitle("MistyBerry Desktop");
  await expect(page.locator(".login-screen")).toBeVisible();
  await expect(page.getByText("MistyBerry", { exact: true })).toBeVisible();
  const brand = page.locator(".brand");
  await expect(brand).toHaveCSS("color", "rgb(65, 75, 112)");
  await page.screenshot({ animations: "disabled", path: info.outputPath("login-screen.png") });
  await brand.getByRole("button", { name: "切换到深色模式" }).click();
  await expect(brand).toHaveCSS("color", "rgb(164, 180, 202)");
  await expect(brand.locator("img")).toHaveCSS("content", /mistyberry-mark-dark\.png/);
  await page.screenshot({ animations: "disabled", path: info.outputPath("login-dark.png") });
});

test("dark desktop with current application catalog", async ({ page }, info) => {
  await desktopFixture(page, true);
  await expect(page.locator("html")).toHaveAttribute("data-theme", "dark");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-menu")).toBeVisible();
  await expect(page.getByText("MistyBerry Agent", { exact: true }).first()).toBeVisible();
  await page.screenshot({ animations: "disabled", path: info.outputPath("desktop-hero.png") });
});

test("current command palette", async ({ page }, info) => {
  await desktopFixture(page, true);
  await page.keyboard.press("Control+k");
  const palette = page.getByRole("dialog", { name: "搜索与命令", exact: true });
  await palette.getByRole("combobox").fill("MistyBerry");
  await expect(palette.getByRole("option").first()).toBeVisible();
  await page.screenshot({ animations: "disabled", path: info.outputPath("command-palette.png") });
});

test("software center using staged demo package metadata", async ({ page }, info) => {
  const installed = manifests().map((app) => ({
    appId: app.id,
    name: app.locales?.["zh-CN"]?.name ?? app.name,
    description: app.description,
    icon: app.icon,
    version: app.version,
    activeVersion: app.version,
    isSystemPackage: !app.id.startsWith("mistyberry-") || app.id === "mistyberry-store",
    publisherName: "MistyBerry Local Publisher",
    publisherKeyId: "demo-publisher",
    requestedCapabilities: app.capabilities,
    grantedCapabilities: app.capabilities,
    aptDependencies: [],
    fileHandlers: [],
    widgets: [],
    enabled: true,
    canUninstall: app.id.startsWith("mistyberry-") && app.id !== "mistyberry-store",
    state: app.backend ? "stopped" : "system",
    updatedAtMs: 1798761600000,
  }));
  await desktopFixture(page, false);
  await page.route("**/api/system/apps/overview", (route) =>
    json(route, { installed, catalog: [], publishers: [], sources: [] }),
  );
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator('.start-app[data-app-id="builtin-package-manager"]').click();
  const store = page.getByTestId("package-manager");
  await expect(store).toBeVisible();
  await expect(store.locator("article.pkg-card").first()).toBeVisible();
  await store.getByRole("textbox", { name: /搜索软件/ }).fill("host-");
  await expect(store.locator("article.pkg-card").first()).toBeVisible();
  await page.screenshot({ animations: "disabled", path: info.outputPath("software-center.png") });
});

test("resource monitor with synthetic system measurements", async ({ page }, info) => {
  await page.route("**/api/system/host/monitor/snapshot**", (route) =>
    json(route, {
      ...sampleSnapshot,
      sampledAtUtc: new Date().toISOString(),
      processes: sampleSnapshot.processes.map((p) => ({
        ...p,
        username: "demo",
        unitName: "mistyberry-demo.service",
        commandLine: "/usr/bin/dotnet MistyBerry.Demo.dll",
      })),
    }),
  );
  const frame = await openStagedPackage(page, "host-monitor", true);
  await expect(frame.getByTestId("toolbar-badge-cpu")).toBeVisible();
  await page.screenshot({ animations: "disabled", path: info.outputPath("resource-monitor.png") });
});

test("system status on eight healthy demo subsystems", async ({ page }, info) => {
  await desktopFixture(page, false);
  await page.route("**/api/system/status", (route) =>
    json(route, {
      coreDb: true, secretsDb: true, opsDb: true, aiDb: true, auditStore: true,
      hostAgent: true, packageSupervisor: true, cronScheduler: true,
      osDescription: "Linux x64", kernelVersion: "0.1.0", uptimeSeconds: 86400,
      architecture: "x86_64",
    }),
  );
  await page.keyboard.press("Control+k");
  const palette = page.getByRole("dialog", { name: "搜索与命令", exact: true });
  await palette.getByRole("combobox").fill("服务状态");
  await expect(palette.getByRole("option").first()).toBeVisible();
  await palette.getByRole("combobox").press("Enter");
  await expect(palette).toBeHidden();
  await expect(page.getByTestId("settings-panel-status")).toBeVisible();
  await expect(page.getByTestId("settings-status-counter")).toHaveText("8 / 8");
  await page.screenshot({ animations: "disabled", path: info.outputPath("system-settings.png") });
});
