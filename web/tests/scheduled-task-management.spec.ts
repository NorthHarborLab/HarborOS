import { expect, test, type Page } from "@playwright/test";
import type { ScheduledTaskConfiguration, ScheduledTaskRecord } from "@desktop/contracts";
import { readFileSync } from "node:fs";
import { fixtureCatalog, installSession, json } from "./helpers/session";

const moduleOrigin = "http://127.0.0.1:5750";
const inputFields = [
  "name",
  "description",
  "targetService",
  "executorKey",
  "scheduleKind",
  "intervalSeconds",
  "cronExpression",
  "timeZoneId",
  "enabled",
  "timeoutSeconds",
  "maxAttempts",
  "retryDelaySeconds",
  "parametersJson",
];
const fields = [
  ...inputFields,
  "revision",
  "appliedRevision",
  "nextRunAt",
  "lastAttemptAt",
  "lastSucceededAt",
  "lastStatus",
  "lastErrorCode",
  "lastErrorMessage",
  "successCount",
  "failureCount",
  "createdAt",
  "updatedAt",
  "source",
  "status",
  "attempts",
  "scheduledAt",
  "startedAt",
  "completedAt",
  "httpStatusCode",
  "errorCode",
  "errorMessage",
];
async function fixture(page: Page) {
  await installSession(page);
  const manifest = {
    id: "task-management",
    name: "任务管理",
    description: "通用周期任务",
    icon: "CalendarClock",
    version: "1.0.0",
    entryUrl: moduleOrigin,
    protocolVersion: 1,
    permissions: ["task.schedule/read"],
    optionalPermissions: ["task.schedule/create", "task.schedule/edit", "task.schedule/run"],
    scheduledTaskManagement: true,
    defaultSize: { width: 1240, height: 760 },
    minSize: { width: 800, height: 520 },
  };
  await page.route("**/desktop-config.json", (route) => {
    const config = JSON.parse(
      readFileSync(new URL("../apps/shell/public/desktop-config.json", import.meta.url), "utf8"),
    ) as { allowedAppOrigins: string[] };
    config.allowedAppOrigins.push(moduleOrigin);
    return json(route, config);
  });
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, { ...fixtureCatalog, apps: [manifest] }),
  );
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "task.schedule", actions: ["read", "create", "edit", "run"] }],
      version: "a".repeat(64),
      entries: ["read", "create", "edit", "run"].map((action) => ({
        resource: "task.schedule",
        action,
        resourceFields: fields,
        visibleFields: fields,
        plaintextFields: fields,
        editableFields: inputFields,
        querySchema: null,
      })),
    }),
  );
  const rows: ScheduledTaskRecord[] = Array.from({ length: 25 }, (_, i) => ({
    id: `task-${i + 1}`,
    name: `示例任务 ${i + 1}`,
    targetService: "reporting",
    executorKey: "refresh",
    scheduleKind: "interval",
    intervalSeconds: 3600,
    timeZoneId: "Asia/Shanghai",
    enabled: true,
    timeoutSeconds: 30,
    maxAttempts: 3,
    retryDelaySeconds: 10,
    parametersJson: "{}",
    description: null,
    cronExpression: null,
    revision: "1",
    appliedRevision: "1",
    lastStatus: i === 0 ? "failed" : "succeeded",
    lastErrorMessage: i === 0 ? "目标服务返回 HTTP 503" : null,
    nextRunAt: "2026-10-18T00:00:00Z",
  }));
  const executors = Array.from({ length: 105 }, (_, i) => ({
    serviceId: "reporting",
    key: i === 0 ? "refresh" : `executor-${i}`,
    name: `示例执行器 ${i + 1}`,
    description: "支持 beforeDate 参数，由所属模块解释",
  }));
  const state = {
    listStatus: 200,
    listDelayMs: 0,
    historyStatus: 200,
    historyAttempts: 3,
    historyDelayMs: 0,
    historyRequests: 0,
    rows,
    pages: [] as number[],
    queryStrings: [] as string[],
    executorPages: [] as number[],
    writes: [] as Array<{ method: string; id?: string; input: object }>,
  };
  await page.route("**/api/tasks/schedules**", async (route) => {
    const url = new URL(route.request().url());
    const path = url.pathname;
    const method = route.request().method();
    const pageNumber = Number(url.searchParams.get("page") ?? 1),
      pageSize = Number(url.searchParams.get("pageSize") ?? 20);
    if (path.endsWith("/create-access") || path.endsWith("/edit-access"))
      return json(route, { editableFields: inputFields });
    if (path.endsWith("/executors")) {
      state.executorPages.push(pageNumber);
      return json(route, {
        items: executors.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
        total: executors.length,
        page: pageNumber,
        pageSize,
      });
    }
    if (path.endsWith("/executions")) {
      state.historyRequests++;
      if (state.historyDelayMs)
        await new Promise((resolve) => setTimeout(resolve, state.historyDelayMs));
      if (state.historyStatus !== 200)
        return json(route, { message: "执行历史服务暂时不可用" }, state.historyStatus);
      return json(route, {
        items: [
          {
            id: "execution-1",
            taskId: path.split("/").at(-2),
            source: "manual",
            status: "failed",
            attempts: state.historyAttempts,
            scheduledAt: "2026-10-17T00:00:00Z",
            completedAt: "2026-10-17T00:00:05Z",
            httpStatusCode: 503,
            errorMessage: "目标服务返回 HTTP 503",
          },
        ],
        total: 1,
        page: pageNumber,
        pageSize,
      });
    }
    if (method === "POST" && path.endsWith("/run")) {
      const id = path.split("/").at(-2)!;
      state.writes.push({ method, id, input: route.request().postDataJSON() as object });
      return json(route, { executionId: "execution-1", taskId: id, status: "queued" }, 202);
    }
    if (method === "POST") {
      const input = route.request().postDataJSON() as ScheduledTaskConfiguration;
      state.writes.push({ method, input });
      state.rows.unshift({ ...input, id: "created-task", revision: "1" });
      return json(route, { id: "created-task", revision: "1" });
    }
    if (method === "PUT") {
      const id = path.split("/").at(-1)!;
      const input = route.request().postDataJSON() as Partial<ScheduledTaskConfiguration>;
      state.writes.push({ method, id, input });
      const index = state.rows.findIndex((row) => row.id === id);
      state.rows[index] = { ...state.rows[index]!, ...input, revision: "2" };
      return json(route, { id, revision: "2" });
    }
    if (path === "/api/tasks/schedules") {
      state.pages.push(pageNumber);
      state.queryStrings.push(url.search);
      if (state.listDelayMs) await new Promise((resolve) => setTimeout(resolve, state.listDelayMs));
      if (state.listStatus !== 200)
        return json(
          route,
          { code: "identity_unavailable", message: "身份服务暂时不可用，请稍后重试" },
          state.listStatus,
        );
      return json(route, {
        items: state.rows.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
        total: state.rows.length,
        page: pageNumber,
        pageSize,
      });
    }
    return json(
      route,
      state.rows.find((row) => row.id === path.split("/").at(-1)),
    );
  });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "任务管理" }).click();
  const frame = page.frameLocator('iframe[aria-label="任务管理"]');
  await expect(frame.getByTestId("task-management")).toBeVisible();
  await expect(frame.locator(".vxe-table--main-wrapper").getByTestId("task-task-1")).toBeVisible();
  return { state, frame };
}

