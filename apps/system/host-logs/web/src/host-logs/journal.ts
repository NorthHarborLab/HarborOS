import {
  formatUtcToDesktopDateTime,
  parseAppIntent,
  type DesktopOpenParams,
  type DesktopHostLogItem,
  type DesktopHostLogQuery,
} from "@mistyberry/desktop-sdk";
import { defaultFilters } from "./definitions/constants";
import type { LogFilters } from "./definitions/types";

export function intentFilters(params?: DesktopOpenParams): LogFilters | undefined {
  const intent = parseAppIntent(params);
  if (intent?.intent !== "open-service-logs") return;
  return { ...defaultFilters, unit: intent.unitName ?? "", search: intent.search ?? "" };
}

export function buildQuery(filters: LogFilters): DesktopHostLogQuery {
  const { unit, priority, sinceMinutes, search } = filters;
  return {
    priority,
    sinceMinutes,
    limit: 200,
    ...(unit && { unit }),
    ...(search.trim() && { search: search.trim() }),
  };
}

export function priorityTone(priority: string) {
  switch (priority.toLowerCase()) {
    case "emerg":
    case "alert":
    case "crit":
    case "critical":
    case "fatal":
    case "err":
    case "error":
      return "danger";
    case "warning":
    case "warn":
      return "warning";
    case "notice":
    case "info":
    case "information":
      return "info";
    default:
      return "neutral";
  }
}

export function timestamp(raw: string) {
  return formatUtcToDesktopDateTime(raw);
}

export function logText(items: DesktopHostLogItem[]) {
  return items
    .map(
      ({ timestamp, priority, unit, identifier, pid, message }) =>
        `${timestamp} [${priority}] ${unit} ${identifier}${pid === null ? "" : `[${pid}]`} : ${message}`,
    )
    .join("\n");
}

export function downloadLogs(items: DesktopHostLogItem[]) {
  const link = document.createElement("a");
  link.href = URL.createObjectURL(new Blob([logText(items)], { type: "text/plain;charset=utf-8" }));
  link.download = `journald-${Date.now()}.txt`;
  try {
    link.click();
  } finally {
    URL.revokeObjectURL(link.href);
  }
}
