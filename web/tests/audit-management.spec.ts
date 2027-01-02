import { expect, test } from "@playwright/test";
import {
  auditEventId,
  auditExportId,
  auditFixture,
  auditRecord,
  openAudit,
} from "./helpers/auditManagement";
import { json } from "./helpers/session";
import { minimizeAndRestore } from "./helpers/windowState";

for (const kind of ["person", "system"] as const) {
  test(`${kind} audit settings save reactive filters and restore the enabled view`, async ({
    page,
  }) => {
    await auditFixture(page, kind, ["read"]);
    await page.goto("/");
    const { frame, win } = await openAudit(page, kind);
    await expect(frame.getByText(auditEventId, { exact: true })).toBeVisible();
    await frame.getByRole("button", { name: "表格设置", exact: true }).click();
    const settings = frame.getByRole("dialog", { name: "表格设置", exact: true });
    await settings.getByRole("radio", { name: "紧凑", exact: true }).check();
    await settings.getByRole("tab", { name: /^已保存视图/ }).click();
    await settings.getByLabel("视图名称", { exact: true }).fill("审计紧凑视图");
    await settings.getByRole("button", { name: "保存为新视图", exact: true }).click();
    await expect(
      settings.getByRole("radio", { name: "启用 审计紧凑视图", exact: true }),
    ).toBeChecked();
    await settings.getByRole("button", { name: "应用设置", exact: true }).click();
    await expect(settings).not.toBeVisible();
    await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
    const reopened = await openAudit(page, kind);
    await expect(reopened.frame.getByText(auditEventId, { exact: true })).toBeVisible();
    await reopened.frame.getByRole("button", { name: "表格设置", exact: true }).click();
    const restored = reopened.frame.getByRole("dialog", { name: "表格设置", exact: true });
    await expect(restored.getByRole("radio", { name: "紧凑", exact: true })).toBeChecked();
    await restored.getByRole("tab", { name: /^已保存视图/ }).click();
    await expect(
      restored.getByRole("radio", { name: "启用 审计紧凑视图", exact: true }),
    ).toBeChecked();
    await expect(restored.getByRole("alert")).toHaveCount(0);
  });
  test(`${kind} audit entry is isolated, read-only and honors field projection`, async ({
    page,
  }) => {
    const state = await auditFixture(page, kind, ["read"]);
    state.records = [
      auditRecord(auditEventId, 1, {
        ...(kind === "system"
          ? { actorId: undefined, actorName: undefined, sourceService: "mistyberry-packages" }
          : { sourceService: undefined }),
        reason: undefined,
      }),
    ];
    await page.goto("/");
    const { frame, win } = await openAudit(page, kind);
    await expect(win.getByTestId("window-settings-button")).toHaveCount(0);
    await expect(frame.getByText(auditEventId, { exact: true })).toBeVisible();
    await expect(frame.getByTestId("open-audit-export")).toHaveCount(0);
    await expect(frame.getByTestId("audit-tab-exports")).toHaveCount(0);

    const row = frame.locator(".vxe-body--row").filter({ hasText: auditEventId });
    await expect(row.first()).toBeVisible();
    const detailButton = frame.getByTestId(`audit-detail-${auditEventId}`).first();
    await expect(
      frame.locator(".table-row-actions").filter({ has: detailButton }).first(),
    ).toBeVisible();
    await detailButton.click();
    const detail = frame.getByRole("dialog", { name: "审计详情", exact: true });
    await expect(detail).toBeVisible();
    await expect(detail.locator("dt", { hasText: "事件 ID" })).toBeVisible();
    await expect(detail.locator("dt", { hasText: "原因" })).toHaveCount(0);
    await expect.poll(() => state.detailRequests).toEqual([auditEventId]);
    await detail.getByRole("button", { name: "关闭", exact: true }).last().click();

    await expect(frame.getByRole("tab", { name: "统计图表", exact: true })).toBeVisible();
    const otherTab = kind === "person" ? "系统操作审计" : "人员审计";
    await expect(frame.getByRole("tab", { name: otherTab, exact: true })).toHaveCount(0);
    await expect(frame.getByRole("tab", { name: "审计配置", exact: true })).toHaveCount(0);
  });
}

