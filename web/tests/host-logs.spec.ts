import { readFileSync } from "node:fs";
import { expect, test } from "@playwright/test";
import { installSession, json, modulePort } from "./helpers/session";

const manifest = JSON.parse(
  readFileSync(
    new URL(
      "../../../src/services/Harbor.Host/management/host-logs/desktop-package.jsonc",
      import.meta.url,
    ),
    "utf8",
  ),
);
const config = JSON.parse(
  readFileSync(new URL("../apps/shell/public/desktop-config.json", import.meta.url), "utf8"),
);
const entry = {
  cursor: "s=1",
  timestamp: "2026-12-22T00:00:00Z",
  priority: "err",
  pid: 345,
  unit: "api.service",
  identifier: "worker",
  message: '{"message":"连接超时","code":504,"traceId":9007199254740993,"context":{"retry":false}}',
};
for (const themeMode of ["light", "dark"]) {
  test("system logs layout and journal maintenance in " + themeMode, async ({ page }) => {
    test.setTimeout(90000);
    const manage = themeMode === "dark";
    await installSession(page);
    await page.route("**/desktop-config.json", (route) =>
      json(route, {
        ...config,
        allowedAppOrigins: [...config.allowedAppOrigins, "http://127.0.0.1:" + modulePort(5758)],
      }),
    );
    await page.route("**/api/identity/auth/desktop-catalog", (route) =>
      json(route, {
        apps: [{ ...manifest, entryUrl: "http://127.0.0.1:5758/" }],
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
        permissions: [{ resource: "host.logs", actions: manage ? ["read", "manage"] : ["read"] }],
      }),
    );
    await page.route("**/api/identity/auth/sudo/status", (route) =>
      json(route, {
        allowSudo: manage,
        isSuperAdmin: false,
        elevated: manage,
        elevatedUntil: manage ? new Date(Date.now() + 300000).toISOString() : null,
        remainingSeconds: manage ? 300 : 0,
        requireMfa: false,
        hostAgentConnected: true,
      }),
    );
    await page.route("**/api/host/logs/sources", (route) =>
      json(route, { journaldAvailable: true, hostAgentConnected: true, units: ["api.service"] }),
    );
    const actions: string[] = [];
    await page.route("**/api/host/logs/query?**", (route) => {
      actions.push("query");
      return json(route, {
        journaldAvailable: true,
        notice: null,
        totalReturned: 6,
        items: [
          entry,
          {
            ...entry,
            cursor: "s=4",
            priority: "info",
            unit: "nginx.service",
            identifier: "nginx",
            pid: 842,
            message: "GET /api/health 200 3.7ms",
          },
          {
            ...entry,
            cursor: "s=5",
            priority: "notice",
            unit: "sshd.service",
            identifier: "sshd",
            pid: 6097,
            message: "Accepted connection from 10.0.0.7:5112",
          },
          {
            ...entry,
            cursor: "s=6",
            priority: "debug",
            unit: "sync.service",
            identifier: "syncd",
            pid: 1452,
            message: "同步完成 duration=86ms",
          },
          {
            ...entry,
            cursor: "s=2",
            priority: "warning",
            message: 'WARN method=GET status=404 path="/api/users"',
          },
          {
            ...entry,
            cursor: "s=3",
            priority: "info",
            message:
              "Started worker in 42ms. Received request with header X-Content-Test: <img src=x> " +
              "long".repeat(300),
          },
        ],
      });
    });
    await page.route("**/api/host/logs/backup", (route) => {
      expect(route.request().method()).toBe("POST");
      actions.push("backup");
      if (actions.length === 2)
        return json(route, { code: "journal_backup_failed", message: "备份失败" }, 503);
      return json(route, {
        archivePath: "/var/backups/harbor-journal/test.export.gz",
        sizeBytes: 215,
      });
    });
    await page.route("**/api/host/logs/cleanup", (route) => {
      expect(route.request().method()).toBe("POST");
      expect(route.request().postDataJSON()).toEqual({ confirmed: true, retainDays: 7 });
      actions.push("cleanup");
      return json(route, { retainDays: 7 });
    });
    await page.goto("/");
    await page.getByRole("button", { name: "开始菜单", exact: true }).click();
    await page.locator(".start-app").filter({ hasText: "系统日志" }).click();
    const app = page.frameLocator('iframe[aria-label="系统日志"]');
    await expect(app.locator("summary")).toHaveCount(6, { timeout: 25000 });
    await expect(app.locator("html")).toHaveAttribute("data-theme", themeMode);
    const rail = app.locator(".logs-nav-rail");
    const main = app.locator(".logs-main");
    await expect(rail.getByRole("tab")).toHaveCount(2);
    await expect(rail.getByRole("tab").locator("svg")).toHaveCount(2);
    await expect(app.locator(".view-bar").getByRole("tab")).toHaveCount(0);
    const railBox = await rail.boundingBox();
    const mainBox = await main.boundingBox();
    if (!railBox || !mainBox) throw new Error("缺少左右分栏容器");
    expect(railBox.x).toBeLessThan(mainBox.x);
    expect(railBox.x + railBox.width).toBeLessThanOrEqual(mainBox.x + 1);
    await expect(app.locator("summary .key").filter({ hasText: "method" })).toHaveText("method");
    await expect(app.locator("summary img")).toHaveCount(0);
    await expect(app.locator("summary time").first()).toHaveText(
      /^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$/,
    );
    await expect(app.locator(".log-head")).toContainText("进程 / PID");
    await expect(app.locator("summary .process").first()).toHaveText("worker[345]");
    await expect(app.locator("summary .warning").last()).toHaveText("404");
    await app.locator("summary").first().click();
    await expect(app.locator(".log-body")).toHaveText("连接超时");
    await expect(app.locator(".detail")).not.toContainText("{");
    await expect(app.locator(".log-fields dd").filter({ hasText: "9007199254740993" })).toHaveText(
      "9007199254740993",
    );
    await app.getByText("查看原文").click();
    expect(await app.locator("pre").textContent()).toBe(entry.message);
    await app.getByText("返回详情").click();
    await expect(app.locator("summary .success").first()).toHaveText("200");
    await app.locator(".logs-app").screenshot({ path: test.info().outputPath("wide.png") });
    const handle = await page.locator(".desktop-window .resize-e").boundingBox();
    if (!handle) throw new Error("缺少窗口缩放手柄");
    await page.mouse.move(handle.x + handle.width / 2, handle.y + handle.height / 2);
    await page.mouse.down();
    await page.mouse.move(100, handle.y + handle.height / 2, { steps: 5 });
    await page.mouse.up();
    for (const selector of [".logs-nav-rail", ".view-bar", ".filters", ".stream"])
      expect(await app.locator(selector).evaluate((el) => el.scrollWidth - el.clientWidth)).toBe(0);
    await app.locator(".logs-app").screenshot({ path: test.info().outputPath("journal.png") });
    const clean = app.getByRole("button", { name: "清理", exact: true });
    if (!manage) {
      await expect(clean).toHaveCount(0);
      await expect(app.getByRole("button", { name: "备份", exact: true })).toHaveCount(0);
      return;
    }
    await clean.click();
    const submit = app.getByRole("button", { name: "确认清理" });
    await expect(submit).toBeDisabled();
    await app.locator("dialog[open] select").selectOption("7");
    const confirm = app.getByLabel("确认清理所有服务的过期归档日志");
    await confirm.check();
    await submit.click();
    await expect(app.getByRole("alert")).toContainText("未执行清理");
    expect(actions).toEqual(["query", "backup"]);
    await confirm.check();
    await submit.click();
    await expect(app.locator(".outcome")).toContainText("test.export.gz");
    await expect.poll(() => actions).toEqual(["query", "backup", "backup", "cleanup", "query"]);
  });
}
