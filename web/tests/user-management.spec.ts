import { readFile } from "node:fs/promises";
import { expect, test, type Page, type FrameLocator } from "@playwright/test";
import type { AppManifest } from "@desktop/core";
import { fixtureCatalog, installSession, json } from "./helpers/session";
import { minimizeAndRestore } from "./helpers/windowState";

type PersonAction =
  | "read"
  | "create"
  | "edit"
  | "archive"
  | "reset-password"
  | "reset-mfa"
  | "unlock";

test.use({ trace: "off", screenshot: "off" });
interface UserRecord {
  linuxUid?: number;
  linuxGid?: number;
  linuxGroups?: string[];
  loginShell?: string;
  homeDirectory?: string;
  allowSudo?: boolean;
  isSuperAdmin?: boolean;
  id: string;
  editableFields: string[];
  username?: string;
  displayName?: string;
  email?: string | null;
  phoneNumber?: string | null;
  birthday?: string | null;
  lastLoginAt?: string | null;
  lastLoginIp?: string | null;
  roleIds?: string[];
  isActive?: boolean;
  isArchived?: boolean;
  allowMultipleSessions?: boolean;
  maxSessions?: number;
}

const app: AppManifest = {
  id: "user-management",
  packageName: "@mistyberry/user-management",
  name: "用户管理",
  description: "管理平台管理员账号、组织与认证状态",
  icon: "UserRound",
  version: "1.2.0",
  entryUrl: "http://127.0.0.1:5684/",
  protocolVersion: 1,
  permissions: ["identity.person/read"],
  optionalPermissions: [
    "identity.person/create",
    "identity.person/edit",
    "identity.person/archive",
    "identity.person/reset-password",
    "identity.person/reset-mfa",
    "identity.person/unlock",
    "identity.role/read",
    "identity.session/read",
    "identity.session/revoke",
    "identity.device/read",
    "identity.device/revoke",
  ],
  userManagement: true,
  defaultSize: { width: 1100, height: 720 },
  minSize: { width: 800, height: 520 },
};

async function fixture(page: Page, personActions: PersonAction[], defaultSize = app.defaultSize) {
  await installSession(page);
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) => {
    const catalog = structuredClone(fixtureCatalog);
    catalog.apps.push({ ...app, defaultSize });
    return json(route, catalog);
  });
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) => {
    const url = new URL(route.request().url());
    return json(route, {
      isHighestAdministrator: false,
      permissions: [
        ...(personActions.length ? [{ resource: "identity.person", actions: personActions }] : []),
        { resource: "identity.role", actions: ["read"] },
      ],
      ...(url.searchParams.get("queryResource") === "identity.person"
        ? {
            querySchema: {
              resource: "identity.person",
              action: "read",
              fields: [
                {
                  name: "displayName",
                  label: "显示名称",
                  valueType: "text",
                  operators: ["contains"],
                  sortable: true,
                },
              ],
              view: {
                filters: [
                  {
                    field: "displayName",
                    label: "显示名称",
                    control: "text",
                    operator: "contains",
                  },
                ],
                sortableFields: ["displayName"],
                defaultSort: [{ field: "displayName", direction: "asc" }],
              },
            },
          }
        : {}),
    });
  });
  const state = {
    details: [] as string[],
    editAccess: [] as string[],
    users: [
      {
        id: "810000000000000010",
        editableFields: [
          "username",
          "displayName",
          "email",
          "phoneNumber",
          "birthday",
          "roleIds",
          "isActive",
          "allowMultipleSessions",
          "maxSessions",
        ],
        username: "auditor",
        displayName: "审计员",
        email: "auditor@example.test",
        phoneNumber: "+8613800138000",
        birthday: "2000-02-29",
        lastLoginAt: "2026-10-18T01:42:00Z",
        lastLoginIp: "192.0.2.18",
        roleIds: ["830000000000000010", "830000000000000011"],
        linuxUid: 1000,
        linuxGid: 1001,
        linuxGroups: ["audit", "operators"],
        loginShell: "/bin/bash",
        homeDirectory: "/home/auditor",
        allowSudo: true,
        isSuperAdmin: false,
        isActive: true,
        isArchived: false,
        allowMultipleSessions: false,
        maxSessions: 5,
      },
    ] as UserRecord[],
    writes: [] as Array<{ path: string; body: unknown }>,
    listQueries: [] as Array<{
      page: number;
      pageSize: number;
      search: string;
      resourceQuery?: string;
    }>,
    listStatus: 200,
    listGate: Promise.resolve(),
    updateStatus: 200,
  };
  await page.route("**/api/identity/admin/**", async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    if (path === "/api/identity/admin/access") return route.fallback();
    if (path === "/api/identity/admin/people" && request.method() === "GET") {
      await state.listGate;
      if (state.listStatus !== 200)
        return json(route, { code: "permission_denied", message: "用户读取权限已收回" }, 403);
      const search = (url.searchParams.get("search") ?? "").toLowerCase();
      const pageNumber = Number(url.searchParams.get("page") ?? 1);
      const pageSize = Number(url.searchParams.get("pageSize") ?? 20);
      state.listQueries.push({
        page: pageNumber,
        pageSize,
        search,
        resourceQuery: url.searchParams.get("resourceQuery") ?? undefined,
      });
      const rows = state.users.filter((user) =>
        `${user.username ?? ""} ${user.displayName ?? ""}`.toLowerCase().includes(search),
      );
      return json(route, {
        items: rows.slice((pageNumber - 1) * pageSize, pageNumber * pageSize),
        total: rows.length,
      });
    }
    if (path === "/api/identity/admin/people/create-access") {
      return json(route, {
        editableFields: [
          "username",
          "displayName",
          "email",
          "phoneNumber",
          "birthday",
          "roleIds",
          "allowMultipleSessions",
          "maxSessions",
        ],
      });
    }
    if (path === "/api/identity/admin/roles")
      return json(route, {
        items: [
          { id: "830000000000000010", name: "审计角色" },
          { id: "830000000000000011", name: "日志管理员" },
        ],
        total: 2,
      });
    const match = path.match(/\/api\/identity\/admin\/people\/([^/]+)(?:\/(.*))?$/);
    if (match) {
      const [, id, action] = match;
      const user = state.users.find((item) => item.id === id);
      if (request.method() === "GET" && action === "edit-access") {
        state.editAccess.push(id!);
        return json(route, { id, editableFields: user?.editableFields ?? [] });
      }
      if (request.method() === "GET" && !action) {
        state.details.push(id!);
        return user ? json(route, user) : json(route, { message: "用户不存在" }, 404);
      }
      const body = request.postDataJSON();
      state.writes.push({ path, body });
      if (state.updateStatus === 409)
        return json(
          route,
          { code: "login_identifier_exists", message: "邮箱已被其他用户使用" },
          409,
        );
      if (request.method() === "PUT" && user) Object.assign(user, body);
      if (action === "archive" && user) user.isArchived = true;
      if (action === "reset-password") return json(route, { temporaryPassword: "Once-Only-9!" });
      return json(route, { id });
    }
    if (path === "/api/identity/admin/people" && request.method() === "POST") {
      const body = request.postDataJSON() as Partial<UserRecord> & { username: string };
      state.writes.push({ path, body });
      const created: UserRecord = {
        id: "810000000000000020",
        editableFields: [],
        isActive: true,
        isArchived: false,
        ...body,
        displayName: body.displayName ?? body.username,
      };
      state.users.push(created);
      return json(route, { id: created.id, temporaryPassword: "Created-Once-8!" });
    }
    return route.fallback();
  });
  return state;
}

