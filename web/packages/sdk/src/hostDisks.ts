import type {
  DesktopCreateHostLuksBackupTicketInput,
  DesktopHostDiskMountOptionFlags,
  DesktopHostDiskOperationKind,
  DesktopHostDiskPreviewInput,
  DesktopHostDisks,
  DesktopHostDisksMethod,
  DesktopHostDiskSubmitInput,
  DesktopHostSmartDictionaryQuery,
  DesktopHostSmartProbeInput,
  DesktopHostSmartSelfTestInput,
  DesktopSaveHostDiskInspectionSettingsInput,
  DesktopSaveHostLuksProfileInput,
  DesktopSaveHostSmartDictionaryInput,
} from "@desktop/contracts";
import { fields, invalid, optionalFlag, positive, requireHost, strings, text } from "./hostParams";

const snowflakePattern = /^[1-9]\d{0,19}$/;

const allowedOperationKinds: readonly DesktopHostDiskOperationKind[] = [
  "Mount",
  "Unmount",
  "SyncFstab",
  "InitPartitionTable",
  "CreatePartition",
  "ResizePartition",
  "DeletePartition",
  "FormatFilesystem",
  "CheckFilesystem",
  "EraseSignatures",
  "CreateRaid",
  "ManageRaidMember",
  "GrowRaid",
  "ScrubRaid",
  "SetRaidSpeed",
  "AssembleRaid",
  "StopRaid",
  "EraseRaidSuperblocks",
  "LuksFormat",
  "LuksOpen",
  "LuksClose",
  "LuksAddKeySlot",
  "LuksRemoveKeySlot",
];

function optionalText(value: unknown): string | null | undefined {
  if (value === undefined || value === null) return value;
  return text(value);
}

function optionalInt(
  value: unknown,
  min = 0,
  max = Number.MAX_SAFE_INTEGER,
): number | null | undefined {
  if (value === undefined || value === null) return value;
  if (typeof value !== "number" || !Number.isSafeInteger(value) || value < min || value > max) {
    invalid();
  }
  return value;
}

function choice<T extends string>(value: unknown, allowed: readonly T[]): T {
  if (typeof value !== "string" || !allowed.includes(value as T)) invalid();
  return value as T;
}

function stringMap(value: unknown): Record<string, string> | undefined {
  if (value === undefined) return undefined;
  if (!value || typeof value !== "object" || Array.isArray(value)) invalid();
  const out: Record<string, string> = {};
  for (const [k, v] of Object.entries(value as Record<string, unknown>)) {
    if (!k || typeof v !== "string") invalid();
    out[k] = v;
  }
  return out;
}

function parseMountOptions(raw: unknown): DesktopHostDiskMountOptionFlags | null | undefined {
  if (raw === undefined || raw === null) return raw;
  const p = fields(raw, "readOnly", "noExec", "noAtime", "relAtime");
  return {
    readOnly: optionalFlag(p.readOnly),
    noExec: optionalFlag(p.noExec),
    noAtime: optionalFlag(p.noAtime),
    relAtime: optionalFlag(p.relAtime),
  };
}

function parsePreviewInput(raw: unknown): DesktopHostDiskPreviewInput {
  const p = fields(
    raw,
    "kind",
    "targetDevicePath",
    "secondaryDevicePaths",
    "mountPoint",
    "fileSystemType",
    "allowOverwriteExistingSignatures",
    "raidLevel",
    "targetKeySlot",
    "survivorKeySlot",
  );
  return {
    kind: choice(p.kind, allowedOperationKinds),
    targetDevicePath: text(p.targetDevicePath),
    secondaryDevicePaths:
      p.secondaryDevicePaths === undefined ? undefined : strings(p.secondaryDevicePaths),
    mountPoint: optionalText(p.mountPoint),
    fileSystemType: optionalText(p.fileSystemType),
    allowOverwriteExistingSignatures: optionalFlag(p.allowOverwriteExistingSignatures),
    raidLevel: optionalText(p.raidLevel),
    targetKeySlot: optionalInt(p.targetKeySlot, 0, 64),
    survivorKeySlot: optionalInt(p.survivorKeySlot, 0, 64),
  };
}

