import type { ConfiguredTaskExecutorRecord, ScheduledTaskExecution } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { TaskRow } from "./types";

export const columns: NonNullable<VxeTableGridOptions<TaskRow>["columns"]> = [
  { field: "name", title: "任务", minWidth: 230, slots: { default: "task" } },
  {
    field: "ownerAppId",
    title: "任务来源 / 所属应用",
    minWidth: 165,
    slots: { default: "source" },
  },
  { field: "scheduleKind", title: "执行周期", minWidth: 160, slots: { default: "schedule" } },
  { field: "enabled", title: "自动执行", width: 95, slots: { default: "enabled" } },
  { field: "lastStatus", title: "最近状态", width: 110, slots: { default: "status" } },
  {
    field: "nextRunAt",
    title: "下次执行（北京时间）",
    minWidth: 180,
    slots: { default: "nextRun" },
  },
  { field: "lastErrorMessage", title: "最近失败原因", minWidth: 200 },
  { field: "actions", title: "操作", width: 180, fixed: "right", slots: { default: "actions" } },
];

export const executorColumns: NonNullable<
  VxeTableGridOptions<ConfiguredTaskExecutorRecord>["columns"]
> = [
  { field: "name", title: "执行器", minWidth: 220, slots: { default: "name" } },
  { field: "kind", title: "类型", width: 140, slots: { default: "kind" } },
  { field: "enabled", title: "状态", width: 88, slots: { default: "enabled" } },
  { field: "description", title: "说明", minWidth: 220 },
  { field: "updatedAt", title: "更新时间", minWidth: 170, slots: { default: "updatedAt" } },
  { field: "actions", title: "操作", width: 130, fixed: "right", slots: { default: "actions" } },
];

export const historyColumns: NonNullable<VxeTableGridOptions<ScheduledTaskExecution>["columns"]> = [
  { field: "source", title: "触发方式", width: 88, slots: { default: "source" } },
  { field: "status", title: "状态", width: 80, slots: { default: "status" } },
  { field: "scheduledAt", title: "计划时间", minWidth: 155, slots: { default: "scheduledAt" } },
  { field: "completedAt", title: "完成时间", minWidth: 155, slots: { default: "completedAt" } },
  { field: "attempts", title: "尝试次数", width: 76 },
  { field: "httpStatusCode", title: "HTTP", width: 70 },
  { field: "errorMessage", title: "失败原因", minWidth: 180 },
];