async function openUsers(page: Page) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "用户管理" }).click();
  const win = page.locator(".desktop-window", { hasText: "用户管理" });
  const frame = page.frameLocator('iframe[aria-label="用户管理"]');
  await expect(frame.getByTestId("user-management")).toBeVisible();
  return { win, frame };
}

test("read permission controls the module entry and read-only UI", async ({ page }) => {
  await fixture(page, []);
  await page.goto("/");
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await expect(page.locator(".start-app").filter({ hasText: "用户管理" })).toHaveCount(0);

  await fixture(page, ["read"]);
  await page.reload();
  const { frame } = await openUsers(page);
  await expect(frame.getByText("审计员", { exact: true }).first()).toBeVisible();
  await expect(frame.getByTestId("create-user")).toHaveCount(0);
  await expect(frame.getByTestId("sync-linux-users")).toHaveCount(0);
  await expect(frame.locator(".user-directory [aria-selected=true]")).toHaveCount(1);
  await expect(frame.locator(".user-hero-actions button")).toHaveCount(0);
  const detail = frame.locator(".user-detail-pane");
  await expect(detail.locator(".linux-pill.role")).toHaveText(["审计角色", "日志管理员"]);
  await expect(detail.locator(".linux-pill.neutral")).toHaveText(["audit", "operators"]);
  await expect(detail).toContainText("单会话限制");
  await expect(frame.getByRole("button", { name: "编辑", exact: true })).toHaveCount(0);
});

test("field projection, conflict draft and minimization preserve authoritative editor state", async ({
  page,
}) => {
  const state = await fixture(page, ["read", "edit"]);
  delete state.users[0]!.email;
  await page.goto("/");
  const { win, frame } = await openUsers(page);
  await expect(frame.locator("dl > div").filter({ hasText: "邮箱" }).locator("dd")).toHaveText(
    "无查看权限",
  );
  await frame.getByRole("button", { name: "编辑", exact: true }).click();
  const editor = frame.getByRole("dialog", { name: "编辑用户" });
  const name = editor.getByRole("textbox", { name: "显示名称" });
  await name.fill("冲突草稿");
  await minimizeAndRestore(page, win, "用户管理");
  await expect(name).toHaveValue("冲突草稿");
  state.updateStatus = 409;
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor.getByText(/邮箱已被其他用户使用/)).toBeVisible();
  await expect(name).toHaveValue("冲突草稿");
  state.updateStatus = 200;
  await editor.getByRole("button", { name: "取消", exact: true }).click();
  await frame.getByRole("button", { name: "编辑", exact: true }).click();
  await editor.getByRole("textbox", { name: "显示名称" }).fill("已保存名称");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(frame.getByText("已保存名称", { exact: true }).first()).toBeVisible();
  expect(state.writes.at(-1)).toMatchObject({ body: { displayName: "已保存名称" } });
  state.listStatus = 403;
  await frame.getByRole("button", { name: "刷新用户", exact: true }).click();
  await expect(frame.getByText("用户读取权限已收回", { exact: true })).toBeVisible();
  await expect(frame.locator(".user-workspace, [role=dialog], .user-hero-name")).toHaveCount(0);
});

test("a forbidden refresh clears the selected user and closes a pending filter dialog", async ({
  page,
}) => {
  const state = await fixture(page, ["read", "edit"]);
  await page.goto("/");
  const { frame } = await openUsers(page);
  await expect(frame.locator(".user-hero-name")).toHaveText("审计员");
  let release!: () => void;
  state.listGate = new Promise<void>((resolve) => {
    release = resolve;
  });
  state.listStatus = 403;
  await frame.getByLabel("刷新用户").click();
  await frame.getByRole("button", { name: "高级筛选" }).click();
  const dialog = frame.getByRole("dialog", { name: "筛选用户" });
  await expect(dialog).toBeVisible();
  release();
  await expect(frame.getByRole("alert")).toContainText("用户读取权限已收回");
  await expect(dialog).toBeHidden();
  await expect(frame.locator(".user-directory-item, .user-detail-pane")).toHaveCount(0);
});

