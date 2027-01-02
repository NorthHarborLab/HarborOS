import type { DesktopHostServiceItem } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function hostServiceColumns(): Columns<DesktopHostServiceItem> {
  return [
    {
      field: "favorite",
      title: "常用",
      width: 64,
      align: "center",
      sortable: true,
      slots: { default: "favorite" },
    },
    {
      field: "unitName",
      title: "服务单元",
      minWidth: 230,
      sortable: true,
      slots: { default: "unit" },
    },
    {
      field: "activeState",
      title: "运行状态",
      width: 148,
      sortable: true,
      slots: { default: "runtime" },
    },
    {
      field: "unitFileState",
      title: "开机自启",
      sortable: true,
      width: 148,
      slots: { default: "autostart" },
    },
    {
      field: "mainPid",
      title: "PID",
      width: 88,
      align: "right",
      slots: { default: "pid" },
    },
    {
      field: "cpuUsagePercent",
      title: "CPU 使用率",
      width: 152,
      align: "right",
      sortable: true,
      slots: { default: "cpu" },
    },
    {
      field: "memoryCurrentBytes",
      title: "内存占用",
      width: 118,
      align: "right",
      sortable: true,
      slots: { default: "memory" },
    },
    {
      field: "actions",
      title: "操作",
      width: 156,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
