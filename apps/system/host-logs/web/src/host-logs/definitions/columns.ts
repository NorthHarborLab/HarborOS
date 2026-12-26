import type { DesktopHostRegistry } from "@harbor/desktop-sdk";
import type { VxeTableGridOptions } from "@harbor/desktop-sdk/ui/grid";

export const registryColumns: VxeTableGridOptions<DesktopHostRegistry>["columns"] = [
  { field: "ecosystem", title: "生态", width: 100 },
  { field: "source", title: "包源地址", minWidth: 230, slots: { default: "source" } },
  { field: "configPath", title: "配置路径", minWidth: 210, slots: { default: "path" } },
];