test("server pagination and search reset the query to the first page", async ({ page }) => {
  const state = await fixture(page, ["read"]);
  for (let index = 1; index <= 21; index += 1)
    state.users.push({
      id: `840000${String(index).padStart(12, "0")}`,
      editableFields: [],
      username: `operator-${index}`,
      displayName: `操作员 ${index}`,
    });
  await page.goto("/");
  const { frame } = await openUsers(page);
  await frame.locator(".directory-pager-next").click();
  await expect.poll(() => state.listQueries.at(-1)?.page).toBe(2);
  await frame.getByRole("textbox", { name: "搜索用户" }).fill("operator-21");
  await frame.getByRole("button", { name: "查询用户" }).click();
  await expect
    .poll(() => state.listQueries.at(-1))
    .toMatchObject({ page: 1, search: "operator-21" });
  await expect(frame.getByRole("option", { name: /operator-21/ })).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await expect(frame.locator(".directory-pager-next")).toHaveCount(0);
  await frame.getByLabel("搜索用户").fill("missing");
  await frame.getByLabel("查询用户").click();
  await expect(frame.getByText("未找到匹配的用户")).toBeVisible();
  await frame.getByRole("button", { name: "清空筛选条件" }).click();
  await expect(frame.locator(".directory-pager-prev")).toBeDisabled();
  await expect(frame.locator(".directory-pager")).toContainText("共 22 人");
  await frame.locator(".directory-pager-next").click();
  await expect(frame.locator(".directory-pager-next")).toBeDisabled();
  await frame.getByLabel("切换为降序").click();
  await expect.poll(() => state.listQueries.at(-1)?.page).toBe(1);
});

test("user create and security operations use authoritative metadata", async ({ page }) => {
  const state = await fixture(page, [
    "read",
    "create",
    "edit",
    "archive",
    "reset-password",
    "reset-mfa",
    "unlock",
  ]);
  await page.goto("/");
  const { win, frame } = await openUsers(page);
  await expect
    .poll(() =>
      frame
        .locator(".directory-pager")
        .evaluate((pager) => pager.getBoundingClientRect().bottom <= innerHeight + 1),
    )
    .toBe(true);
  await expect
    .poll(() =>
      win.evaluate((element) => element.getBoundingClientRect().bottom <= innerHeight - 40),
    )
    .toBe(true);
  await frame.getByTestId("create-user").click();
  const editor = frame.getByRole("dialog", { name: "新建用户" });
  await expect
    .poll(() =>
      editor.evaluate((dialog) => {
        const footer = dialog.querySelector(".modal-footer")?.getBoundingClientRect();
        const bounds = dialog.getBoundingClientRect();
        return Boolean(footer && footer.bottom <= bounds.bottom && bounds.bottom <= innerHeight);
      }),
    )
    .toBe(true);
  await editor.getByRole("textbox", { name: "用户名" }).fill("new_operator");
  await editor.getByRole("textbox", { name: "显示名称" }).fill("新操作员");
  await editor.getByRole("checkbox", { name: "允许多个会话" }).check();
  await editor.getByRole("spinbutton", { name: "最大并发会话数" }).fill("3");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  const password = frame.getByRole("dialog", { name: "一次性临时密码" });
  await expect(password.getByText("Created-Once-8!", { exact: true })).toBeVisible();
  await password.getByRole("button", { name: "我已安全保存", exact: true }).click();
  await expect(frame.getByRole("option", { name: /new_operator/ })).toBeVisible();
  expect(state.writes[0]?.body).toMatchObject({
    username: "new_operator",
    displayName: "新操作员",
    allowMultipleSessions: true,
    maxSessions: 3,
  });

  const actions = frame.locator(".user-hero-actions");
  await expect(actions).toBeVisible();
  await actions.getByRole("button", { name: "停用", exact: true }).click();
  await expect(frame.getByText("已停用", { exact: true }).first()).toBeVisible();
  expect(state.writes.at(-1)).toMatchObject({ body: { isActive: false } });

  await expect(actions).toBeVisible();
  await expect(actions.getByRole("button")).toHaveText(["编辑", "启用", "更多"]);
  await actions.getByRole("button", { name: "启用", exact: true }).click();
  await expect(actions.getByRole("button", { name: "停用" })).toBeVisible();
  expect(state.writes.at(-1)).toMatchObject({ body: { isActive: true } });
  await actions.getByRole("button", { name: "更多" }).click();
  await frame.getByRole("menuitem", { name: "重置密码", exact: true }).click();
  const reset = frame.getByRole("dialog", { name: /重置密码/ });
  await reset.getByRole("textbox", { name: "操作原因" }).fill("员工请求重置");
  await reset.getByRole("textbox", { name: "核验说明" }).fill("已电话复核身份");
  await reset.getByRole("button", { name: "重置密码", exact: true }).click();
  await expect(frame.getByText("Once-Only-9!", { exact: true })).toBeVisible();
  expect(state.writes.at(-1)).toEqual({
    path: "/api/identity/admin/people/810000000000000010/reset-password",
    body: { reason: "员工请求重置", verificationNote: "已电话复核身份" },
  });
  await frame
    .getByRole("dialog", { name: "一次性临时密码" })
    .getByRole("button", { name: "我已安全保存", exact: true })
    .click();

  for (const [label, action] of [
    ["解锁", "unlock"],
    ["重置 MFA", "reset-mfa"],
    ["归档", "archive"],
  ] as const) {
    await actions.getByRole("button", { name: "更多" }).click();
    await frame.getByRole("menuitem", { name: label, exact: true }).click();
    const dialog = frame.getByRole("dialog", { name: new RegExp(label) });
    await dialog.getByLabel("操作原因").fill("操作请求");
    await dialog.getByLabel("核验说明").fill("已核验");
    await dialog.locator(".modal-footer .primary").click();
    await expect(dialog).toBeHidden();
    expect(state.writes.at(-1)).toEqual({
      path: "/api/identity/admin/people/810000000000000010/" + action,
      body: { reason: "操作请求", verificationNote: "已核验" },
    });
  }
  await expect(frame.locator(".user-hero-card")).toContainText("已归档");
  await expect(actions).toHaveCount(0);
});