test("audit uses real offset paging, resets filters and clears protected data after read revocation", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  const state = await auditFixture(page, "person", ["read"]);
  state.records = Array.from({ length: 41 }, (_, index) =>
    auditRecord(`2573241935872041${String(index + 1).padStart(2, "0")}`, index + 1),
  );
  await page.goto("/");
  const { frame, win } = await openAudit(page, "person");
  const grid = frame.locator('.audit-grid-shell[aria-label="人员审计"]');
  await expect(grid.locator(".vxe-body--row").first()).toContainText("identity.person.view.1");
  const metrics = await grid.evaluate((element) => {
    const body = element.querySelector(".vxe-table--body-wrapper")!.getBoundingClientRect();
    const pager = element.querySelector(".vxe-pager")!.getBoundingClientRect();
    return {
      bodyRatio: body.height / innerHeight,
      pagerVisible: pager.bottom <= innerHeight,
      fits: document.documentElement.scrollHeight <= innerHeight,
    };
  });
  expect(metrics.bodyRatio).toBeGreaterThan(0.62);
  expect(metrics.pagerVisible && metrics.fits).toBe(true);

  await grid.locator(".vxe-pager--next-btn").click();
  await expect
    .poll(() => state.listRequests.at(-1))
    .toMatchObject({
      kind: "person",
      offset: 20,
      limit: 20,
    });
  await frame.getByTestId("open-audit-filter").click();
  const filter = frame.getByRole("dialog", { name: "筛选审计记录", exact: true });
  await filter.getByLabel("操作", { exact: true }).fill("identity.person.view.41");
  await minimizeAndRestore(page, win, "系统审计");
  await expect(filter.getByLabel("操作", { exact: true })).toHaveValue("identity.person.view.41");
  await filter.getByRole("button", { name: "查询", exact: true }).click();
  await expect(grid.locator(".vxe-body--row").first()).toContainText("identity.person.view.41");
  await expect
    .poll(() => state.listRequests.at(-1))
    .toMatchObject({
      kind: "person",
      offset: 0,
      limit: 20,
      operation: "identity.person.view.41",
    });

  await expect(filter).not.toBeVisible();
  await page.screenshot({ path: "test-results/system-audit-list.png" });
  state.listStatus = 403;
  await frame.getByTestId("refresh-audit").click();
  await expect(frame.getByText("没有人员审计查看权限", { exact: true })).toBeVisible();
  await expect(frame.getByText(auditEventId)).toHaveCount(0);
  await expect(frame.getByTestId("audit-tab-records")).toHaveCount(0);
});