test("task management queries actual pages and renders failure reasons", async ({ page }) => {
  const { state, frame } = await fixture(page);
  expect(state.pages.at(-1)).toBe(1);
  await expect(frame.getByText("目标服务返回 HTTP 503", { exact: true }).first()).toBeVisible();
  await frame.locator(".vxe-pager--next-btn").click();
  await expect(frame.locator(".grid-shell .vxe-body--row")).toHaveCount(5);
  expect(state.pages.at(-1)).toBe(2);
  await expect(frame.getByTestId("task-task-21")).toBeVisible();
});
test("task creation reads complete executor options and submits cron and module parameters", async ({
  page,
}) => {
  const { state, frame } = await fixture(page);
  await frame.getByRole("button", { name: "新建手动任务", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "新建手动任务", exact: true });
  await expect(dialog).toBeVisible();
  await dialog.getByLabel("任务名称", { exact: true }).fill("未提交的任务");
  await dialog.getByRole("button", { name: "重置", exact: true }).click();
  await expect(dialog.getByLabel("任务名称", { exact: true })).toHaveValue("");
  await dialog.getByLabel("任务名称", { exact: true }).fill("按日自动清理");
  await dialog.getByLabel("模块执行器", { exact: true }).selectOption("reporting::executor-104");
  expect(state.executorPages).toEqual([1, 2]);
  await dialog.getByLabel("执行周期", { exact: true }).selectOption("cron");
  await dialog.getByLabel("Cron 表达式").fill("0 0 2 * * ?");
  await dialog.getByLabel("执行参数（JSON 对象）").fill('{"beforeDate":"2026-10-01"}');
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).toBeHidden();
  expect(state.writes[0]).toMatchObject({
    method: "POST",
    input: {
      name: "按日自动清理",
      executorKey: "executor-104",
      scheduleKind: "cron",
      cronExpression: "0 0 2 * * ?",
      parametersJson: '{"beforeDate":"2026-10-01"}',
    },
  });
});
test("manual execution uses the selected list identity and shows execution history", async ({
  page,
}) => {
  const { state, frame } = await fixture(page);
  await expect(
    frame.locator(".grid-shell .vxe-body--row").first().locator(".table-row-actions"),
  ).toBeVisible();
  await frame
    .locator(".grid-shell .vxe-body--row")
    .first()
    .locator(".table-row-actions")
    .getByRole("button", { name: "立即执行", exact: true })
    .click();
  await expect(frame.getByTestId("task-history")).toBeVisible();
  await expect(frame.getByTestId("task-history")).toContainText("目标服务返回 HTTP 503");
  expect(state.writes[0]).toEqual({ method: "POST", id: "task-1", input: { revision: "1" } });
});
test("task query failures remain visible and can recover without empty-state ambiguity", async ({
  page,
}) => {
  const { state, frame } = await fixture(page);
  state.listStatus = 503;
  state.listDelayMs = 1000;
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(frame.locator(".grid-shell .vxe-loading:visible")).toHaveCount(1);

  await expect(frame.getByTestId("task-query-failure")).toBeVisible();
  const alertBottom = await frame
    .getByTestId("task-query-failure")
    .evaluate((element) => element.getBoundingClientRect().bottom);
  const headerTop = await frame
    .locator(".grid-shell .vxe-header--row")
    .first()
    .evaluate((element) => element.getBoundingClientRect().top);
  expect(alertBottom).toBeLessThanOrEqual(headerTop);

  await expect(frame.locator(".vxe-table--empty-content:visible")).toHaveCount(0);
  state.listStatus = 200;
  await frame
    .getByTestId("task-query-failure")
    .getByRole("button", { name: "重新加载", exact: true })
    .click();
  await expect(frame.getByTestId("task-query-failure")).toBeHidden();
});
test("task management layout keeps grid paging visible and editor content independently scrollable", async ({
  page,
}) => {
  const { frame } = await fixture(page);
  await expect(frame.locator(".vxe-pager")).toBeInViewport();
  const row = frame.locator(".grid-shell .vxe-body--row").first();
  const rowHeight = await row.evaluate((element) => element.getBoundingClientRect().height);
  const contentHeight = await row
    .locator(".task-link")
    .evaluate((element) => element.getBoundingClientRect().height);
  expect(contentHeight).toBeLessThanOrEqual(rowHeight);
  await frame.getByRole("button", { name: "新建手动任务", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "新建手动任务", exact: true });
  const metrics = await dialog
    .locator(".task-form-section .form-grid")
    .first()
    .evaluate((element) => {
      const style = getComputedStyle(element);
      return { columns: style.gridTemplateColumns.split(" ").length, width: element.clientWidth };
    });
  expect(metrics.columns).toBe(2);
  await expect(dialog.locator(".modal-footer")).toBeInViewport();
  const body = dialog.locator(".modal-body");
  expect(await body.evaluate((element) => element.scrollHeight > element.clientHeight)).toBe(true);
  await dialog.getByRole("button", { name: "最大化", exact: true }).click();
  await expect(dialog.locator(".modal-footer")).toBeInViewport();
});