async function workspaceMetrics(frame: FrameLocator) {
  return frame.locator(".user-workspace").evaluate((el) => ({
    selected: el.querySelector("[aria-selected=true]")?.getAttribute("data-testid"),
    height: el.clientHeight,
    top: el.querySelector(".directory-list")?.scrollTop,
    details: el.querySelector(".user-detail-pane")?.scrollTop,
    pager: el.querySelector(".directory-pager")?.textContent,
  }));
}

test("optional user profile modal layout overlays the directory and persists nullable details", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1744, height: 1000 });
  test.setTimeout(90_000);
  const state = await fixture(page, ["read", "edit", "create"]);
  const example = state.users[0]!;
  state.users = Array.from({ length: 45 }, (_, index) => ({
    ...example,
    id: `840000${String(index + 1).padStart(12, "0")}`,
    username: `operator-${index + 1}`,
  }));
  await page.goto("/");
  const { win, frame } = await openUsers(page);
  await frame.locator(".directory-pager-next").click();
  await expect.poll(() => state.listQueries.at(-1)?.page).toBe(2);
  await frame.getByTestId("user-item-" + state.users[25]!.id).click();
  const body = frame.locator(".directory-list");
  await body.evaluate((el) => (el.scrollTop = 100));
  const before = await workspaceMetrics(frame);
  expect(state.details).toHaveLength(0);
  const queries = state.listQueries.length;
  await frame.getByRole("button", { name: "编辑", exact: true }).first().click();
  const editor = frame.getByRole("dialog", { name: "编辑用户", exact: true });
  await expect(editor).toBeVisible();
  expect(await workspaceMetrics(frame)).toEqual(before);
  expect(state.details).toEqual([state.users[25]!.id]);
  expect(state.editAccess).toEqual(state.details);
  expect(state.listQueries.length).toBe(queries);
  expect(await editor.evaluate((element) => getComputedStyle(element).position)).toBe("fixed");
  const phone = editor.getByRole("textbox", { name: "手机号" });
  const birthday = editor.getByRole("textbox", { name: "生日" });
  await expect(phone).toHaveValue("+8613800138000");
  await expect(birthday).toHaveValue("2000-02-29");
  await expect(phone).not.toHaveAttribute("required");
  await expect(birthday).not.toHaveAttribute("required");
  await expect(editor.getByRole("region", { name: "登录记录" })).toContainText("2026-10-18");
  await expect(editor.getByRole("region", { name: "登录记录" }).locator("input")).toHaveCount(0);
  await expect(editor.getByRole("region", { name: "登录记录" })).toContainText("192.0.2.18");
  await phone.fill("13800138001");
  await editor.getByRole("button", { name: "重置", exact: true }).click();
  await expect(phone).toHaveValue("+8613800138000");
  await phone.fill("");
  await birthday.fill("");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  expect(state.writes.at(-1)?.body).toEqual({ phoneNumber: null, birthday: null });
  await expect.poll(() => state.listQueries.length).toBeGreaterThan(queries);
  expect(state.listQueries.at(-1)?.page).toBe(2);
  await expect(frame.getByTestId("user-item-" + state.users[25]!.id)).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await expect(frame.locator("dl > div").filter({ hasText: "手机号" }).locator("dd")).toHaveText(
    "—",
  );
  await frame.getByRole("button", { name: "编辑", exact: true }).first().click();
  await expect(phone).toHaveValue("");
  await expect(birthday).toHaveValue("");
  await phone.fill("+8613900139000");
  await birthday.fill("2000-02-29");
  await editor.getByRole("button", { name: "保存", exact: true }).click();
  await expect(editor).not.toBeVisible();
  expect(state.writes.at(-1)?.body).toEqual({
    phoneNumber: "+8613900139000",
    birthday: "2000-02-29",
  });
  await frame.getByRole("button", { name: "编辑", exact: true }).first().click();
  await expect(phone).toHaveValue("+8613900139000");
  await expect(birthday).toHaveValue("2000-02-29");
  await editor.getByRole("button", { name: "取消", exact: true }).click();
  await expect(editor).not.toBeVisible();
  const stable = await workspaceMetrics(frame);
  const stableScroll = await body.evaluate((element) => ({
    top: element.scrollTop,
    left: element.scrollLeft,
  }));
  await frame.getByRole("button", { name: "编辑", exact: true }).click();
  await editor.getByRole("button", { name: "最大化", exact: true }).click();
  expect(await workspaceMetrics(frame)).toEqual(stable);
  await editor.getByRole("button", { name: "还原窗口", exact: true }).click();
  await editor.getByRole("button", { name: "取消", exact: true }).click();
  await expect(editor).not.toBeVisible();
  expect(
    await body.evaluate((element) => ({ top: element.scrollTop, left: element.scrollLeft })),
  ).toEqual(stableScroll);

  await win.getByRole("button", { name: "最大化", exact: true }).click();
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.getByRole("button", { name: "个性化", exact: true }).click();
  const preferences = page.getByRole("dialog", { name: "桌面个性化" });
  await preferences.getByRole("radio", { name: "暗色", exact: true }).check();
  await preferences.getByRole("button", { name: "紫罗兰", exact: true }).click();
  await preferences.getByRole("button", { name: "保存", exact: true }).click();
  await expect(frame.locator("html")).toHaveAttribute("data-theme", "dark");
  await expect(preferences).not.toBeVisible();
  await frame.getByRole("button", { name: "编辑", exact: true }).first().click();
  await expect(editor).toHaveCSS("opacity", "1");

  await expect
    .poll(() =>
      editor
        .locator(".user-form-grid")
        .evaluate((element) => getComputedStyle(element).gridTemplateColumns.split(" ").length),
    )
    .toBe(2);
  await editor.getByRole("button", { name: "取消", exact: true }).click();
});