test("audit export uses authorized fields and fixed create, publish and download paths", async ({
  page,
}) => {
  const state = await auditFixture(page, "person");
  state.exportFields = [
    { name: "eventId", label: "事件 ID" },
    { name: "operation", label: "操作" },
  ];
  await page.goto("/");
  const { frame, win } = await openAudit(page, "person");
  await frame.getByTestId("open-audit-export").click();
  const dialog = frame.getByRole("dialog", { name: "选择导出字段", exact: true });
  await expect(dialog.getByTestId("audit-export-fields").getByRole("checkbox")).toHaveCount(2);
  await expect(dialog.getByText("操作人", { exact: true })).toHaveCount(0);
  await dialog.getByLabel("操作", { exact: true }).uncheck();
  await minimizeAndRestore(page, win, "系统审计");
  await expect(dialog.getByLabel("操作", { exact: true })).not.toBeChecked();
  await dialog.getByRole("button", { name: "生成导出", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  await expect
    .poll(() => state.createRequests)
    .toEqual([{ kind: "person", filters: {}, fields: ["eventId"] }]);

  const exportRow = frame.locator(".vxe-body--row").filter({ hasText: auditExportId });
  await expect(exportRow.locator(".table-row-actions").first()).toBeVisible();
  await frame.getByTestId(`audit-publish-${auditExportId}`).click();
  await expect.poll(() => state.publishRequests).toEqual([auditExportId]);
  await expect(exportRow.getByText("已发布", { exact: true })).toBeVisible();

  await expect(exportRow.locator(".table-row-actions").first()).toBeVisible();
  await page.screenshot({ path: "test-results/system-audit-export.png" });
  const downloadPromise = page.waitForEvent("download");
  await frame.getByTestId(`audit-download-${auditExportId}`).click();
  const download = await downloadPromise;
  await expect.poll(() => state.downloadRequests).toEqual([auditExportId]);
  expect(download.suggestedFilename()).toMatch(/\.csv$/);
});

test("audit export preserves a 409 selection, reports 410 and revokes export on 403", async ({
  page,
}) => {
  const state = await auditFixture(page, "system");
  await page.goto("/");
  const { frame } = await openAudit(page, "system");
  await frame.getByTestId("open-audit-export").click();
  const dialog = frame.getByRole("dialog", { name: "选择导出字段", exact: true });
  await dialog.getByLabel("结果", { exact: true }).uncheck();
  state.createStatus = 409;
  await dialog.getByRole("button", { name: "生成导出", exact: true }).click();
  await expect(frame.getByRole("alert")).toContainText("授权或范围已变化");
  await expect(dialog).toBeVisible();
  await expect(dialog.getByLabel("结果", { exact: true })).not.toBeChecked();

  state.createStatus = 200;
  await dialog.getByRole("button", { name: "生成导出", exact: true }).click();
  const exportRow = frame.locator(".vxe-body--row").filter({ hasText: auditExportId });
  state.publishStatus = 409;
  await expect(exportRow.locator(".table-row-actions").first()).toBeVisible();
  await frame.getByTestId(`audit-publish-${auditExportId}`).click();
  await expect(frame.getByRole("alert")).toContainText("授权或范围已变化");
  await expect(exportRow.getByText("已生成", { exact: true })).toBeVisible();

  state.publishStatus = 200;
  await expect(exportRow.locator(".table-row-actions").first()).toBeVisible();
  await frame.getByTestId(`audit-publish-${auditExportId}`).click();
  await expect(exportRow.getByText("已发布", { exact: true })).toBeVisible();
  state.downloadStatus = 410;
  await expect(exportRow.locator(".table-row-actions").first()).toBeVisible();
  await frame.getByTestId(`audit-download-${auditExportId}`).click();
  await expect(frame.locator('[role="alert"]:not([data-motion="leave"])')).toContainText(
    "导出已过期",
  );
  expect(state.downloadRequests).toEqual([auditExportId]);

  state.optionsStatus = 403;
  await frame.getByTestId("audit-tab-records").click();
  await frame.getByTestId("open-audit-export").click();
  await expect(frame.getByText("审计导出权限已收回", { exact: true })).toBeVisible();
  await expect(frame.getByTestId("audit-tab-exports")).toHaveCount(0);
  await expect(frame.getByTestId("open-audit-export")).toHaveCount(0);
});

test("closing audit aborts the pending host request and reopening starts cleanly", async ({
  page,
}) => {
  const state = await auditFixture(page, "person", ["read"]);
  await page.addInitScript(() => {
    if (window !== window.top) return;
    const control = { aborted: 0, hold: true, started: 0 };
    Object.defineProperty(window, "auditPending", { value: control });
    const nativeFetch = window.fetch.bind(window);
    window.fetch = (input, options) => {
      if (!control.hold || !String(input).includes("/api/audit/events?"))
        return nativeFetch(input, options);
      control.started += 1;
      return new Promise<Response>((_resolve, reject) => {
        options?.signal?.addEventListener(
          "abort",
          () => {
            control.aborted += 1;
            reject(new DOMException("Audit module closed", "AbortError"));
          },
          { once: true },
        );
      });
    };
  });
  await page.goto("/");
  let { frame, win } = await openAudit(page, "person");
  const counters = () =>
    page.evaluate(
      () =>
        (
          window as typeof window & {
            auditPending: { aborted: number; hold: boolean; started: number };
          }
        ).auditPending,
    );
  await expect.poll(counters).toEqual({ aborted: 0, hold: true, started: 1 });
  await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await expect.poll(counters).toEqual({ aborted: 1, hold: true, started: 1 });
  await expect(win).toHaveCount(0);

  await page.evaluate(
    () =>
      ((window as typeof window & { auditPending: { hold: boolean } }).auditPending.hold = false),
  );
  ({ frame, win } = await openAudit(page, "person"));
  await expect(frame.getByText(state.records[0]!.eventId!, { exact: true })).toBeVisible();
  await win.getByRole("button", { name: "关闭窗口", exact: true }).click();
});

test("audit retention settings save retention days and report cleanup counts", async ({ page }) => {
  const state = await auditFixture(page, "settings");
  await page.goto("/");
  const { frame, win } = await openAudit(page, "settings");
  await expect(frame.getByText("90 天", { exact: true })).toBeVisible();
  const settings = win.getByTestId("window-settings-button");
  await settings.click();
  await expect(settings).toHaveAttribute("aria-pressed", "true");
  await expect(frame.getByTestId("audit-retention-panel")).toBeVisible();
  await frame.getByTestId("edit-audit-settings").click();
  const dialog = frame.getByRole("dialog", { name: "编辑审计配置", exact: true });
  await expect(dialog.getByLabel("导出最大行数")).toHaveCount(0);
  await dialog.getByLabel("投递历史保留天数").fill("0");
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeDisabled();
  await dialog.getByRole("button", { name: "重置", exact: true }).click();
  await expect(dialog.getByLabel("投递历史保留天数")).toHaveValue("45");
  await dialog.getByLabel("保留天数", { exact: true }).fill("120");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(frame.getByText("120 天", { exact: true })).toBeVisible();
  expect(JSON.parse(state.settingsWrites[0]!.body!)).not.toHaveProperty("exportMaxRows");
  await frame.getByTestId("cleanup-audit-settings").click();
  await expect(
    frame.getByRole("dialog", { name: "确认清理过期数据" }).getByRole("button", { name: "最大化" }),
  ).toHaveCount(0);
  await frame
    .getByRole("dialog", { name: "确认清理过期数据", exact: true })
    .getByRole("button", { name: "确认清理", exact: true })
    .click();
  await expect(frame.locator(".retention-status-banner")).toContainText(
    "已清理 4 条事件和 2 份导出",
  );
  expect(state.settingsWrites.map((item) => item.path)).toEqual([
    "/api/audit/settings",
    "/api/audit/settings/cleanup",
  ]);
});

test("system audit rail switches events and settings in dark mode", async ({ page }) => {
  const state = await auditFixture(page, "person", ["read"]);
  state.permissions.push(
    { resource: "audit.system", actions: ["read"] },
    { resource: "audit.settings", actions: ["read"] },
  );
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    json(route, {
      themeMode: "dark",
      backgroundColor: "rgb(32, 32, 32)",
      wallpaperId: "aurora",
      shortcutAppIds: [],
      version: 1,
    }),
  );
  await page.goto("/");
  const { frame, win } = await openAudit(page, "person");
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "dark");
  const rail = frame.locator(".audit-nav-rail");
  const analytics = rail.getByRole("tab", { name: "统计图表" });
  const system = rail.getByRole("tab", { name: "系统操作审计" });
  const settings = win.getByTestId("window-settings-button");
  await expect(settings).toHaveAttribute("aria-label", "审计配置");
  await expect(settings).toHaveAttribute("aria-pressed", "false");
  await expect(rail.getByRole("tab")).toHaveText(["统计图表", "人员审计", "系统操作审计"]);
  await expect(rail).toHaveCSS("width", "196px");
  await rail.getByRole("button", { name: "收起左侧导航栏" }).click();
  await expect(rail).toHaveCSS("width", "52px");
  await system.click();
  await expect(frame.locator('.audit-grid-shell[aria-label="系统操作审计"]')).toBeVisible();
  await expect.poll(() => state.listRequests.at(-1)?.kind).toBe("system");
  await rail.getByRole("button", { name: "展开左侧导航栏" }).click();
  await system.press("ArrowDown");
  await expect(analytics).toBeFocused();
  await expect(frame.getByTestId("audit-stats-kind-system")).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await analytics.press("ArrowDown");
  await expect(rail.getByRole("tab", { name: "人员审计" })).toBeFocused();
  await settings.click();
  await expect(settings).toHaveAttribute("aria-pressed", "true");
  await expect(rail).toBeVisible();
  await expect(rail.getByRole("tab", { selected: true })).toHaveCount(0);
  await expect(analytics).toHaveAttribute("tabindex", "0");
  const stage = frame.locator("#audit-stage");
  await expect(stage).toHaveRole("region");
  await expect(stage).toHaveAccessibleName("审计配置");
  await expect(stage).not.toHaveAttribute("aria-labelledby");
  await expect(stage.locator(".audit-context-bar")).toHaveCSS("height", "42px");
  await expect(frame.locator(".retention-card")).toHaveCount(5);
  await expect(frame.getByText("已启用", { exact: true })).toBeVisible();
  await expect(frame.getByText("已暂停", { exact: true })).toBeVisible();
  await expect(frame.getByTestId("edit-audit-settings")).toHaveCount(0);
  await expect(frame.getByTestId("cleanup-audit-settings")).toHaveCount(0);
  await expect(frame.getByTestId("audit-tab-records")).toHaveCount(0);
  await expect(frame.locator("h1")).toHaveCount(0);

  await settings.click();
  await expect(settings).toHaveAttribute("aria-pressed", "false");
  await expect(stage).toHaveRole("tabpanel");
  await expect(stage).toHaveAttribute("aria-labelledby", "audit-nav-person");
  await settings.click();
  await expect(settings).toHaveAttribute("aria-pressed", "true");
  await analytics.press("ArrowDown");
  await expect(analytics).toBeFocused();
  await expect(analytics).toHaveAttribute("aria-selected", "true");
  await settings.click();
  await expect(settings).toHaveAttribute("aria-pressed", "true");
  await analytics.press("ArrowUp");
  await expect(system).toBeFocused();
  await settings.click();
  await expect(settings).toHaveAttribute("aria-pressed", "true");
  await system.click();
  await expect(settings).toHaveAttribute("aria-pressed", "false");
  await expect(system).toHaveAttribute("aria-selected", "true");

  await settings.click();
  await expect(frame.getByText("已启用", { exact: true })).toBeVisible();
  state.settingsStatus = 403;
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(settings).toHaveCount(0);
  await expect(system).toHaveAttribute("aria-selected", "true");
  await expect(stage).toHaveAttribute("aria-labelledby", "audit-nav-system");
  await expect(frame.getByTestId("audit-retention-panel")).toHaveCount(0);
});

