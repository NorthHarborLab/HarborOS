import type {
  DesktopHostBackupBlockDevice,
  DesktopHostBackupDeletion,
  DesktopHostBackupDestinationKind,
  DesktopHostBackupDownloadTicket,
  DesktopHostBackupEncryptionMode,
  DesktopHostBackupFsEntry,
  DesktopHostBackupFsListing,
  DesktopHostBackupItem,
  DesktopHostBackupList,
  DesktopHostBackupOssBucket,
  DesktopHostBackupPlan,
  DesktopHostBackupScheduleKind,
  DesktopHostBackupSecretOption,
  DesktopHostBackupSftpTarget,
  DesktopHostBackupSymlinkPolicy,
  DesktopHostBackupTargets,
  DesktopHostBackupTriggerKind,
  DesktopHostBackupVerification,
} from "@desktop/contracts";
import { record, text, flag, integer, list, choice } from "../hostShared/json";

function nullableText(value: unknown): string | null {
  return value == null ? null : text(value);
}

function nullableInteger(value: unknown): number | null {
  return value == null ? null : integer(value);
}

function downloadUrl(value: unknown) {
  const path = text(value);
  if (
    !/^\/api\/host\/backups\/download\/[\w.-]+$/.test(path) ||
    path.endsWith("/.") ||
    path.endsWith("/..")
  )
    throw new Error("备份下载地址无效");
  return new URL(path, window.location.origin).href;
}

export function parseBackupItem(value: unknown): DesktopHostBackupItem {
  const item = record(value);
  const parsed: DesktopHostBackupItem = {
    id: text(item.id),
    name: text(item.name),
    fileName: text(item.fileName),
    sizeBytes: integer(item.sizeBytes),
    sha256: text(item.sha256),
    includedDatabases: list(item.includedDatabases, text),
    includedPaths: list(item.includedPaths, text),
    entryCount: integer(item.entryCount),
    verified: flag(item.verified),
    createdAt: text(item.createdAt),
    createdBy: text(item.createdBy),
  };
  if (item.innerArchiveBytes !== undefined) {
    parsed.innerArchiveBytes = integer(item.innerArchiveBytes);
  }
  if (item.excludePatterns !== undefined) {
    parsed.excludePatterns = item.excludePatterns === null ? [] : list(item.excludePatterns, text);
  }
  if (item.encryptionMode !== undefined) {
    parsed.encryptionMode = choice<DesktopHostBackupEncryptionMode>(
      item.encryptionMode,
      "none",
      "password",
      "tpm2",
    );
  }
  if (item.destinationKind !== undefined) {
    parsed.destinationKind = choice<DesktopHostBackupDestinationKind>(
      item.destinationKind,
      "local",
      "special-path",
      "oss",
      "sftp",
    );
  }
  if (item.destinationTarget !== undefined) {
    parsed.destinationTarget = text(item.destinationTarget);
  }
  if (item.triggerKind !== undefined) {
    parsed.triggerKind = choice<DesktopHostBackupTriggerKind>(
      item.triggerKind,
      "manual",
      "scheduled",
      "device-attached",
      "path-changed",
    );
  }
  if (item.planId !== undefined) {
    parsed.planId = nullableText(item.planId);
  }
  return parsed;
}

export function parseBackupList(value: unknown): DesktopHostBackupList {
  const item = record(value);
  const parsed: DesktopHostBackupList = {
    canManage: flag(item.canManage),
    backupRootPath: text(item.backupRootPath),
    detectedSqliteDatabases: list(item.detectedSqliteDatabases, text),
    totalSizeBytes: integer(item.totalSizeBytes),
    items: list(item.items, parseBackupItem),
    total: integer(item.total),
  };
  if (item.tpmAvailable !== undefined) parsed.tpmAvailable = flag(item.tpmAvailable);
  if (item.tpmDetails !== undefined) parsed.tpmDetails = text(item.tpmDetails);
  if (item.maxSourceBytes !== undefined) parsed.maxSourceBytes = integer(item.maxSourceBytes);
  if (item.plansCount !== undefined) parsed.plansCount = integer(item.plansCount);
  if (item.enabledPlansCount !== undefined)
    parsed.enabledPlansCount = integer(item.enabledPlansCount);
  return parsed;
}

export function parseBackupVerification(value: unknown): DesktopHostBackupVerification {
  const item = record(value);
  return {
    id: text(item.id),
    valid: flag(item.valid),
    actualSha256: text(item.actualSha256),
    expectedSha256: text(item.expectedSha256),
    entryCount: integer(item.entryCount),
    message: text(item.message),
  };
}

export function parseBackupDownloadTicket(value: unknown): DesktopHostBackupDownloadTicket {
  const item = record(value);
  const parsed: DesktopHostBackupDownloadTicket = {
    ticket: text(item.ticket),
    downloadUrl: downloadUrl(item.downloadUrl),
    fileName: text(item.fileName),
    sizeBytes: integer(item.sizeBytes),
    expiresAt: text(item.expiresAt),
  };
  if (item.decrypted !== undefined) parsed.decrypted = flag(item.decrypted);
  if (item.encryptionMode !== undefined) {
    parsed.encryptionMode = choice<DesktopHostBackupEncryptionMode>(
      item.encryptionMode,
      "none",
      "password",
      "tpm2",
    );
  }
  return parsed;
}

export function parseBackupDeletion(value: unknown): DesktopHostBackupDeletion {
  const item = record(value);
  return {
    deleted: choice(item.deleted, true),
    id: text(item.id),
  };
}

