import type { AppManifest } from "@desktop/core";
import type {
  DesktopManagedRole,
  DesktopPermissionCatalog,
  DesktopPermissionModule,
  DesktopRoleCreate,
  DesktopRolePatch,
} from "@desktop/contracts";
import { expect, type Page } from "@playwright/test";
import { fixtureCatalog, installSession, json } from "./session";

export const permissionApp: AppManifest = {
  id: "permission-management",
  packageName: "@mistyberry/permission-management",
  menuId: "identity.role",
  name: "角色权限",
  description: "统一管理后台角色、功能与数据列授权、权限目录中文展示及接口准入策略",
  icon: "mistyberry:permission-management",
  version: "1.1.0",
  protocolVersion: 1,
  permissions: ["identity.role/read", "identity.permission/read"],
  optionalPermissions: [
    "identity.role/create",
    "identity.role/edit",
    "identity.role/delete",
    "identity.permission/edit",
    "desktop.package/read",
  ],
  permissionManagement: true,
  defaultSize: {
    width: 1220,
    height: 740,
  },
  minSize: {
    width: 840,
    height: 520,
  },
  permissionMode: "any",
  foundationManagement: "permissions",
  entryUrl: "http://127.0.0.1:5685/",
};
export const roleId = "257324193587204097";
export const permissionCatalog: DesktopPermissionCatalog = {
  total: 3,
  isHighestAdministrator: true,
  delegableGrants: [],
  items: [
    {
      resource: "identity.person",
      name: "用户管理",
      targetService: "mistyberry-identity",
      type: "resource",
      lifecycle: "active",
      origin: "registered",
      parentResource: null,
      actions: ["read", "edit", "archive"],
      fields: [
        {
          name: "displayName",
          label: "显示名称",
          canEdit: true,
          supportsMaskedView: false,
          supportsExport: true,
        },
        {
          name: "email",
          label: "邮箱",
          canEdit: true,
          supportsMaskedView: true,
          supportsExport: true,
        },
      ],
      mutationActions: ["edit", "archive"],
      exportActions: [],
    },
    {
      resource: "desktop.package",
      name: "模块管理",
      targetService: "mistyberry-packages",
      type: "resource",
      lifecycle: "active",
      origin: "registered",
      parentResource: null,
      actions: ["read", "install", "upgrade"],
      fields: [
        {
          name: "name",
          label: "模块名称",
          canEdit: true,
          supportsMaskedView: false,
          supportsExport: true,
        },
      ],
      mutationActions: ["install", "upgrade"],
      exportActions: [],
    },
    {
      resource: "legacy.report",
      name: "历史报表",
      targetService: "legacy",
      type: "resource",
      lifecycle: "retired",
      origin: "registered",
      parentResource: null,
      actions: ["read"],
      fields: [],
      mutationActions: [],
      exportActions: [],
    },
  ],
};

