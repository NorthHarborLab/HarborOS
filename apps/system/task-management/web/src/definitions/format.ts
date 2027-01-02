import {
  formatUtcToDatetimeLocal,
  formatUtcToDesktopDateTime,
} from "@mistyberry/desktop-sdk/ui/dateTime";
import type {
  ConfiguredTaskExecutorKind,
  ScheduledTaskRecord,
  ScheduledTaskState,
} from "@mistyberry/desktop-sdk";
import { t } from "../i18n";

export function stateLabel(state?: ScheduledTaskState | null): string {
  switch (state) {
    case "queued":
      return t("stateQueued");
    case "running":
      return t("stateRunning");
    case "retrying":
      return t("stateRetrying");
    case "succeeded":
      return t("stateSucceeded");
    case "failed":
      return t("stateFailed");
    case "cancelled":
      return t("stateCancelled");
    default:
      return t("stateNever");
  }
}

export function executorKindLabel(kind: ConfiguredTaskExecutorKind): string {
  switch (kind) {
    case "http-webhook":
      return t("kindWebhook");
    case "host-command":
      return t("kindHostCommand");
    case "notification-message":
      return t("kindNotification");
  }
}

export function ownerAppLabel(row: ScheduledTaskRecord): string {
  switch (row.ownerAppId) {
    case "host-backup":
      return "MistyBerry Backup";
    case "host-gateway":
      return "MistyBerry Gateway";
    case "host-logs":
      return t("appHostLogs");
    case "host-ladder":
      return t("appHostLadder");
    case "local-files":
      return "MistyBerry File";
    case "object-storage":
      return t("appObjectStorage");
    case "system-audit":
      return t("appSystemAudit");
    case "system-parameters":
      return t("appSystemParameters");
    case "permission-catalog":
    case "permission-management":
      return t("appPermissions");
    case "dev-workbench":
      return t("appDevWorkbench");
    case "builtin-memos":
      return t("appBuiltinMemos");
    default:
      if (row.ownerAppId) return row.ownerAppId;
      if (row.ownerService) return row.ownerService;
      return t("sourceUser");
  }
}

export function sourceLabel(row: ScheduledTaskRecord): string {
  if (row.ownerAppId === "builtin-memos") return t("sourceMemo");
  return row.managementMode === "app" ? t("sourceApp") : t("sourceUser");
}

export function time(value?: string | null): string {
  return formatUtcToDesktopDateTime(value);
}

export function toDatetimeLocalInput(value?: string | null, timeZone?: string | null): string {
  return formatUtcToDatetimeLocal(value, timeZone ?? undefined);
}

export function schedule(row: ScheduledTaskRecord): string {
  if (row.scheduleKind === "once") return t("scheduleOnce", { time: time(row.runAt) });
  if (row.scheduleKind === "cron") return row.cronExpression ?? "—";
  if (row.intervalSeconds === undefined) return "—";
  const seconds = row.intervalSeconds;
  return seconds % 86400 === 0
    ? t("everyDays", { count: seconds / 86400 })
    : seconds % 3600 === 0
      ? t("everyHours", { count: seconds / 3600 })
      : seconds % 60 === 0
        ? t("everyMinutes", { count: seconds / 60 })
        : t("everySeconds", { count: seconds });
}
