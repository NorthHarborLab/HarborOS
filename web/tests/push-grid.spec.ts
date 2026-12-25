import { expect, test, type Route } from "@playwright/test";
import { permissionFixture, openPermissions } from "./helpers/permissionManagement";

test("business grid layout keeps rows and a draft until the user chooses to reload", async ({
  page,
}) => {
  const state = await permissionFixture(page);
  const streams: Route[] = [];
  await page.route("**/api/identity/desktop/events?**", (route) => {
    streams.push(route);
  });
  await page.goto("/");
  const { frame } = await openPermissions(page);
  const grid = frame.locator(".grid-shell");
  await expect(grid.getByText("审计角色", { exact: true }).first()).toBeVisible();
  const reads = () => state.listQueries.length;
  const before = reads();
  await grid.getByRole("button", { name: "编辑", exact: true }).first().click();
  const editor = frame.getByRole("dialog", { name: "编辑角色", exact: true });
  await expect(editor).toBeVisible();
  await editor.getByLabel("角色名称", { exact: true }).fill("未保存业务草稿");
  state.roles[0]!.name = "另一会话已修改";
  await expect.poll(() => streams.length).toBe(1);
  await streams[0]!.fulfill({
    contentType: "text/event-stream",
    body: `data: ${JSON.stringify({ version: 1, eventId: "grid-change-1", cursor: "1", type: "data.changed", resource: "identity.role", occurredAt: "2026-10-14T00:00:00Z" })}\n\n`,
  });
  await expect(
    grid.getByRole("button", { name: "有新数据 · 重新加载", exact: true }),
  ).toBeVisible();
  const notices = page.getByRole("complementary", { name: "数据更新提示" });
  await expect(notices.getByText("数据已发生变化，是否重新加载？").first()).toBeVisible();
  expect(reads()).toBe(before);
  await notices.getByRole("button", { name: "重新加载", exact: true }).first().click();
  await expect(page.getByText("请先完成或取消当前操作", { exact: true })).toBeVisible();
  await expect(editor.getByLabel("角色名称", { exact: true })).toHaveValue("未保存业务草稿");
  expect(reads()).toBe(before);
  await editor.getByRole("button", { name: "重置", exact: true }).click();
  await editor.getByRole("button", { name: "取消", exact: true }).click();
  await grid.getByRole("button", { name: "有新数据 · 重新加载", exact: true }).click();
  await expect(grid.getByText("另一会话已修改", { exact: true }).first()).toBeVisible();
  await expect(grid.getByRole("button", { name: "有新数据 · 重新加载", exact: true })).toHaveCount(
    0,
  );
  expect(reads()).toBe(before + 1);
});