test("automatic polling updates the current page without masks, remounts or applying draft filters", async ({
  page,
}) => {
  const { state, frame } = await fixture(page);
  await frame.locator(".grid-shell .vxe-pager--next-btn").click();
  const row = frame.getByTestId("task-task-21");
  await expect(row).toBeVisible();
  const identity = await row.elementHandle();
  await frame.getByLabel("任务名称", { exact: true }).fill("尚未提交的搜索");
  await frame.getByLabel("任务名称", { exact: true }).blur();
  state.listDelayMs = 650;
  state.rows[20] = { ...state.rows[20]!, name: "轮询更新后的任务" };
  await frame.getByTestId("task-management").evaluate((root) => {
    root.setAttribute("data-observed-masks", "0");
    const check = () => {
      if (!root.isConnected) return;
      const visible = Array.from(
        root.querySelectorAll(".vxe-loading, .vxe-table--loading, .vxe-loading--custom-wrapper"),
      ).some(
        (node) =>
          getComputedStyle(node).display !== "none" && node.getBoundingClientRect().height > 0,
      );
      if (visible) root.setAttribute("data-observed-masks", "1");
      requestAnimationFrame(check);
    };
    requestAnimationFrame(check);
  });
  await expect(row).toContainText("轮询更新后的任务", { timeout: 12000 });
  await expect(frame.getByTestId("task-management")).toHaveAttribute("data-observed-masks", "0");
  expect(await row.evaluate((node, previous) => node === previous, identity)).toBe(true);
  expect(state.pages.at(-1)).toBe(2);
  expect(new URLSearchParams(state.queryStrings.at(-1)).has("query")).toBe(false);
  await expect(frame.getByLabel("任务名称", { exact: true })).toHaveValue("尚未提交的搜索");
});