test("keyboard navigation and refresh keep the selected profile without detail calls", async ({
  page,
}) => {
  const state = await fixture(page, ["read", "edit"]);
  const sample = state.users[0]!;
  state.users = Array.from({ length: 4 }, (_, index) => ({
    ...sample,
    id: String(81000 + index),
    displayName: "操作员" + index,
  }));
  await page.goto("/");
  const { frame } = await openUsers(page);
  const selected = frame.locator(".user-directory-item[aria-selected=true]");
  await selected.focus();
  for (const [key, index] of [
    ["ArrowDown", 1],
    ["End", 3],
    ["ArrowUp", 2],
    ["Home", 0],
    ["End", 3],
  ] as const) {
    await selected.press(key);
    await expect(selected).toBeFocused();
    await expect(frame.locator(".user-hero-name")).toHaveText("操作员" + index);
  }
  const refresh = frame.getByLabel("刷新用户");
  state.users[3]!.displayName = "已刷新";
  await refresh.click();
  await expect(frame.locator(".user-hero-name")).toHaveText("已刷新");
  state.users.pop();
  await refresh.click();
  await expect(frame.locator(".user-hero-name")).toHaveText("操作员0");
  expect(state.details).toHaveLength(0);
  expect(state.editAccess).toHaveLength(0);
});

test("dynamic user filters and remote sorting reach the list request", async ({ page }) => {
  const state = await fixture(page, ["read"]);
  await page.goto("/");
  const { frame } = await openUsers(page);
  const sort = frame.getByLabel("排序字段");
  const currentSort = () => JSON.parse(state.listQueries.at(-1)?.resourceQuery ?? "{}").sort;
  await expect.poll(currentSort).toEqual([{ field: "displayName", direction: "asc" }]);
  await expect(sort).toHaveValue("displayName");
  await frame.getByLabel("切换为降序").click();
  await expect.poll(currentSort).toEqual([{ field: "displayName", direction: "desc" }]);
  await frame.getByLabel("刷新用户").click();
  await expect(frame.getByLabel("切换为升序")).toBeEnabled();
  await frame.getByLabel("切换为升序").click();
  await expect.poll(currentSort).toEqual([{ field: "displayName", direction: "asc" }]);
  await sort.selectOption("");
  await expect.poll(currentSort).toEqual([]);
  await frame.getByLabel("显示已归档").check();
  await frame.getByRole("button", { name: "删除筛选条件：归档范围" }).click();
  await expect(frame.getByLabel("显示已归档")).not.toBeChecked();
  expect(currentSort()).toEqual([]);
  await frame.getByRole("button", { name: "高级筛选", exact: true }).click();
  const dialog = frame.getByRole("dialog", { name: "筛选用户", exact: true });
  await dialog.getByRole("textbox", { name: "显示名称", exact: true }).fill("审计");
  await dialog.getByRole("button", { name: "应用", exact: true }).click();
  await expect
    .poll(() => {
      const value = state.listQueries.at(-1)?.resourceQuery;
      return value ? JSON.parse(value).filters?.[0]?.field : undefined;
    })
    .toBe("displayName");
  await sort.selectOption("displayName");
  await expect
    .poll(() => {
      const value = state.listQueries.at(-1)?.resourceQuery;
      if (!value) return false;
      const query = JSON.parse(value);
      return (
        query.filters?.[0]?.field === "displayName" &&
        query.filters[0].operator === "contains" &&
        query.filters[0].value === "审计" &&
        query.sort?.[0]?.field === "displayName" &&
        query.sort[0].direction === "asc"
      );
    })
    .toBe(true);
  expect(state.listQueries.at(-1)?.page).toBe(1);
  const filters = frame.locator(".desktop-active-filters");
  await expect(filters).toContainText("显示名称：包含 审计");
  await frame.getByRole("textbox", { name: "搜索用户", exact: true }).fill("auditor");
  await expect(filters.locator(".desktop-active-filters__item")).toHaveCount(1);
  await frame.getByRole("button", { name: "查询用户", exact: true }).click();
  await expect(filters.locator(".desktop-active-filters__item")).toHaveCount(2);
  await expect.poll(() => state.listQueries.at(-1)?.search).toBe("auditor");
  const beforeRemove = state.listQueries.length;
  await filters.getByRole("button", { name: "删除筛选条件：显示名称", exact: true }).click();
  await expect(filters.locator(".desktop-active-filters__item")).toHaveCount(1);
  await expect.poll(() => state.listQueries.length).toBe(beforeRemove + 1);
  expect(state.listQueries.at(-1)?.search).toBe("auditor");
  expect(JSON.parse(state.listQueries.at(-1)!.resourceQuery!).filters).toEqual([]);
  expect(JSON.parse(state.listQueries.at(-1)!.resourceQuery!).sort).toEqual([
    { field: "displayName", direction: "asc" },
  ]);
  const beforeReset = state.listQueries.length;
  await filters.getByRole("button", { name: "重置筛选", exact: true }).click();
  await expect(filters).toHaveCount(0);
  await expect.poll(() => state.listQueries.length).toBe(beforeReset + 1);
  expect(state.listQueries.at(-1)?.search).toBe("");
  expect(state.listQueries.at(-1)?.page).toBe(1);
  await frame.getByRole("button", { name: "高级筛选", exact: true }).click();
  await expect(dialog.getByRole("textbox", { name: "显示名称", exact: true })).toHaveValue("");
  await dialog.getByRole("textbox", { name: "显示名称", exact: true }).fill("未应用");
  await dialog.getByRole("button", { name: "取消", exact: true }).click();
  await expect(filters).toHaveCount(0);
  expect(state.listQueries.length).toBe(beforeReset + 1);
});

