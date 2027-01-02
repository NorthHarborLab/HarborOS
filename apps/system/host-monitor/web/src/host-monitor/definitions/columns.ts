import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { t } from "../i18n";
import type { HostProcessItem, HostStartupItem, HostUserMetric } from "./types";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function processColumns(): Columns<HostProcessItem> {
  return [
    {
      field: "name",
      title: t("colProcessName"),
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
      title: t("colState"),
      width: 82,
      slots: { default: "state" },
    },
    {
      field: "username",
      title: t("colUser"),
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
      title: t("colMemoryRss"),
      width: 106,
      align: "right",
      sortable: true,
      slots: { default: "memory" },
    },
    {
      field: "diskReadBytesPerSec",
      title: t("colDiskRw"),
      width: 112,
      align: "right",
      sortable: true,
      slots: { default: "disk" },
    },
    {
      field: "threads",
      title: t("colThreads"),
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
      title: t("colActions"),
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
      title: t("colHostUser"),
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
      title: t("colActiveProcesses"),
      width: 120,
      align: "right",
      sortable: true,
      slots: { default: "processCount" },
    },
    {
      field: "threadCount",
      title: t("colTotalThreads"),
      width: 116,
      align: "right",
      sortable: true,
      slots: { default: "threadCount" },
    },
    {
      field: "cpuPercent",
      title: t("colTotalCpu"),
      width: 132,
      align: "right",
      sortable: true,
      slots: { default: "cpu" },
    },
    {
      field: "memoryBytes",
      title: t("colTotalMemory"),
      width: 176,
      align: "right",
      sortable: true,
      slots: { default: "memory" },
    },
    {
      field: "actions",
      title: t("colActions"),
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
      title: t("colSystemdUnit"),
      minWidth: 260,
      sortable: true,
      slots: { default: "unit" },
    },
    {
      field: "unitFileState",
      title: t("colAutostartState"),
      width: 152,
      sortable: true,
      slots: { default: "autostart" },
    },
    {
      field: "activeState",
      title: t("colRuntimeState"),
      width: 148,
      sortable: true,
      slots: { default: "runtime" },
    },
    {
      field: "mainPid",
      title: t("colMainPid"),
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
      title: t("colMemoryUsage"),
      width: 124,
      align: "right",
      sortable: true,
      slots: { default: "memory" },
    },
    {
      field: "actions",
      title: t("colActions"),
      width: 124,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
