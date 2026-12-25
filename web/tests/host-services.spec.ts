import { readFileSync } from "node:fs";
import { expect, test } from "@playwright/test";
import { installSession, json, modulePort } from "./helpers/session";

const manifest = JSON.parse(
  readFileSync(
    new URL(
      "../../../src/services/Harbor.Host/management/host-services/desktop-package.jsonc",
      import.meta.url,
    ),
    "utf8",
  ),
);
const config = JSON.parse(
  readFileSync(new URL("../apps/shell/public/desktop-config.json", import.meta.url), "utf8"),
);
const origin = "http://127.0.0.1:5728";
const service = {
  unitName: "demo.service",
  displayName: "demo",
  description: "Demo service",
  loadState: "loaded",
  activeState: "active",
  subState: "running",
  unitFileState: "enabled",
  mainPid: 1000,
  memoryCurrentBytes: 10485760,
  cpuUsagePercent: 1.2,
  favorite: true,
  canControl: true,
};

for (const { themeMode, canControl, elevated } of [
  { themeMode: "dark", canControl: true, elevated: false },
  { themeMode: "light", canControl: false, elevated: false },
  { themeMode: "light", canControl: true, elevated: true },
]) {
  test(`Harbor Services layout, startup sorting and row permissions in ${themeMode} mode (elevated=${elevated})`, async ({
    page,
  }) => {
    test.setTimeout(60000);
    await installSession(page);
    await page.route("**/desktop-config.json", (route) =>
      json(route, {
        ...config,
        allowedAppOrigins: [...config.allowedAppOrigins, `http://127.0.0.1:${modulePort(5728)}`],
      }),
    );
    await page.route("**/api/identity/auth/desktop-catalog", (route) =>
      json(route, {
        apps: [{ ...manifest, entryUrl: origin + "/" }],
      }),
    );
    await page.route("**/api/identity/auth/desktop-preferences", (route) =>
      json(route, {
        themeMode,
        wallpaperId: "aurora",
        backgroundColor: "#12243b",
        shortcutAppIds: [],
        version: 1,
      }),
    );
    await page.route("**/api/identity/admin/access**", (route) =>
      json(route, {
        isHighestAdministrator: false,
        permissions: [
          { resource: "host.service", actions: canControl ? ["read", "control"] : ["read"] },
        ],
      }),
    );
    await page.route("**/api/identity/auth/sudo/status", (route) =>
      json(route, {
        allowSudo: canControl,
        isSuperAdmin: false,
        elevated,
        elevatedUntil: elevated ? new Date(Date.now() + 300000).toISOString() : null,
        remainingSeconds: elevated ? 300 : 0,
        requireMfa: false,
        hostAgentConnected: true,
      }),
    );
    const queries: URLSearchParams[] = [];
    await page.route("**/api/host/services?**", (route) => {
      queries.push(new URL(route.request().url()).searchParams);
      return json(route, {
        hostAgentConnected: true,
        page: 1,
        pageSize: 50,
        total: 307,
        summary: {
          total: 307,
          running: 92,
          failed: 0,
          enabled: 75,
          favorites: 5,
          totalMemoryBytes: 22978075033,
        },
        items: Array.from({ length: 50 }, (_, index) =>
          index === 0
            ? service
            : {
                ...service,
                unitName: `worker-${index}.service`,
                activeState: "inactive",
                subState: "dead",
                unitFileState: "disabled",
                favorite: false,
              },
        ),
      });
    });
    await page.route("**/api/host/services/demo.service", (route) =>
      json(route, { service, unitFileContent: "[Unit]" }),
    );
    await page.route("**/api/host/services/demo.service/logs**", (route) =>
      json(route, {
        unitName: service.unitName,
        items: [{ timestamp: "2026-12-22T00:00:00Z", priority: "6", message: "Service started" }],
      }),
    );
    await page.goto("/");
    await page.getByRole("button", { name: "开始菜单", exact: true }).click();
    await page.locator(".start-app").filter({ hasText: "Harbor Services" }).click();
    const app = page.frameLocator('iframe[aria-label="Harbor Services"]');
    const rail = app.locator(".hs-nav-rail");
    const bar = app.locator(".hs-command-bar");
    await expect(rail.getByRole("tab", { name: /全部.*307/ })).toBeVisible({ timeout: 20000 });
    await expect(rail.getByRole("tab")).toHaveCount(6);
    await expect(rail.getByRole("tab").locator("svg")).toHaveCount(6);
    await expect(bar.getByRole("tab")).toHaveCount(0);
    const railBox = await rail.boundingBox();
    const stageBox = await app.locator(".hs-main-stage").boundingBox();
    if (!railBox || !stageBox) throw new Error("Missing left-right layout containers");
    expect(railBox.x).toBeLessThan(stageBox.x);
    expect(railBox.x + railBox.width).toBeLessThanOrEqual(stageBox.x + 1);
    await expect(app.locator("html")).toHaveAttribute("data-theme", themeMode);
    if (elevated) await expect(bar.getByText("退出提权")).toBeVisible();
    const handle = await page.locator(".desktop-window .resize-e").boundingBox();
    if (!handle) throw new Error("Missing window resize handle");
    await page.mouse.move(handle.x + handle.width / 2, handle.y + handle.height / 2);
    await page.mouse.down();
    await page.mouse.move(100, handle.y + handle.height / 2, { steps: 5 });
    await page.mouse.up();
    await expect
      .poll(async () => {
        const [rw, bw] = await Promise.all([
          rail.evaluate((el) => el.getBoundingClientRect().width),
          bar.evaluate((el) => el.clientWidth),
        ]);
        return rw + bw;
      })
      .toBeCloseTo(860, -1);
    expect(await rail.evaluate((el) => el.scrollWidth - el.clientWidth)).toBe(0);
    expect(await bar.evaluate((el) => el.scrollWidth - el.clientWidth)).toBe(0);
    await bar.screenshot({ path: test.info().outputPath("toolbar-min.png") });
    await page.getByRole("button", { name: "最大化", exact: true }).click();
    for (const width of [1541, 1392, 1351, 1240, 1201, 1024]) {
      await page.setViewportSize({ width, height: 780 });
      await expect
        .poll(async () => {
          const [rw, bw] = await Promise.all([
            rail.evaluate((el) => el.getBoundingClientRect().width),
            bar.evaluate((el) => el.clientWidth),
          ]);
          return rw + bw;
        })
        .toBeCloseTo(width, -1);
      if (width === 1392) await page.screenshot({ path: test.info().outputPath("wide.png") });
      expect(await rail.evaluate((el) => el.scrollWidth - el.clientWidth)).toBe(0);
      expect(
        await bar.evaluate((el) => el.scrollWidth - el.clientWidth),
        `overflow at ${width}px`,
      ).toBe(0);
      expect(await bar.evaluate((el) => el.getBoundingClientRect().height)).toBeLessThanOrEqual(46);
    }
    const actions = app.locator(".table-row-actions:visible").first();
    await expect(actions.getByRole("button")).toHaveText(
      canControl ? ["重启", "日志", "更多"] : ["日志", "更多"],
    );
    const menu = app.getByRole("group", { name: "更多服务操作" });
    await actions.getByText("更多").click();
    await expect(menu.getByRole("button")).toHaveText(
      canControl ? ["停止", "重载", "禁用自启", "配置"] : ["配置"],
    );
    await expect(menu).toBeInViewport();
    await page.screenshot({ path: test.info().outputPath("services.png") });
    if (canControl) {
      await menu.getByText("停止").click();
      await expect(app.getByText("确认停止服务")).toBeVisible();
      await app.getByRole("button", { name: "取消", exact: true }).click();
    } else {
      await page.keyboard.press("Escape");
    }
    await expect(menu).toBeHidden();
    if (canControl) {
      await actions.getByText("重启").click();
      await expect(app.getByText("确认重启服务")).toBeVisible();
      await app.getByRole("button", { name: "取消", exact: true }).click();
      await app.getByRole("button", { name: "更多", exact: true }).nth(1).click();
      await expect(menu.getByRole("button")).toHaveText(["启动", "启用自启", "配置"]);
      await page.keyboard.press("Escape");
      await expect(menu).toBeHidden();
    }
    const startup = app.locator("th:visible").filter({ hasText: "开机自启" }).first();
    for (const order of ["desc", "asc"]) {
      await startup.click();
      await expect.poll(() => queries.at(-1)?.get("sortBy")).toBe("unitFileState");
      await expect.poll(() => queries.at(-1)?.get("sortOrder")).toBe(order);
    }
    await actions.getByText("日志").click();
    await expect(app.getByText("Service started")).toBeVisible();
    await expect(app.getByText("日志中心")).toHaveCount(0);
  });
}
