import { expect, test, type Route } from "@playwright/test";
import { openPermissions, permissionFixture, roleId } from "./helpers/permissionManagement";
import { minimizeAndRestore } from "./helpers/windowState";

test("permission cache layout shares snapshots across windows and applies pushed revocations", async ({
  page,
}) => {
  const state = await permissionFixture(page);
  const streams: Route[] = [];
  await page.route("**/api/identity/desktop/events?**", (route) => {
    streams.push(route);
  });
  let version = "a".repeat(64),
    fullRequests = 0,
    versionRequests = 0;
  const fields = ["code", "name", "description", "requireMfa", "grants"];
  await page.route("**/api/identity/admin/access**", async (route) => {
    const url = new URL(route.request().url());
    if (!url.searchParams.has("permissionSnapshot")) return route.fallback();
    if (url.searchParams.get("versionOnly") === "true") {
      versionRequests++;
      return route.fulfill({ json: { version } });
    }
    fullRequests++;
    const permissions = [
      "identity.role/read",
      "identity.role/create",
      "identity.role/edit",
      "identity.role/delete",
      "identity.permission/read",
      "desktop.package/read",
    ];
    return route.fulfill({
      json: {
        version,
        entries: permissions.map((permission) => {
          const [resource, action] = permission.split("/");
          return {
            resource,
            action,
            resourceFields: resource === "identity.role" ? fields : [],
            visibleFields:
              resource === "identity.role"
                ? fields.filter((field) => version.startsWith("a") || field !== "description")
                : [],
            plaintextFields: resource === "identity.role" ? fields : [],
            editableFields: [],
            querySchema: null,
          };
        }),
      },
    });
  });
  await page.goto("/");
  let opened = await openPermissions(page);
  await expect(
    opened.frame.locator(".vxe-header--column").filter({ hasText: "角色说明" }).first(),
  ).toBeVisible();
  await opened.win.getByRole("button", { name: "关闭窗口", exact: true }).click();
  await expect(opened.win).toHaveCount(0);
  opened = await openPermissions(page);
  // 窗口挂载可能早于权限版本请求, 等待受权限控制的列再次可见
  await expect(
    opened.frame.locator(".vxe-header--column").filter({ hasText: "角色说明" }).first(),
  ).toBeVisible();
  expect(fullRequests).toBe(1);
  expect(versionRequests).toBe(1);
  version = "b".repeat(64);
  delete state.roles[0]!.description;
  await expect.poll(() => streams.length).toBe(1);
  await streams[0]!.fulfill({
    contentType: "text/event-stream",
    body: `data: ${JSON.stringify({ version: 1, eventId: "permission-change", cursor: "1", type: "control.changed", resource: "permissions", occurredAt: "2026-10-14T00:00:00Z" })}\n\n`,
  });
  await expect(
    opened.frame.locator(".vxe-header--column").filter({ hasText: "角色说明" }),
  ).toHaveCount(0);
  await expect.poll(() => fullRequests).toBe(2);
  expect(versionRequests).toBe(2);
});

test("resource grant layout grants a single module and persists without expanding unrelated resources", async ({
  page,
}) => {
  const state = await permissionFixture(page);
  await page.goto("/");
  const { frame } = await openPermissions(page);
  await frame.getByTestId("create-role").click();
  const editor = frame.getByRole("dialog", { name: "新建角色", exact: true });
  await editor.getByRole("textbox", { name: "角色代码", exact: true }).fill("resource-grant");
  await editor.getByRole("textbox", { name: "角色名称", exact: true }).fill("资源全部授权");
  await editor.getByRole("button", { name: "一键赋予用户管理全部权限", exact: true }).click();
  await expect(
    editor.getByRole("checkbox", { name: "授予归档权限，操作代码 archive", exact: true }),
  ).toBeChecked();
  await editor.getByRole("combobox", { name: "按模块筛选权限" }).selectOption("user-management");
  await editor.getByRole("button", { name: "赋予当前模块全部权限", exact: true }).click();
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  const saved = state.roles.find((row) => row.code === "resource-grant")!;
  expect(saved.grants).toHaveLength(1);
  expect(saved.grants![0]).toMatchObject({
    resource: "identity.person",
    actions: ["read", "edit", "archive"],
    fields: expect.arrayContaining([
      expect.objectContaining({ field: "email", viewPlaintext: true, edit: true }),
    ]),
  });
  await page.reload();
  const reopened = await openPermissions(page);
  await expect(reopened.frame.getByText("资源全部授权", { exact: true }).first()).toBeVisible();
});

