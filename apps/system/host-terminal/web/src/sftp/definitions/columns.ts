import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { DesktopSftpEntry, DesktopSftpTransferJob, LocalPaneRow } from "./types";

type Columns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function localFilesColumns(): Columns<LocalPaneRow> {
  return [
    {
      type: "checkbox",
      width: 40,
      align: "center",
    },
    {
      field: "name",
      title: "名称",
      minWidth: 190,
      sortable: true,
      slots: { default: "name" },
    },
    {
      field: "sizeBytes",
      title: "大小",
      width: 96,
      align: "right",
      sortable: true,
      slots: { default: "size" },
    },
    {
      field: "modeOctal",
      title: "权限",
      width: 108,
      slots: { default: "mode" },
    },
    {
      field: "modifiedAt",
      title: "修改时间",
      width: 148,
      sortable: true,
      slots: { default: "modifiedAt" },
    },
    {
      field: "actions",
      title: "操作",
      width: 186,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function remoteFilesColumns(): Columns<DesktopSftpEntry> {
  return [
    {
      field: "name",
      title: "名称",
      minWidth: 190,
      sortable: true,
      slots: { default: "name" },
    },
    {
      field: "sizeBytes",
      title: "大小",
      width: 96,
      align: "right",
      sortable: true,
      slots: { default: "size" },
    },
    {
      field: "permissionsOctal",
      title: "权限",
      width: 118,
      sortable: true,
      slots: { default: "permissions" },
    },
    {
      field: "updatedAt",
      title: "修改时间",
      width: 148,
      sortable: true,
      slots: { default: "updatedAt" },
    },
    {
      field: "actions",
      title: "操作",
      width: 344,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export function transferQueueColumns(): Columns<DesktopSftpTransferJob> {
  return [
    {
      field: "direction",
      title: "方向与主机",
      width: 176,
      slots: { default: "direction" },
    },
    {
      field: "localPath",
      title: "本机 ↔ 远程路径",
      minWidth: 280,
      slots: { default: "paths" },
    },
    {
      field: "transferredBytes",
      title: "传输进度与断点续传",
      width: 268,
      slots: { default: "progress" },
    },
    {
      field: "speedBytesPerSec",
      title: "实时速率",
      width: 116,
      align: "right",
      slots: { default: "speed" },
    },
    {
      field: "status",
      title: "状态",
      width: 172,
      slots: { default: "status" },
    },
    {
      field: "actions",
      title: "操作",
      width: 184,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}
