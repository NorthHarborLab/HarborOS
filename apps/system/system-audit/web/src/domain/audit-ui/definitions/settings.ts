import type { DesktopAuditSettings, DesktopAuditSettingsUpdate } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
import { validateRetentionDays } from "./tabs";

export type AuditSettingsDraft = Required<DesktopAuditSettingsUpdate>;
export type AuditSettingsPatch =
  | DesktopAuditSettingsUpdate
  | { exportMaxRows: number; retentionDays?: never };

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
    if (deliveryError) return t("val.deliveryPrefix", { error: deliveryError });
    for (const key of ["cleanup", "partition"] as const) {
      const label = key === "cleanup" ? t("val.cleanupLabel") : t("val.partitionLabel");
      if (draft[`${key}ScheduleKind`] === "interval") {
        const seconds = draft[`${key}IntervalSeconds`];
        if (!Number.isInteger(seconds) || seconds < 60 || seconds > 31_536_000) {
          return t("val.intervalRange", { label });
        }
      } else if (!draft[`${key}CronExpression`]?.trim()) {
        return t("val.cronRequired", { label });
      }
    }
  }
  if (
    fields.includes("exportMaxRows") &&
    (!Number.isInteger(draft.exportMaxRows) ||
      draft.exportMaxRows < 1 ||
      draft.exportMaxRows > 10000)
  ) {
    return t("val.exportMaxRange");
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