function parseSubmitInput(raw: unknown): DesktopHostDiskSubmitInput {
  const p = fields(
    raw,
    "idempotencyKey",
    "kind",
    "targetDevicePath",
    "expectedIdentityDigest",
    "expectedSecondaryDigests",
    "expectedTopologyVersion",
    "confirmationCode",
    "allowOverwriteExistingSignatures",
    "partitionTableType",
    "partitionStartBytes",
    "partitionSizeBytes",
    "partitionLabel",
    "partitionTypeRole",
    "fileSystemType",
    "volumeLabel",
    "mountPoint",
    "persistFstab",
    "mountOptions",
    "raidName",
    "raidLevel",
    "raidChunkKib",
    "raidSpareDevices",
    "raidMemberAction",
    "raidMemberDevice",
    "raidReplacementDevice",
    "raidGrowTargetDisks",
    "raidScrubAction",
    "raidSpeedMinKib",
    "raidSpeedMaxKib",
    "expectedRaidUuid",
    "luksMapperName",
    "expectedLuksUuid",
    "luksPassphrase",
    "luksNewPassphrase",
    "luksTargetKeySlot",
    "luksVerifiedSurvivorSlot",
    "luksSurvivorSecretReference",
    "luksSurvivorSecretField",
  );
  return {
    idempotencyKey: text(p.idempotencyKey),
    kind: choice(p.kind, allowedOperationKinds),
    targetDevicePath: text(p.targetDevicePath),
    expectedIdentityDigest: text(p.expectedIdentityDigest),
    expectedSecondaryDigests: stringMap(p.expectedSecondaryDigests),
    expectedTopologyVersion: optionalText(p.expectedTopologyVersion),
    confirmationCode: optionalText(p.confirmationCode),
    allowOverwriteExistingSignatures: optionalFlag(p.allowOverwriteExistingSignatures),
    partitionTableType: optionalText(p.partitionTableType),
    partitionStartBytes: optionalInt(p.partitionStartBytes, 0),
    partitionSizeBytes: optionalInt(p.partitionSizeBytes, 1),
    partitionLabel: optionalText(p.partitionLabel),
    partitionTypeRole: optionalText(p.partitionTypeRole),
    fileSystemType: optionalText(p.fileSystemType),
    volumeLabel: optionalText(p.volumeLabel),
    mountPoint: optionalText(p.mountPoint),
    persistFstab: optionalFlag(p.persistFstab),
    mountOptions: parseMountOptions(p.mountOptions),
    raidName: optionalText(p.raidName),
    raidLevel: optionalText(p.raidLevel),
    raidChunkKib: optionalInt(p.raidChunkKib, 4, 65536),
    raidSpareDevices: p.raidSpareDevices === undefined ? undefined : strings(p.raidSpareDevices),
    raidMemberAction: optionalText(p.raidMemberAction),
    raidMemberDevice: optionalText(p.raidMemberDevice),
    raidReplacementDevice: optionalText(p.raidReplacementDevice),
    raidGrowTargetDisks: optionalInt(p.raidGrowTargetDisks, 2, 128),
    raidScrubAction: optionalText(p.raidScrubAction),
    raidSpeedMinKib: optionalInt(p.raidSpeedMinKib, 0, 100_000_000),
    raidSpeedMaxKib: optionalInt(p.raidSpeedMaxKib, 0, 100_000_000),
    expectedRaidUuid: optionalText(p.expectedRaidUuid),
    luksMapperName: optionalText(p.luksMapperName),
    expectedLuksUuid: optionalText(p.expectedLuksUuid),
    luksPassphrase: optionalText(p.luksPassphrase),
    luksNewPassphrase: optionalText(p.luksNewPassphrase),
    luksTargetKeySlot: optionalInt(p.luksTargetKeySlot, 0, 64),
    luksVerifiedSurvivorSlot: optionalInt(p.luksVerifiedSurvivorSlot, 0, 64),
    luksSurvivorSecretReference: optionalText(p.luksSurvivorSecretReference),
    luksSurvivorSecretField: optionalText(p.luksSurvivorSecretField),
  };
}