test("audit export limit saves independently and removes stale fields on refresh", async ({
  page,
}) => {
  const state = await auditFixture(page, "settings", ["read", "edit"]);
  state.editableFields = ["exportMaxRows"];
  state.settings = { exportMaxRows: 500 };
  await page.goto("/");
  const { frame, win } = await openAudit(page, "settings");
  await expect(frame.getByText("500 行", { exact: true })).toBeVisible();
  await expect(frame.getByText("无权查看", { exact: true })).toHaveCount(4);
  await frame.getByTestId("edit-audit-settings").click();
  const dialog = frame.getByRole("dialog", { name: "编辑审计配置" });
  await expect(dialog.getByLabel("保留天数")).toHaveCount(0);
  const input = dialog.getByLabel("导出最大行数");
  await input.fill("10001");
  const save = dialog.getByRole("button", { name: "保存", exact: true });
  await expect(save).toBeDisabled();
  await input.fill("250");
  await save.click();
  await expect(frame.getByText("250 行", { exact: true })).toBeVisible();
  expect(JSON.parse(state.settingsWrites[0]!.body!)).toEqual({ exportMaxRows: 250 });
  state.settings = {};
  state.editableFields = [];
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(frame.getByText("无权查看", { exact: true })).toHaveCount(5);
  await expect(frame.getByTestId("edit-audit-settings")).toHaveCount(0);
  state.settingsStatus = 403;
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(frame.getByText("没有审计配置访问权限", { exact: true })).toBeVisible();
  await expect(win.getByTestId("window-settings-button")).toHaveCount(0);
});