test("permissions module entry remains independent from package management", async ({ page }) => {
  await permissionFixture(page, [], { catalog: false });
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "角色权限" })).toHaveCount(0);
  await page.locator(".start-app").filter({ hasText: "模块管理" }).click();
  await expect(page.getByTestId("package-manager")).toBeVisible();
  await expect(page.getByRole("button", { name: "打开角色权限", exact: true })).toHaveCount(0);
});

test("installed permission package opens independently and remains read-only", async ({ page }) => {
  const state = await permissionFixture(page, ["read"]);
  await page.goto("/");
  const { frame } = await openPermissions(page);
  await expect(frame.getByText("审计角色", { exact: true }).first()).toBeVisible();
  await expect(frame.getByTestId("create-role")).toHaveCount(0);
  await expect(frame.getByRole("button", { name: "编辑", exact: true })).toHaveCount(0);
  await expect(frame.getByRole("button", { name: "删除", exact: true })).toHaveCount(0);
  await frame.getByRole("button", { name: "查看权限", exact: true }).first().click();
  const details = frame.getByRole("dialog", { name: "查看权限", exact: true });
  await details.getByTestId("grant-resource-identity.person").click();
  await expect(
    details.getByRole("checkbox", { name: "授予查看权限，操作代码 read", exact: true }),
  ).toBeDisabled();
  await expect(details.getByRole("textbox", { name: "角色名称", exact: true })).toBeDisabled();
  await expect(details.getByRole("button", { name: "保存", exact: true })).toHaveCount(0);
  await details.getByRole("button", { name: "关闭", exact: true }).last().click();
  await expect(details).not.toBeVisible();
  expect(state.writes).toHaveLength(0);
});

test("create role writes selected module actions and fields then reads persisted result", async ({
  page,
}) => {
  const state = await permissionFixture(page);
  await page.goto("/");
  const { frame } = await openPermissions(page);
  await frame.getByTestId("create-role").click();
  const editor = frame.getByRole("dialog", { name: "新建角色", exact: true });
  await editor.getByRole("textbox", { name: "角色代码", exact: true }).fill("support");
  await editor.getByRole("textbox", { name: "角色名称", exact: true }).fill("客服角色");
  await editor.getByRole("combobox", { name: "按模块筛选权限" }).selectOption("user-management");
  await editor.getByTestId("grant-resource-identity.person").click();
  await editor.getByRole("checkbox", { name: "授予查看权限，操作代码 read", exact: true }).check();
  await editor
    .getByRole("checkbox", {
      name: "显示名称 明文查看，字段代码 displayName",
      exact: true,
    })
    .check();
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  await expect(frame.getByText("客服角色", { exact: true }).first()).toBeVisible();
  expect(state.writes[0]?.body).toMatchObject({
    code: "support",
    name: "客服角色",
    grants: [
      {
        resource: "identity.person",
        actions: ["read"],
        fields: expect.arrayContaining([
          expect.objectContaining({ field: "displayName", viewPlaintext: true }),
        ]),
      },
    ],
  });
  expect(
    state.roles
      .find((row) => row.code === "support")
      ?.grants?.some((grant) => grant.resource === "desktop.package"),
  ).toBe(false);
});