function parseLuksProfileInput(raw: unknown): DesktopSaveHostLuksProfileInput {
  const p = fields(
    raw,
    "id",
    "name",
    "luksUuid",
    "mapperName",
    "secretReference",
    "secretFieldKey",
    "expectedInnerFsUuid",
    "expectedFsType",
    "autoUnlockOnStartup",
    "autoMountAfterUnlock",
    "mountPoint",
    "mountOptions",
    "concurrencyVersion",
  );
  if (typeof p.autoUnlockOnStartup !== "boolean" || typeof p.autoMountAfterUnlock !== "boolean") {
    invalid();
  }
  return {
    id: p.id == null ? p.id : text(p.id, snowflakePattern),
    name: text(p.name),
    luksUuid: text(p.luksUuid),
    mapperName: text(p.mapperName),
    secretReference: text(p.secretReference),
    secretFieldKey: text(p.secretFieldKey),
    expectedInnerFsUuid: optionalText(p.expectedInnerFsUuid),
    expectedFsType: optionalText(p.expectedFsType),
    autoUnlockOnStartup: p.autoUnlockOnStartup,
    autoMountAfterUnlock: p.autoMountAfterUnlock,
    mountPoint: optionalText(p.mountPoint),
    mountOptions: parseMountOptions(p.mountOptions),
    concurrencyVersion: optionalInt(p.concurrencyVersion, 0),
  };
}

function parseLuksBackupTicketInput(raw: unknown): DesktopCreateHostLuksBackupTicketInput {
  const p = fields(
    raw,
    "devicePath",
    "expectedIdentityDigest",
    "expectedLuksUuid",
    "confirmationCode",
  );
  return {
    devicePath: text(p.devicePath),
    expectedIdentityDigest: text(p.expectedIdentityDigest),
    expectedLuksUuid: text(p.expectedLuksUuid),
    confirmationCode: text(p.confirmationCode),
  };
}

function parseSmartDictionaryInput(raw: unknown): DesktopSaveHostSmartDictionaryInput {
  const p = fields(
    raw,
    "id",
    "protocol",
    "attributeKey",
    "vendorPattern",
    "modelPattern",
    "englishName",
    "chineseName",
    "category",
    "rawDecodeKind",
    "severityRule",
    "unitLabel",
    "chineseDescription",
    "concurrencyVersion",
  );
  return {
    id: p.id == null ? p.id : text(p.id, snowflakePattern),
    protocol: text(p.protocol),
    attributeKey: text(p.attributeKey),
    vendorPattern: optionalText(p.vendorPattern),
    modelPattern: optionalText(p.modelPattern),
    englishName: text(p.englishName),
    chineseName: text(p.chineseName),
    category: text(p.category),
    rawDecodeKind: text(p.rawDecodeKind),
    severityRule: text(p.severityRule),
    unitLabel: optionalText(p.unitLabel),
    chineseDescription: text(p.chineseDescription),
    concurrencyVersion: optionalInt(p.concurrencyVersion, 0),
  };
}

function parseInspectionSettingsInput(raw: unknown): DesktopSaveHostDiskInspectionSettingsInput {
  const p = fields(
    raw,
    "enabled",
    "scheduleKind",
    "intervalMinutes",
    "cronExpression",
    "timeZoneId",
    "standbyPolicy",
    "ssdTempWarnCelsius",
    "hddTempWarnCelsius",
    "snapshotRetentionDays",
    "autoRaidCheckMonthly",
    "concurrencyVersion",
  );
  if (typeof p.enabled !== "boolean" || typeof p.autoRaidCheckMonthly !== "boolean") invalid();
  return {
    enabled: p.enabled,
    scheduleKind: choice(p.scheduleKind, ["interval", "cron"] as const),
    intervalMinutes: positive(p.intervalMinutes, 525600),
    cronExpression: optionalText(p.cronExpression),
    timeZoneId: text(p.timeZoneId),
    standbyPolicy: choice(p.standbyPolicy, ["SkipSleeping", "AllowWake"] as const),
    ssdTempWarnCelsius: positive(p.ssdTempWarnCelsius, 120),
    hddTempWarnCelsius: positive(p.hddTempWarnCelsius, 120),
    snapshotRetentionDays: positive(p.snapshotRetentionDays, 3650),
    autoRaidCheckMonthly: p.autoRaidCheckMonthly,
    concurrencyVersion: optionalInt(p.concurrencyVersion, 0),
  };
}