test("history polling keeps details visible and reports stale data on failure", async ({
  page,
}) => {
  const { state, frame } = await fixture(page);
  await frame.getByTestId("task-task-1").click();
  const history = frame.getByTestId("task-history");
  await expect(history.locator(".vxe-body--row")).toHaveCount(1);
  const identity = await history.elementHandle();
  state.historyDelayMs = 650;
  state.historyAttempts = 4;
  await history.evaluate((root) => {
    root.setAttribute("data-observed-masks", "0");
    const check = () => {
      if (!root.isConnected) return;
      if (
        Array.from(
          root.querySelectorAll(".vxe-loading, .vxe-table--loading, .vxe-loading--custom-wrapper"),
        ).some(
          (node) =>
            getComputedStyle(node).display !== "none" && node.getBoundingClientRect().height > 0,
        )
      )
        root.setAttribute("data-observed-masks", "1");
      requestAnimationFrame(check);
    };
    requestAnimationFrame(check);
  });
  await expect(history.locator(".vxe-body--column[colid]")).toContainText(
    ["手动执行", "失败", "2026/10/17", "2026/10/17", "4", "503", "目标服务返回 HTTP 503"],
    { timeout: 12000 },
  );
  await expect(history).toHaveAttribute("data-observed-masks", "0");
  expect(await history.evaluate((node, previous) => node === previous, identity)).toBe(true);
  state.historyStatus = 503;
  await expect(history.getByRole("alert")).toContainText("上次成功加载的执行历史", {
    timeout: 12000,
  });
  await expect(history.locator(".vxe-body--row")).toHaveCount(1);
  await expect(history.locator(".vxe-table--empty-content:visible")).toHaveCount(0);
  state.historyStatus = 200;
  await history.getByRole("button", { name: "重新加载", exact: true }).click();
  await expect(history.getByRole("alert")).toHaveCount(0);
});

test("polling preserves the user's table scroll position", async ({ page }) => {
  const { state, frame } = await fixture(page);
  const body = frame.locator(".grid-shell .vxe-table--scroll-y-handle").first();
  await body.evaluate((element) => {
    element.scrollTop = 220;
  });
  const before = await body.evaluate((element) => element.scrollTop);
  expect(before).toBeGreaterThan(100);
  const requests = state.pages.length;
  await expect.poll(() => state.pages.length, { timeout: 12000 }).toBeGreaterThan(requests);
  await expect.poll(() => body.evaluate((element) => element.scrollTop)).toBe(before);
  await frame.getByRole("button", { name: "新建手动任务", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "新建手动任务", exact: true });
  await dialog.getByRole("switch").focus();
  await page.keyboard.press("Space");
  await expect(dialog.getByRole("switch")).not.toBeChecked();
  await dialog.getByRole("button", { name: "重置", exact: true }).click();
  await expect(dialog.getByRole("switch")).toBeChecked();
  const requestsBeforeEdit = state.pages.length;
  await page.waitForTimeout(5300);
  expect(state.pages.length).toBe(requestsBeforeEdit);
});

test("task management design keeps grouped fields and fixed actions at desktop and narrow widths", async ({
  page,
}, testInfo) => {
  await page.setViewportSize({ width: 1487, height: 1106 });
  const { frame } = await fixture(page);
  const window = page.locator('.desktop-window[aria-label="任务管理"]');
  await window.getByRole("button", { name: "最大化", exact: true }).click();
  await frame.getByRole("button", { name: "新建手动任务", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "新建手动任务", exact: true });
  await expect(dialog.getByRole("heading", { name: "基本信息", exact: true })).toBeVisible();
  await expect(dialog.getByRole("heading", { name: "执行计划", exact: true })).toBeVisible();
  await expect(dialog.locator(".modal-footer")).toBeInViewport();
  await window.screenshot({ path: testInfo.outputPath("task-editor-desktop.png") });
  await page.locator('iframe[aria-label="任务管理"]').evaluate((element) => {
    element.style.width = "650px";
  });
  await expect
    .poll(() =>
      dialog
        .locator(".form-grid")
        .first()
        .evaluate((element) => getComputedStyle(element).gridTemplateColumns.split(" ").length),
    )
    .toBe(1);
  await expect(dialog.locator(".modal-footer")).toBeInViewport();
  await dialog.screenshot({ path: testInfo.outputPath("task-editor-narrow.png") });
});
