import {
  isValidIanaTimeZone,
  validateCronExpression,
  type DesktopCreateHostBackupInput,
  type DesktopHostBackupPlan,
  type DesktopSaveHostBackupPlanInput,
} from "@mistyberry/desktop-sdk";
import { t } from "../backupMessages";
import type { BackupDraft, BackupPlanDraft } from "./types";

export const initialDraft: BackupDraft = {
  name: "",
  includeDatabases: true,
  selectedDatabases: [],
  paths: "",
  excludes: "",
  symlinkPolicy: "skip",
  destinationKind: "local",
  targetPath: "",
  targetDeviceId: "",
  ossBucketKey: "",
  sftpRemoteHostId: "",
  encryptionMode: "none",
  password: "",
  keep: "",
};

export const initialPlanDraft: BackupPlanDraft = {
  id: null,
  version: null,
  name: "",
  enabled: true,
  includeDatabases: true,
  selectedDatabases: [],
  paths: "",
  excludes: "",
  symlinkPolicy: "skip",
  destinationKind: "local",
  targetPath: "",
  targetDeviceId: "",
  ossBucketKey: "",
  sftpRemoteHostId: "",
  retentionKeepLatest: 7,
  encryptionMode: "none",
  passwordSecretReference: "",
  scheduleEnabled: true,
  scheduleKind: "cron",
  cronExpression: "0 3 * * *",
  intervalMinutes: 1440,
  timeZoneId: "UTC",
  deviceTriggerEnabled: false,
  triggerDeviceId: "",
  pathChangeTriggerEnabled: false,
  quietWindowSeconds: 60,
  cooldownSeconds: 300,
  guardRequireDeviceOnline: false,
  guardMaxCpuPercent: "",
  guardMinFreeSpaceMiB: "",
};

function parseLines(raw: string): string[] {
  return [
    ...new Set(
      raw
        .split(/\r?\n/)
        .map((line) => line.trim())
        .filter(Boolean),
    ),
  ];
}

export function planToDraft(plan: DesktopHostBackupPlan): BackupPlanDraft {
  return {
    id: plan.id,
    version: plan.version,
    name: plan.name,
    enabled: plan.enabled,
    includeDatabases: plan.includeDatabases,
    selectedDatabases: [...plan.selectedDatabases],
    paths: plan.customPaths.join("\n"),
    excludes: plan.excludePatterns.join("\n"),
    symlinkPolicy: plan.symlinkPolicy,
    destinationKind: plan.destinationKind,
    targetPath: plan.targetPath ?? "",
    targetDeviceId: plan.targetDeviceId ?? "",
    ossBucketKey: plan.ossBucketKey ?? "",
    sftpRemoteHostId: plan.sftpRemoteHostId ?? "",
    retentionKeepLatest: plan.retentionKeepLatest ?? "",
    encryptionMode: plan.encryptionMode,
    passwordSecretReference: plan.passwordSecretReference ?? "",
    scheduleEnabled: plan.scheduleEnabled,
    scheduleKind: plan.scheduleKind,
    cronExpression: plan.cronExpression ?? "0 3 * * *",
    intervalMinutes: plan.intervalMinutes,
    timeZoneId: plan.timeZoneId,
    deviceTriggerEnabled: plan.deviceTriggerEnabled,
    triggerDeviceId: plan.triggerDeviceId ?? "",
    pathChangeTriggerEnabled: plan.pathChangeTriggerEnabled,
    quietWindowSeconds: plan.quietWindowSeconds,
    cooldownSeconds: plan.cooldownSeconds,
    guardRequireDeviceOnline: plan.guardRequireDeviceOnline,
    guardMaxCpuPercent: plan.guardMaxCpuPercent ?? "",
    guardMinFreeSpaceMiB: plan.guardMinFreeSpaceMiB ?? "",
  };
}

export function prepareBackup(
  draft: BackupDraft,
  databaseCount: number,
): { input: DesktopCreateHostBackupInput; error?: never } | { error: string; input?: never } {
  const name = draft.name.trim();
  const extraPaths = parseLines(draft.paths);
  const excludePatterns = parseLines(draft.excludes);
  if (name.length > 128) return { error: t("errBackupNameLength") };
  const hasDatabases =
    draft.includeDatabases && (draft.selectedDatabases.length > 0 ? true : databaseCount > 0);
  if (!hasDatabases && !extraPaths.length) {
    return { error: t("errNoBackupSources") };
  }
  if (extraPaths.length > 128) return { error: t("errTooManyPaths") };
  if (extraPaths.some((path) => !path.startsWith("/") || path.includes("\0"))) {
    return { error: t("errAbsolutePaths") };
  }
  if (draft.destinationKind === "special-path") {
    if (!draft.targetDeviceId.trim() && !draft.targetPath.trim()) {
      return { error: t("errSpecialTargetRequired") };
    }
    if (
      !draft.targetDeviceId.trim() &&
      (!draft.targetPath.trim().startsWith("/") || draft.targetPath.includes("\0"))
    ) {
      return { error: t("errSpecialTargetAbsolute") };
    }
  }
  if (draft.destinationKind === "oss" && !draft.ossBucketKey.trim()) {
    return { error: t("errOssBucketRequired") };
  }
  if (draft.destinationKind === "sftp") {
    if (!draft.sftpRemoteHostId.trim()) return { error: t("errSftpHostRequired") };
    if (draft.targetPath.trim() && !draft.targetPath.trim().startsWith("/")) {
      return { error: t("errSftpPathAbsolute") };
    }
  }
  if (draft.encryptionMode === "password" && draft.password.length < 8) {
    return { error: t("errPasswordTooShort") };
  }
  const keep = draft.keep;
  if (keep !== "" && (!Number.isInteger(keep) || keep < 1 || keep > 2147483647)) {
    return { error: t("errRetentionRange") };
  }
  return {
    input: {
      name: name || null,
      includeDatabases: draft.includeDatabases,
      selectedDatabases: draft.includeDatabases ? [...draft.selectedDatabases] : null,
      extraPaths,
      excludePatterns,
      symlinkPolicy: draft.symlinkPolicy,
      destinationKind: draft.destinationKind,
      targetPath: draft.targetPath.trim() || null,
      targetDeviceId: draft.targetDeviceId.trim() || null,
      ossBucketKey: draft.ossBucketKey.trim() || null,
      sftpRemoteHostId: draft.sftpRemoteHostId.trim() || null,
      encryptionMode: draft.encryptionMode,
      password: draft.encryptionMode === "password" ? draft.password : null,
      retentionKeepLatest: keep === "" ? null : keep,
    },
  };
}

