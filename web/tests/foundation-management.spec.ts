import { expect, test, type FrameLocator } from "@playwright/test";
import { mkdir } from "node:fs/promises";
import { foundationFixture, openFoundation } from "./helpers/foundationManagement";

async function openPermissionDisplayEditor(frame: FrameLocator, name = "示例资源") {
  const row = frame.locator(".vxe-body--row:visible").filter({ hasText: name }).first();
  await expect(row).toBeVisible();
  const rowId = await row.getAttribute("rowid");
  expect(rowId).toBeTruthy();
  await expect(
    frame.locator(`.vxe-body--row[rowid="${rowId}"] .table-row-actions:visible`).first(),
  ).toBeVisible();
  await frame
    .locator(`.vxe-body--row[rowid="${rowId}"] .table-row-actions:visible`)
    .first()
    .getByRole("button", { name: "编辑展示", exact: true })
    .click();
}

test("permission catalog edits and restores display fields for registered nodes", async ({
  page,
}) => {
  const state = await foundationFixture(page, "permissions");
  await page.goto("/");
  const frame = await openFoundation(page, "permissions");
  await expect(frame.getByText("示例资源", { exact: true }).first()).toBeVisible();
  await openPermissionDisplayEditor(frame);
  const dialog = frame.getByRole("dialog", { name: "编辑权限展示", exact: true });
  await dialog.getByLabel("名称", { exact: true }).fill("修改后的资源");
  await dialog.getByLabel("说明", { exact: true }).fill("修改后的说明");
  await dialog.getByLabel("排序", { exact: true }).fill("30");
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect.poll(() => state.writes.length).toBe(1);
  const saved = JSON.parse(state.writes[0]?.body ?? "{}") as Record<string, unknown>;
  expect(saved).toEqual({
    name: "修改后的资源",
    description: "修改后的说明",
    sort: 30,
    expectedVersion: "0",
  });
  expect(state.writes[0]?.path).toContain(
    "/api/identity/admin/permission-catalog/resource/mistyberry-identity/fixture.resource/display",
  );
  await expect(frame.getByText("已自定义", { exact: true }).first()).toBeVisible();
  await openPermissionDisplayEditor(frame, "修改后的资源");
  await dialog.getByRole("button", { name: "恢复默认展示", exact: true }).click();
  await expect.poll(() => state.writes.at(-1)?.body).toBeNull();
  await expect(frame.getByText("示例资源", { exact: true }).first()).toBeVisible();
  await expect(frame.getByText("已自定义", { exact: true })).toHaveCount(0);
});

test("permission display editor does not expose technical catalog fields", async ({ page }) => {
  await foundationFixture(page, "permissions");
  await page.goto("/");
  const frame = await openFoundation(page, "permissions");
  await expect(frame.getByText("示例资源", { exact: true }).first()).toBeVisible();
  await openPermissionDisplayEditor(frame);
  const dialog = frame.getByRole("dialog", { name: "编辑权限展示", exact: true });
  await expect(dialog.getByLabel("节点标识", { exact: true })).toBeDisabled();
  await expect(dialog.getByLabel("名称", { exact: true })).toBeVisible();
  await expect(dialog.getByLabel("说明", { exact: true })).toBeVisible();
  await expect(dialog.getByLabel("排序", { exact: true })).toBeVisible();
  await expect(dialog.getByRole("tab")).toHaveCount(0);
});

