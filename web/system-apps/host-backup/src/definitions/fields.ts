import {
  isValidIanaTimeZone,
  validateCronExpression,
  type DesktopCreateHostBackupInput,
  type DesktopHostBackupPlan,
  type DesktopSaveHostBackupPlanInput,
} from "@mistyberry/desktop-sdk";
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
  if (name.length > 128) return { error: "备份名称最多 128 个字符" };
  const hasDatabases =
    draft.includeDatabases && (draft.selectedDatabases.length > 0 ? true : databaseCount > 0);
  if (!hasDatabases && !extraPaths.length) {
    return { error: "请选择可用的 SQLite 数据库或填写自定义路径" };
  }
  if (extraPaths.length > 128) return { error: "自定义路径最多 128 个" };
  if (extraPaths.some((path) => !path.startsWith("/") || path.includes("\0"))) {
    return { error: "请为每个源路径填写宿主机绝对路径" };
  }
  if (draft.destinationKind === "special-path") {
    if (!draft.targetDeviceId.trim() && !draft.targetPath.trim()) {
      return { error: "特殊路径目标须选择在线设备或填写绝对目录路径" };
    }
    if (
      !draft.targetDeviceId.trim() &&
      (!draft.targetPath.trim().startsWith("/") || draft.targetPath.includes("\0"))
    ) {
      return { error: "特殊目标目录必须为宿主机绝对路径" };
    }
  }
  if (draft.destinationKind === "oss" && !draft.ossBucketKey.trim()) {
    return { error: "请选择对象存储逻辑桶" };
  }
  if (draft.destinationKind === "sftp") {
    if (!draft.sftpRemoteHostId.trim()) return { error: "请选择 SFTP 远程主机" };
    if (draft.targetPath.trim() && !draft.targetPath.trim().startsWith("/")) {
      return { error: "SFTP 远端目录必须为绝对路径" };
    }
  }
  if (draft.encryptionMode === "password" && draft.password.length < 8) {
    return { error: "手动加密密码长度至少为 8 个字符" };
  }
  const keep = draft.keep;
  if (keep !== "" && (!Number.isInteger(keep) || keep < 1 || keep > 2147483647)) {
    return { error: "保留份数应为 1 至 2147483647 之间的整数" };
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
  if (!name) return { error: "请填写方案名称" };
  if (name.length > 128) return { error: "方案名称最多 128 个字符" };
  if (!draft.includeDatabases && !customPaths.length) {
    return { error: "请至少启用 SQLite 数据库备份或填写一个自定义源路径" };
  }
  if (customPaths.some((path) => !path.startsWith("/") || path.includes("\0"))) {
    return { error: "自定义源路径必须为宿主机绝对路径" };
  }
  if (
    draft.destinationKind === "special-path" &&
    !draft.targetDeviceId.trim() &&
    !draft.targetPath.trim()
  ) {
    return { error: "特殊路径目标须指定设备选择器或绝对目录" };
  }
  if (draft.destinationKind === "oss" && !draft.ossBucketKey.trim()) {
    return { error: "请选择目标对象存储逻辑桶" };
  }
  if (draft.destinationKind === "sftp" && !draft.sftpRemoteHostId.trim()) {
    return { error: "请选择目标 SFTP 远程主机" };
  }
  if (draft.encryptionMode === "password" && !draft.passwordSecretReference.trim()) {
    return { error: "自动方案使用口令加密时必须选择密钥引用" };
  }
  if (draft.scheduleEnabled && draft.scheduleKind === "cron") {
    const check = validateCronExpression(draft.cronExpression, { dialect: "unix-5-6" });
    if (!check.valid) {
      return { error: check.error ?? "请填写 5 段或 6 段 Cron 表达式" };
    }
  }
  if (draft.scheduleEnabled && draft.timeZoneId.trim() && !isValidIanaTimeZone(draft.timeZoneId)) {
    return { error: "请选择或填写有效的 IANA 时区标识" };
  }
  if (
    draft.scheduleEnabled &&
    draft.scheduleKind === "interval" &&
    (!Number.isInteger(draft.intervalMinutes) || draft.intervalMinutes < 1)
  ) {
    return { error: "间隔分钟数须为大于等于 1 的整数" };
  }
  if (draft.deviceTriggerEnabled && !draft.triggerDeviceId.trim()) {
    return { error: "启用设备插入触发时须填写目标设备 ID 选择器" };
  }
  if (draft.pathChangeTriggerEnabled && !customPaths.length) {
    return { error: "启用路径变更触发时须填写至少一个自定义源路径" };
  }
  const keep = draft.retentionKeepLatest;
  if (keep !== "" && (!Number.isInteger(keep) || keep < 1)) {
    return { error: "保留份数须为正整数" };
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