async function governanceFixture(page: Page, kind: "sessions" | "devices", dark: boolean) {
  const actions: PersonAction[] = [
    "read",
    "edit",
    "archive",
    "unlock",
    "reset-password",
    "reset-mfa",
  ];
  const state = await fixture(page, actions);
  const example = state.users[0]!;
  state.users = Array.from({ length: 12 }, (_, index) => ({
    ...example,
    id: String(81000 + index),
    displayName: "操作员" + index,
  }));
  const accountId = state.users.at(-1)!.id;
  const session = kind === "sessions";
  const resource = session ? "identity.session" : "identity.device";
  const fields = [
    "accountId",
    "createdAt",
    "revokedAt",
    ...(session ? ["sourceIp", "step", "userAgent"] : ["name"]),
  ];
  const requests: URL[] = [];
  const revoked = new Set<string>();
  const writes: string[] = [];
  const policy = { read: true, revoke: true };
  const exports: string[] = [];
  await page.route("**/api/identity/admin/access**", (route) => {
    const params = new URL(route.request().url()).searchParams;
    const permissions = [
      { resource: "identity.person", actions },
      { resource, actions: ["read", "revoke"] },
    ];
    if (params.has("exportResource")) {
      exports.push(params.get("exportResource")!);
      return json(route, { exportableFields: fields });
    }
    if (params.has("permissionSnapshot")) {
      const entries = permissions.flatMap((grant) =>
        grant.actions.map((action) => ({
          resource: grant.resource,
          action,
          resourceFields: grant.resource === resource ? [...fields, "username", "expiresAt"] : [],
          visibleFields: grant.resource === resource ? fields : [],
          editableFields: [],
          plaintextFields: [],
          querySchema: null,
        })),
      );
      return json(route, { version: "a".repeat(64), entries });
    }
    return json(route, { permissions, isHighestAdministrator: false });
  });
  await page.route("**/api/identity/admin/" + kind + "**", (route) => {
    const req = route.request();
    const url = new URL(req.url());
    if (req.method() === "POST") {
      writes.push(url.pathname);
      if (!policy.revoke)
        return json(route, { code: "permission_denied", message: "撤销权限已收回" }, 403);
      const id = url.pathname.split("/").at(-2)!;
      revoked.add(id);
      return json(route, { id });
    }
    requests.push(url);
    if (!policy.read)
      return json(route, { code: "permission_denied", message: "读取权限已收回" }, 403);
    const start =
      (Number(url.searchParams.get("page")) - 1) * Number(url.searchParams.get("pageSize"));
    const items = Array.from({ length: 21 }, (_, index) => {
      const id = String(82000 + index);
      return {
        id,
        accountId,
        username: "未授权用户名",
        editableFields: [],
        createdAt: "2026-10-01T00:00:00Z",
        expiresAt: "2027-01-01T00:00:00Z",
        revokedAt: revoked.has(id) ? "2026-12-01T00:00:00Z" : null,
        ...(session
          ? {
              sourceIp: "192.0.2." + (index + 1),
              step: "authenticated",
              userAgent: "Example Browser / " + index,
            }
          : { name: "设备 " + index }),
      };
    });
    return json(route, {
      items: items.slice(start, start + Number(url.searchParams.get("pageSize"))),
      total: items.length,
    });
  });
  await page.goto("/");
  const { frame } = await openUsers(page);
  if (dark) {
    await page.getByRole("button", { name: "开始菜单", exact: true }).click();
    await page.getByRole("button", { name: "个性化", exact: true }).click();
    const preferences = page.getByRole("dialog", { name: "桌面个性化" });
    await preferences.getByRole("radio", { name: "暗色", exact: true }).check();
    await preferences.getByRole("button", { name: "保存", exact: true }).click();
    await expect(preferences).toBeHidden();
  }
  await frame.getByTestId("user-item-" + accountId).click();
  const more = frame.getByRole("button", { name: "更多", exact: true }).last();
  await expect(more).toBeVisible();
  return { frame, more, accountId, requests, revoked, writes, policy, exports, resource };
}

