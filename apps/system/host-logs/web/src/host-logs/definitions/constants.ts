import { t } from "../i18n";
import type { LogFilters } from "./types";

export function getPriorities(): Record<LogFilters["priority"], string> {
  return {
    all: t("priorityAll"),
    err: t("priorityErr"),
    warning: t("priorityWarning"),
    info: t("priorityInfo"),
    debug: t("priorityDebug"),
  };
}

export function getRanges(): ReadonlyArray<readonly [LogFilters["sinceMinutes"], string]> {
  return [
    [15, t("range15m")],
    [60, t("range1h")],
    [360, t("range6h")],
    [1440, t("range24h")],
    [10080, t("range7d")],
  ];
}

export const defaultFilters: LogFilters = {
  unit: "",
  priority: "all",
  sinceMinutes: 60,
  search: "",
};
export const pollInterval = 3000;
