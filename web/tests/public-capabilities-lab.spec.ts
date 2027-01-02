import { readFile } from "node:fs/promises";
import { expect, test, type FrameLocator, type Page } from "@playwright/test";
import { installSession } from "./helpers/session";
import { chooseDesktopMessage } from "./helpers/desktopFeedback";

async function openLaboratory(page: Page): Promise<{
  frame: FrameLocator;
  window: ReturnType<Page["locator"]>;
}> {
  await page.goto("/");
  await page
    .locator(".desktop-grid")
    .getByRole("button", { name: "桌面实验室", exact: true })
    .dblclick();
  const window = page.getByRole("region", { name: "桌面实验室", exact: true });
  const frame = page.frameLocator('iframe[aria-label="桌面实验室"]');
  await expect(frame.getByText("已连接桌面", { exact: true })).toBeVisible({ timeout: 15_000 });
  await frame.getByRole("button", { name: "公共能力", exact: true }).click();
  await expect(frame.getByRole("heading", { name: "公共能力契约" })).toBeVisible();
  return { frame, window };
}

async function openCommandPalette(page: Page, query: string) {
  const palette = page.getByRole("dialog", { name: "搜索与命令", exact: true });
  await expect(palette).toBeVisible();
  await palette.getByRole("combobox", { name: "搜索应用与命令" }).fill(query);
  return palette;
}

async function downloadText(page: Page, action: () => Promise<void>): Promise<string> {
  const requested = page.waitForEvent("download");
  await action();
  const download = await requested;
  const path = await download.path();
  if (!path) throw new Error("浏览器未提供下载文件路径");
  return readFile(path, "utf8");
}

test.beforeEach(async ({ page }) => {
  await installSession(page);
});

test("laboratory task result remains downloadable from history after module close and refresh", async ({
  page,
}) => {
  const laboratory = await openLaboratory(page);
  await laboratory.frame.getByTestId("public-task-create").click();
  await expect(laboratory.frame.locator("code").filter({ hasText: "running" })).toBeVisible();
  await laboratory.frame.getByRole("button", { name: "更新 55%" }).click();
  await expect(laboratory.frame.locator("code").filter({ hasText: "55%" })).toBeVisible();
  await laboratory.frame.getByRole("button", { name: "完成并生成样例" }).click();
  await expect(laboratory.frame.locator("code").filter({ hasText: "completed" })).toBeVisible();

  expect(
    await downloadText(page, () => laboratory.frame.getByTestId("public-task-download").click()),
  ).toBe("MistyBerry desktop task sample\n");

  await laboratory.window.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  let center = page.getByRole("dialog", { name: "任务与下载中心" });
  await expect(center.getByText("实验室公共任务", { exact: true })).toBeVisible();
  expect(
    await downloadText(page, () =>
      center.getByRole("button", { name: "下载：实验室公共任务" }).click(),
    ),
  ).toBe("MistyBerry desktop task sample\n");

  await page.reload();
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  center = page.getByRole("dialog", { name: "任务与下载中心" });
  await expect(center.getByText("实验室公共任务", { exact: true })).toBeVisible();
  expect(
    await downloadText(page, () =>
      center.getByRole("button", { name: "下载：实验室公共任务" }).click(),
    ),
  ).toBe("MistyBerry desktop task sample\n");
});

test("laboratory commands are searchable, execute from iframe Ctrl+K and disappear on unregister", async ({
  page,
}) => {
  const { frame } = await openLaboratory(page);
  await frame.getByTestId("public-command-register").click();
  await frame.locator("body").press("Control+k");
  let palette = await openCommandPalette(page, "实验室 记录问候");
  const command = palette.getByRole("option", { name: /实验室：记录问候/ });
  await expect(command).toBeVisible();
  await command.click();
  await expect(frame.getByText("public.commands.execute", { exact: false }).first()).toBeVisible();

  await frame.getByRole("button", { name: "注销本面板命令", exact: true }).click();
  await frame.locator("body").press("Control+k");
  palette = await openCommandPalette(page, "实验室 记录问候");
  await expect(palette.getByRole("option", { name: /实验室：记录问候/ })).toHaveCount(0);
  await expect(palette.getByText("没有找到匹配的应用或命令", { exact: true })).toBeVisible();
});

