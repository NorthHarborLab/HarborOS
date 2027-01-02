import type { DesktopAuditRecord } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { AuditExportRow, AuditRow } from "./types";

export function auditColumns(fields: ReadonlySet<keyof DesktopAuditRecord>) {
  const columns: NonNullable<VxeTableGridOptions<AuditRow>["columns"]> = [];
  if (fields.has("occurredAtUtc"))
    columns.push({
      field: "occurredAtUtc",
      minWidth: 168,
      slots: { default: "occurredAtUtc" },
      title: "发生时间",
    });
  if (fields.has("eventId"))
    columns.push({
      field: "eventId",
      minWidth: 210,
      slots: { default: "eventId" },
      title: "事件 ID",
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
      title: "操作人 / 来源",
    });
  if (["category", "operation"].some((field) => fields.has(field as keyof DesktopAuditRecord)))
    columns.push({
      field: "operation",
      minWidth: 178,
      slots: { default: "operation" },
      title: "类别 / 操作",
    });
  if (["targetResource", "targetId"].some((field) => fields.has(field as keyof DesktopAuditRecord)))
    columns.push({
      field: "targetResource",
      minWidth: 188,
      slots: { default: "target" },
      title: "目标",
    });
  if (fields.has("outcome"))
    columns.push({
      align: "center",
      field: "outcome",
      slots: { default: "outcome" },
      title: "结果",
      width: 100,
    });
  if (fields.has("eventId"))
    columns.push({
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
      title: "操作",
      width: 108,
    });
  return columns;
}

export const exportColumns = [
  { field: "id", minWidth: 210, title: "导出 ID" },
  { field: "rowCount", title: "行数", width: 90 },
  {
    align: "center" as const,
    field: "status",
    slots: { default: "status" },
    title: "状态",
    width: 100,
  },
  { field: "expiresAt", minWidth: 170, slots: { default: "expiresAt" }, title: "到期时间" },
  {
    align: "right" as const,
    fixed: "right" as const,
    slots: { default: "actions" },
    title: "操作",
    width: 108,
  },
] satisfies VxeTableGridOptions<AuditExportRow>["columns"];
