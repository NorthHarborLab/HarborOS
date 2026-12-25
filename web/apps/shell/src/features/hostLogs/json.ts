import type {
  DesktopHostLogBackup,
  DesktopHostLogMaintenanceSchedule,
  DesktopHostLogSources,
  DesktopHostLogItem,
  DesktopHostLogQueryResult,
  DesktopHostToolchain,
  DesktopHostRegistry,
  DesktopHostToolchainSnapshot,
} from "@desktop/contracts";
import { record, text, flag, integer, list, choice } from "../hostShared/json";
export function parseLogBackup(value: unknown): DesktopHostLogBackup {
  const item = record(value);
  return { archivePath: text(item.archivePath), sizeBytes: integer(item.sizeBytes) };
}
export function parseLogCleanup(value: unknown) {
  return { retainDays: integer(record(value).retainDays) };
}
export function parseLogMaintenanceSchedule(value: unknown): DesktopHostLogMaintenanceSchedule {
  const item = record(value);
  return {
    logCleanupEnabled: flag(item.logCleanupEnabled),
    retainDays: integer(item.retainDays),
    backupBeforeCleanup: flag(item.backupBeforeCleanup),
    logScheduleKind: choice(item.logScheduleKind, "interval", "cron"),
    logIntervalSeconds: integer(item.logIntervalSeconds),
    logCronExpression: item.logCronExpression == null ? null : text(item.logCronExpression),
    partitionsEnabled: flag(item.partitionsEnabled),
    deliveryHistoryRetentionDays: integer(item.deliveryHistoryRetentionDays),
    partitionScheduleKind: choice(item.partitionScheduleKind, "interval", "cron"),
    partitionIntervalSeconds: integer(item.partitionIntervalSeconds),
    partitionCronExpression:
      item.partitionCronExpression == null ? null : text(item.partitionCronExpression),
    timeZoneId: text(item.timeZoneId),
    revision: text(item.revision),
    updatedAtUtc: text(item.updatedAtUtc),
    logNextRunAt: item.logNextRunAt == null ? null : text(item.logNextRunAt),
    logLastStatus: item.logLastStatus == null ? null : text(item.logLastStatus),
    logLastSucceededAt: item.logLastSucceededAt == null ? null : text(item.logLastSucceededAt),
    partitionNextRunAt: item.partitionNextRunAt == null ? null : text(item.partitionNextRunAt),
    partitionLastStatus: item.partitionLastStatus == null ? null : text(item.partitionLastStatus),
    partitionLastSucceededAt:
      item.partitionLastSucceededAt == null ? null : text(item.partitionLastSucceededAt),
    synced: typeof item.synced === "boolean" ? item.synced : undefined,
  };
}
export function parseLogSources(value: unknown): DesktopHostLogSources {
  const item = record(value);
  return {
    journaldAvailable: flag(item.journaldAvailable),
    hostAgentConnected: flag(item.hostAgentConnected),
    units: list(item.units, text),
  };
}
export function parseLogItem(value: unknown): DesktopHostLogItem {
  const item = record(value);
  return {
    cursor: text(item.cursor),
    timestamp: text(item.timestamp),
    unit: text(item.unit),
    priority: text(item.priority),
    pid: item.pid === null ? null : integer(item.pid),
    identifier: text(item.identifier),
    message: text(item.message),
  };
}
export function parseLogQueryResult(value: unknown): DesktopHostLogQueryResult {
  const item = record(value);
  return {
    journaldAvailable: flag(item.journaldAvailable),
    notice: item.notice === null ? null : text(item.notice),
    totalReturned: integer(item.totalReturned),
    items: list(item.items, parseLogItem),
  };
}
export function parseToolchain(value: unknown): DesktopHostToolchain {
  const item = record(value);
  return {
    id: text(item.id),
    name: text(item.name),
    category: text(item.category),
    installed: flag(item.installed),
    version: item.version === null ? null : text(item.version),
    executablePath: item.executablePath === null ? null : text(item.executablePath),
    hint: item.hint === null ? null : text(item.hint),
  };
}
export function parseRegistry(value: unknown): DesktopHostRegistry {
  const item = record(value);
  return {
    ecosystem: text(item.ecosystem),
    source: text(item.source),
    configPath: text(item.configPath),
  };
}
export function parseToolchainSnapshot(value: unknown): DesktopHostToolchainSnapshot {
  const item = record(value);
  return {
    osDescription: text(item.osDescription),
    kernelVersion: text(item.kernelVersion),
    architecture: text(item.architecture),
    capturedAt: text(item.capturedAt),
    installedCount: integer(item.installedCount),
    totalProbed: integer(item.totalProbed),
    toolchains: list(item.toolchains, parseToolchain),
    registries: list(item.registries, parseRegistry),
  };
}