for (const kind of ["sessions", "devices"] as const) {
  test(
    kind + " layout projects account records, confirms revocation and reloads the current page",
    async ({ page }) => {
      const session = kind === "sessions";
      const title = session ? "用户会话" : "信任设备";
      const { frame, more, accountId, requests, revoked, writes, exports, resource } =
        await governanceFixture(page, kind, !session);
      await expect(frame.locator("html")).toHaveAttribute("data-theme", session ? "light" : "dark");
      await expect
        .poll(() =>
          more.evaluate((el) => {
            const bounds = el.getBoundingClientRect();
            const cell = el.closest(".user-hero-actions")!.getBoundingClientRect();
            return (
              bounds.right <= cell.right + 1 &&
              bounds.left >= cell.left &&
              bounds.right <= innerWidth
            );
          }),
        )
        .toBe(true);
      await more.focus();
      await more.press("ArrowDown");
      const menu = frame.getByRole("menu");
      const item = menu.getByRole("menuitem", { name: title });
      await expect(item).toBeFocused();
      await expect(menu.getByRole("menuitem")).toHaveText([
        title,
        "解锁",
        "重置密码",
        "重置 MFA",
        "归档",
      ]);
      await expect(menu.getByRole("menuitem", { name: "归档" })).toHaveAttribute(
        "data-danger",
        "true",
      );
      await expect
        .poll(() =>
          menu.evaluate((node) => {
            const rect = node.getBoundingClientRect();
            return (
              node.parentElement === document.body &&
              getComputedStyle(node).position === "fixed" &&
              rect.top >= 0 &&
              rect.bottom <= innerHeight &&
              rect.left >= 0 &&
              rect.right <= innerWidth
            );
          }),
        )
        .toBe(true);
      await item.press("End");
      await expect(menu.getByRole("menuitem", { name: "归档" })).toBeFocused();
      await page.keyboard.press("Escape");
      await expect(menu).toBeHidden();
      await expect(more).toBeFocused();
      await more.click();
      await item.click();
      const modal = frame.getByRole("dialog", { name: title + " · 操作员11", exact: true });
      await expect(modal).toBeVisible();
      await expect(
        modal.getByText(session ? "192.0.2.1" : "设备 0", { exact: true }).first(),
      ).toBeVisible();
      expect(requests[0]?.searchParams.get("accountId")).toBe(accountId);
      expect(requests[0]?.searchParams.get("pageSize")).toBe("20");
      await expect(modal).not.toContainText("到期时间");
      await expect(modal).not.toContainText("未授权用户名");
      await expect(
        modal.getByText(session ? "认证阶段" : "设备名称", { exact: true }).first(),
      ).toBeVisible();
      await expect
        .poll(() =>
          modal.evaluate((el) => {
            const bounds = el.getBoundingClientRect();
            const pager = el.querySelector(".vxe-pager")!.getBoundingClientRect();
            return (
              bounds.left >= 0 &&
              bounds.right <= innerWidth &&
              bounds.top >= 0 &&
              bounds.bottom <= innerHeight &&
              pager.bottom <= bounds.bottom &&
              pager.height > 0
            );
          }),
        )
        .toBe(true);
      const download = page.waitForEvent("download", { timeout: 12000 });
      await modal
        .getByRole("button", { name: /导出/ })
        .first()
        .click();
      await expect.poll(() => exports).toContain(resource);
      const csv = await readFile(await (await download).path(), "utf8");
      expect(csv).toContain(session ? "192.0.2.21" : "设备 20");
      expect(csv).not.toMatch(/到期时间|未授权用户名|2027-01-01/);
      await modal.locator(".vxe-pager--next-btn").click();
      const last = session ? "192.0.2.21" : "设备 20";
      await expect(modal.getByText(last, { exact: true }).first()).toBeVisible();
      await modal.getByRole("button", { name: "查看详情" }).first().click();
      const detail = frame.getByRole("dialog", { name: title + "详情" });
      await expect(detail).toContainText(last);
      await expect(detail).not.toContainText("未授权用户名");
      await expect(detail).not.toContainText("到期时间");
      if (session) await expect(detail).toContainText("Example Browser / 20");
      await detail.locator("button.primary").click();
      const revoke = modal.getByRole("button", { name: "撤销", exact: true }).first();
      await revoke.click();
      const confirmation = frame.getByRole("dialog", { name: "撤销" + title });
      await confirmation.getByRole("button", { name: "取消" }).click();
      expect(writes).toHaveLength(0);
      await revoke.click();
      await confirmation.getByRole("button", { name: "确认撤销" }).click();
      await expect(revoke).toBeDisabled();
      await expect.poll(() => writes).toEqual(["/api/identity/admin/" + kind + "/82020/revoke"]);
      await expect(confirmation).toBeHidden();
      await expect(modal).toContainText("2026-12-01");
      expect(revoked.has("82020")).toBe(true);
      const count = requests.length;
      await modal.getByRole("button", { name: "刷新", exact: true }).click();
      await expect.poll(() => requests.length).toBeGreaterThan(count);
      expect(requests.at(-1)?.searchParams.get("page")).toBe("2");
      expect(requests.every((url) => url.searchParams.get("accountId") === accountId)).toBe(true);
      await expect(revoke).toBeDisabled();
      await modal.locator(".modal-footer .primary").click();
      await expect(modal).toBeHidden();
      const before = requests.length;
      await frame.getByRole("button", { name: "查看" + title, exact: true }).click();
      await expect(modal).toBeVisible();
      await expect.poll(() => requests.length).toBeGreaterThan(before);
      expect(requests.at(-1)?.searchParams.get("accountId")).toBe(accountId);
      await expect(modal).not.toContainText("未授权用户名");
      await modal.locator(".modal-footer .primary").click();
      await expect(modal).toBeHidden();
    },
  );
}
test("governance menu closes on outside click, scroll and resize, and handles revoked permissions", async ({
  page,
}) => {
  const { frame, more, policy } = await governanceFixture(page, "sessions", false);
  const menu = frame.getByRole("menu");
  for (const event of ["scroll", "resize", "outside"]) {
    await more.click();
    await expect(menu).toBeVisible();
    if (event === "outside") await frame.getByRole("textbox", { name: "搜索用户" }).click();
    else if (event === "resize")
      await more.evaluate(() => window.dispatchEvent(new Event("resize")));
    else await frame.locator(".directory-list").dispatchEvent("scroll");
    await expect(menu).toBeHidden();
  }
  await more.click();
  await menu.getByRole("menuitem", { name: "用户会话" }).click();
  const modal = frame.getByRole("dialog", { name: /用户会话 ·/ });
  policy.revoke = false;
  const revoke = modal.getByRole("button", { name: "撤销", exact: true });
  await revoke.first().click();
  await frame.getByRole("button", { name: "确认撤销" }).click();
  await expect(revoke).toHaveCount(0);
  await expect(modal).toContainText("192.0.2.1");
  policy.read = false;
  await modal.getByRole("button", { name: "刷新", exact: true }).click();
  await expect(modal).toBeHidden();
  await expect(frame.getByText("192.0.2.1", { exact: true })).toHaveCount(0);
  await more.click();
  await expect(menu.getByRole("menuitem", { name: "用户会话" })).toHaveCount(0);
  await expect(frame.getByRole("button", { name: "查看用户会话" })).toHaveCount(0);
});

