import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { DesktopHostPortItem } from "./types";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function hostPortsColumns(): Columns<DesktopHostPortItem> {
  return [
    {
      field: "port",
      title: "端口",
      width: 148,
      sortable: true,
      slots: { default: "port" },
    },
    {
      field: "protocol",
      title: "协议",
      width: 118,
      sortable: true,
      slots: { default: "protocol" },
    },
    {
      field: "localAddress",
      title: "监听地址与暴露范围",
      minWidth: 215,
      sortable: true,
      slots: { default: "address" },
    },
    {
      field: "processName",
      title: "所属进程",
      minWidth: 196,
      sortable: true,
      slots: { default: "process" },
    },
    {
      field: "username",
      title: "用户",
      width: 116,
      sortable: true,
      slots: { default: "username" },
    },
    {
      field: "commandLine",
      title: "命令行与工作目录",
      minWidth: 240,
      slots: { default: "command" },
    },
    {
      field: "actions",
      title: "操作",
      width: 196,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