test("module upgrade and filters preserve unrelated grants, conflict drafts and minimize state", async ({
  page,
}) => {
  const state = await permissionFixture(page);
  await page.goto("/");
  const { win, frame } = await openPermissions(page);
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "个性化", exact: true }).click();
  const settings = page.getByRole("dialog", { name: "桌面个性化" });
  await settings.getByRole("radio", { name: "暗色", exact: true }).check();
  await settings.getByRole("button", { name: "保存", exact: true }).click();
  await expect(settings).not.toBeVisible();
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "dark");
  await frame.getByRole("button", { name: "编辑", exact: true }).first().click();
  const editor = frame.getByRole("dialog", { name: "编辑角色", exact: true });
  await editor.getByRole("textbox", { name: "角色名称", exact: true }).fill("审计角色新版");
  await editor.getByRole("combobox", { name: "按模块筛选权限" }).selectOption("user-management");
  await editor.getByTestId("grant-resource-identity.person").click();
  await editor.getByRole("checkbox", { name: "授予查看权限，操作代码 read", exact: true }).check();
  state.modules[0]!.version = "1.1.0";
  state.modules[0]!.optionalPermissions!.push("identity.person/archive");
  state.modules[0]!.enabled = false;
  await editor.getByRole("button", { name: "刷新权限目录", exact: true }).click();
  await expect(
    editor.getByRole("checkbox", { name: "授予归档权限，操作代码 archive", exact: true }),
  ).not.toBeChecked();
  await minimizeAndRestore(page, win, "角色权限");
  await expect(editor.getByRole("textbox", { name: "角色名称", exact: true })).toHaveValue(
    "审计角色新版",
  );
  const beforeToast = await editor
    .locator(".modal-body")
    .evaluate((el) => ({ height: el.clientHeight, scroll: el.scrollTop }));
  state.writeStatus = 409;
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor.getByRole("alert")).toContainText("角色已发生变化");
  await expect
    .poll(() =>
      editor.getByRole("alert").evaluate((el) => {
        const bounds = el.getBoundingClientRect();
        const body = el.closest(".modal-body")!.getBoundingClientRect();
        return bounds.top >= body.top && bounds.bottom <= body.bottom;
      }),
    )
    .toBe(true);
  await expect(editor.getByRole("textbox", { name: "角色名称", exact: true })).toHaveValue(
    "审计角色新版",
  );
  await expect
    .poll(() =>
      editor.evaluate((el) => {
        const footer = el.querySelector(".modal-footer")!.getBoundingClientRect();
        return (
          footer.bottom <= innerHeight &&
          el.scrollHeight <= el.clientHeight + 1 &&
          document.documentElement.scrollWidth <= innerWidth
        );
      }),
    )
    .toBe(true);
  expect(
    await editor
      .locator(".modal-body")
      .evaluate((el) => ({ height: el.clientHeight, scroll: el.scrollTop })),
  ).toEqual(beforeToast);
  await expect(editor.locator(".field-permissions")).toHaveCSS("height", "112px");
  await page.screenshot({ path: "test-results/permission-management-toast.png" });
  await editor.getByRole("button", { name: "关闭提示", exact: true }).click();
  await expect(editor.getByRole("alert")).toHaveCount(0);
  await page.screenshot({ path: "test-results/permission-management-dark-editor.png" });
  state.writeStatus = 200;
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  expect(state.roles[0]?.grants).toEqual(
    expect.arrayContaining([
      expect.objectContaining({ resource: "legacy.report", actions: ["read"] }),
      expect.objectContaining({ resource: "identity.person", actions: ["read"] }),
    ]),
  );
  await expect(frame.getByText("审计角色新版", { exact: true }).first()).toBeVisible();
});

