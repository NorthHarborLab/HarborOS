import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { t } from "../i18n";
import type { PersonRow } from "./types";

export function loginTime(value: string | null | undefined): string {
  if (value === undefined) return t("noViewPermission");
  if (value === null) return t("neverLoggedIn");
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? "—"
    : formatDesktopDateTime(date, { includeZoneLabel: false });
}

export function isRootAccount(row: Pick<PersonRow, "isRoot" | "linuxUid"> | undefined): boolean {
  return Boolean(row && (row.isRoot === true || row.linuxUid === 0));
}

export function formatUidGid(row: Pick<PersonRow, "linuxUid" | "linuxGid"> | undefined): string {
  if (row?.linuxUid === undefined || row.linuxGid === undefined) return t("noViewPermission");
  if (row.linuxUid < 0 || row.linuxGid < 0) return "—";
  return `${row.linuxUid}:${row.linuxGid}`;
}

export function fieldText(value: string | null | undefined) {
  return value === undefined ? t("noViewPermission") : value || "—";
}

export function userName(row?: PersonRow) {
  return row?.displayName || row?.username || row?.id || t("userFallback");
}

export function userInitial(row: PersonRow) {
  return Array.from(userName(row).trim())[0]?.toUpperCase() || "·";
}

export function userStatus(row: PersonRow) {
  if (row.isArchived) return "archived";
  if (row.isActive === undefined) return undefined;
  return row.isActive ? "active" : "inactive";
}

export function sessionPolicy(row: PersonRow) {
  if (row.allowMultipleSessions === undefined) return t("noViewPermission");
  if (!row.allowMultipleSessions) return t("singleSessionPolicy");
  return row.maxSessions === undefined
    ? t("multiSessionLimitHidden")
    : t("multiSessionMax", { max: row.maxSessions });
}

export function roleSummary(ids: string[] | undefined, readable: boolean) {
  if (ids === undefined) return t("noViewPermission");
  if (!ids.length) return t("unassigned");
  if (!readable) return t("assignedHiddenNames", { count: ids.length });
  return "";
}