export async function permissionFixture(
  page: Page,
  roleActions = ["read", "create", "edit", "delete"],
  options: { catalog?: boolean; packages?: boolean; installed?: boolean } = {},
) {
  await installSession(page);
  const state = {
    roleActions,
    catalog: structuredClone(permissionCatalog),
    modules: [
      {
        appId: "user-management",
        name: "用户管理包",
        packageName: "@mistyberry/user-management",
        version: "1.0.1",
        installed: true,
        enabled: true,
        permissions: ["identity.person/read"],
        optionalPermissions: ["identity.person/edit"],
      },
    ] as DesktopPermissionModule[],
    roles: [
      {
        id: roleId,
        code: "auditor",
        name: "审计角色",
        description: "只读业务审计",
        requireMfa: true,
        editableFields: ["name", "description", "requireMfa", "grants"],
        grants: [
          {
            resource: "legacy.report",
            actions: ["read"],
            fields: [],
          },
        ],
      },
    ] as DesktopManagedRole[],
    writes: [] as Array<{
      method: string;
      path: string;
      body?: DesktopRoleCreate | DesktopRolePatch;
    }>,
    listQueries: [] as Array<{
      page: number;
      pageSize: number;
      search: string;
      resourceQuery?: string;
    }>,
    moduleQueries: [] as Array<{ offset: number; limit: number }>,
    listStatus: 200,
    writeStatus: 200,
  };
  await page.unroute("**/api/identity/auth/desktop-catalog");
  await page.route("**/api/identity/auth/desktop-catalog", (route) =>
    json(route, {
      ...fixtureCatalog,
      apps: [...fixtureCatalog.apps, ...(options.installed === false ? [] : [permissionApp])],
    }),
  );
  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) => {
    const url = new URL(route.request().url());
    return json(route, {
      isHighestAdministrator: false,
      permissions: [
        { resource: "identity.role", actions: state.roleActions },
        ...(options.catalog === false
          ? []
          : [{ resource: "identity.permission", actions: ["read"] }]),
        ...(options.packages === false ? [] : [{ resource: "desktop.package", actions: ["read"] }]),
      ],
      ...(url.searchParams.get("queryResource") === "identity.role"
        ? {
            querySchema: {
              resource: "identity.role",
              action: "read",
              fields: [
                {
                  name: "name",
                  label: "角色名称",
                  valueType: "text",
                  operators: ["contains"],
                  sortable: true,
                },
              ],
              view: {
                filters: [
                  { field: "name", label: "角色名称", control: "text", operator: "contains" },
                ],
                sortableFields: ["name"],
                defaultSort: [],
              },
            },
          }
        : {}),
    });
  });
  await page.route("**/api/packages/desktop-packages**", (route) => {
    const url = new URL(route.request().url());
    if (url.pathname.endsWith("/versions")) return json(route, { items: [], total: 0 });
    const offset = Number(url.searchParams.get("offset") ?? 0),
      limit = Number(url.searchParams.get("limit") ?? 20);
    state.moduleQueries.push({ offset, limit });
    return json(route, {
      items: state.modules.slice(offset, offset + limit),
      total: state.modules.length,
    });
  });
  await page.route("**/api/identity/admin/**", async (route) => {
    const request = route.request(),
      url = new URL(request.url()),
      path = url.pathname;
    if (path === "/api/identity/admin/access") return route.fallback();
    if (path.endsWith("/permissions"))
      return json(route, {
        ...state.catalog,
        endpoints: [],
        items: state.catalog.items.map((resource) => ({
          ...resource,
          actionDefinitions:
            resource.actionDefinitions ??
            resource.actions.map((name) => ({
              name,
              label:
                (
                  {
                    read: "查看",
                    edit: "编辑",
                    archive: "归档",
                    install: "安装",
                    upgrade: "升级",
                  } as Record<string, string>
                )[name] ?? name,
              endpoints: [],
              isMutation: name !== "read",
              isExport: false,
            })),
        })),
      });
    if (path.endsWith("/roles/create-access"))
      return json(route, {
        editableFields: ["code", "name", "description", "requireMfa", "grants"],
      });
    if (path.endsWith("/roles") && request.method() === "GET") {
      if (state.listStatus !== 200)
        return json(
          route,
          { code: "permission_denied", message: "角色读取权限已收回" },
          state.listStatus,
        );
      const current = Number(url.searchParams.get("page") ?? 1),
        pageSize = Number(url.searchParams.get("pageSize") ?? 20),
        search = url.searchParams.get("search") ?? "";
      state.listQueries.push({
        page: current,
        pageSize,
        search,
        resourceQuery: url.searchParams.get("resourceQuery") ?? undefined,
      });
      const rows = state.roles.filter((row) =>
        `${row.code} ${row.name} ${row.description}`.includes(search),
      );
      return json(route, {
        items: rows.slice((current - 1) * pageSize, current * pageSize),
        total: rows.length,
      });
    }
    const match = path.match(/\/roles\/([^/]+)(?:\/(edit-access))?$/);
    if (match && request.method() === "GET") {
      const role = state.roles.find((row) => row.id === match[1]);
      if (!role) return json(route, { message: "角色不存在" }, 404);
      return json(route, match[2] ? { id: role.id, editableFields: role.editableFields } : role);
    }
    if (path.includes("/roles") && ["POST", "PUT", "DELETE"].includes(request.method())) {
      const body =
        request.method() === "DELETE"
          ? undefined
          : (request.postDataJSON() as DesktopRoleCreate | DesktopRolePatch);
      state.writes.push({ method: request.method(), path, body });
      if (state.writeStatus !== 200)
        return json(
          route,
          { code: "role_conflict", message: "角色已发生变化，请核对后重试" },
          state.writeStatus,
        );
      if (request.method() === "POST") {
        const created = {
          id: "257324193587204099",
          editableFields: ["name", "description", "requireMfa", "grants"],
          ...body,
        };
        state.roles.push(created);
        return json(route, { id: created.id });
      }
      if (request.method() === "PUT") {
        const role = state.roles.find((row) => row.id === match?.[1]);
        if (role) Object.assign(role, body);
        return json(route, { id: match?.[1] });
      }
      state.roles = state.roles.filter((row) => row.id !== match?.[1]);
      return route.fulfill({ status: 204 });
    }
    return route.fallback();
  });
  return state;
}

export async function openPermissions(page: Page) {
  await page.getByRole("button", { name: "开始菜单", exact: true }).click();
  await page.locator(".start-app").filter({ hasText: "角色权限" }).click();
  const win = page.locator('.desktop-window[aria-label="角色权限"]');
  const frame = page.frameLocator('iframe[aria-label="角色权限"]');
  await expect(frame.getByTestId("permission-management")).toBeVisible({ timeout: 15_000 });
  return { win, frame };
}