test("role projection, pagination and server denial remain authoritative", async ({ page }) => {
  const state = await permissionFixture(page);
  const original = state.roles[0]!;
  state.roles = Array.from({ length: 42 }, (_, index) => ({
    ...original,
    id: `40000000-0000-0000-0000-${String(index + 1).padStart(12, "0")}`,
    name: `角色 ${index + 1}`,
  }));
  await page.goto("/");
  const { frame, win } = await openPermissions(page);
  await expect(frame.getByText("角色 1", { exact: true }).first()).toBeVisible();
  await frame.locator(".vxe-pager--next-btn").click();
  await expect.poll(() => state.listQueries.at(-1)?.page).toBe(2);
  await expect(frame.getByRole("textbox", { name: "搜索角色" })).toHaveCount(0);
  const rowsHeight = await frame
    .locator(".vxe-table--body-inner-wrapper")
    .first()
    .evaluate((el) => el.clientHeight);
  await expect
    .poll(() => frame.locator(".vxe-toolbar").evaluate((el) => el.getBoundingClientRect().height))
    .toBeLessThanOrEqual(48);
  const queriesBefore = state.listQueries.length;
  await frame.getByRole("button", { name: "筛选角色", exact: true }).click();
  const filter = frame.getByRole("dialog", { name: "筛选角色", exact: true });
  await filter.getByRole("textbox", { name: "搜索角色" }).fill("未提交");
  await filter.getByRole("button", { name: "取消", exact: true }).click();
  await expect(filter).not.toBeVisible();
  expect(state.listQueries).toHaveLength(queriesBefore);
  await frame.getByRole("button", { name: "筛选角色", exact: true }).click();
  await expect(filter.getByRole("textbox", { name: "搜索角色" })).toHaveValue("");
  await filter.getByRole("textbox", { name: "搜索角色" }).fill("角色 42");
  await minimizeAndRestore(page, win, "角色权限");
  await expect(filter.getByRole("textbox", { name: "搜索角色" })).toHaveValue("角色 42");
  expect(state.listQueries).toHaveLength(queriesBefore);
  await page.screenshot({ path: "test-results/permission-role-filter.png" });
  await filter.getByRole("textbox", { name: "搜索角色" }).press("Enter");
  await expect(filter).not.toBeVisible();
  await expect(frame.getByText("角色 42", { exact: true }).first()).toBeVisible();
  expect(state.listQueries.at(-1)).toMatchObject({ page: 1, search: "角色 42" });
  await expect(frame.getByRole("button", { name: "筛选角色", exact: true })).toHaveAttribute(
    "aria-pressed",
    "true",
  );
  await frame.getByRole("button", { name: "筛选角色", exact: true }).click();
  await expect(filter.getByRole("textbox", { name: "搜索角色" })).toHaveValue("角色 42");
  await filter.getByRole("textbox", { name: "搜索角色" }).fill("其他条件");
  await filter.getByRole("button", { name: "重置", exact: true }).click();
  await expect(filter.getByRole("textbox", { name: "搜索角色" })).toHaveValue("角色 42");
  await filter.getByRole("textbox", { name: "搜索角色" }).press("Escape");
  await expect(filter).not.toBeVisible();
  await frame.getByRole("button", { name: "清空筛选", exact: true }).click();
  await expect(frame.getByText("角色 1", { exact: true }).first()).toBeVisible();
  expect(state.listQueries.at(-1)).toMatchObject({ page: 1, search: "" });
  await expect(frame.getByRole("button", { name: "筛选角色", exact: true })).toHaveAttribute(
    "aria-pressed",
    "false",
  );
  expect(
    await frame
      .locator(".vxe-table--body-inner-wrapper")
      .first()
      .evaluate((el) => el.clientHeight),
  ).toBe(rowsHeight);
  await expect
    .poll(() =>
      frame
        .locator(".table-row-actions:visible")
        .first()
        .evaluate((el) => {
          const cell = el.closest("td")!.getBoundingClientRect();
          return [...el.querySelectorAll("button")].every((button) => {
            const bounds = button.getBoundingClientRect();
            return (
              button.scrollHeight <= button.clientHeight &&
              bounds.left >= cell.left &&
              bounds.right <= cell.right
            );
          });
        }),
    )
    .toBe(true);
  await page.screenshot({ path: "test-results/permission-role-list.png" });
  state.listStatus = 403;
  await frame.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(frame.getByRole("alert")).toContainText("角色读取权限已收回");
  await expect(frame.getByText("角色 1", { exact: true })).toHaveCount(0);
  await expect(frame.getByTestId("foundation-management")).toBeVisible();
  await expect(frame.getByRole("tablist")).toHaveCount(0);
});

test("permission editor layout and partial field edits work without catalog or module-list access", async ({
  page,
}) => {
  const state = await permissionFixture(page, ["read", "edit"], {
    catalog: false,
    packages: false,
  });
  state.roles[0] = { id: roleId, code: "limited", name: "受限角色", editableFields: ["name"] };
  await page.goto("/");
  const { frame, win } = await openPermissions(page);
  await frame.getByRole("button", { name: "编辑", exact: true }).first().click();
  const editor = frame.getByRole("dialog", { name: "编辑角色", exact: true });
  await editor.getByRole("textbox", { name: "角色名称", exact: true }).fill("受限角色改名");
  await expect
    .poll(() =>
      editor.evaluate((el) => {
        const footer = el.querySelector(".modal-footer")!.getBoundingClientRect();
        return footer.bottom <= innerHeight && el.scrollHeight <= el.clientHeight + 1;
      }),
    )
    .toBe(true);
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  expect(state.writes[0]?.body).toEqual({ name: "受限角色改名" });
  const handle = await win.locator(".resize-se").boundingBox();
  if (!handle) throw new Error("Missing resize handle");
  await page.mouse.move(handle.x + handle.width / 2, handle.y + handle.height / 2);
  await page.mouse.down();
  await page.mouse.move(0, 0, { steps: 10 });
  await page.mouse.up();
  await expect
    .poll(() =>
      frame
        .locator(".vxe-pager")
        .evaluate((el) => el.getBoundingClientRect().bottom <= innerHeight),
    )
    .toBe(true);
  await page.screenshot({ path: "test-results/permission-management-minimum.png" });
});