function parseBlockDevice(value: unknown): DesktopHostBackupBlockDevice {
  const item = record(value);
  return {
    devicePath: text(item.devicePath),
    diskName: text(item.diskName),
    deviceIds: list(item.deviceIds, text),
    filesystemUuid: nullableText(item.filesystemUuid),
    label: nullableText(item.label),
    usbId: nullableText(item.usbId),
    vendor: text(item.vendor),
    model: text(item.model),
    serial: nullableText(item.serial),
    transport: text(item.transport),
    isRemovable: flag(item.isRemovable),
    sizeBytes: integer(item.sizeBytes),
    mountPoint: nullableText(item.mountPoint),
    fileSystem: nullableText(item.fileSystem),
    availableBytes: nullableInteger(item.availableBytes),
  };
}

function parseOssBucket(value: unknown): DesktopHostBackupOssBucket {
  const item = record(value);
  return {
    bucketId: text(item.bucketId),
    bucketKey: text(item.bucketKey),
    name: text(item.name),
    profileName: text(item.profileName),
    providerKind: text(item.providerKind),
    maxFileBytes: integer(item.maxFileBytes),
  };
}

function parseSftpTarget(value: unknown): DesktopHostBackupSftpTarget {
  const item = record(value);
  return {
    id: text(item.id),
    name: text(item.name),
    host: text(item.host),
    port: integer(item.port),
    username: text(item.username),
    fingerprintPinned: flag(item.fingerprintPinned),
    defaultPath: nullableText(item.defaultPath),
  };
}

function parseSecretOption(value: unknown): DesktopHostBackupSecretOption {
  const item = record(value);
  const parsed: DesktopHostBackupSecretOption = {
    reference: text(item.reference),
    displayName: text(item.displayName),
    keys: list(item.keys, text),
  };
  if (item.updatedAt !== undefined) parsed.updatedAt = nullableText(item.updatedAt);
  return parsed;
}

export function parseBackupTargets(value: unknown): DesktopHostBackupTargets {
  const item = record(value);
  return {
    blockDevices: list(item.blockDevices, parseBlockDevice),
    ossBuckets: list(item.ossBuckets, parseOssBucket),
    sftpHosts: list(item.sftpHosts, parseSftpTarget),
    secretOptions: list(item.secretOptions, parseSecretOption),
    tpmAvailable: flag(item.tpmAvailable),
    tpmDetails: text(item.tpmDetails),
  };
}

function parseFsEntry(value: unknown): DesktopHostBackupFsEntry {
  const item = record(value);
  return {
    name: text(item.name),
    fullPath: text(item.fullPath),
    isDirectory: flag(item.isDirectory),
    isSymlink: flag(item.isSymlink),
    sizeBytes: integer(item.sizeBytes),
    lastModifiedAt: text(item.lastModifiedAt),
  };
}

export function parseBackupFsListing(value: unknown): DesktopHostBackupFsListing {
  const item = record(value);
  return {
    currentPath: text(item.currentPath),
    parentPath: nullableText(item.parentPath),
    entries: list(item.entries, parseFsEntry),
  };
}

export function parseBackupPlan(value: unknown): DesktopHostBackupPlan {
  const item = record(value);
  return {
    id: text(item.id),
    name: text(item.name),
    enabled: flag(item.enabled),
    includeDatabases: flag(item.includeDatabases),
    selectedDatabases: list(item.selectedDatabases, text),
    customPaths: list(item.customPaths, text),
    excludePatterns: list(item.excludePatterns, text),
    symlinkPolicy: choice<DesktopHostBackupSymlinkPolicy>(item.symlinkPolicy, "reject", "skip"),
    destinationKind: choice<DesktopHostBackupDestinationKind>(
      item.destinationKind,
      "local",
      "special-path",
      "oss",
      "sftp",
    ),
    targetPath: nullableText(item.targetPath),
    targetDeviceId: nullableText(item.targetDeviceId),
    ossBucketKey: nullableText(item.ossBucketKey),
    sftpRemoteHostId: nullableText(item.sftpRemoteHostId),
    retentionKeepLatest: nullableInteger(item.retentionKeepLatest),
    encryptionMode: choice<DesktopHostBackupEncryptionMode>(
      item.encryptionMode,
      "none",
      "password",
      "tpm2",
    ),
    passwordSecretReference: nullableText(item.passwordSecretReference),
    scheduleEnabled: flag(item.scheduleEnabled),
    scheduleKind: choice<DesktopHostBackupScheduleKind>(item.scheduleKind, "cron", "interval"),
    cronExpression: nullableText(item.cronExpression),
    intervalMinutes: integer(item.intervalMinutes),
    timeZoneId: text(item.timeZoneId),
    deviceTriggerEnabled: flag(item.deviceTriggerEnabled),
    triggerDeviceId: nullableText(item.triggerDeviceId),
    pathChangeTriggerEnabled: flag(item.pathChangeTriggerEnabled),
    quietWindowSeconds: integer(item.quietWindowSeconds),
    cooldownSeconds: integer(item.cooldownSeconds),
    guardRequireDeviceOnline: flag(item.guardRequireDeviceOnline),
    guardMaxCpuPercent: nullableInteger(item.guardMaxCpuPercent),
    guardMinFreeSpaceMiB: nullableInteger(item.guardMinFreeSpaceMiB),
    nextRunAt: nullableText(item.nextRunAt),
    lastTriggeredAt: nullableText(item.lastTriggeredAt),
    lastSucceededAt: nullableText(item.lastSucceededAt),
    lastStatus: text(item.lastStatus),
    lastErrorMessage: nullableText(item.lastErrorMessage),
    lastPackageId: nullableText(item.lastPackageId),
    runCount: integer(item.runCount),
    createdAt: text(item.createdAt),
    updatedAt: text(item.updatedAt),
    createdBy: text(item.createdBy),
    version: integer(item.version),
  };
}

export function parseBackupPlans(value: unknown): DesktopHostBackupPlan[] {
  return list(value, parseBackupPlan);
}
