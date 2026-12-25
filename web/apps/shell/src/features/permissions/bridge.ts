import type { AppManifest } from "@desktop/core";
import { canOpenApp } from "@desktop/core";
import type { DesktopPageQuery, DesktopRoles } from "@desktop/contracts";
import { canUseModulePermission } from "../desktop/moduleAccess";
import { request } from "../auth/api";
import { requestUrl } from "../auth/requestUrl";

export function canUsePermissionManagement(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.permissionManagement === true &&
    installed.permissionManagement === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "identity.role/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}
function queryValues(query: DesktopPageQuery): object {
  return {
    page: query.page,
    pageSize: query.pageSize,
    ...(query.search ? { search: query.search } : {}),
    ...(query.resourceQuery ? { resourceQuery: JSON.stringify(query.resourceQuery) } : {}),
  };
}

/** Fixed management routes, with independent permissions for every lookup source. */
export function createPermissionManagementBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
  onChanged(): Promise<void>;
}): DesktopRoles {
  let saving = false;
  function requireAccess(permission: string) {
    if (options.signal.aborted || !options.active() || !options.can(permission))
      throw Object.assign(new Error("没有权限管理操作权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
  }
  async function send<T>(
    permission: string,
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE",
    query?: object,
    body?: unknown,
  ): Promise<T> {
    requireAccess(permission);
    const writing = method !== "GET";
    if (writing && saving)
      throw Object.assign(new Error("操作正在提交，请稍候"), { code: "BUSY", status: 409 });
    if (writing) saving = true;
    try {
      const result = await request<T>(requestUrl(path, query), {
        method,
        signal: options.signal,
        ...(body === undefined ? {} : { body: JSON.stringify(body) }),
      });
      requireAccess(permission);
      if (writing) await options.onChanged();
      requireAccess(permission);
      return result;
    } finally {
      if (writing) saving = false;
    }
  }
  const role = (action: string) => `identity.role/${action}`;
  const target = (id: string) => `/api/identity/admin/roles/${encodeURIComponent(id)}`;
  return {
    list: (query) => send(role("read"), "/api/identity/admin/roles", "GET", queryValues(query)),
    get: (id) => send(role("read"), target(id), "GET"),
    createAccess: () => send(role("create"), "/api/identity/admin/roles/create-access", "GET"),
    editAccess: (id) => send(role("edit"), `${target(id)}/edit-access`, "GET"),
    create: (input) => send(role("create"), "/api/identity/admin/roles", "POST", undefined, input),
    update: (id, input) => send(role("edit"), target(id), "PUT", undefined, input),
    remove: async (id) => {
      await send<void>(role("delete"), target(id), "DELETE");
      return { id };
    },
    catalog: () => send("identity.permission/read", "/api/identity/admin/permissions", "GET"),
    modules: (query) =>
      send("desktop.package/read", "/api/packages/desktop-packages", "GET", {
        offset: (query.page - 1) * query.pageSize,
        limit: query.pageSize,
        query: query.search ?? "",
      }),
  };
}
