import type { ConfiguredTaskExecutorRecord, ScheduledTaskExecution } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { t } from "../i18n";
import type { TaskRow } from "./types";

export function buildTaskColumns(): NonNullable<VxeTableGridOptions<TaskRow>["columns"]> {
  return [
    { field: "name", title: t("colTask"), minWidth: 230, slots: { default: "task" } },
    {
      field: "ownerAppId",
      title: t("colSourceOwner"),
      minWidth: 165,
      slots: { default: "source" },
    },
    {
      field: "scheduleKind",
      title: t("colSchedule"),
      minWidth: 160,
      slots: { default: "schedule" },
    },
    { field: "enabled", title: t("colAutoRun"), width: 95, slots: { default: "enabled" } },
    { field: "lastStatus", title: t("colLastStatus"), width: 110, slots: { default: "status" } },
    {
      field: "nextRunAt",
      title: t("colNextRun"),
      minWidth: 180,
      slots: { default: "nextRun" },
    },
    { field: "lastErrorMessage", title: t("colLastError"), minWidth: 200 },
    {
      field: "actions",
      title: t("colActions"),
      width: 180,
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function buildExecutorColumns(): NonNullable<
  VxeTableGridOptions<ConfiguredTaskExecutorRecord>["columns"]
> {
  return [
    { field: "name", title: t("colExecutor"), minWidth: 220, slots: { default: "name" } },
    { field: "kind", title: t("colKind"), width: 140, slots: { default: "kind" } },
    { field: "enabled", title: t("colStatus"), width: 88, slots: { default: "enabled" } },
    { field: "description", title: t("colDescription"), minWidth: 220 },
    {
      field: "updatedAt",
      title: t("colUpdatedAt"),
      minWidth: 170,
      slots: { default: "updatedAt" },
    },
    {
      field: "actions",
      title: t("colActions"),
      width: 130,
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function buildHistoryColumns(): NonNullable<
  VxeTableGridOptions<ScheduledTaskExecution>["columns"]
> {
  return [
    { field: "source", title: t("colTriggerSource"), width: 88, slots: { default: "source" } },
    { field: "status", title: t("colStatus"), width: 80, slots: { default: "status" } },
    {
      field: "scheduledAt",
      title: t("colScheduledAt"),
      minWidth: 155,
      slots: { default: "scheduledAt" },
    },
    {
      field: "completedAt",
      title: t("colCompletedAt"),
      minWidth: 155,
      slots: { default: "completedAt" },
    },
    { field: "attempts", title: t("colAttempts"), width: 76 },
    { field: "httpStatusCode", title: t("colHttp"), width: 70 },
    { field: "errorMessage", title: t("colFailureReason"), minWidth: 180 },
  ];
}
