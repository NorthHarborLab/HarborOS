import type { DesktopAuditRecord } from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { desktopLocale, t } from "../i18n";
import { auditFieldLabels, categoryLabels, outcomeLabels } from "./constants";
import type { AuditDetailEntry } from "./types";

const detailOrder = Object.keys(auditFieldLabels) as Array<keyof DesktopAuditRecord>;

export function auditDetailEntries(record?: DesktopAuditRecord): AuditDetailEntry[] {
  if (!record) return [];
  return detailOrder.flatMap((key) =>
    Object.hasOwn(record, key)
      ? [{ key, label: auditFieldLabels[key], value: displayAuditValue(record[key], key) }]
      : [],
  );
}

export function displayAuditValue(
  value: DesktopAuditRecord[keyof DesktopAuditRecord],
  key: keyof DesktopAuditRecord,
): string {
  if (value === null || value === "") return "—";
  if (value === undefined) return t("common.unavailable");
  if (key === "occurredAtUtc" || key === "receivedAtUtc") return dateTime(String(value));
  if (key === "category")
    return categoryLabels[value as keyof typeof categoryLabels] ?? String(value);
  if (key === "outcome") return outcomeLabels[value as keyof typeof outcomeLabels] ?? String(value);
  if (key === "changedFields" && Array.isArray(value)) {
    const sep = desktopLocale.value === "en-US" ? ", " : "、";
    return value.join(sep) || "—";
  }
  return typeof value === "object" ? JSON.stringify(value, null, 2) : String(value);
}

export function dateTime(value?: string): string {
  if (!value) return "—";
  return formatDesktopDateTime(value);
}

export function actorText(row: DesktopAuditRecord): string {
  return row.actorName ?? row.actorId ?? row.sourceService ?? "—";
}

export function operationText(row: DesktopAuditRecord): string {
  const category = row.category ? categoryLabels[row.category] : undefined;
  return [category, row.operation].filter(Boolean).join(" / ") || "—";
}

export function targetText(row: DesktopAuditRecord): string {
  return [row.targetResource, row.targetId].filter(Boolean).join(" / ") || "—";
}
