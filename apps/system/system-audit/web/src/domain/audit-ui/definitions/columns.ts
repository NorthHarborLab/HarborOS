import type { DesktopAuditRecord } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { t } from "../i18n";
import type { AuditExportRow, AuditRow } from "./types";

export function auditColumns(fields: ReadonlySet<keyof DesktopAuditRecord>) {
  const columns: NonNullable<VxeTableGridOptions<AuditRow>["columns"]> = [];
  if (fields.has("occurredAtUtc"))
    columns.push({
      field: "occurredAtUtc",
      minWidth: 168,
      slots: { default: "occurredAtUtc" },
      title: t("field.occurredAtUtc"),
    });
  if (fields.has("eventId"))
    columns.push({
      field: "eventId",
      minWidth: 210,
      slots: { default: "eventId" },
      title: t("field.eventId"),
    });
  if (
    ["actorName", "actorId", "sourceService"].some((field) =>
      fields.has(field as keyof DesktopAuditRecord),
    )
  )
    columns.push({
      field: "actorName",
      minWidth: 165,
      slots: { default: "actor" },
      title: t("col.actorOrSource"),
    });
  if (["category", "operation"].some((field) => fields.has(field as keyof DesktopAuditRecord)))
    columns.push({
      field: "operation",
      minWidth: 178,
      slots: { default: "operation" },
      title: t("col.categoryOrOp"),
    });
  if (["targetResource", "targetId"].some((field) => fields.has(field as keyof DesktopAuditRecord)))
    columns.push({
      field: "targetResource",
      minWidth: 188,
      slots: { default: "target" },
      title: t("col.target"),
    });
  if (fields.has("outcome"))
    columns.push({
      align: "center",
      field: "outcome",
      slots: { default: "outcome" },
      title: t("field.outcome"),
      width: 100,
    });
  if (fields.has("eventId"))
    columns.push({
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
      title: t("col.actions"),
      width: 108,
    });
  return columns;
}

export function getExportColumns(): NonNullable<VxeTableGridOptions<AuditExportRow>["columns"]> {
  return [
    { field: "id", minWidth: 210, title: t("col.exportId") },
    { field: "rowCount", title: t("col.rowCount"), width: 90 },
    {
      align: "center",
      field: "status",
      slots: { default: "status" },
      title: t("col.status"),
      width: 108,
    },
    {
      field: "expiresAt",
      minWidth: 170,
      slots: { default: "expiresAt" },
      title: t("col.expiresAt"),
    },
    {
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
      title: t("col.actions"),
      width: 108,
    },
  ];
}

export const exportColumns = getExportColumns();
