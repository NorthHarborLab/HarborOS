import type {
  DesktopHostServiceDetail,
  DesktopHostServiceItem,
  DesktopHostServiceList,
  DesktopHostServiceLogEntry,
  DesktopHostServiceLogs,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("宿主机服务响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("宿主机服务响应字符串字段无效");
  return value;
}

function asNumber(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new Error("宿主机服务响应数值字段无效");
  }
  return value;
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("宿主机服务响应布尔字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asNullableNumber(value: unknown): number | null {
  if (value === null || value === undefined) return null;
  return asNumber(value);
}

export function parseHostServiceItem(value: unknown): DesktopHostServiceItem {
  const r = asRecord(value);
  return {
    unitName: asString(r.unitName),
    displayName: asString(r.displayName),
    description: asString(r.description),
    loadState: asString(r.loadState),
    activeState: asString(r.activeState),
    subState: asString(r.subState),
    unitFileState: asString(r.unitFileState),
    mainPid: asNumber(r.mainPid),
    memoryCurrentBytes: asNullableNumber(r.memoryCurrentBytes),
    cpuUsageNanoseconds: asNullableNumber(r.cpuUsageNanoseconds),
    cpuUsagePercent: asNullableNumber(r.cpuUsagePercent),
    activeSince: asNullableString(r.activeSince),
    favorite: asBool(r.favorite),
    canControl: asBool(r.canControl),
  };
}

export function parseHostServiceList(value: unknown): DesktopHostServiceList {
  const r = asRecord(value);
  const s = asRecord(r.summary);
  if (!Array.isArray(r.items)) throw new Error("宿主机服务列表项无效");
  return {
    hostAgentConnected: asBool(r.hostAgentConnected),
    summary: {
      total: asNumber(s.total),
      running: asNumber(s.running),
      failed: asNumber(s.failed),
      enabled: asNumber(s.enabled),
      favorites: asNumber(s.favorites),
      ...(s.totalMemoryBytes === undefined || s.totalMemoryBytes === null
        ? {}
        : { totalMemoryBytes: asNumber(s.totalMemoryBytes) }),
    },
    items: r.items.map(parseHostServiceItem),
    total: asNumber(r.total),
    page: asNumber(r.page),
    pageSize: asNumber(r.pageSize),
  };
}

export function parseHostServiceDetail(value: unknown): DesktopHostServiceDetail {
  const r = asRecord(value);
  return {
    service: parseHostServiceItem(r.service),
    fragmentPath: asNullableString(r.fragmentPath),
    execMainStatus: asNullableNumber(r.execMainStatus),
    cpuTimeMs: asNullableNumber(r.cpuTimeMs),
    unitFileContent: asString(r.unitFileContent),
  };
}

function parseHostServiceLogEntry(value: unknown): DesktopHostServiceLogEntry {
  const r = asRecord(value);
  return {
    timestamp: asString(r.timestamp),
    priority: asString(r.priority),
    pid: asNullableNumber(r.pid),
    message: asString(r.message),
  };
}

export function parseHostServiceLogs(value: unknown): DesktopHostServiceLogs {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("宿主机服务日志列表无效");
  return {
    unitName: asString(r.unitName),
    items: r.items.map(parseHostServiceLogEntry),
    notice: asNullableString(r.notice),
  };
}

export function parseHostServiceDaemonReload(value: unknown): { reloaded: boolean } {
  const r = asRecord(value);
  return { reloaded: asBool(r.reloaded) };
}

export function parseHostServiceFavorite(value: unknown): { unitName: string; favorite: boolean } {
  const r = asRecord(value);
  return {
    unitName: asString(r.unitName),
    favorite: asBool(r.favorite),
  };
}
