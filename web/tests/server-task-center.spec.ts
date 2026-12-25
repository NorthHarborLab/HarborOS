import { shellColors } from "./helpers/theme";
import { expect, test, type Page } from "@playwright/test";

import { chooseDesktopMessage } from "./helpers/desktopFeedback";
import { installSession, json } from "./helpers/session";

const createdAt = "2026-10-15T08:00:00Z";

function job(id: string, status: string, invocationId: string) {
  return {
    id,
    invocationId,
    status,
    cancellationRequested: false,
    attemptCount: 1,
    result: null,
    errorCode: status === "unknown" ? "completion-unknown" : null,
    createdAt,
    completedAt: ["pending", "processing"].includes(status) ? null : "2026-10-15T08:01:00Z",
  };
}

async function installTaskFixture(page: Page) {
  await installSession(page);
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource: "ai.job", actions: ["read", "cancel", "download"] }],
    }),
  );
  const pending = true;
  let cancellationRequested = false;
  let cancelRequests = 0;
  const downloads: string[] = [];
  const history = [
    job("72000000-0000-4000-8000-000000000001", "succeeded", "successful-result"),
    job("72000000-0000-4000-8000-000000000002", "unknown", "unknown-result"),
    ...Array.from({ length: 99 }, (_, index) =>
      job(
        `73000000-0000-4000-8000-${String(index).padStart(12, "0")}`,
        "failed",
        `history-${index}`,
      ),
    ),
  ];
  const readableFields = [
    "invocationId",
    "status",
    "cancellationRequested",
    "attemptCount",
    "result",
    "errorCode",
    "createdAt",
    "completedAt",
  ];
  await page.route("**/api/ai/jobs?**", (route) => {
    const url = new URL(route.request().url());
    const view = url.searchParams.get("view");
    const pageNumber = Number(url.searchParams.get("page"));
    if (view === "active")
      return json(route, {
        items: pending
          ? [
              {
                ...job("71000000-0000-4000-8000-000000000001", "pending", "active-result"),
                cancellationRequested,
              },
              {
                ...job("71000000-0000-4000-8000-000000000002", "pending", "restricted-result"),
                status: undefined,
              },
            ]
          : [],
        total: pending ? 2 : 0,
        page: pageNumber,
        pageSize: 100,
        readableFields,
        exportableFields: ["result"],
      });
    const offset = (pageNumber - 1) * 100;
    const items = [
      ...(pending
        ? []
        : [job("71000000-0000-4000-8000-000000000001", "cancelled", "active-result")]),
      ...history,
    ];
    return json(route, {
      items: items.slice(offset, offset + 100),
      total: items.length,
      page: pageNumber,
      pageSize: 100,
      readableFields,
      exportableFields: ["result"],
    });
  });
  await page.route("**/api/ai/jobs/*/cancel", async (route) => {
    cancelRequests += 1;
    cancellationRequested = true;
    return json(route, {
      ...job("71000000-0000-4000-8000-000000000001", "pending", "active-result"),
      cancellationRequested,
    });
  });
  await page.route("**/api/ai/jobs/*/result?**", async (route) => {
    const format = new URL(route.request().url()).searchParams.get("format") ?? "json";
    downloads.push(format);
    await route.fulfill({
      status: 200,
      contentType: format === "text" ? "text/plain" : "application/json",
      headers: {
        "Content-Disposition": `attachment; filename=result.${format === "text" ? "txt" : "json"}`,
      },
      body: format === "text" ? "完成" : JSON.stringify({ result: "完成" }),
    });
  });
  await page.route("**/api/ai/jobs/*", (route) => {
    const id = new URL(route.request().url()).pathname.split("/").at(-1)!;
    const item =
      pending && id === "71000000-0000-4000-8000-000000000001"
        ? job(id, "pending", "active-result")
        : history.find((entry) => entry.id === id);
    return item
      ? json(route, {
          ...item,
          result:
            item.status === "succeeded"
              ? {
                  model: "fixture-model",
                  provider: "fixture-provider",
                  message: { role: "Assistant", parts: [{ type: "text", text: "完成" }] },
                }
              : null,
          exportableFields: ["result"],
        })
      : json(route, { code: "not-found", message: "不存在" }, 404);
  });
  return { downloads, cancelRequests: () => cancelRequests };
}

