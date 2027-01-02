import { t } from "../backupMessages";
import {
  formatBytes as formatSdkBytes,
  formatUtcToDesktopDateTime,
  type DesktopHostBackupDestinationKind,
  type DesktopHostBackupEncryptionMode,
  type DesktopHostBackupItem,
  type DesktopHostBackupPlan,
  type DesktopHostBackupTriggerKind,
} from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";

export function getBackupColumns(): NonNullable<
  VxeTableGridOptions<DesktopHostBackupItem>["columns"]
> {
  return [
    { field: "name", title: t("colBackupName"), minWidth: 180 },
    {
      field: "destinationKind",
      title: t("colDestination"),
      width: 112,
      slots: { default: "destination" },
    },
    {
      field: "encryptionMode",
      title: t("colEncryption"),
      width: 96,
      slots: { default: "encryption" },
    },
    {
      field: "triggerKind",
      title: t("colTrigger"),
      width: 96,
      slots: { default: "trigger" },
    },
    {
      field: "includedDatabases",
      title: t("colSources"),
      align: "right",
      width: 96,
      slots: { default: "sources" },
    },
    {
      field: "sizeBytes",
      title: t("colSize"),
      align: "right",
      width: 108,
      slots: { default: "size" },
    },
    { field: "sha256", title: t("colSha256"), minWidth: 140, slots: { default: "hash" } },
    { field: "createdAt", title: t("colCreatedAt"), width: 168, slots: { default: "created" } },
    {
      field: "actions",
      title: t("colActions"),
      fixed: "right",
      align: "right",
      width: 280,
      slots: { default: "actions" },
    },
  ];
}

export function getPlanColumns(): NonNullable<
  VxeTableGridOptions<DesktopHostBackupPlan>["columns"]
> {
  return [
    { field: "name", title: t("colPlanName"), minWidth: 170 },
    {
      field: "enabled",
      title: t("colPlanStatus"),
      width: 82,
      slots: { default: "enabled" },
    },
    {
      field: "destinationKind",
      title: t("colTargetAndEncryption"),
      minWidth: 160,
      slots: { default: "target" },
    },
    {
      field: "scheduleEnabled",
      title: t("colTriggerStrategy"),
      minWidth: 190,
      slots: { default: "triggers" },
    },
    {
      field: "lastStatus",
      title: t("colLastResult"),
      width: 110,
      slots: { default: "status" },
    },
    {
      field: "nextRunAt",
      title: t("colNextRun"),
      width: 168,
      slots: { default: "nextRun" },
    },
    {
      field: "actions",
      title: t("colActions"),
      fixed: "right",
      align: "right",
      width: 220,
      slots: { default: "planActions" },
    },
  ];
}

export const backupColumns: VxeTableGridOptions<DesktopHostBackupItem>["columns"] =
  getBackupColumns();

export const planColumns: VxeTableGridOptions<DesktopHostBackupPlan>["columns"] = getPlanColumns();

export function formatBytes(bytes: number): string {
  return formatSdkBytes(bytes, { decimals: 2, fallback: "0 B" });
}

export function destinationLabel(kind?: DesktopHostBackupDestinationKind): string {
  switch (kind) {
    case "special-path":
      return t("destSpecialPath");
    case "oss":
      return t("destOss");
    case "sftp":
      return t("destSftp");
    default:
      return t("destLocal");
  }
}

export function encryptionLabel(mode?: DesktopHostBackupEncryptionMode): string {
  switch (mode) {
    case "password":
      return t("encPassword");
    case "tpm2":
      return t("encTpm2");
    default:
      return t("hostKey");
  }
}

export function triggerLabel(kind?: DesktopHostBackupTriggerKind): string {
  switch (kind) {
    case "scheduled":
      return t("trigScheduled");
    case "device-attached":
      return t("trigDeviceAttached");
    case "path-changed":
      return t("trigPathChanged");
    default:
      return t("trigManual");
  }
}

export function planStatusLabel(status: string): string {
  switch (status) {
    case "succeeded":
      return t("statusSucceeded");
    case "failed":
      return t("statusFailed");
    case "running":
      return t("statusRunning");
    case "skipped":
      return t("statusSkipped");
    default:
      return t("statusIdle");
  }
}

export function formatBackupDateTime(value: string | null | undefined): string {
  return formatUtcToDesktopDateTime(value);
}
