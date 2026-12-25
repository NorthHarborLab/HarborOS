import type {
  DesktopCreateHostBackupInput,
  DesktopHostBackup,
  DesktopHostBackupDestinationKind,
  DesktopHostBackupEncryptionMode,
  DesktopHostBackupMethod,
  DesktopHostBackupScheduleKind,
  DesktopHostBackupSymlinkPolicy,
  DesktopSaveHostBackupPlanInput,
} from "@desktop/contracts";
import { fields, invalid, positive, text, strings, optionalFlag, requireHost } from "./hostParams";

const snowflakePattern = /^[1-9]\d{0,19}$/;

function optionalText(value: unknown): string | null | undefined {
  if (value === undefined || value === null) return value;
  return text(value);
}

function optionalStrings(value: unknown): string[] | null | undefined {
  if (value === undefined || value === null) return value;
  return strings(value);
}

function optionalPositive(value: unknown, max = 2147483647): number | null | undefined {
  if (value === undefined || value === null) return value;
  return positive(value, max);
}

function nonNegative(value: unknown, max = 604800): number {
  if (typeof value !== "number" || !Number.isSafeInteger(value) || value < 0 || value > max) {
    invalid();
  }
  return value;
}

function choice<T extends string>(value: unknown, allowed: readonly T[]): T | undefined {
  if (value === undefined) return undefined;
  if (typeof value !== "string" || !allowed.includes(value as T)) invalid();
  return value as T;
}

function parseCreateInput(raw: unknown): DesktopCreateHostBackupInput {
  const p = fields(
    raw === undefined ? {} : raw,
    "name",
    "includeDatabases",
    "extraPaths",
    "retentionKeepLatest",
    "selectedDatabases",
    "excludePatterns",
    "symlinkPolicy",
    "encryptionMode",
    "password",
    "destinationKind",
    "targetPath",
    "targetDeviceId",
    "ossBucketKey",
    "sftpRemoteHostId",
  );
  return {
    name: optionalText(p.name),
    includeDatabases: optionalFlag(p.includeDatabases),
    extraPaths: p.extraPaths === undefined ? undefined : strings(p.extraPaths),
    retentionKeepLatest: optionalPositive(p.retentionKeepLatest),
    selectedDatabases: optionalStrings(p.selectedDatabases),
    excludePatterns: optionalStrings(p.excludePatterns),
    symlinkPolicy: choice<DesktopHostBackupSymlinkPolicy>(p.symlinkPolicy, ["reject", "skip"]),
    encryptionMode: choice<DesktopHostBackupEncryptionMode>(p.encryptionMode, [
      "none",
      "password",
      "tpm2",
    ]),
    password: optionalText(p.password),
    destinationKind: choice<DesktopHostBackupDestinationKind>(p.destinationKind, [
      "local",
      "special-path",
      "oss",
      "sftp",
    ]),
    targetPath: optionalText(p.targetPath),
    targetDeviceId: optionalText(p.targetDeviceId),
    ossBucketKey: optionalText(p.ossBucketKey),
    sftpRemoteHostId:
      p.sftpRemoteHostId == null ? p.sftpRemoteHostId : text(p.sftpRemoteHostId, snowflakePattern),
  };
}

function parsePlanInput(raw: unknown): DesktopSaveHostBackupPlanInput {
  const p = fields(
    raw,
    "name",
    "enabled",
    "includeDatabases",
    "selectedDatabases",
    "customPaths",
    "excludePatterns",
    "symlinkPolicy",
    "destinationKind",
    "targetPath",
    "targetDeviceId",
    "ossBucketKey",
    "sftpRemoteHostId",
    "retentionKeepLatest",
    "encryptionMode",
    "passwordSecretReference",
    "scheduleEnabled",
    "scheduleKind",
    "cronExpression",
    "intervalMinutes",
    "timeZoneId",
    "deviceTriggerEnabled",
    "triggerDeviceId",
    "pathChangeTriggerEnabled",
    "quietWindowSeconds",
    "cooldownSeconds",
    "guardRequireDeviceOnline",
    "guardMaxCpuPercent",
    "guardMinFreeSpaceMiB",
    "version",
  );
  return {
    name: text(p.name),
    enabled: optionalFlag(p.enabled),
    includeDatabases: optionalFlag(p.includeDatabases),
    selectedDatabases: optionalStrings(p.selectedDatabases),
    customPaths: optionalStrings(p.customPaths),
    excludePatterns: optionalStrings(p.excludePatterns),
    symlinkPolicy: choice<DesktopHostBackupSymlinkPolicy>(p.symlinkPolicy, ["reject", "skip"]),
    destinationKind: choice<DesktopHostBackupDestinationKind>(p.destinationKind, [
      "local",
      "special-path",
      "oss",
      "sftp",
    ]),
    targetPath: optionalText(p.targetPath),
    targetDeviceId: optionalText(p.targetDeviceId),
    ossBucketKey: optionalText(p.ossBucketKey),
    sftpRemoteHostId:
      p.sftpRemoteHostId == null ? p.sftpRemoteHostId : text(p.sftpRemoteHostId, snowflakePattern),
    retentionKeepLatest: optionalPositive(p.retentionKeepLatest),
    encryptionMode: choice<DesktopHostBackupEncryptionMode>(p.encryptionMode, [
      "none",
      "password",
      "tpm2",
    ]),
    passwordSecretReference: optionalText(p.passwordSecretReference),
    scheduleEnabled: optionalFlag(p.scheduleEnabled),
    scheduleKind: choice<DesktopHostBackupScheduleKind>(p.scheduleKind, ["cron", "interval"]),
    cronExpression: optionalText(p.cronExpression),
    intervalMinutes:
      p.intervalMinutes === undefined ? undefined : positive(p.intervalMinutes, 525600),
    timeZoneId: p.timeZoneId === undefined ? undefined : text(p.timeZoneId),
    deviceTriggerEnabled: optionalFlag(p.deviceTriggerEnabled),
    triggerDeviceId: optionalText(p.triggerDeviceId),
    pathChangeTriggerEnabled: optionalFlag(p.pathChangeTriggerEnabled),
    quietWindowSeconds:
      p.quietWindowSeconds === undefined ? undefined : positive(p.quietWindowSeconds, 86400),
    cooldownSeconds:
      p.cooldownSeconds === undefined ? undefined : nonNegative(p.cooldownSeconds, 604800),
    guardRequireDeviceOnline: optionalFlag(p.guardRequireDeviceOnline),
    guardMaxCpuPercent: optionalPositive(p.guardMaxCpuPercent, 100),
    guardMinFreeSpaceMiB: optionalPositive(p.guardMinFreeSpaceMiB, 10_000_000),
    version: optionalPositive(p.version),
  };
}

