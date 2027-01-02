import type { DesktopAiModel } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export const modelColumns: Columns<DesktopAiModel> = [
  { field: "upstreamModel", title: "模型", minWidth: 220, slots: { default: "model" } },
  { field: "capabilities", title: "能力", minWidth: 200, slots: { default: "capabilities" } },
  { field: "tokenPricing", title: "计费配置", width: 136, slots: { default: "pricing" } },
  { field: "maxConcurrent", title: "每身份并发", width: 112 },
  { field: "requestsPerMinute", title: "每身份 RPM", width: 116 },
  { field: "enabled", title: "状态", width: 90, slots: { default: "enabled" } },
  { align: "right", title: "操作", width: 96, fixed: "right", slots: { default: "actions" } },
];
