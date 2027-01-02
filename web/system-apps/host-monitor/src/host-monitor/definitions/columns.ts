import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { HostProcessItem, HostStartupItem, HostUserMetric } from "./types";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function processColumns(): Columns<HostProcessItem> {
  return [
    {
      field: "name",
      title: "进程名称",
      minWidth: 174,
      sortable: true,
      slots: { default: "name" },
    },
    {
      field: "pid",
      title: "PID",
      width: 76,
      align: "right",
      sortable: true,
      slots: { default: "pid" },
    },
    {
      field: "state",
      title: "状态",
      width: 82,
      slots: { default: "state" },
    },
    {
      field: "username",
      title: "用户",
      width: 90,
      slots: { default: "username" },
    },
    {
      field: "cpuPercent",
      title: "CPU",
      width: 78,
      align: "right",
      sortable: true,
      slots: { default: "cpu" },
    },
    {
      field: "memoryRssBytes",
      title: "内存 (RSS)",
      width: 106,
      align: "right",
      sortable: true,
      slots: { default: "memory" },
    },
    {
      field: "diskReadBytesPerSec",
      title: "磁盘读写",
      width: 112,
      align: "right",
      sortable: true,
      slots: { default: "disk" },
    },
    {
      field: "threads",
      title: "线程",
      width: 70,
      align: "right",
      sortable: true,
      slots: { default: "threads" },
    },
    {
      field: "nice",
      title: "Nice",
      width: 58,
      align: "right",
      slots: { default: "nice" },
    },
    {
      field: "actions",
      title: "操作",
      width: 164,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function userColumns(): Columns<HostUserMetric> {
  return [
    {
      field: "username",
      title: "宿主机用户",
      minWidth: 200,
      sortable: true,
      slots: { default: "username" },
    },
    {
      field: "uid",
      title: "UID",
      width: 96,
      align: "right",
      sortable: true,
      slots: { default: "uid" },
    },
    {
      field: "processCount",
      title: "活跃进程数",
      width: 120,
      align: "right",
      sortable: true,
      slots: { default: "processCount" },
    },
    {
      field: "threadCount",
      title: "总线程数",
      width: 116,
      align: "right",
      sortable: true,
      slots: { default: "threadCount" },
    },
    {
      field: "cpuPercent",
      title: "合计 CPU",
      width: 132,
      align: "right",
      sortable: true,
      slots: { default: "cpu" },
    },
    {
      field: "memoryBytes",
      title: "合计内存占用",
      width: 176,
      align: "right",
      sortable: true,
      slots: { default: "memory" },
    },
    {
      field: "actions",
      title: "操作",
      width: 120,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function startupColumns(): Columns<HostStartupItem> {
  return [
    {
      field: "unitName",
      title: "systemd 服务单元",
      minWidth: 260,
      sortable: true,
      slots: { default: "unit" },
    },
    {
      field: "unitFileState",
      title: "开机自启状态",
      width: 152,
      sortable: true,
      slots: { default: "autostart" },
    },
    {
      field: "activeState",
      title: "当前运行态",
      width: 148,
      sortable: true,
      slots: { default: "runtime" },
    },
    {
      field: "mainPid",
      title: "主 PID",
      width: 92,
      align: "right",
      slots: { default: "pid" },
    },
    {
      field: "cpuUsagePercent",
      title: "CPU",
      width: 112,
      align: "right",
      sortable: true,
      slots: { default: "cpu" },
    },
    {
      field: "memoryCurrentBytes",
      title: "内存占用",
      width: 124,
      align: "right",
      sortable: true,
      slots: { default: "memory" },
    },
    {
      field: "actions",
      title: "操作",
      width: 124,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