test("system event revocation names the last visible tab", async ({ page }) => {
  const state = await auditFixture(page, "system", ["read"]);
  await page.goto("/");
  const { frame } = await openAudit(page, "system");
  await expect(frame.getByText(auditEventId, { exact: true })).toBeVisible();
  state.listStatus = 403;
  await frame.getByTestId("refresh-audit").click();
  await expect(frame.getByText("没有系统操作审计查看权限", { exact: true })).toBeVisible();
});

for (const kind of ["person", "system"] as const) {
  test(`${kind}-only analytics starts with the authorized kind and reports its revocation`, async ({
    page,
  }) => {
    const state = await auditFixture(page, kind, ["read"]);
    await page.goto("/");
    const { frame, win } = await openAudit(page, "analytics");
    await expect(frame.getByTestId("audit-kpi-total")).toContainText("1");
    expect(state.statsRequests).toEqual([{ kind, windowDays: 30 }]);
    expect(state.listRequests).toEqual([]);
    await expect(win.getByTestId("window-settings-button")).toHaveCount(0);
    state.statsStatus = 403;
    await frame.getByTestId("refresh-audit-stats").click();
    const message = kind === "person" ? "没有人员审计查看权限" : "没有系统操作审计查看权限";
    await expect(frame.getByText(message, { exact: true })).toBeVisible();
    await expect(frame.getByTestId("audit-analytics-panel")).toHaveCount(0);
    await expect(frame.locator(".audit-nav-rail")).toHaveCount(0);
  });
}