for (const [width, height] of [
  [1744, 1000],
  [1100, 720],
  [1024, 720],
  [800, 520],
] as const) {
  test(`split workspace layout fits ${width}×${height} in both themes`, async ({ page }) => {
    // Keep Shell controls accessible while opening even the smallest application window.
    const desktop = { width: Math.max(1280, width + 120), height: Math.max(900, height + 180) };
    await page.setViewportSize(desktop);
    const state = await fixture(page, ["read", "create", "edit", "unlock", "archive"], {
      width,
      height,
    });
    const first = state.users[0]!;
    state.users = Array.from({ length: 21 }, (_, i) => ({
      ...first,
      id: String(81000 + i),
      displayName: i ? "操作员" + i : "平台管理员",
      linuxUid: i ? 1000 + i : 0,
      isSuperAdmin: !i,
      homeDirectory: "/home/" + "long-directory".repeat(9),
      linuxGroups: ["operators", "docker", "group".repeat(20)],
      allowMultipleSessions: true,
      maxSessions: 7,
    }));
    await page.goto("/");
    const { frame, win } = await openUsers(page);
    await expect(frame.locator(".user-hero-name")).toHaveText("平台管理员");
    await expect
      .poll(() =>
        win.evaluate((el) => [(el as HTMLElement).offsetWidth, (el as HTMLElement).offsetHeight]),
      )
      .toEqual([width, height]);
    await expect
      .poll(() => frame.locator("html").evaluate(() => innerWidth))
      .toBeGreaterThanOrEqual(width - 4);
    for (const theme of ["light", "dark"] as const) {
      if (theme === "dark") {
        await page.getByRole("button", { name: "开始菜单", exact: true }).click();
        await page.getByRole("button", { name: "个性化", exact: true }).click();
        const preferences = page.getByRole("dialog", { name: "桌面个性化" });
        await preferences.getByRole("radio", { name: "暗色", exact: true }).check();
        await preferences.getByRole("button", { name: "保存", exact: true }).click();
        await expect(preferences).toBeHidden();
      }
      await expect(frame.locator("html")).toHaveAttribute("data-theme", theme);
      await expect(frame.locator(".user-workspace")).toContainText("允许多个会话 · 最大并发 7 个");
      await expect(frame.locator(".user-bento-grid > section")).toHaveCount(4);
      await expect(frame.locator(".user-toolbar .primary")).toHaveCount(1);
      await expect(frame.locator("h1")).toHaveCount(0);
      const metrics = await frame.locator(".user-workspace").evaluate((workspace) => {
        const toolbar = document.querySelector(".user-toolbar")!;
        const directory = workspace.querySelector(".user-directory")!;
        const detail = workspace.querySelector(".user-detail-pane")!;
        const grid = workspace.querySelector(".user-bento-grid")!;
        const pager = directory.querySelector(".directory-pager")!.getBoundingClientRect();
        const input = toolbar.querySelector("form input")!;
        const checkbox = toolbar.querySelector("input[type=checkbox]")!.getBoundingClientRect();
        const bounds = workspace.getBoundingClientRect();
        const controlRects = [
          ...document.querySelectorAll(
            ".user-toolbar button, .user-toolbar input, .user-toolbar label, .user-hero-actions button, .directory-header button, .directory-header select",
          ),
        ].map((el) => el.getBoundingClientRect());
        return {
          pageFits:
            document.documentElement.scrollWidth <= innerWidth &&
            document.documentElement.scrollHeight <= innerHeight,
          panesFit: [
            workspace,
            toolbar,
            directory,
            detail,
            grid,
            ...grid.querySelectorAll("section,dd"),
          ].every((el) => el.scrollWidth <= el.clientWidth),
          controlsFit: controlRects.every(
            (r) =>
              r.left >= 0 &&
              r.right <= innerWidth &&
              r.top >= 0 &&
              r.bottom <= innerHeight &&
              r.width > 0,
          ),
          columns: getComputedStyle(grid).gridTemplateColumns.split(" ").length,
          fullHeight:
            bounds.height > innerHeight * 0.86 &&
            pager.bottom <= innerHeight &&
            pager.bottom >= innerHeight - 2 &&
            directory.clientHeight === detail.clientHeight,
          header: toolbar.clientHeight + 1,
          title: getComputedStyle(detail.querySelector("h2")!).fontSize,
          checkbox: [checkbox.width, checkbox.height],
          input: [
            getComputedStyle(input).borderWidth,
            getComputedStyle(input).maxWidth,
            getComputedStyle(input).backgroundColor,
          ],
        };
      });
      expect(metrics).toEqual({
        pageFits: true,
        panesFit: true,
        controlsFit: true,
        columns: width === 800 ? 1 : 2,
        fullHeight: true,
        header: 44,
        title: "18px",
        checkbox: [18, 18],
        input: ["0px", "none", "rgba(0, 0, 0, 0)"],
      });
      await frame.getByLabel("搜索用户").focus();
      await expect(frame.locator(".search-box")).toHaveCSS("outline-style", "solid");
      await expect(frame.getByLabel("搜索用户")).toHaveCSS("outline-style", "none");
      await frame
        .locator(".user-management")
        .screenshot({ path: `test-results/user-workspace-${width}-${theme}.png` });
      await page.setViewportSize({ width, height });
      await expect
        .poll(() =>
          frame
            .locator("html")
            .evaluate(
              (el) =>
                el.scrollWidth <= innerWidth &&
                Array.from(el.querySelectorAll(".user-directory,.user-detail-pane")).every(
                  (pane) => pane.scrollWidth <= pane.clientWidth,
                ),
            ),
        )
        .toBe(true);
      await page.setViewportSize(desktop);
    }
  });
}
