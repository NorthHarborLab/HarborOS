import { t } from "../backupMessages";
import {
  formatBytes as formatSdkBytes,
  formatUtcToDesktopDateTime,
  type DesktopHostBackupDestinationKind,
  type DesktopHostBackupEncryptionMode,
  type DesktopHostBackupItem,
  type DesktopHostBackupPlan,
  type DesktopHostBackupTriggerKind,
} from "@harbor/desktop-sdk";
import type { VxeTableGridOptions } from "@harbor/desktop-sdk/ui/grid";

export const backupColumns: VxeTableGridOptions<DesktopHostBackupItem>["columns"] = [
  { field: "name", title: "备份名称", minWidth: 180 },
  {
    field: "destinationKind",
    title: "目标介质",
    width: 112,
    slots: { default: "destination" },
  },
  {
    field: "encryptionMode",
    title: "加密",
    width: 96,
    slots: { default: "encryption" },
  },
  {
    field: "triggerKind",
    title: "来源",
    width: 96,
    slots: { default: "trigger" },
  },
  {
    field: "includedDatabases",
    title: "DB / 路径",
    align: "right",
    width: 96,
    slots: { default: "sources" },
  },
  { field: "sizeBytes", title: "大小", align: "right", width: 108, slots: { default: "size" } },
  { field: "sha256", title: "SHA-256", minWidth: 140, slots: { default: "hash" } },
  { field: "createdAt", title: "创建时间", width: 168, slots: { default: "created" } },
  {
    field: "actions",
    title: "操作",
    fixed: "right",
    align: "right",
    width: 280,
    slots: { default: "actions" },
  },
];

export const planColumns: VxeTableGridOptions<DesktopHostBackupPlan>["columns"] = [
  { field: "name", title: "方案名称", minWidth: 170 },
  {
    field: "enabled",
    title: "状态",
    width: 82,
    slots: { default: "enabled" },
  },
  {
    field: "destinationKind",
    title: "目标与加密",
    minWidth: 160,
    slots: { default: "target" },
  },
  {
    field: "scheduleEnabled",
    title: "触发策略",
    minWidth: 190,
    slots: { default: "triggers" },
  },
  {
    field: "lastStatus",
    title: "最近结果",
    width: 110,
    slots: { default: "status" },
  },
  {
    field: "nextRunAt",
    title: "下次运行",
    width: 168,
    slots: { default: "nextRun" },
  },
  {
    field: "actions",
    title: "操作",
    fixed: "right",
    align: "right",
    width: 220,
    slots: { default: "planActions" },
  },
];

export function formatBytes(bytes: number): string {
  return formatSdkBytes(bytes, { decimals: 2, fallback: "0 B" });
}

export function destinationLabel(kind?: DesktopHostBackupDestinationKind): string {
  switch (kind) {
    case "special-path":
      return "U盘/特殊路径";
    case "oss":
      return "OSS 逻辑桶";
    case "sftp":
      return "SFTP 远端";
    default:
      return "本地仓库";
  }
}

export function encryptionLabel(mode?: DesktopHostBackupEncryptionMode): string {
  switch (mode) {
    case "password":
      return "口令加密";
    case "tpm2":
      return "TPM 2.0";
    default:
      return t("hostKey");
  }
}

export function triggerLabel(kind?: DesktopHostBackupTriggerKind): string {
  switch (kind) {
    case "scheduled":
      return "定时触发";
    case "device-attached":
      return "设备插入";
    case "path-changed":
      return "路径变更";
    default:
      return "手动备份";
  }
}

export function planStatusLabel(status: string): string {
  switch (status) {
    case "succeeded":
      return "成功";
    case "failed":
      return "失败";
    case "running":
      return "执行中";
    case "skipped":
      return "已跳过";
    default:
      return "待机";
  }
}

export function formatBackupDateTime(value: string | null | undefined): string {
  return formatUtcToDesktopDateTime(value);
}