for (const theme of ["light", "dark"] as const) {
  test(`audit charts render and drill down with scoped permissions in ${theme} mode`, async ({
    page,
  }) => {
    await page.setViewportSize({ width: theme === "light" ? 1920 : 1024, height: 900 });
    await page.emulateMedia({ reducedMotion: "reduce" });
    const state = await auditFixture(page, "person", ["read"]);
    state.permissions.push({ resource: "audit.system", actions: ["read"] });
    state.records.push(
      auditRecord("257324193587204110", 2, { outcome: "Failed", category: "login" }),
      auditRecord("257324193587204111", 3, { outcome: "Denied", category: "authorization" }),
    );
    await page.route("**/api/identity/auth/desktop-preferences", (route) =>
      json(route, {
        themeMode: theme,
        backgroundColor: "rgb(32, 32, 32)",
        wallpaperId: "aurora",
        shortcutAppIds: [],
        version: 1,
      }),
    );
    await page.goto("/");
    const { frame, win } = await openAudit(page, "analytics");
    await win.getByRole("button", { name: "最大化" }).click();
    await expect(frame.locator("html")).toHaveAttribute("data-theme", theme);
    const panel = frame.getByTestId("audit-analytics-panel");
    const analytics = frame.getByTestId("audit-center-tab-analytics");
    await expect(panel).toBeVisible();
    await expect(frame.locator("h1")).toHaveCount(0);
    await expect(frame.getByTestId("audit-kpi-total")).toContainText("3");
    await expect(frame.getByTestId("audit-kpi-succeeded")).toContainText("33.3%");
    for (const key of ["failed", "denied", "scope"])
      await expect(frame.getByTestId("audit-kpi-" + key)).toContainText("1");
    for (const key of ["trend", "distribution", "services", "ranking"]) {
      const canvas = frame
        .getByTestId("audit-chart-" + key)
        .locator("canvas")
        .first();
      await expect(canvas).toBeVisible();
      expect(await canvas.evaluate((node) => node.clientWidth > 0 && node.clientHeight > 0)).toBe(
        true,
      );
    }
    await expect
      .poll(() =>
        panel.evaluate(
          (element) =>
            element.scrollWidth <= element.clientWidth &&
            document.documentElement.scrollWidth <= innerWidth,
        ),
      )
      .toBe(true);
    await page.screenshot({ path: `test-results/audit-charts-${theme}.png` });
    await frame.getByTestId("audit-stats-kind-system").click();
    await expect
      .poll(() => state.statsRequests.at(-1))
      .toMatchObject({ kind: "system", windowDays: 30 });
    await expect(frame.getByRole("button", { name: "活跃主体 Top 8" })).toHaveCount(0);
    await frame.getByTestId("audit-stats-window-7").click();
    await expect
      .poll(() => state.statsRequests.at(-1))
      .toMatchObject({ kind: "system", windowDays: 7 });
    await frame.getByTestId("audit-stats-kind-person").click();
    await expect
      .poll(() => state.statsRequests.at(-1))
      .toMatchObject({ kind: "person", windowDays: 7 });
    await frame.getByRole("button", { name: "执行结果" }).click();
    await frame.getByRole("button", { name: "活跃主体 Top 8" }).click();
    const service = frame.getByTestId("audit-chart-services");
    await service.locator("canvas").first().click();
    await expect(frame.getByTestId("audit-center-tab-person")).toHaveAttribute(
      "aria-selected",
      "true",
    );
    await expect
      .poll(() => state.listRequests.at(-1))
      .toMatchObject({
        kind: "person",
        sourceService: "mistyberry-identity",
        from: "2026-09-29T16:00:00.000Z",
        to: "2026-10-06T16:00:00.000Z",
        offset: 0,
      });
    state.readableStatsFields = state.readableStatsFields.filter(
      (field) => field !== "sourceService",
    );
    await analytics.click();
    await expect(service).toContainText("无查看来源服务统计的权限");
    await expect(service.locator("canvas")).toHaveCount(0);
    state.statsStatus = 403;
    await frame.getByTestId("refresh-audit-stats").click();
    await expect(frame.getByTestId("audit-center-tab-person")).toHaveCount(0);
    await expect(panel).toHaveCount(0);
    await expect(frame.locator("canvas")).toHaveCount(0);
  });
}

