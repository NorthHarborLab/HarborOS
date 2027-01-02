import { expect, test, type Page } from "@playwright/test";
import { installSession, primary } from "./helpers/session";

async function search(page: Page, text: string) {
  await expect(page.getByRole("button", { name: "开始菜单", exact: true })).toBeEnabled();
  await page.keyboard.press("Control+k");
  const palette = page.getByRole("dialog", { name: "搜索与命令", exact: true });
  await palette.getByRole("combobox").fill(text);
  return palette;
}

test("public capability layout command search keyboard, recent apps and account isolation", async ({
  page,
}) => {
  await installSession(page);
  await page.goto("/");
  const palette = await search(page, "计算器");
  await expect(palette.getByRole("option")).toHaveCount(1);
  await palette.getByRole("combobox").press("Enter");
  await expect(page.getByRole("region", { name: "计算器", exact: true })).toBeVisible();
  await page.keyboard.press("Control+k");
  await expect(palette).toBeVisible();
  await expect(palette.getByRole("option").first()).toContainText("计算器");
  await expect(palette.getByRole("option").first()).toContainText("已打开窗口");
  await expect(palette.getByRole("option").filter({ hasText: "最近使用" }).first()).toContainText(
    "计算器",
  );
  await palette.getByRole("combobox").fill("任务与下载");
  await palette.getByRole("combobox").press("Enter");
  await expect(page.getByRole("dialog", { name: "任务与下载中心" })).toBeVisible();
  await page.getByRole("button", { name: "关闭任务中心" }).click();
  await page.reload();
  await search(page, "计算器");
  await expect(palette.getByRole("option").filter({ hasText: "最近使用" })).toContainText("计算器");
  await palette.getByRole("combobox").press("Escape");
  await expect(palette).not.toBeVisible();
  await installSession(page, { ...primary, id: "command-other-account", username: "other" });
  await page.reload();
  await search(page, "计算器");
  await expect(palette.getByRole("option")).not.toContainText("最近使用");
  await page.screenshot({ path: "test-results/command-palette.png" });
});

test("public capability layout memo draft survives reload, restores and clears after save", async ({
  page,
}) => {
  await installSession(page);
  await page.goto("/");
  await search(page, "备忘列表");
  await page.getByRole("combobox", { name: "搜索应用与命令" }).press("Enter");
  let win = page.getByRole("region", { name: "备忘列表", exact: true });
  await win.getByRole("button", { name: "新建备忘" }).click();
  let modal = page.getByRole("dialog", { name: "新建备忘" });
  await modal.getByPlaceholder("要记录什么？").fill("草稿恢复验收");
  await modal.getByPlaceholder("补充详细内容（可选）").fill("恢复后才提交");
  await modal.getByRole("button", { name: "取消（保留草稿）" }).click();
  await expect(modal).not.toBeVisible();
  await page.reload();
  await search(page, "备忘列表");
  await page.getByRole("combobox", { name: "搜索应用与命令" }).press("Enter");
  win = page.getByRole("region", { name: "备忘列表", exact: true });
  await win.getByRole("button", { name: "新建备忘" }).click();
  modal = page.getByRole("dialog", { name: "新建备忘" });
  await expect(modal.getByText(/保存的未提交草稿/)).toBeVisible();
  await modal.getByRole("button", { name: "恢复", exact: true }).click();
  await expect(modal.getByPlaceholder("要记录什么？")).toHaveValue("草稿恢复验收");
  await expect(modal.getByPlaceholder("补充详细内容（可选）")).toHaveValue("恢复后才提交");
  await modal.getByRole("button", { name: "保存", exact: true }).click();
  await expect(win.getByText("草稿恢复验收", { exact: true })).toBeVisible();
  await win.getByRole("button", { name: "新建备忘" }).click();
  await expect(modal.getByText(/保存的未提交草稿/)).toHaveCount(0);
  await expect(modal.getByPlaceholder("要记录什么？")).toHaveValue("");
});

test("about desktop layout displays the existing desktop logo", async ({ page }) => {
  await installSession(page);
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "设置", exact: true }).click();
  await page.locator("#settings-tab-about").click();
  const about = page.getByTestId("settings-panel-about");
  const logo = about.getByRole("img", { name: "MistyBerry Desktop Logo", exact: true });
  await expect(logo).toBeVisible();
  await expect(logo).toHaveAttribute("src", "/login-assets/mistyberry-mark.png");
  await expect.poll(() => logo.evaluate((image: HTMLImageElement) => image.naturalWidth)).toBe(640);
});
