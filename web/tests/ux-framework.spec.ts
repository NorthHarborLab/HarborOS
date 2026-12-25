import { expect, test, type Page } from "@playwright/test";
import { installSession } from "./helpers/session";
import {
  openStorageManagement,
  sampleBucket,
  storageManagementFixture,
} from "./helpers/storageManagement";
import { minimizeAndRestore } from "./helpers/windowState";

async function openTool(page: Page, name: string) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: name }).click();
  const win = page.getByRole("region", { name, exact: true });
  await expect(win).toBeVisible();
  await expect(win).not.toHaveAttribute("data-motion");
  return win;
}

test("UX calculator accepts typing immediately and memo validation starts after interaction", async ({
  page,
}) => {
  await installSession(page);
  await page.goto("/");
  const calculator = await openTool(page, "计算器");
  await page.keyboard.type("12+3");
  await page.keyboard.press("Enter");
  await expect(calculator.locator("output")).toHaveText("15");
  await calculator.getByRole("button", { name: "关闭窗口", exact: true }).click();
  const memos = await openTool(page, "备忘列表");
  await memos.getByRole("button", { name: "新建备忘", exact: true }).click();
  const editor = page.getByRole("dialog", { name: "新建备忘", exact: true });
  const title = editor.getByPlaceholder("要记录什么？");
  await expect(title).toBeFocused();
  await expect(editor.getByText("请输入标题", { exact: true })).toHaveCount(0);
  await editor.getByPlaceholder("补充详细内容（可选）").focus();
  await expect(editor.getByText("请输入标题", { exact: true })).toBeVisible();
  await title.fill("检查窗口体验");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  await expect(memos.getByText("检查窗口体验", { exact: true })).toBeVisible();
});

test("UX layout keeps pager reachable after viewport shrink without remount or lost pagination", async ({
  page,
}) => {
  const state = await storageManagementFixture(page, "object-storage");
  state.buckets = Array.from({ length: 45 }, (_, index) =>
    sampleBucket(`1920001${String(index).padStart(12, "0")}`, index + 1),
  );
  await page.goto("/");
  const { frame, win } = await openStorageManagement(page, "object-storage");
  await expect(frame.getByRole("button", { name: "上一页", exact: true })).toBeDisabled();
  await frame.getByRole("button", { name: "下一页", exact: true }).click();
  await expect(frame.getByRole("textbox", { name: "页数", exact: true })).toHaveValue("2");
  await frame.locator("body").evaluate((body) => {
    body.dataset.uxInstance = "original";
  });
  await page.setViewportSize({ width: 1280, height: 640 });
  await expect
    .poll(async () => {
      const bounds = await win.boundingBox();
      return bounds ? bounds.y + bounds.height : Infinity;
    })
    .toBeLessThanOrEqual(600);
  await expect(frame.getByRole("button", { name: "下一页", exact: true })).toBeInViewport();
  await expect(frame.getByRole("textbox", { name: "页数", exact: true })).toHaveValue("2");
  await expect(frame.locator("body")).toHaveAttribute("data-ux-instance", "original");
  await minimizeAndRestore(page, win, "对象存储");
  await expect(frame.getByRole("textbox", { name: "页数", exact: true })).toHaveValue("2");
  await expect(frame.locator("body")).toHaveAttribute("data-ux-instance", "original");
});
