import { parseDatetimeLocalToUtcIso, type DesktopAuditFilters } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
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
  const from = utc(draft.from, t("filter.startTime"));
  const to = utc(draft.to, t("filter.endTime"));
  if (from) result.from = from;
  if (to) result.to = to;
  if (from && to && from >= to) throw new Error(t("filter.endBeforeStart"));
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
    if (!converted) throw new Error(t("filter.invalidTimeFormat", { label }));
    return converted;
  }
  const date = new Date(normalized);
  if (Number.isNaN(date.getTime())) throw new Error(t("filter.invalidTimeFormat", { label }));
  return date.toISOString();
}

function assignText<
  Key extends "sourceService" | "operation" | "actorId" | "targetResource" | "targetId",
>(result: DesktopAuditFilters, key: Key, value: string): void {
  const normalized = value.trim();
  if (normalized) result[key] = normalized;
}
