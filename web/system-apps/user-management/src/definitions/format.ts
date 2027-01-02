import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import type { PersonRow } from "./types";

export function loginTime(value: string | null | undefined): string {
  if (value === undefined) return "无查看权限";
  if (value === null) return "尚未登录";
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? "—"
    : formatDesktopDateTime(date, { includeZoneLabel: false });
}

export function isRootAccount(row: Pick<PersonRow, "isRoot" | "linuxUid"> | undefined): boolean {
  return Boolean(row && (row.isRoot === true || row.linuxUid === 0));
}

export function formatUidGid(row: Pick<PersonRow, "linuxUid" | "linuxGid"> | undefined): string {
  if (row?.linuxUid === undefined || row.linuxGid === undefined) return "无查看权限";
  if (row.linuxUid < 0 || row.linuxGid < 0) return "—";
  return `${row.linuxUid}:${row.linuxGid}`;
}

export function fieldText(value: string | null | undefined) {
  return value === undefined ? "无查看权限" : value || "—";
}

export function userName(row?: PersonRow) {
  return row?.displayName || row?.username || row?.id || "用户";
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
  if (row.allowMultipleSessions === undefined) return "无查看权限";
  if (!row.allowMultipleSessions) return "单会话限制（仅保留 1 个活动会话）";
  return row.maxSessions === undefined
    ? "允许多个会话 · 并发上限无查看权限"
    : `允许多个会话 · 最大并发 ${row.maxSessions} 个`;
}

export function roleSummary(ids: string[] | undefined, readable: boolean) {
  if (ids === undefined) return "无查看权限";
  if (!ids.length) return "未分配";
  if (!readable) return `已分配 ${ids.length} 个（名称无查看权限）`;
  return "";
}