test("module choices load all pages and role deletion preserves conflicts before 204 success", async ({
  page,
}) => {
  const state = await permissionFixture(page);
  const original = state.modules[0]!;
  state.modules = Array.from({ length: 101 }, (_, index) => ({
    ...original,
    appId: `module-${index + 1}`,
    name: `模块 ${index + 1}`,
  }));
  await page.goto("/");
  const { frame } = await openPermissions(page);
  await frame.getByRole("button", { name: "查看权限", exact: true }).first().click();
  const details = frame.getByRole("dialog", { name: "查看权限", exact: true });
  await details.getByRole("combobox", { name: "按模块筛选权限" }).selectOption("module-101");
  expect(state.moduleQueries).toEqual(
    expect.arrayContaining([
      { offset: 0, limit: 100 },
      { offset: 100, limit: 100 },
    ]),
  );
  await details.getByRole("button", { name: "关闭", exact: true }).last().click();
  await expect(frame.locator(".table-row-actions").first()).toBeVisible();
  await frame
    .locator(".table-row-actions")
    .first()
    .getByRole("button", { name: "删除", exact: true })
    .click();
  const dialog = frame.getByRole("dialog", { name: "删除角色", exact: true });
  state.writeStatus = 409;
  await dialog.getByRole("button", { name: "删除", exact: true }).click();
  await expect(dialog.getByRole("alert")).toContainText("角色已发生变化");
  expect(state.roles).toHaveLength(1);
  state.writeStatus = 200;
  await dialog.getByRole("button", { name: "删除", exact: true }).click();
  await expect(dialog).not.toBeVisible();
  await expect(frame.getByText("审计角色", { exact: true })).toHaveCount(0);
  expect(state.writes.at(-1)).toMatchObject({
    method: "DELETE",
    path: `/api/identity/admin/roles/${roleId}`,
  });
  expect(state.roles).toHaveLength(0);
});

test("dynamic role filters and remote sorting reach the list request", async ({ page }) => {
  const state = await permissionFixture(page, ["read"]);
  await page.goto("/");
  const { frame } = await openPermissions(page);
  await frame.getByRole("button", { name: "高级筛选", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "筛选角色", exact: true });
  await dialog.getByRole("textbox", { name: "角色名称", exact: true }).fill("审计");
  await dialog.getByRole("button", { name: "应用", exact: true }).click();
  await expect
    .poll(() => {
      const value = state.listQueries.at(-1)?.resourceQuery;
      return value ? JSON.parse(value).filters?.[0]?.field : undefined;
    })
    .toBe("name");
  await frame
    .locator(".vxe-header--column")
    .filter({ hasText: "角色名称", visible: true })
    .locator(".vxe-sort--asc-btn")
    .click();
  await expect
    .poll(() => {
      const value = state.listQueries.at(-1)?.resourceQuery;
      if (!value) return false;
      const query = JSON.parse(value);
      return (
        query.filters?.[0]?.field === "name" &&
        query.filters[0].operator === "contains" &&
        query.filters[0].value === "审计" &&
        query.sort?.[0]?.field === "name" &&
        query.sort[0].direction === "asc"
      );
    })
    .toBe(true);
  expect(state.listQueries.at(-1)?.page).toBe(1);
});

test("role permissions share a keyboard rail and reload the catalog for the next role editor", async ({
  page,
}) => {
  const state = await permissionFixture(page);
  await page.goto("/");
  const { frame } = await openPermissions(page);
  const role = frame.getByRole("tab", { name: "角色管理" });
  const catalog = frame.getByRole("tab", { name: "权限配置" });
  await expect(role).toHaveAttribute("aria-selected", "true");
  await expect(frame.getByRole("button", { name: "刷新", exact: true })).toHaveCount(1);
  await frame.getByRole("button", { name: "收起左侧导航栏" }).click();
  await expect(frame.locator(".role-perm-nav-rail")).toHaveCSS("width", "52px");
  await role.press("End");
  await expect(catalog).toBeFocused();
  await expect(frame.getByText("用户管理", { exact: true }).first()).toBeVisible();
  state.catalog.items[0]!.name = "更新后的用户管理";
  await catalog.press("Home");
  await expect(role).toBeFocused();
  await frame.getByRole("button", { name: "查看权限", exact: true }).first().click();
  await expect(frame.getByTestId("grant-resource-identity.person")).toContainText(
    "更新后的用户管理",
  );
});