test("permission catalog edits administrator endpoint access through the desktop bridge", async ({
  page,
}) => {
  const state = await foundationFixture(page, "permissions");
  await page.goto("/");
  const frame = await openFoundation(page, "permissions");
  await frame.getByRole("button", { name: "展开全部", exact: true }).click();
  const endpoint = frame
    .locator(".vxe-body--row:visible")
    .filter({ hasText: "示例管理接口" })
    .first();
  await expect(endpoint).toBeVisible();
  const rowId = await endpoint.getAttribute("rowid");
  await expect(
    frame.locator(`.vxe-body--row[rowid="${rowId}"] .table-row-actions:visible`).first(),
  ).toBeVisible();
  await frame
    .locator(`.vxe-body--row[rowid="${rowId}"] .table-row-actions:visible`)
    .first()
    .getByRole("button", { name: "访问策略", exact: true })
    .click();
  const dialog = frame.getByRole("dialog", { name: "编辑接口访问策略", exact: true });
  await expect(dialog.getByLabel("接口类型", { exact: true })).toHaveValue("管理端");
  await expect(dialog).toContainText("不改变既有数据范围和字段权限");
  await dialog.getByLabel("启用此管理端点", { exact: true }).uncheck();
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect.poll(() => state.writes.at(-1)?.body).toContain('"isEnabled":false');
  expect(state.writes.at(-1)?.path).toBe(
    "/api/identity/admin/permission-catalog/endpoints/mistyberry-identity/fixture-admin-get/access",
  );
});

test("invalid endpoint access remains repairable when an old permission is no longer active", async ({
  page,
}) => {
  const state = await foundationFixture(page, "permissions");
  state.endpointAccessValid = false;
  await page.goto("/");
  const frame = await openFoundation(page, "permissions");
  await frame.getByRole("button", { name: "展开全部", exact: true }).click();
  const endpoint = frame
    .locator(".vxe-body--row:visible")
    .filter({ hasText: "示例管理接口" })
    .first();
  const rowId = await endpoint.getAttribute("rowid");
  await expect(
    frame.locator(`.vxe-body--row[rowid="${rowId}"] .table-row-actions:visible`).first(),
  ).toBeVisible();
  await frame
    .locator(`.vxe-body--row[rowid="${rowId}"] .table-row-actions:visible`)
    .first()
    .getByRole("button", { name: "访问策略", exact: true })
    .click();
  const dialog = frame.getByRole("dialog", { name: "编辑接口访问策略", exact: true });
  await expect(dialog.getByRole("alert")).toContainText("当前策略引用已失效");
  await expect(dialog).toContainText("fixture.resource");
  await dialog.getByText("fixture.resource/retired", { exact: true }).click();
  await dialog.getByText("示例资源 · 查询", { exact: true }).click();
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect.poll(() => state.writes.at(-1)?.body).toContain('"action":"read"');
});

test("endpoint access stays read-only without all three editable fields", async ({ page }) => {
  const state = await foundationFixture(page, "permissions");
  state.endpointEditableFields = ["isEnabled", "permissionMode"];
  await page.goto("/");
  const frame = await openFoundation(page, "permissions");
  await frame.getByRole("button", { name: "展开全部", exact: true }).click();
  const endpoint = frame
    .locator(".vxe-body--row:visible")
    .filter({ hasText: "示例管理接口" })
    .first();
  const rowId = await endpoint.getAttribute("rowid");
  await expect(
    frame.locator(`.vxe-body--row[rowid="${rowId}"] .table-row-actions:visible`).first(),
  ).toBeVisible();
  await frame
    .locator(`.vxe-body--row[rowid="${rowId}"] .table-row-actions:visible`)
    .first()
    .getByRole("button", { name: "访问策略", exact: true })
    .click();
  const dialog = frame.getByRole("dialog", { name: "编辑接口访问策略", exact: true });
  await expect(dialog.getByRole("status")).toContainText("没有完整编辑权限");
  await expect(dialog.getByLabel("启用此管理端点", { exact: true })).toBeDisabled();
  await expect(dialog.locator("select.control-select")).toBeDisabled();
  await expect(dialog.locator('.action-picker input[type="checkbox"]')).toBeDisabled();
  await expect(dialog.getByRole("button", { name: "保存", exact: true })).toBeDisabled();
  await expect(dialog.getByRole("button", { name: "恢复默认策略", exact: true })).toBeDisabled();
  expect(state.writes).toHaveLength(0);
});

