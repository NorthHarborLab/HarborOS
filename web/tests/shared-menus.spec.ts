import { expect, test } from "@playwright/test";
import { prepareMenus } from "./helpers/sharedMenus";

test("create a shared category then delete it through real write requests", async ({ page }) => {
  const state = await prepareMenus(page);
  await page.getByRole("button", { name: "菜单配置", exact: true }).click();
  const manager = page.getByTestId("menu-manager");
  await manager.getByRole("button", { name: "新建分类", exact: true }).click();
  const editor = page.getByRole("dialog", { name: "新建分类", exact: true });
  await editor.getByLabel("菜单名称").fill("新工作区");
  await editor.getByRole("button", { name: "选择菜单图标", exact: true }).click();
  const iconPicker = page.getByRole("dialog", { name: "选择图标", exact: true });
  await iconPicker.getByLabel("搜索图标", { exact: true }).fill("briefcase-business");
  await iconPicker.getByRole("button", { name: "选择 briefcase-business", exact: true }).click();
  await expect(iconPicker).toBeHidden();
  await expect(editor.getByRole("button", { name: "选择菜单图标", exact: true })).toContainText(
    "briefcase-business",
  );
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).toBeHidden();
  expect(state.writes[0]!.method).toBe("POST");
  await manager.getByRole("button", { name: "筛选菜单", exact: true }).click();
  const filter = page.getByRole("dialog", { name: "筛选菜单", exact: true });
  await filter.getByLabel("搜索菜单").fill("新工作区");
  await filter.getByRole("button", { name: "查询", exact: true }).click();
  const row = manager.locator(".vxe-body--row").filter({ hasText: "新工作区" });
  await expect(row).toBeVisible();
  await expect(row.locator(".table-row-actions").first()).toBeVisible();
  expect(await page.locator("main.desktop").evaluate((element) => element.scrollTop)).toBe(0);
  await row
    .locator(".table-row-actions")
    .first()
    .getByRole("button", { name: "删除分类", exact: true })
    .click();
  await page
    .getByRole("dialog", { name: "删除分类", exact: true })
    .getByRole("button", { name: "删除", exact: true })
    .click();
  await expect(row).toHaveCount(0);
  expect(state.writes.at(-1)!.method).toBe("DELETE");
  expect(state.rows.some((item) => item.key === "created-category")).toBe(false);
});

test("icon picker layout exposes the complete searchable icon library", async ({ page }) => {
  await page.setViewportSize({ width: 1024, height: 720 });
  await prepareMenus(page);
  await page.getByRole("button", { name: "菜单配置", exact: true }).click();
  await page
    .getByTestId("menu-manager")
    .getByRole("button", { name: "新建分类", exact: true })
    .click();
  const editor = page.getByRole("dialog", { name: "新建分类", exact: true });
  await editor.getByRole("button", { name: "选择菜单图标", exact: true }).click();
  const picker = page.getByRole("dialog", { name: "选择图标", exact: true });
  await expect(picker).toBeVisible();
  const bounds = await picker.boundingBox();
  expect(bounds).not.toBeNull();
  expect(bounds!.x).toBeGreaterThanOrEqual(0);
  expect(bounds!.y).toBeGreaterThanOrEqual(0);
  expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(page.viewportSize()!.width);
  expect(bounds!.y + bounds!.height).toBeLessThanOrEqual(page.viewportSize()!.height);
  await expect
    .poll(() => picker.locator(".menu-icon-picker__option").count())
    .toBeGreaterThan(1000);
  await picker.getByLabel("搜索图标", { exact: true }).fill("folder-tree");
  await expect(picker.getByRole("button", { name: "选择 folder-tree", exact: true })).toBeVisible();
  await expect(picker.locator(".menu-icon-picker__option")).toHaveCount(1);
  await page.screenshot({ path: "test-results/Shared menu icon picker.png" });
  await picker.getByRole("button", { name: "关闭图标选择", exact: true }).click();
  await editor.getByRole("button", { name: "取消", exact: true }).click();
});

test("package details omit menu and permission management shortcuts", async ({ page }) => {
  await prepareMenus(page);
  await page.getByRole("button", { name: "软件包", exact: true }).click();
  await page.getByRole("region", { name: "模块列表" }).getByRole("button").first().click();
  const details = page.getByTestId("package-details");
  await expect(details).toBeVisible();
  await expect(details.getByRole("button", { name: "配置菜单", exact: true })).toHaveCount(0);
  await expect(details.getByRole("button", { name: "打开角色权限", exact: true })).toHaveCount(0);
});

test("menu management needs its own read permission and read-only access cannot mutate", async ({
  page,
}) => {
  await prepareMenus(page, []);
  await expect(page.getByRole("button", { name: "菜单配置", exact: true })).toHaveCount(0);
  await page.unrouteAll({ behavior: "wait" });
  await prepareMenus(page, ["read"]);
  await page.getByRole("button", { name: "菜单配置", exact: true }).click();
  const manager = page.getByTestId("menu-manager");
  await expect(manager.locator(".vxe-table").getByText("实验入口", { exact: true })).toBeVisible();
  await expect(manager.getByRole("button", { name: "编辑", exact: true })).toHaveCount(0);
  await expect(manager.getByRole("button", { name: "新建分类" })).toHaveCount(0);
});