test("laboratory form draft restores, discards and clears only after successful save", async ({
  page,
}) => {
  const { frame } = await openLaboratory(page);
  await frame.getByTestId("public-draft-open").click();
  let dialog = frame.getByRole("dialog", { name: "公共草稿样例" });
  await dialog.getByLabel("标题").fill("待恢复草稿");
  await dialog.getByLabel("说明").fill("第一次取消后恢复");
  await dialog.getByLabel(/本地秘密/).fill("never-persist-this");
  await dialog.getByRole("button", { name: "取消（保留草稿）" }).click();

  await frame.getByTestId("public-draft-open").click();
  dialog = frame.getByRole("dialog", { name: "公共草稿样例" });
  await expect(dialog.getByText(/保存的未提交草稿/)).toBeVisible();
  await dialog.getByRole("button", { name: "恢复", exact: true }).click();
  await expect(dialog.getByLabel("标题")).toHaveValue("待恢复草稿");
  await expect(dialog.getByLabel("说明")).toHaveValue("第一次取消后恢复");
  await expect(dialog.getByLabel(/本地秘密/)).toHaveValue("此字段故意不进入持久化草稿");
  await dialog.getByLabel("标题").fill("待丢弃草稿");
  await dialog.getByRole("button", { name: "取消（保留草稿）" }).click();

  await frame.getByTestId("public-draft-open").click();
  dialog = frame.getByRole("dialog", { name: "公共草稿样例" });
  await dialog.getByRole("button", { name: "丢弃", exact: true }).click();
  await expect(dialog.getByText(/保存的未提交草稿/)).toHaveCount(0);
  await dialog.getByLabel("标题").fill("成功清理草稿");
  await dialog.getByLabel("说明").fill("保存后不应再恢复");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();

  await frame.getByTestId("public-draft-open").click();
  dialog = frame.getByRole("dialog", { name: "公共草稿样例" });
  await expect(dialog.getByText(/保存的未提交草稿/)).toHaveCount(0);
  await expect(dialog.getByLabel("标题")).toHaveValue("公共能力草稿");
});