export function createHostBackupClient(
  call: <T>(method: DesktopHostBackupMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostBackup {
  return {
    list: () => call("hostBackup.list", {}),
    listTargets: () => call("hostBackup.listTargets", {}),
    browseFs: (path) => call("hostBackup.browseFs", path == null ? {} : { path }),
    create: (input) => call("hostBackup.create", { input: input ?? {} }, 300000),
    verify: (backupId, input) =>
      call("hostBackup.verify", input === undefined ? { backupId } : { backupId, input }, 300000),
    createDownloadTicket: (backupId, input) =>
      call(
        "hostBackup.createDownloadTicket",
        input === undefined ? { backupId } : { backupId, input },
        120000,
      ),
    delete: (backupId) => call("hostBackup.delete", { backupId }),
    listPlans: () => call("hostBackup.listPlans", {}),
    createPlan: (input) => call("hostBackup.createPlan", { input }),
    updatePlan: (planId, input) => call("hostBackup.updatePlan", { planId, input }),
    deletePlan: (planId) => call("hostBackup.deletePlan", { planId }),
    runPlan: (planId) => call("hostBackup.runPlan", { planId }, 300000),
  };
}

export async function dispatchHostBackup(
  method: DesktopHostBackupMethod,
  raw: unknown,
  service?: DesktopHostBackup,
) {
  requireHost(service);
  switch (method) {
    case "hostBackup.list":
      fields(raw);
      return service.list();
    case "hostBackup.listTargets":
      fields(raw);
      return service.listTargets();
    case "hostBackup.browseFs": {
      const p = fields(raw, "path");
      return service.browseFs(optionalText(p.path));
    }
    case "hostBackup.create": {
      const { input } = fields(raw, "input");
      return service.create(parseCreateInput(input));
    }
    case "hostBackup.verify": {
      const p = fields(raw, "backupId", "input");
      const id = text(p.backupId, /^[\w-]+$/);
      if (p.input === undefined) return service.verify(id);
      const body = fields(p.input, "password");
      return service.verify(id, { password: optionalText(body.password) });
    }
    case "hostBackup.createDownloadTicket": {
      const p = fields(raw, "backupId", "input");
      const id = text(p.backupId, /^[\w-]+$/);
      if (p.input === undefined) return service.createDownloadTicket(id);
      const body = fields(p.input, "decrypt", "password");
      return service.createDownloadTicket(id, {
        decrypt: optionalFlag(body.decrypt),
        password: optionalText(body.password),
      });
    }
    case "hostBackup.delete": {
      const id = text(fields(raw, "backupId").backupId, /^[\w-]+$/);
      return service.delete(id);
    }
    case "hostBackup.listPlans":
      fields(raw);
      return service.listPlans();
    case "hostBackup.createPlan": {
      const { input } = fields(raw, "input");
      return service.createPlan(parsePlanInput(input));
    }
    case "hostBackup.updatePlan": {
      const p = fields(raw, "planId", "input");
      return service.updatePlan(text(p.planId, snowflakePattern), parsePlanInput(p.input));
    }
    case "hostBackup.deletePlan": {
      const id = text(fields(raw, "planId").planId, snowflakePattern);
      return service.deletePlan(id);
    }
    case "hostBackup.runPlan": {
      const id = text(fields(raw, "planId").planId, snowflakePattern);
      return service.runPlan(id);
    }
    default:
      return invalid();
  }
}