export function createHostDisksClient(
  call: <T>(method: DesktopHostDisksMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostDisks {
  return {
    getTopology: () => call("hostDisks.getTopology", {}, 30000),
    listOperations: () => call("hostDisks.listOperations", {}),
    getOperation: (operationId) => call("hostDisks.getOperation", { operationId }),
    previewOperation: (input) => call("hostDisks.previewOperation", { input }, 30000),
    mountVolume: (input) => call("hostDisks.mountVolume", { input }, 60000),
    unmountVolume: (input) => call("hostDisks.unmountVolume", { input }, 60000),
    syncFstab: (input) => call("hostDisks.syncFstab", { input }, 30000),
    initPartitionTable: (input) => call("hostDisks.initPartitionTable", { input }, 60000),
    createPartition: (input) => call("hostDisks.createPartition", { input }, 60000),
    resizePartition: (input) => call("hostDisks.resizePartition", { input }, 180000),
    deletePartition: (input) => call("hostDisks.deletePartition", { input }, 60000),
    formatFilesystem: (input) => call("hostDisks.formatFilesystem", { input }, 180000),
    checkFilesystem: (input) => call("hostDisks.checkFilesystem", { input }, 180000),
    eraseSignatures: (input) => call("hostDisks.eraseSignatures", { input }, 60000),
    createRaid: (input) => call("hostDisks.createRaid", { input }, 120000),
    manageRaidMember: (input) => call("hostDisks.manageRaidMember", { input }, 120000),
    scrubRaid: (input) => call("hostDisks.scrubRaid", { input }, 30000),
    setRaidSpeed: (input) => call("hostDisks.setRaidSpeed", { input }, 30000),
    assembleRaid: (input) => call("hostDisks.assembleRaid", { input }, 120000),
    growRaid: (input) => call("hostDisks.growRaid", { input }, 120000),
    stopRaid: (input) => call("hostDisks.stopRaid", { input }, 60000),
    eraseRaidSuperblocks: (input) => call("hostDisks.eraseRaidSuperblocks", { input }, 60000),
    listLuksProfiles: () => call("hostDisks.listLuksProfiles", {}),
    saveLuksProfile: (input) => call("hostDisks.saveLuksProfile", { input }),
    deleteLuksProfile: (profileId) => call("hostDisks.deleteLuksProfile", { profileId }),
    unlockWithProfile: (profileId) => call("hostDisks.unlockWithProfile", { profileId }, 120000),
    formatLuks: (input) => call("hostDisks.formatLuks", { input }, 180000),
    openLuks: (input) => call("hostDisks.openLuks", { input }, 120000),
    closeLuks: (input) => call("hostDisks.closeLuks", { input }, 60000),
    addLuksKeySlot: (input) => call("hostDisks.addLuksKeySlot", { input }, 180000),
    removeLuksKeySlot: (input) => call("hostDisks.removeLuksKeySlot", { input }, 120000),
    createLuksHeaderBackupTicket: (input) =>
      call("hostDisks.createLuksHeaderBackupTicket", { input }, 60000),
    getSmartOverview: () => call("hostDisks.getSmartOverview", {}, 30000),
    listSmartSnapshots: (assetId, limit) =>
      call("hostDisks.listSmartSnapshots", limit === undefined ? { assetId } : { assetId, limit }),
    probeSmart: (input) =>
      call("hostDisks.probeSmart", input === undefined ? {} : { input }, 60000),
    triggerSmartSelfTest: (input) => call("hostDisks.triggerSmartSelfTest", { input }, 30000),
    listSmartDictionary: (query) =>
      call("hostDisks.listSmartDictionary", query === undefined ? {} : { query }),
    saveSmartDictionaryEntry: (input) => call("hostDisks.saveSmartDictionaryEntry", { input }),
    updateInspectionSettings: (input) => call("hostDisks.updateInspectionSettings", { input }),
  };
}

export async function dispatchHostDisks(
  method: DesktopHostDisksMethod,
  raw: unknown,
  service?: DesktopHostDisks,
) {
  requireHost(service);
  switch (method) {
    case "hostDisks.getTopology":
      fields(raw);
      return service.getTopology();
    case "hostDisks.listOperations":
      fields(raw);
      return service.listOperations();
    case "hostDisks.getOperation":
      return service.getOperation(text(fields(raw, "operationId").operationId, snowflakePattern));
    case "hostDisks.previewOperation":
      return service.previewOperation(parsePreviewInput(fields(raw, "input").input));
    case "hostDisks.mountVolume":
      return service.mountVolume(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.unmountVolume":
      return service.unmountVolume(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.syncFstab":
      return service.syncFstab(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.initPartitionTable":
      return service.initPartitionTable(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.createPartition":
      return service.createPartition(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.resizePartition":
      return service.resizePartition(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.deletePartition":
      return service.deletePartition(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.formatFilesystem":
      return service.formatFilesystem(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.checkFilesystem":
      return service.checkFilesystem(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.eraseSignatures":
      return service.eraseSignatures(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.createRaid":
      return service.createRaid(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.manageRaidMember":
      return service.manageRaidMember(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.scrubRaid":
      return service.scrubRaid(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.setRaidSpeed":
      return service.setRaidSpeed(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.assembleRaid":
      return service.assembleRaid(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.growRaid":
      return service.growRaid(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.stopRaid":
      return service.stopRaid(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.eraseRaidSuperblocks":
      return service.eraseRaidSuperblocks(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.listLuksProfiles":
      fields(raw);
      return service.listLuksProfiles();
    case "hostDisks.saveLuksProfile":
      return service.saveLuksProfile(parseLuksProfileInput(fields(raw, "input").input));
    case "hostDisks.deleteLuksProfile":
      return service.deleteLuksProfile(text(fields(raw, "profileId").profileId, snowflakePattern));
    case "hostDisks.unlockWithProfile":
      return service.unlockWithProfile(text(fields(raw, "profileId").profileId, snowflakePattern));
    case "hostDisks.formatLuks":
      return service.formatLuks(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.openLuks":
      return service.openLuks(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.closeLuks":
      return service.closeLuks(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.addLuksKeySlot":
      return service.addLuksKeySlot(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.removeLuksKeySlot":
      return service.removeLuksKeySlot(parseSubmitInput(fields(raw, "input").input));
    case "hostDisks.createLuksHeaderBackupTicket":
      return service.createLuksHeaderBackupTicket(
        parseLuksBackupTicketInput(fields(raw, "input").input),
      );
    case "hostDisks.getSmartOverview":
      fields(raw);
      return service.getSmartOverview();
    case "hostDisks.listSmartSnapshots": {
      const p = fields(raw, "assetId", "limit");
      return service.listSmartSnapshots(
        text(p.assetId, snowflakePattern),
        p.limit === undefined ? undefined : positive(p.limit, 200),
      );
    }
    case "hostDisks.probeSmart": {
      const p = fields(raw, "input");
      if (p.input === undefined) return service.probeSmart();
      const body = fields(p.input, "devicePath", "allowWake");
      const parsed: DesktopHostSmartProbeInput = {
        devicePath: optionalText(body.devicePath),
        allowWake: optionalFlag(body.allowWake),
      };
      return service.probeSmart(parsed);
    }
    case "hostDisks.triggerSmartSelfTest": {
      const body = fields(fields(raw, "input").input, "devicePath", "mode");
      const parsed: DesktopHostSmartSelfTestInput = {
        devicePath: text(body.devicePath),
        mode: choice(body.mode, ["short", "extended", "abort"] as const),
      };
      return service.triggerSmartSelfTest(parsed);
    }
    case "hostDisks.listSmartDictionary": {
      const p = fields(raw, "query");
      if (p.query === undefined) return service.listSmartDictionary();
      const q = fields(p.query, "page", "pageSize", "protocol", "category", "keyword");
      const parsed: DesktopHostSmartDictionaryQuery = {
        page: q.page === undefined ? undefined : positive(q.page, 10000),
        pageSize: q.pageSize === undefined ? undefined : positive(q.pageSize, 200),
        protocol: optionalText(q.protocol),
        category: optionalText(q.category),
        keyword: optionalText(q.keyword),
      };
      return service.listSmartDictionary(parsed);
    }
    case "hostDisks.saveSmartDictionaryEntry":
      return service.saveSmartDictionaryEntry(
        parseSmartDictionaryInput(fields(raw, "input").input),
      );
    case "hostDisks.updateInspectionSettings":
      return service.updateInspectionSettings(
        parseInspectionSettingsInput(fields(raw, "input").input),
      );
    default:
      return invalid();
  }
}
