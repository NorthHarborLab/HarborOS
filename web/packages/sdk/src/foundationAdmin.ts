import type { DesktopFoundationAdmin, DesktopPermissionDisplayTarget } from "@desktop/contracts";

function invalid(): Error {
  return Object.assign(new Error("基础管理请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}
function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}
function only(value: Record<string, unknown>, allowed: string[]): void {
  if (Object.keys(value).some((key) => !allowed.includes(key))) throw invalid();
}
function text(value: unknown, max = 200, required = true): string {
  if (typeof value !== "string" || value.length > max || (required && !value.trim()))
    throw invalid();
  return value;
}
function catalogKey(value: unknown, max = 200): string {
  const result = text(value, max);
  if (!/^[a-zA-Z0-9._-]+$/.test(result)) throw invalid();
  return result;
}
function permissionDisplayInput(value: unknown) {
  const source = record(value);
  only(source, ["name", "description", "sort", "expectedVersion"]);
  if (
    (source.description !== null && typeof source.description !== "string") ||
    !Number.isSafeInteger(source.sort)
  )
    throw invalid();
  return {
    name: text(source.name, 200),
    description: source.description === null ? null : text(source.description, 2000, false),
    sort: Number(source.sort),
    expectedVersion: text(source.expectedVersion, 40),
  };
}
function permissionDisplayTarget(value: unknown): DesktopPermissionDisplayTarget {
  const source = record(value);
  only(source, ["kind", "serviceId", "key", "parentKey"]);
  const kind = text(source.kind, 20);
  if (!["module", "resource", "action", "field", "endpoint"].includes(kind)) throw invalid();
  const serviceId = catalogKey(source.serviceId, 100);
  const key = catalogKey(source.key);
  const requiresParent = kind === "action" || kind === "field";
  if (requiresParent !== (source.parentKey !== undefined)) throw invalid();
  return {
    kind: kind as DesktopPermissionDisplayTarget["kind"],
    serviceId,
    key,
    ...(requiresParent ? { parentKey: catalogKey(source.parentKey, 150) } : {}),
  };
}
function endpointAccessInput(value: unknown) {
  const source = record(value);
  only(source, ["isEnabled", "permissionMode", "permissions", "expectedVersion"]);
  if (
    typeof source.isEnabled !== "boolean" ||
    !["all", "any"].includes(String(source.permissionMode)) ||
    !Array.isArray(source.permissions)
  )
    throw invalid();
  const permissions = source.permissions.map((value) => {
    const permission = record(value);
    only(permission, ["resource", "action"]);
    return { resource: catalogKey(permission.resource), action: catalogKey(permission.action) };
  });
  return {
    isEnabled: source.isEnabled,
    permissionMode: source.permissionMode as "all" | "any",
    permissions,
    expectedVersion: text(source.expectedVersion, 100),
  };
}

function scheduleKind(value: unknown): "interval" | "cron" {
  if (value !== "interval" && value !== "cron") throw invalid();
  return value;
}
function optionalScheduleKind(value: unknown): "interval" | "cron" | undefined {
  if (value === undefined) return undefined;
  return scheduleKind(value);
}
function boundedInt(value: unknown, min: number, max: number): number {
  if (typeof value !== "number" || !Number.isSafeInteger(value) || value < min || value > max)
    throw invalid();
  return value;
}
function auditSettingsInput(value: Record<string, unknown>) {
  only(value, [
    "retentionDays",
    "exportMaxRows",
    "autoCleanupEnabled",
    "cleanupScheduleKind",
    "cleanupIntervalSeconds",
    "cleanupCronExpression",
    "deliveryHistoryRetentionDays",
    "partitionsEnabled",
    "partitionScheduleKind",
    "partitionIntervalSeconds",
    "partitionCronExpression",
    "timeZoneId",
  ]);
  const exportMaxRows =
    value.exportMaxRows === undefined ? undefined : boundedInt(value.exportMaxRows, 1, 10000);
  if (exportMaxRows !== undefined && Object.keys(value).length === 1) {
    return { exportMaxRows };
  }
  const retentionDays = boundedInt(value.retentionDays, 1, 3650);
  const hasExtras = Object.keys(value).some((key) => key !== "retentionDays");
  if (!hasExtras) return retentionDays;
  if (value.autoCleanupEnabled !== undefined && typeof value.autoCleanupEnabled !== "boolean")
    throw invalid();
  if (value.partitionsEnabled !== undefined && typeof value.partitionsEnabled !== "boolean")
    throw invalid();
  return {
    retentionDays,
    ...(exportMaxRows === undefined ? {} : { exportMaxRows }),
    ...(value.autoCleanupEnabled === undefined
      ? {}
      : { autoCleanupEnabled: value.autoCleanupEnabled }),
    ...(value.cleanupScheduleKind === undefined
      ? {}
      : { cleanupScheduleKind: optionalScheduleKind(value.cleanupScheduleKind) }),
    ...(value.cleanupIntervalSeconds === undefined
      ? {}
      : { cleanupIntervalSeconds: boundedInt(value.cleanupIntervalSeconds, 60, 31_536_000) }),
    ...(value.cleanupCronExpression === undefined
      ? {}
      : {
          cleanupCronExpression:
            value.cleanupCronExpression === null || value.cleanupCronExpression === ""
              ? null
              : text(value.cleanupCronExpression, 200),
        }),
    ...(value.deliveryHistoryRetentionDays === undefined
      ? {}
      : { deliveryHistoryRetentionDays: boundedInt(value.deliveryHistoryRetentionDays, 1, 3650) }),
    ...(value.partitionsEnabled === undefined
      ? {}
      : { partitionsEnabled: value.partitionsEnabled }),
    ...(value.partitionScheduleKind === undefined
      ? {}
      : { partitionScheduleKind: optionalScheduleKind(value.partitionScheduleKind) }),
    ...(value.partitionIntervalSeconds === undefined
      ? {}
      : { partitionIntervalSeconds: boundedInt(value.partitionIntervalSeconds, 60, 31_536_000) }),
    ...(value.partitionCronExpression === undefined
      ? {}
      : {
          partitionCronExpression:
            value.partitionCronExpression === null || value.partitionCronExpression === ""
              ? null
              : text(value.partitionCronExpression, 200),
        }),
    ...(value.timeZoneId === undefined ? {} : { timeZoneId: text(value.timeZoneId, 100) }),
  };
}
function permissionMaintenanceInput(value: unknown) {
  const s = record(value);
  only(s, [
    "catalogRetirementEnabled",
    "catalogRetentionDays",
    "catalogScheduleKind",
    "catalogIntervalSeconds",
    "catalogCronExpression",
    "partitionsEnabled",
    "deliveryHistoryRetentionDays",
    "partitionScheduleKind",
    "partitionIntervalSeconds",
    "partitionCronExpression",
    "timeZoneId",
    "revision",
  ]);
  if (typeof s.catalogRetirementEnabled !== "boolean" || typeof s.partitionsEnabled !== "boolean")
    throw invalid();
  return {
    catalogRetirementEnabled: s.catalogRetirementEnabled,
    catalogRetentionDays: boundedInt(s.catalogRetentionDays, 1, 3650),
    catalogScheduleKind: scheduleKind(s.catalogScheduleKind),
    catalogIntervalSeconds: boundedInt(s.catalogIntervalSeconds, 60, 31_536_000),
    catalogCronExpression:
      s.catalogCronExpression == null || s.catalogCronExpression === ""
        ? null
        : text(s.catalogCronExpression, 200),
    partitionsEnabled: s.partitionsEnabled,
    deliveryHistoryRetentionDays: boundedInt(s.deliveryHistoryRetentionDays, 1, 3650),
    partitionScheduleKind: scheduleKind(s.partitionScheduleKind),
    partitionIntervalSeconds: boundedInt(s.partitionIntervalSeconds, 60, 31_536_000),
    partitionCronExpression:
      s.partitionCronExpression == null || s.partitionCronExpression === ""
        ? null
        : text(s.partitionCronExpression, 200),
    timeZoneId: text(s.timeZoneId, 100),
    ...(s.revision == null || s.revision === "" ? {} : { revision: text(s.revision, 40) }),
  };
}

export async function dispatchFoundationAdmin(
  method: string,
  params: unknown,
  handler: DesktopFoundationAdmin,
): Promise<unknown> {
  const p = record(params);
  switch (method) {
    case "foundationAdmin.listPermissions":
      only(p, []);
      return handler.listPermissions();
    case "foundationAdmin.permissionDisplayAccess":
      only(p, ["target"]);
      return handler.permissionDisplayAccess(permissionDisplayTarget(p.target));
    case "foundationAdmin.updatePermissionDisplay":
      only(p, ["target", "input"]);
      return handler.updatePermissionDisplay(
        permissionDisplayTarget(p.target),
        permissionDisplayInput(p.input),
      );
    case "foundationAdmin.resetPermissionDisplay":
      only(p, ["target", "expectedVersion"]);
      return handler.resetPermissionDisplay(
        permissionDisplayTarget(p.target),
        text(p.expectedVersion, 40),
      );
    case "foundationAdmin.endpointAccess":
      only(p, ["serviceId", "endpointId"]);
      return handler.endpointAccess(catalogKey(p.serviceId, 100), catalogKey(p.endpointId));
    case "foundationAdmin.updateEndpointAccess":
      only(p, ["serviceId", "endpointId", "input"]);
      return handler.updateEndpointAccess(
        catalogKey(p.serviceId, 100),
        catalogKey(p.endpointId),
        endpointAccessInput(p.input),
      );
    case "foundationAdmin.resetEndpointAccess":
      only(p, ["serviceId", "endpointId", "expectedVersion"]);
      return handler.resetEndpointAccess(
        catalogKey(p.serviceId, 100),
        catalogKey(p.endpointId),
        text(p.expectedVersion, 100),
      );
    case "foundationAdmin.getAuditSettings":
      only(p, []);
      return handler.getAuditSettings();
    case "foundationAdmin.updateAuditSettings":
      return handler.updateAuditSettings(auditSettingsInput(p));
    case "foundationAdmin.cleanupAudit":
      only(p, []);
      return handler.cleanupAudit();
    case "foundationAdmin.permissionMaintenanceSettings":
      only(p, []);
      return handler.permissionMaintenanceSettings();
    case "foundationAdmin.updatePermissionMaintenanceSettings":
      only(p, ["input"]);
      return handler.updatePermissionMaintenanceSettings(permissionMaintenanceInput(p.input));
    default:
      throw Object.assign(new Error("基础管理能力不可用"), { code: "FORBIDDEN", status: 403 });
  }
}