test("permission modal layout keeps two columns in a short dark window and captures evidence", async ({
  page,
}) => {
  await mkdir(".artifacts/validation-remaining", { recursive: true });
  await page.setViewportSize({ width: 1100, height: 640 });
  await foundationFixture(page, "permissions");
  await page.unroute("**/api/identity/auth/desktop-preferences");
  await page.route("**/api/identity/auth/desktop-preferences", (route) =>
    route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        themeMode: "dark",
        accentColor: "#7c3aed",
        wallpaperId: "aurora",
        backgroundColor: "#12243b",
        shortcutAppIds: [],
        version: 1,
      }),
    }),
  );
  await page.goto("/");
  const frame = await openFoundation(page, "permissions");
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "dark");
  await openPermissionDisplayEditor(frame);
  const dialog = frame.getByRole("dialog", { name: "编辑权限展示", exact: true });
  await expect
    .poll(() =>
      dialog.evaluate((element) => {
        const style = getComputedStyle(element);
        const transform =
          style.transform === "none" ? new DOMMatrix() : new DOMMatrix(style.transform);
        return (
          Number.parseFloat(style.opacity) >= 0.99 &&
          transform.a === 1 &&
          transform.b === 0 &&
          transform.c === 0 &&
          transform.d === 1 &&
          transform.e === 0 &&
          transform.f === 0
        );
      }),
    )
    .toBe(true);
  const columns = await dialog
    .locator(".editor-grid")
    .evaluate((element) =>
      getComputedStyle(element).gridTemplateColumns.split(" ").filter(Boolean),
    );
  expect(columns.length).toBe(2);
  const bounds = await dialog.boundingBox();
  expect(bounds).not.toBeNull();
  expect((bounds?.y ?? 0) + (bounds?.height ?? 0)).toBeLessThanOrEqual(640);
  const layout = await dialog.evaluate((element) => {
    const title = element.querySelector(".modal-title")!;
    const body = element.querySelector(".modal-body")!;
    const footer = element.querySelector(".modal-footer")!;
    const input = element.querySelector("input")!;
    const dialogStyle = getComputedStyle(element);
    const inputStyle = getComputedStyle(input);
    const titleBounds = title.getBoundingClientRect();
    const bodyBounds = body.getBoundingClientRect();
    const footerBounds = footer.getBoundingClientRect();
    return {
      opaqueBackground: dialogStyle.backgroundColor === "rgb(44, 44, 44)",
      dialogBorder: Number.parseFloat(dialogStyle.borderTopWidth) >= 1,
      inputBorder: Number.parseFloat(inputStyle.borderTopWidth) >= 1,
      bodyCanScroll: ["auto", "scroll"].includes(getComputedStyle(body).overflowY),
      titleBeforeBody: titleBounds.bottom <= bodyBounds.top + 1,
      footerAfterBody: footerBounds.top >= bodyBounds.bottom - 1,
      footerInsideDialog: footerBounds.bottom <= element.getBoundingClientRect().bottom + 1,
    };
  });
  expect(layout).toEqual({
    opaqueBackground: true,
    dialogBorder: true,
    inputBorder: true,
    bodyCanScroll: true,
    titleBeforeBody: true,
    footerAfterBody: true,
    footerInsideDialog: true,
  });
  await page.screenshot({
    path: ".artifacts/validation-remaining/foundation-permission-dark-short.png",
    fullPage: true,
  });
});

test("permission conflict retains draft, cancel restores source, and read revocation clears rows", async ({
  page,
}) => {
  const state = await foundationFixture(page, "permissions");
  await page.goto("/");
  const frame = await openFoundation(page, "permissions");
  await openPermissionDisplayEditor(frame);
  let dialog = frame.getByRole("dialog", { name: "编辑权限展示", exact: true });
  await dialog.getByLabel("名称", { exact: true }).fill("conflicting draft");
  state.permissionWriteStatus = 409;
  await dialog.getByRole("button", { name: "保存", exact: true }).click();
  await expect(frame.getByRole("alert")).toContainText("目录已更新");
  await expect(dialog.getByLabel("名称", { exact: true })).toHaveValue("conflicting draft");
  await dialog.getByRole("button", { name: "取消", exact: true }).click();
  await frame.getByRole("button", { name: "关闭提示", exact: true }).click();
  await openPermissionDisplayEditor(frame);
  dialog = frame.getByRole("dialog", { name: "编辑权限展示", exact: true });
  await expect(dialog.getByLabel("名称", { exact: true })).toHaveValue("示例资源");
  await dialog.getByRole("button", { name: "取消", exact: true }).click();
  state.permissionReadStatus = 403;
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(frame.getByText("示例资源", { exact: true })).toHaveCount(0);
  await expect(frame.getByRole("alert")).toContainText("权限已撤回");
});

