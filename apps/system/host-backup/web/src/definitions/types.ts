import type {
  DesktopHostBackupDestinationKind,
  DesktopHostBackupEncryptionMode,
  DesktopHostBackupList,
  DesktopHostBackupScheduleKind,
  DesktopHostBackupSymlinkPolicy,
} from "@mistyberry/desktop-sdk";

export type WorkspaceTab = "packages" | "plans" | "targets";

export type BackupSummary = Omit<DesktopHostBackupList, "items">;

export interface BackupDraft {
  name: string;
  includeDatabases: boolean;
  selectedDatabases: string[];
  paths: string;
  excludes: string;
  symlinkPolicy: DesktopHostBackupSymlinkPolicy;
  destinationKind: DesktopHostBackupDestinationKind;
  targetPath: string;
  targetDeviceId: string;
  ossBucketKey: string;
  sftpRemoteHostId: string;
  encryptionMode: DesktopHostBackupEncryptionMode;
  password: string;
  keep: number | "";
}

export interface BackupPlanDraft {
  id: string | null;
  version: number | null;
  name: string;
  enabled: boolean;
  includeDatabases: boolean;
  selectedDatabases: string[];
  paths: string;
  excludes: string;
  symlinkPolicy: DesktopHostBackupSymlinkPolicy;
  destinationKind: DesktopHostBackupDestinationKind;
  targetPath: string;
  targetDeviceId: string;
  ossBucketKey: string;
  sftpRemoteHostId: string;
  retentionKeepLatest: number | "";
  encryptionMode: DesktopHostBackupEncryptionMode;
  passwordSecretReference: string;
  scheduleEnabled: boolean;
  scheduleKind: DesktopHostBackupScheduleKind;
  cronExpression: string;
  intervalMinutes: number;
  timeZoneId: string;
  deviceTriggerEnabled: boolean;
  triggerDeviceId: string;
  pathChangeTriggerEnabled: boolean;
  quietWindowSeconds: number;
  cooldownSeconds: number;
  guardRequireDeviceOnline: boolean;
  guardMaxCpuPercent: number | "";
  guardMinFreeSpaceMiB: number | "";
}
