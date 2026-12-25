import type { DesktopFoundationAdmin, DesktopFoundationAdminBridgeKind } from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import JSONbig from "json-bigint";
import { request } from "../auth/api";
import { requestUrl } from "../auth/requestUrl";
import { canUseModulePermission } from "../desktop/moduleAccess";

export function canUseFoundationManagement(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  kind: DesktopFoundationAdminBridgeKind,
  permission: string,
): boolean {
  const capabilityAllowed =
    kind === "permissions"
      ? running.foundationManagement === "permissions" &&
        installed?.foundationManagement === "permissions"
      : running.auditManagement === "person" && installed?.auditManagement === "person";
  const baseAllowed =
    kind === "permissions"
      ? canUseModulePermission(running, installed, permissions, "identity.permission/read")
      : ["audit.settings/read", "audit.settings/edit"].some((value) =>
          canUseModulePermission(running, installed, permissions, value),
        );
  return Boolean(
    installed &&
    capabilityAllowed &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    baseAllowed &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

const lossless = JSONbig({ strict: true, storeAsString: true });
function response<T>(value: unknown): T {
  if (value === undefined) return undefined as T;
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw new Error("基础管理响应格式错误");
  return value as T;
}

export function createFoundationManagementBridge(options: {
  kind: DesktopFoundationAdminBridgeKind;
  signal: AbortSignal;
  active: () => boolean;
  can: (permission: string) => boolean;
  onChanged: () => Promise<void>;
}): DesktopFoundationAdmin {
  let writing = false;
  function ensure(
    permission: string,
    kinds: DesktopFoundationAdminBridgeKind | DesktopFoundationAdminBridgeKind[],
  ): void {
    const allowed = Array.isArray(kinds) ? kinds : [kinds];
    if (
      !allowed.includes(options.kind) ||
      options.signal.aborted ||
      !options.active() ||
      !options.can(permission)
    )
      throw Object.assign(new Error("当前模块无权执行此操作"), { code: "FORBIDDEN", status: 403 });
  }
  async function send<T>(
    permission: string,
    kinds: DesktopFoundationAdminBridgeKind | DesktopFoundationAdminBridgeKind[],
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE",
    query?: object,
    body?: unknown,
  ): Promise<T> {
    ensure(permission, kinds);
    const mutation = method !== "GET";
    if (mutation && writing)
      throw Object.assign(new Error("已有操作正在提交"), { code: "BUSY", status: 409 });
    if (mutation) writing = true;
    try {
      const value = await request<T>(
        requestUrl(path, query),
        {
          method,
          signal: options.signal,
          ...(body === undefined ? {} : { body: lossless.stringify(body) }),
        },
        (text) => response<T>(text ? (lossless.parse(text) as unknown) : undefined),
      );
      ensure(permission, kinds);
      if (mutation) await options.onChanged();
      return value;
    } finally {
      if (mutation) writing = false;
    }
  }
  return {
    listPermissions: () =>
      send("identity.permission/read", "permissions", "/api/identity/admin/permissions", "GET"),
    permissionDisplayAccess: (target) =>
      send(
        "identity.permission/edit",
        "permissions",
        `/api/identity/admin/permission-catalog/${encodeURIComponent(target.kind)}/${encodeURIComponent(target.serviceId)}/${encodeURIComponent(target.key)}/edit-access`,
        "GET",
        target.parentKey ? { parentKey: target.parentKey } : undefined,
      ),
    updatePermissionDisplay: (target, input) =>
      send(
        "identity.permission/edit",
        "permissions",
        `/api/identity/admin/permission-catalog/${encodeURIComponent(target.kind)}/${encodeURIComponent(target.serviceId)}/${encodeURIComponent(target.key)}/display`,
        "PUT",
        target.parentKey ? { parentKey: target.parentKey } : undefined,
        input,
      ),
    resetPermissionDisplay: (target, expectedVersion) =>
      send(
        "identity.permission/edit",
        "permissions",
        `/api/identity/admin/permission-catalog/${encodeURIComponent(target.kind)}/${encodeURIComponent(target.serviceId)}/${encodeURIComponent(target.key)}/display`,
        "DELETE",
        { ...(target.parentKey ? { parentKey: target.parentKey } : {}), expectedVersion },
      ),
    endpointAccess: (serviceId, endpointId) =>
      send(
        "identity.permission/read",
        "permissions",
        `/api/identity/admin/permission-catalog/endpoints/${encodeURIComponent(serviceId)}/${encodeURIComponent(endpointId)}/access`,
        "GET",
      ),
    updateEndpointAccess: (serviceId, endpointId, input) =>
      send(
        "identity.permission/edit",
        "permissions",
        `/api/identity/admin/permission-catalog/endpoints/${encodeURIComponent(serviceId)}/${encodeURIComponent(endpointId)}/access`,
        "PUT",
        undefined,
        input,
      ),
    resetEndpointAccess: (serviceId, endpointId, expectedVersion) =>
      send(
        "identity.permission/edit",
        "permissions",
        `/api/identity/admin/permission-catalog/endpoints/${encodeURIComponent(serviceId)}/${encodeURIComponent(endpointId)}/access`,
        "DELETE",
        { expectedVersion },
      ),
    getAuditSettings: () =>
      options.can("audit.settings/read")
        ? send("audit.settings/read", "audit-settings", "/api/audit/settings", "GET")
        : send("audit.settings/edit", "audit-settings", "/api/audit/settings/edit-access", "GET"),
    updateAuditSettings: (input) =>
      send(
        "audit.settings/edit",
        "audit-settings",
        "/api/audit/settings",
        "PUT",
        undefined,
        typeof input === "number" ? { retentionDays: input } : input,
      ),
    cleanupAudit: () =>
      send("audit.settings/cleanup", "audit-settings", "/api/audit/settings/cleanup", "POST"),
    permissionMaintenanceSettings: () =>
      send(
        "identity.permission/read",
        "permissions",
        "/api/identity/admin/permission-catalog/maintenance-settings",
        "GET",
      ),
    updatePermissionMaintenanceSettings: (input) =>
      send(
        "identity.permission/edit",
        "permissions",
        "/api/identity/admin/permission-catalog/maintenance-settings",
        "PUT",
        undefined,
        input,
      ),
  };
}