test("laboratory unified settings persist columns and manage enabled views after reload", async ({
  page,
}) => {
  let { frame } = await openLaboratory(page);
  let grid = frame.getByTestId("public-views-grid");
  await expect(grid.getByRole("button", { name: "视图", exact: true })).toHaveCount(0);
  await expect(grid.getByRole("button", { name: "表格设置", exact: true })).toHaveCount(1);
  await grid.getByRole("button", { name: "表格设置", exact: true }).click();
  let settings = frame.getByRole("dialog", { name: "表格设置", exact: true });
  await settings.getByRole("checkbox", { name: "显示 说明", exact: true }).uncheck();
  await settings.getByLabel("说明 列宽", { exact: true }).fill("260");
  await settings.getByLabel("说明 固定位置", { exact: true }).selectOption("right");
  await settings.getByRole("radio", { name: "紧凑", exact: true }).check();
  await settings.getByRole("tab", { name: /已保存视图/ }).click();
  await settings.getByLabel("视图名称", { exact: true }).fill("紧凑能力视图");
  await settings.getByRole("button", { name: "保存为新视图", exact: true }).click();
  await expect(
    settings.getByRole("radio", { name: "启用 紧凑能力视图", exact: true }),
  ).toBeChecked();
  await settings.getByRole("button", { name: "应用设置", exact: true }).click();
  await expect(settings).not.toBeVisible();
  await expect(grid.locator(".vxe-header--column").filter({ hasText: "说明" })).toHaveCount(0);
  await expect
    .poll(() =>
      grid
        .locator(".vxe-body--row")
        .first()
        .evaluate((row) => row.getBoundingClientRect().height),
    )
    .toBe(30);
  await page.reload();
  ({ frame } = await openLaboratory(page));
  grid = frame.getByTestId("public-views-grid");
  await expect(grid.locator(".vxe-header--column").filter({ hasText: "说明" })).toHaveCount(0);
  await expect
    .poll(() =>
      grid
        .locator(".vxe-body--row")
        .first()
        .evaluate((row) => row.getBoundingClientRect().height),
    )
    .toBe(30);
  await grid.getByRole("button", { name: "表格设置", exact: true }).click();
  settings = frame.getByRole("dialog", { name: "表格设置", exact: true });
  await expect(settings.getByLabel("说明 列宽", { exact: true })).toHaveValue("260");
  await expect(settings.getByLabel("说明 固定位置", { exact: true })).toHaveValue("right");
  await settings.getByRole("checkbox", { name: "显示 说明", exact: true }).check();
  await settings.getByRole("radio", { name: "宽松", exact: true }).check();
  await settings.getByRole("tab", { name: /已保存视图/ }).click();
  await settings.getByRole("button", { name: "更新 紧凑能力视图", exact: true }).click();
  await expect(settings.getByRole("row").filter({ hasText: "紧凑能力视图" })).toContainText("宽松");
  await settings.getByLabel("视图名称", { exact: true }).fill("备用能力视图");
  await settings.getByRole("button", { name: "保存为新视图", exact: true }).click();
  await expect(
    settings.getByRole("radio", { name: "启用 备用能力视图", exact: true }),
  ).toBeChecked();
  await settings.getByRole("radio", { name: "启用 紧凑能力视图", exact: true }).check();
  await expect(
    settings.getByRole("radio", { name: "启用 备用能力视图", exact: true }),
  ).not.toBeChecked();
  await settings.getByRole("button", { name: "删除 备用能力视图", exact: true }).click();
  const confirmation = frame.getByRole("dialog", { name: "删除视图", exact: true });
  await confirmation.getByRole("button", { name: "删除", exact: true }).click();
  await expect(confirmation).not.toBeVisible();
  await expect(settings.getByRole("radio", { name: "启用 备用能力视图", exact: true })).toHaveCount(
    0,
  );
  await settings.getByRole("button", { name: "应用设置", exact: true }).click();
  await expect
    .poll(() =>
      grid
        .locator(".vxe-body--row")
        .first()
        .evaluate((row) => row.getBoundingClientRect().height),
    )
    .toBe(44);
  await page.screenshot({ path: "test-results/unified-grid-settings.png" });
});
test("task cleanup layout removes selected history, keeps running tasks and persists after refresh", async ({
  page,
}) => {
  const laboratory = await openLaboratory(page);
  await laboratory.frame.getByTestId("public-task-create").click();
  await laboratory.frame.getByRole("button", { name: "完成并生成样例", exact: true }).click();
  await laboratory.frame.getByRole("button", { name: "创建失败样例", exact: true }).click();
  await laboratory.frame.getByTestId("public-task-create").click();
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  let center = page.getByRole("dialog", { name: "任务与下载中心", exact: true });
  await expect(center.getByText("实验室公共任务", { exact: true })).toHaveCount(2);
  await center.getByRole("button", { name: "清理：实验室失败任务", exact: true }).click();
  await chooseDesktopMessage(page, "取消", "清理任务记录");
  await expect(center.getByText("实验室失败任务", { exact: true })).toBeVisible();
  await center.getByRole("button", { name: "清理：实验室失败任务", exact: true }).click();
  await chooseDesktopMessage(page, "清理", "清理任务记录");
  await expect(center.getByText("实验室失败任务", { exact: true })).toHaveCount(0);
  await center.getByRole("button", { name: "清理历史", exact: true }).click();
  await chooseDesktopMessage(page, "清理", "清理任务记录");
  await expect(center.getByText("实验室公共任务", { exact: true })).toHaveCount(1);
  await expect(center.getByRole("button", { name: "清理历史", exact: true })).toBeDisabled();
  await center.getByRole("button", { name: "关闭任务中心", exact: true }).click();
  await laboratory.frame.getByRole("button", { name: "更新 55%", exact: true }).click();
  await expect(
    laboratory.frame.locator(".public-capabilities code").filter({ hasText: "55%" }),
  ).toBeVisible();
  await laboratory.frame.getByRole("button", { name: "完成并生成样例", exact: true }).click();
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  await center.getByRole("button", { name: "清理历史", exact: true }).click();
  await chooseDesktopMessage(page, "清理", "清理任务记录");
  await expect(center.getByText("暂无任务记录", { exact: true })).toBeVisible();
  await page.reload();
  await page.getByRole("button", { name: "任务与下载中心", exact: true }).click();
  center = page.getByRole("dialog", { name: "任务与下载中心", exact: true });
  await expect(center.getByText("暂无任务记录", { exact: true })).toBeVisible();
  await expect(center.getByRole("button", { name: "清理历史", exact: true })).toBeDisabled();
});

