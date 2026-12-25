import type { VxeTableGridOptions } from "@harbor/desktop-sdk/ui/grid";
import type { Application } from "./types";
export function appColumns(
  summary: boolean,
): NonNullable<VxeTableGridOptions<Application>["columns"]> {
  return [
    { field: "name", title: "系统应用", minWidth: 200, slots: { default: "name" } },
    summary
      ? { field: "binding", title: "出站策略", minWidth: 135, slots: { default: "binding" } }
      : { field: "processes", title: "状态", width: 100, slots: { default: "status" } },
    { field: "actual", title: "实际出口", minWidth: 120, slots: { default: "actual" } },
    summary
      ? { title: "延迟", width: 95, slots: { default: "delay" } }
      : { field: "count", title: "连接数", width: 85, align: "right" },
    ...(summary
      ? [{ field: "rate" as const, title: "下载速率", minWidth: 155, slots: { default: "rate" } }]
      : []),
  ];
}
