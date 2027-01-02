import type { DesktopAuditSettings, DesktopAuditSettingsUpdate } from "@mistyberry/desktop-sdk";
import { validateRetentionDays } from "./tabs";

export type AuditSettingsDraft = Required<DesktopAuditSettingsUpdate>;
export type AuditSettingsPatch =
  | DesktopAuditSettingsUpdate
  | { exportMaxRows: number; retentionDays?: never };

// 1.0.200 的客户端原样转发对象，但旧类型只声明了包含保留天数的写入。
export interface AuditSettingsWriter {
  updateAuditSettings(input: number | AuditSettingsPatch): Promise<void>;
}

export function settingsDraft(settings: Partial<DesktopAuditSettings>): AuditSettingsDraft {
  return {
    retentionDays: settings.retentionDays ?? 90,
    deliveryHistoryRetentionDays: settings.deliveryHistoryRetentionDays ?? 90,
    exportMaxRows: settings.exportMaxRows ?? 10000,
    autoCleanupEnabled: settings.autoCleanupEnabled ?? true,
    cleanupScheduleKind: settings.cleanupScheduleKind ?? "cron",
    cleanupIntervalSeconds: settings.cleanupIntervalSeconds ?? 86400,
    cleanupCronExpression: settings.cleanupCronExpression ?? "0 20 3 * * ?",
    partitionsEnabled: settings.partitionsEnabled ?? true,
    partitionScheduleKind: settings.partitionScheduleKind ?? "cron",
    partitionIntervalSeconds: settings.partitionIntervalSeconds ?? 21600,
    partitionCronExpression: settings.partitionCronExpression ?? "0 10 2 * * ?",
    timeZoneId: settings.timeZoneId ?? "Asia/Shanghai",
  };
}

export function validateAuditSettings(
  draft: AuditSettingsDraft,
  fields: readonly string[],
): string | null {
  if (fields.includes("retentionDays")) {
    const daysError = validateRetentionDays(draft.retentionDays);
    if (daysError) return daysError;
    const deliveryError = validateRetentionDays(draft.deliveryHistoryRetentionDays);
    if (deliveryError) return "投递历史" + deliveryError;
    for (const key of ["cleanup", "partition"] as const) {
      const label = key === "cleanup" ? "清理" : "分区";
      if (draft[`${key}ScheduleKind`] === "interval") {
        const seconds = draft[`${key}IntervalSeconds`];
        if (!Number.isInteger(seconds) || seconds < 60 || seconds > 31_536_000) {
          return label + "间隔必须是 60 到 31536000 之间的整数秒";
        }
      } else if (!draft[`${key}CronExpression`]?.trim()) {
        return "请填写" + label + " Cron 表达式";
      }
    }
  }
  if (
    fields.includes("exportMaxRows") &&
    (!Number.isInteger(draft.exportMaxRows) ||
      draft.exportMaxRows < 1 ||
      draft.exportMaxRows > 10000)
  ) {
    return "导出最大行数必须是 1 到 10000 之间的整数";
  }
  return null;
}

export function auditSettingsPatch(
  draft: AuditSettingsDraft,
  fields: readonly string[],
): AuditSettingsPatch | null {
  const exportLimit = fields.includes("exportMaxRows")
    ? { exportMaxRows: draft.exportMaxRows }
    : null;
  if (!fields.includes("retentionDays")) return exportLimit;
  return {
    ...exportLimit,
    retentionDays: draft.retentionDays,
    deliveryHistoryRetentionDays: draft.deliveryHistoryRetentionDays,
    autoCleanupEnabled: draft.autoCleanupEnabled,
    cleanupScheduleKind: draft.cleanupScheduleKind,
    ...(draft.cleanupScheduleKind === "interval"
      ? { cleanupIntervalSeconds: draft.cleanupIntervalSeconds }
      : { cleanupCronExpression: draft.cleanupCronExpression?.trim() }),
    partitionsEnabled: draft.partitionsEnabled,
    partitionScheduleKind: draft.partitionScheduleKind,
    ...(draft.partitionScheduleKind === "interval"
      ? { partitionIntervalSeconds: draft.partitionIntervalSeconds }
      : { partitionCronExpression: draft.partitionCronExpression?.trim() }),
    timeZoneId: draft.timeZoneId.trim() || "Asia/Shanghai",
  };
}