export function preparePlan(
  draft: BackupPlanDraft,
): { input: DesktopSaveHostBackupPlanInput; error?: never } | { error: string; input?: never } {
  const name = draft.name.trim();
  const customPaths = parseLines(draft.paths);
  const excludePatterns = parseLines(draft.excludes);
  if (!name) return { error: t("errPlanNameRequired") };
  if (name.length > 128) return { error: t("errPlanNameLength") };
  if (!draft.includeDatabases && !customPaths.length) {
    return { error: t("errPlanNoSources") };
  }
  if (customPaths.some((path) => !path.startsWith("/") || path.includes("\0"))) {
    return { error: t("errPlanAbsolutePaths") };
  }
  if (
    draft.destinationKind === "special-path" &&
    !draft.targetDeviceId.trim() &&
    !draft.targetPath.trim()
  ) {
    return { error: t("errPlanSpecialTarget") };
  }
  if (draft.destinationKind === "oss" && !draft.ossBucketKey.trim()) {
    return { error: t("errPlanOssBucket") };
  }
  if (draft.destinationKind === "sftp" && !draft.sftpRemoteHostId.trim()) {
    return { error: t("errPlanSftpHost") };
  }
  if (draft.encryptionMode === "password" && !draft.passwordSecretReference.trim()) {
    return { error: t("errPlanSecretRef") };
  }
  if (draft.scheduleEnabled && draft.scheduleKind === "cron") {
    const check = validateCronExpression(draft.cronExpression, { dialect: "unix-5-6" });
    if (!check.valid) {
      return { error: check.error ?? t("errPlanCronInvalid") };
    }
  }
  if (draft.scheduleEnabled && draft.timeZoneId.trim() && !isValidIanaTimeZone(draft.timeZoneId)) {
    return { error: t("errPlanTimeZoneInvalid") };
  }
  if (
    draft.scheduleEnabled &&
    draft.scheduleKind === "interval" &&
    (!Number.isInteger(draft.intervalMinutes) || draft.intervalMinutes < 1)
  ) {
    return { error: t("errPlanIntervalInvalid") };
  }
  if (draft.deviceTriggerEnabled && !draft.triggerDeviceId.trim()) {
    return { error: t("errPlanDeviceIdRequired") };
  }
  if (draft.pathChangeTriggerEnabled && !customPaths.length) {
    return { error: t("errPlanPathChangePaths") };
  }
  const keep = draft.retentionKeepLatest;
  if (keep !== "" && (!Number.isInteger(keep) || keep < 1)) {
    return { error: t("errPlanRetentionPositive") };
  }
  return {
    input: {
      name,
      enabled: draft.enabled,
      includeDatabases: draft.includeDatabases,
      selectedDatabases: draft.includeDatabases ? [...draft.selectedDatabases] : [],
      customPaths,
      excludePatterns,
      symlinkPolicy: draft.symlinkPolicy,
      destinationKind: draft.destinationKind,
      targetPath: draft.targetPath.trim() || null,
      targetDeviceId: draft.targetDeviceId.trim() || null,
      ossBucketKey: draft.ossBucketKey.trim() || null,
      sftpRemoteHostId: draft.sftpRemoteHostId.trim() || null,
      retentionKeepLatest: keep === "" ? null : keep,
      encryptionMode: draft.encryptionMode,
      passwordSecretReference:
        draft.encryptionMode === "password" ? draft.passwordSecretReference.trim() : null,
      scheduleEnabled: draft.scheduleEnabled,
      scheduleKind: draft.scheduleKind,
      cronExpression: draft.cronExpression.trim() || null,
      intervalMinutes: draft.intervalMinutes,
      timeZoneId: draft.timeZoneId.trim() || "UTC",
      deviceTriggerEnabled: draft.deviceTriggerEnabled,
      triggerDeviceId: draft.triggerDeviceId.trim() || null,
      pathChangeTriggerEnabled: draft.pathChangeTriggerEnabled,
      quietWindowSeconds: draft.quietWindowSeconds,
      cooldownSeconds: draft.cooldownSeconds,
      guardRequireDeviceOnline: draft.guardRequireDeviceOnline,
      guardMaxCpuPercent: draft.guardMaxCpuPercent === "" ? null : draft.guardMaxCpuPercent,
      guardMinFreeSpaceMiB: draft.guardMinFreeSpaceMiB === "" ? null : draft.guardMinFreeSpaceMiB,
      version: draft.version,
    },
  };
}