test("system-only charts honor custom Beijing dates, presets and filter clearing", async ({
  page,
}) => {
  const state = await auditFixture(page, "system", ["read"]);
  await page.clock.setFixedTime(new Date("2026-10-18T06:00:00Z"));
  state.readableStatsFields = state.readableStatsFields.filter((field) => field !== "outcome");
  await page.goto("/");
  const { frame } = await openAudit(page, "analytics");
  await expect(frame.getByTestId("audit-stats-kind-system")).toHaveText("系统操作审计");
  await expect(frame.getByTestId("audit-stats-kind-person")).toHaveCount(0);
  await expect(frame.getByTestId("audit-kpi-succeeded")).toContainText("无权查看");
  await expect(frame.getByTestId("audit-chart-trend").locator("canvas").first()).toBeVisible();
  await frame.getByTestId("open-audit-stats-filter").click();
  const dialog = frame.getByRole("dialog", { name: "筛选审计记录" });
  await expect(dialog.getByLabel("结果", { exact: true })).toHaveCount(0);
  await dialog.getByRole("button", { name: "时间范围（北京时间）" }).click();
  const calendar = dialog.getByRole("dialog", { name: "时间范围（北京时间）" });
  await expect(calendar.locator(".calendar-month")).toHaveCount(2);
  await calendar.getByRole("button", { name: "2026-10-01" }).click();
  await calendar.getByRole("button", { name: "2026-10-02" }).click();
  await calendar.getByLabel("开始时间").fill("00:00");
  await calendar.getByLabel("结束时间").fill("00:00");
  await calendar.getByRole("button", { name: "确定", exact: true }).click();
  await expect(calendar).toHaveCount(0);
  await dialog.getByLabel("来源服务", { exact: true }).fill("mistyberry-identity");
  await dialog.getByRole("button", { name: "查询", exact: true }).click();
  await expect(frame.getByTestId("audit-stats-window-30")).toHaveAttribute("aria-pressed", "false");
  await expect(frame.getByTestId("audit-chart-trend")).toContainText("暂无可见数据");
  expect(state.statsRequests.at(-1)).toMatchObject({
    kind: "system",
    from: "2026-09-30T16:00:00.000Z",
    to: "2026-10-01T16:00:00.000Z",
  });
  await frame.getByTestId("audit-stats-window-90").click();
  await expect
    .poll(() => state.statsRequests.at(-1))
    .toEqual({ kind: "system", windowDays: 90, sourceService: "mistyberry-identity" });
  await frame.getByRole("button", { name: "清空筛选", exact: true }).click();
  await expect.poll(() => state.statsRequests.at(-1)).toEqual({ kind: "system", windowDays: 90 });
  await expect(frame.getByTestId("audit-kpi-total")).toContainText("1");
});

test("analytics revocation falls back to full-width settings with edit access alone", async ({
  page,
}) => {
  const state = await auditFixture(page, "settings", ["edit"]);
  state.permissions.push({ resource: "audit.system", actions: ["read"] });
  await page.goto("/");
  const { frame, win } = await openAudit(page, "analytics");
  await expect(frame.getByTestId("audit-kpi-total")).toContainText("1");
  state.statsStatus = 403;
  await frame.getByTestId("refresh-audit-stats").click();
  await expect(win.getByTestId("window-settings-button")).toHaveAttribute("aria-pressed", "true");
  await expect(frame.locator(".audit-nav-rail")).toHaveCount(0);
  await expect(frame.getByTestId("edit-audit-settings")).toBeVisible();
  await expect(frame.getByText("无权查看", { exact: true })).toHaveCount(5);
});