test("catalog-only layout aligns the fixed column and expands matching paths", async ({ page }) => {
  await page.setViewportSize({ width: 1050, height: 690 });
  await foundationFixture(page);
  await page.goto("/");
  const frame = await openFoundation(page);
  await expect(frame.getByRole("tablist")).toHaveCount(0);
  await expect(frame.getByRole("button", { name: "刷新", exact: true })).toHaveCount(1);
  const grid = frame.getByTestId("foundation-management");
  const main = grid.locator(".vxe-table--main-wrapper");
  await expect(main).toContainText("系统登记 · 生效中");
  await expect(main).toContainText("身份与权限");
  await expect(main).not.toContainText("registered");
  const search = frame.getByRole("textbox", { name: "搜索权限目录" });
  await search.fill("fixture-admin-get");
  await expect(main).toContainText("示例模块");
  await expect(main).toContainText("示例管理接口");
  await expect(main).not.toContainText("示例资源");
  await frame.getByRole("button", { name: "清空搜索" }).click();
  await frame.getByRole("combobox", { name: "节点类型" }).selectOption("details");
  await expect(main).toContainText("支持脱敏");
  await expect(main).not.toContainText("示例管理接口");
  await frame.getByRole("combobox", { name: "节点类型" }).selectOption("");
  await frame.getByRole("button", { name: "展开全部" }).click();
  await expect(main.locator(".vxe-body--row")).toHaveCount(6);
  await expect
    .poll(() =>
      grid.evaluate((element) => {
        const rows = (section: string) =>
          Array.from(element.querySelectorAll(section + " .vxe-body--row")).map((row) => ({
            id: row.getAttribute("rowid"),
            bottom: row.getBoundingClientRect().bottom,
            height: row.getBoundingClientRect().height,
          }));
        const left = rows(".vxe-table--main-wrapper");
        const right = rows(".vxe-table--fixed-right-wrapper");
        return (
          left.length === 6 &&
          right.length === 6 &&
          left.every(
            (row, i) =>
              row.id === right[i]?.id &&
              row.bottom === right[i]?.bottom &&
              row.height === right[i]?.height,
          )
        );
      }),
    )
    .toBe(true);
});

test("permission maintenance opens in the window settings with inline square controls", async ({
  page,
}) => {
  const state = await foundationFixture(page);
  await page.goto("/");
  const frame = await openFoundation(page);
  await page.getByRole("button", { name: "自动退役与分区维护", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "自动退役与分区维护" });
  await expect(dialog).toContainText("（成功）");
  await expect(dialog).toContainText("（执行中）");
  await expect(dialog.getByRole("button", { name: "最大化" })).toHaveCount(0);
  const rows = dialog.locator(".switch-row");
  await expect(rows).toHaveCount(2);
  for (const row of await rows.all()) {
    // 弹窗入场时的缩放会让边界框出现亚像素偏差，等实际渲染尺寸和对齐同时满足要求。
    await expect(async () => {
      const box = await row.getByRole("checkbox").boundingBox();
      const label = await row.locator("span").boundingBox();
      expect(box).toMatchObject({ width: 18, height: 18 });
      expect(Math.abs(box!.y + box!.height / 2 - label!.y - label!.height / 2)).toBeLessThan(2);
    }).toPass({ timeout: 5_000 });
  }
  await rows.first().getByRole("checkbox").uncheck();
  await dialog.getByRole("button", { name: "保存计划" }).click();
  await expect(dialog).toHaveCount(0);
  expect(JSON.parse(state.writes[0]!.body!)).toMatchObject({
    catalogRetirementEnabled: false,
    partitionsEnabled: true,
  });
});