test("desktop common services complete reminder, attachment, workspace, linkage and diagnostic flows", async ({
  page,
}) => {
  const laboratory = await openLaboratory(page);
  await laboratory.frame.getByRole("button", { name: "桌面公共服务", exact: true }).click();
  const panel = laboratory.frame.locator(".common-services");
  await expect(panel.getByRole("heading", { name: "桌面公共服务", exact: true })).toBeVisible();

  await panel.getByRole("button", { name: "创建提醒", exact: true }).click();
  await expect(page.getByText("桌面实验室提醒", { exact: true }).last()).toBeVisible({
    timeout: 10_000,
  });
  await page.getByRole("button", { name: "10 分钟后", exact: true }).click();

  await panel.getByRole("button", { name: "发布变更", exact: true }).click();
  await expect(
    laboratory.frame.getByText("common.dataLinks.changed", { exact: false }).first(),
  ).toBeVisible();

  await panel.getByRole("button", { name: "选择附件", exact: true }).click();
  const picker = page.getByRole("dialog", { name: "选择附件", exact: true });
  await picker.locator('input[type="file"]').setInputFiles({
    name: "laboratory.txt",
    mimeType: "text/plain",
    buffer: Buffer.from("desktop attachment preview"),
  });
  await picker.getByRole("button", { name: "选择", exact: true }).click();
  await expect(panel.getByText(/laboratory\.txt/)).toBeVisible();
  await panel.getByRole("button", { name: "预览所选", exact: true }).click();
  const preview = page.getByRole("dialog", { name: "附件预览", exact: true });
  await expect(preview.getByText("laboratory.txt", { exact: true })).toBeVisible();
  await preview.getByRole("button", { name: "关闭", exact: true }).click();

  const workspaceName = `验收工作区-${Date.now()}`;
  await panel.getByLabel("名称", { exact: true }).fill(workspaceName);
  await panel.getByRole("button", { name: "保存当前", exact: true }).click();
  await panel.getByRole("button", { name: "管理", exact: true }).click();
  const manager = page.getByRole("dialog", { name: "命名工作区", exact: true });
  await expect(manager.getByText(workspaceName, { exact: true })).toBeVisible();
  await manager.getByRole("button", { name: "关闭", exact: true }).click();

  await panel.getByRole("button", { name: "读取报告", exact: true }).click();
  await expect(
    laboratory.frame.getByText("common.diagnostics.report", { exact: false }).first(),
  ).toBeVisible();
  await panel.getByRole("button", { name: "打开反馈", exact: true }).click();
  const feedback = page.getByRole("dialog", { name: "桌面诊断与问题反馈", exact: true });
  await expect(feedback.getByLabel("问题描述")).toHaveValue(/桌面实验室反馈测试/);
  await feedback.getByText("预览诊断信息", { exact: true }).click();
  await expect(feedback.getByText(/desktopVersion/)).toBeVisible();
  const requested = page.waitForEvent("download");
  await feedback.getByRole("button", { name: "下载反馈包", exact: true }).click();
  const download = await requested;
  const path = await download.path();
  if (!path) throw new Error("浏览器未提供诊断包路径");
  const diagnostic = JSON.parse(await readFile(path, "utf8")) as Record<string, unknown>;
  expect(diagnostic).toHaveProperty("report.desktopVersion");
  expect(JSON.stringify(diagnostic)).not.toMatch(/accessToken|password|secret/i);
});

test("laboratory sample sorting orders the complete dataset before paging", async ({ page }) => {
  await installSession(page);
  const { frame } = await openLaboratory(page);
  await frame.getByRole("button", { name: "公共 UI", exact: true }).click();
  const grid = frame.locator(".vxe-grid");
  const header = grid.locator(".vxe-header--column").filter({ hasText: /^编号$/, visible: true });
  const first = grid.locator(".vxe-table--main-wrapper .vxe-body--row").first();
  await header.locator(".vxe-sort--desc-btn").click();
  await expect(first.locator("td").first()).toHaveText("24");
  await expect(header.locator(".vxe-sort--desc-btn")).toHaveClass(/sort--active/);
  await grid.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(first.locator("td").first()).toHaveText("24");
  await expect(header.locator(".vxe-sort--desc-btn")).toHaveClass(/sort--active/);
  await grid.locator(".vxe-pager--next-btn").click();
  await expect(first.locator("td").first()).toHaveText("14");
  await header.locator(".vxe-sort--asc-btn").click();
  await expect(first.locator("td").first()).toHaveText("1");
  await expect(header.locator(".vxe-sort--asc-btn")).toHaveClass(/sort--active/);
});