async function openCenter(page: Page) {
  await page.goto("/");
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  return page.getByRole("dialog", { name: "任务与下载中心", exact: true });
}

test("task center drawer layout keeps scoped row styles and actions within the viewport", async ({
  page,
}) => {
  await installTaskFixture(page);
  const center = await openCenter(page);
  const row = center.locator(".task-row", { hasText: "successful-result" });
  const main = row.locator(".task-row-main");
  await expect(main).toHaveCSS("display", "grid");
  await expect(main).toHaveCSS("border-top-width", "0px");
  await expect(row.locator(".task-action").first()).toHaveCSS("display", "flex");
  await expect(row.locator(".task-status")).toHaveCSS("color", (await shellColors(page)).success);

  for (const width of [1440, 1280, 1024]) {
    await page.setViewportSize({ width, height: 900 });
    const bounds = await center.boundingBox();
    expect(bounds).not.toBeNull();
    expect(bounds!.height).toBeGreaterThan(780);
    expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(width);
    expect(bounds!.y + bounds!.height).toBeLessThanOrEqual(844);
    const content = center.locator(".task-center-content");
    expect(await content.evaluate((element) => element.scrollWidth <= element.clientWidth)).toBe(
      true,
    );
    const title = await main.locator("strong").boundingBox();
    const detail = await main.locator(":scope > span").first().boundingBox();
    expect(detail!.y).toBeGreaterThan(title!.y);
    await center.screenshot({ path: `test-results/task-center-drawer-${width}.png` });
  }
  await center.getByRole("button", { name: "关闭任务中心" }).click();
  await expect(center).toHaveCount(0);
  await expect(page.getByRole("button", { name: "任务与下载中心", exact: true })).toBeFocused();
});

test("server task center survives reload and enforces actions, downloads, paging and hidden history", async ({
  page,
}) => {
  const state = await installTaskFixture(page);
  let center = await openCenter(page);
  const active = center.locator(".task-row", { hasText: "active-result" });
  await expect(active).toContainText("排队中");
  const restricted = center.locator(".task-row", { hasText: "restricted-result" });
  await expect(restricted).toContainText("无权查看");
  await expect(restricted.getByRole("button", { name: /取消|下载|清理/ })).toHaveCount(0);

  await page.reload();
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  center = page.getByRole("dialog", { name: "任务与下载中心", exact: true });
  await expect(center.locator(".task-row", { hasText: "active-result" })).toContainText("排队中");
  expect(state.cancelRequests()).toBe(0);

  const successful = center.locator(".task-row", { hasText: "successful-result" });
  const jsonDownload = page.waitForEvent("download");
  await successful.getByRole("button", { name: /下载：AI 异步任务/ }).click();
  await jsonDownload;
  await successful.locator(".task-row-main").click();
  await center.getByRole("button", { name: "下载文本" }).click();
  await expect.poll(() => state.downloads).toEqual(["json", "text"]);

  const unknown = center.locator(".task-row", { hasText: "unknown-result" });
  await expect(unknown).toContainText("结果未知");
  await expect(unknown.getByRole("button", { name: /取消|重试/ })).toHaveCount(0);

  await center
    .locator(".task-row", { hasText: "active-result" })
    .getByRole("button", { name: "取消：AI 异步任务", exact: true })
    .click();
  await expect(center.locator(".task-row", { hasText: "active-result" })).toContainText(
    "正在请求取消",
  );
  await expect(
    center
      .locator(".task-row", { hasText: "active-result" })
      .getByRole("button", { name: "取消：AI 异步任务", exact: true }),
  ).toHaveCount(0);
  expect(state.cancelRequests()).toBe(1);

  await expect(center.getByRole("button", { name: /加载更多服务器历史/ })).toBeVisible();
  await center.getByRole("button", { name: /加载更多服务器历史/ }).click();
  await expect(center.getByRole("button", { name: /加载更多服务器历史/ })).toHaveCount(0);

  await successful.getByRole("button", { name: /清理/ }).click();
  await chooseDesktopMessage(page, "清理", "清理任务记录");
  await expect(center.locator(".task-row", { hasText: "successful-result" })).toHaveCount(0);
  await center.getByRole("button", { name: "恢复隐藏" }).click();
  await expect(center.locator(".task-row", { hasText: "successful-result" })).toBeVisible();
});