test("menu layout presents categories and application entries as an expanded tree", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await prepareMenus(page);
  await page.getByRole("button", { name: "菜单配置", exact: true }).click();
  const manager = page.getByTestId("menu-manager");
  const categoryRow = manager.locator(".vxe-body--row").filter({ hasText: "工作管理" });
  const entryRow = manager.locator(".vxe-body--row").filter({ hasText: "实验入口" });
  await expect(entryRow).toBeVisible();
  await page
    .locator('.desktop-window[aria-label="模块管理"]')
    .getByRole("button", { name: "最大化", exact: true })
    .click();
  const region = manager.locator(".vxe-table--body-wrapper").first();
  await expect.poll(async () => (await region.boundingBox())?.height ?? 0).toBeGreaterThan(500);
  await expect(manager.locator(".vxe-pager")).toHaveCount(0);
  const categoryName = await categoryRow.locator(".menu-name").boundingBox();
  const entryName = await entryRow.locator(".menu-name").boundingBox();
  expect(categoryName).not.toBeNull();
  expect(entryName).not.toBeNull();
  expect(entryName!.x).toBeGreaterThan(categoryName!.x + 12);
  await page.screenshot({ path: "test-results/Shared menu configuration.png" });
  const treeToggle = categoryRow.locator(".vxe-cell--tree-btn");
  await expect(treeToggle).toBeVisible();
  await treeToggle.click();
  await expect(entryRow).toBeHidden();
  await treeToggle.click();
  await expect(entryRow).toBeVisible();
  await manager.getByRole("button", { name: "筛选菜单", exact: true }).click();
  const filter = page.getByRole("dialog", { name: "筛选菜单", exact: true });
  await filter.getByLabel("搜索菜单").fill("实验");
  await filter.getByRole("button", { name: "查询", exact: true }).click();
  await expect(filter).toBeHidden();
  await expect(entryRow).toBeVisible();
  await expect(categoryRow).toBeVisible();
  await expect(manager.locator(".vxe-table").getByText("分类 1", { exact: true })).toHaveCount(0);
});

test("menu edits submit permitted changed fields and retain a conflicting draft", async ({
  page,
}) => {
  const state = await prepareMenus(page, ["read", "edit"], ["name"]);
  await page.getByRole("button", { name: "菜单配置", exact: true }).click();
  const row = page
    .getByTestId("menu-manager")
    .locator(".vxe-body--row")
    .filter({ hasText: "实验入口" });
  await row.getByRole("button", { name: "编辑", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "编辑菜单", exact: true });
  await dialog.getByLabel("菜单名称").fill("新的实验入口");
  await expect(dialog.getByRole("button", { name: "选择菜单图标" })).toHaveCount(0);
  state.failure = { status: 409, message: "菜单已被其他管理员修改" };
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog.getByRole("alert")).toContainText("菜单已被其他管理员修改");
  await expect(dialog.getByLabel("菜单名称")).toHaveValue("新的实验入口");
  expect(state.writes[0]!.body).toEqual({ name: "新的实验入口", expectedVersion: "snapshot-1" });
  state.failure = undefined;
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).toBeHidden();
  await expect(
    page
      .getByTestId("menu-manager")
      .locator(".vxe-table")
      .getByText("新的实验入口", { exact: true }),
  ).toBeVisible();
  expect(state.rows.find((item) => item.key === "laboratory")!.icon).toBe("lucide:microscope");
  await expect(page.locator(".desktop-shortcut").filter({ hasText: "新的实验入口" })).toBeVisible();
});

test("application menu icon background persists and immediately updates desktop presentation", async ({
  page,
}) => {
  const state = await prepareMenus(page);
  await page.getByRole("button", { name: "菜单配置", exact: true }).click();
  const row = page
    .getByTestId("menu-manager")
    .locator(".vxe-body--row")
    .filter({ hasText: "实验入口" });
  await row.getByRole("button", { name: "编辑", exact: true }).click();
  const dialog = page.getByRole("dialog", { name: "编辑菜单", exact: true });
  await expect(dialog.getByLabel("选择图标背景颜色")).toBeVisible();
  await dialog.getByLabel("选择图标背景颜色").fill("#184a72");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).toBeHidden();
  expect(state.writes.at(-1)?.body).toEqual({
    iconBackground: "#184A72",
    expectedVersion: "snapshot-1",
  });
  const shortcut = page.locator(".desktop-shortcut", { hasText: "实验入口" }).first();
  await expect(shortcut.locator(".shortcut-icon")).toHaveCSS(
    "background-image",
    /rgb\(24, 74, 114\)/,
  );
});

test("a rejected menu mutation clears protected rows and drafts", async ({ page }) => {
  const state = await prepareMenus(page);
  await page.getByRole("button", { name: "菜单配置", exact: true }).click();
  const manager = page.getByTestId("menu-manager");
  await manager
    .locator(".vxe-body--row")
    .filter({ hasText: "实验入口" })
    .getByRole("button", { name: "编辑", exact: true })
    .click();
  const dialog = page.getByRole("dialog", { name: "编辑菜单", exact: true });
  await dialog.getByLabel("菜单名称").fill("权限撤回前的草稿");
  state.failure = { status: 403, message: "菜单编辑权限已被撤回" };
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(dialog).toBeHidden();
  await expect(manager.getByRole("alert")).toContainText("菜单编辑权限已被撤回");
  await expect(manager.locator(".vxe-table")).toHaveCount(0);
});
