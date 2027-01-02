import { parseDatetimeLocalToUtcIso, type DesktopAuditFilters } from "@mistyberry/desktop-sdk";
import type { AuditFilterDraft } from "./types";

export function emptyAuditFilters(): AuditFilterDraft {
  return {
    actorId: "",
    category: "",
    from: "",
    operation: "",
    outcome: "",
    sourceService: "",
    targetId: "",
    targetResource: "",
    to: "",
  };
}

export function cloneAuditFilters(filters: AuditFilterDraft): AuditFilterDraft {
  return { ...filters };
}

export function toAuditFilters(draft: AuditFilterDraft): DesktopAuditFilters {
  const result: DesktopAuditFilters = {};
  const from = utc(draft.from, "开始时间");
  const to = utc(draft.to, "结束时间");
  if (from) result.from = from;
  if (to) result.to = to;
  if (from && to && from >= to) throw new Error("结束时间必须晚于开始时间");
  if (draft.category) result.category = draft.category;
  if (draft.outcome) result.outcome = draft.outcome;
  assignText(result, "sourceService", draft.sourceService);
  assignText(result, "operation", draft.operation);
  assignText(result, "actorId", draft.actorId);
  assignText(result, "targetResource", draft.targetResource);
  assignText(result, "targetId", draft.targetId);
  return result;
}

function utc(value: string, label: string): string | undefined {
  if (!value.trim()) return undefined;
  const normalized = value.trim();
  if (/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2})?$/.test(normalized)) {
    const converted = parseDatetimeLocalToUtcIso(normalized, "Asia/Shanghai");
    if (!converted) throw new Error(`${label}格式无效`);
    return converted;
  }
  const date = new Date(normalized);
  if (Number.isNaN(date.getTime())) throw new Error(`${label}格式无效`);
  return date.toISOString();
}

function assignText<
  Key extends "sourceService" | "operation" | "actorId" | "targetResource" | "targetId",
>(result: DesktopAuditFilters, key: Key, value: string): void {
  const normalized = value.trim();
  if (normalized) result[key] = normalized;
}
