import type { DesktopDevForgeItem } from "@mistyberry/desktop-sdk";
import type { DesktopDevTask } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { DesktopDevProject } from "./types";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function projectDirectoryColumns(): Columns<DesktopDevProject> {
  return [
    {
      field: "name",
      title: "项目名称与宿主机路径",
      minWidth: 260,
      slots: { default: "project" },
    },
    {
      field: "defaultEngine",
      title: "默认引擎",
      width: 145,
      slots: { default: "engine" },
    },
    {
      field: "defaultMode",
      title: "默认策略",
      width: 180,
      slots: { default: "strategy" },
    },
    {
      field: "workspacesCount",
      title: "Worktrees",
      width: 96,
      align: "right",
      slots: { default: "workspaces" },
    },
    {
      field: "__actions",
      title: "操作",
      width: 168,
      fixed: "right",
      align: "right",
      slots: { default: "actions" },
    },
  ];
}

export function forgeColumns(writable: boolean): Columns<DesktopDevForgeItem> {
  const columns: Columns<DesktopDevForgeItem> = [
    { field: "number", title: "编号", width: 132, slots: { default: "number" } },
    { field: "title", title: "标题与分支", minWidth: 205, slots: { default: "subject" } },
    { field: "state", title: "状态", width: 108 },
  ];
  if (writable)
    columns.push({
      field: "__actions",
      title: "操作",
      fixed: "right",
      width: 95,
      align: "right",
      slots: { default: "actions" },
    });
  return columns;
}

export function taskColumns(goals: boolean): Columns<DesktopDevTask> {
  const columns: Columns<DesktopDevTask> = [
    { field: "title", title: "会话与工作区", minWidth: 208, slots: { default: "session" } },
    { field: "status", title: "引擎与状态", width: 136, slots: { default: "status" } },
    { field: "queued", title: "待发指令", width: 108, slots: { default: "queue" } },
  ];
  if (goals)
    columns.push({
      field: "goal",
      title: "目标与轮次",
      minWidth: 178,
      slots: { default: "progress" },
    });
  columns.push({
    field: "__actions",
    title: "操作",
    width: goals ? 196 : 104,
    fixed: "right",
    align: "right",
    slots: { default: "actions" },
  });
  return columns;
}
