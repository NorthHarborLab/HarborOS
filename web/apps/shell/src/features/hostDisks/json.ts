import type {
  DesktopHostBlockDeviceIdentity,
  DesktopHostBlockNode,
  DesktopHostDiskAlertItem,
  DesktopHostDiskAssetItem,
  DesktopHostDiskDeletion,
  DesktopHostDiskFreeRegion,
  DesktopHostDiskInspectionSettings,
  DesktopHostDiskMountOptionFlags,
  DesktopHostDiskMountUsage,
  DesktopHostDiskOperationKind,
  DesktopHostDiskOperationRecord,
  DesktopHostDiskOperationState,
  DesktopHostDiskPermissions,
  DesktopHostDiskPreviewResult,
  DesktopHostDiskSafetyState,
  DesktopHostDiskToolCapabilities,
  DesktopHostDiskTopology,
  DesktopHostLuksHeaderDownloadTicket,
  DesktopHostLuksKeySlot,
  DesktopHostLuksProfile,
  DesktopHostLuksProfileList,
  DesktopHostLuksSecretOption,
  DesktopHostLuksVolume,
  DesktopHostManagedFstabEntry,
  DesktopHostMdRaidArray,
  DesktopHostMdRaidMember,
  DesktopHostSmartAssessment,
  DesktopHostSmartDecodedAttribute,
  DesktopHostSmartDictionaryItem,
  DesktopHostSmartDictionaryPage,
  DesktopHostSmartOverview,
  DesktopHostSmartSelfTestResult,
  DesktopHostSmartSnapshotDetail,
} from "@desktop/contracts";
import { choice, flag, integer, list, record, text } from "../hostShared/json";

const safetyStates: readonly DesktopHostDiskSafetyState[] = [
  "Unknown",
  "Protected",
  "InUse",
  "Reserved",
  "Available",
];

function parseSafetyState(value: unknown) {
  return choice(typeof value === "number" ? safetyStates[value] : value, ...safetyStates);
}

const operationKinds: readonly DesktopHostDiskOperationKind[] = [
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

const operationStates: readonly DesktopHostDiskOperationState[] = [
  "Requested",
  "Executing",
  "Succeeded",
  "FailedBeforeWrite",
  "PartiallyApplied",
  "OutcomeUnknown",
  "RequiresRecovery",
  "Rejected",
];

const smartAssessments: readonly DesktopHostSmartAssessment[] = [
  "Unknown",
  "Passed",
  "Failed",
  "Unsupported",
  "SkippedSleeping",
  "TimedOut",
  "InvalidData",
  "Unavailable",
];

function nullableText(value: unknown): string | null {
  return value == null ? null : text(value);
}

function nullableInteger(value: unknown): number | null {
  return value == null ? null : integer(value);
}

function finiteNumber(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new Error("宿主机响应数值无效");
  }
  return value;
}

function nullableNumber(value: unknown): number | null {
  return value == null ? null : finiteNumber(value);
}

function stringMap(value: unknown): Record<string, string> {
  if (value == null) return {};
  const obj = record(value);
  const out: Record<string, string> = {};
  for (const [k, v] of Object.entries(obj)) {
    out[k] = text(v);
  }
  return out;
}

export function parseBlockIdentity(value: unknown): DesktopHostBlockDeviceIdentity {
  const item = record(value);
  return {
    bootId: text(item.bootId),
    devicePath: text(item.devicePath),
    canonicalByDiskSeqPath: nullableText(item.canonicalByDiskSeqPath),
    major: integer(item.major),
    minor: integer(item.minor),
    diskSequence: integer(item.diskSequence),
    parentDevicePath: nullableText(item.parentDevicePath),
    parentMajor: nullableInteger(item.parentMajor),
    parentMinor: nullableInteger(item.parentMinor),
    parentDiskSequence: nullableInteger(item.parentDiskSequence),
    capacityBytes: integer(item.capacityBytes),
    logicalSectorBytes: integer(item.logicalSectorBytes),
    physicalSectorBytes: integer(item.physicalSectorBytes),
    partitionNumber: nullableInteger(item.partitionNumber),
    partitionStartBytes: nullableInteger(item.partitionStartBytes),
    partitionLengthBytes: nullableInteger(item.partitionLengthBytes),
    partitionTableUuid: nullableText(item.partitionTableUuid),
    partitionUuid: nullableText(item.partitionUuid),
    existingSignatures: list(item.existingSignatures ?? [], text),
    model: nullableText(item.model),
    serial: nullableText(item.serial),
    wwn: nullableText(item.wwn),
    observedTopologyVersion: text(item.observedTopologyVersion),
  };
}

function parseFreeRegion(value: unknown): DesktopHostDiskFreeRegion {
  const item = record(value);
  return {
    startBytes: integer(item.startBytes),
    lengthBytes: integer(item.lengthBytes),
    endExclusiveBytes: integer(item.endExclusiveBytes),
    alignedStartBytes: integer(item.alignedStartBytes),
    alignedLengthBytes: integer(item.alignedLengthBytes),
  };
}

function parseMountUsage(value: unknown): DesktopHostDiskMountUsage {
  const item = record(value);
  return {
    mountId: integer(item.mountId),
    mountPoint: text(item.mountPoint),
    mountSource: text(item.mountSource),
    fileSystemType: text(item.fileSystemType),
    isReadOnly: flag(item.isReadOnly),
    totalBytes: integer(item.totalBytes),
    usedBytes: integer(item.usedBytes),
    availableBytes: integer(item.availableBytes),
    rootFreeBytes: integer(item.rootFreeBytes),
    usagePercent: finiteNumber(item.usagePercent),
    totalInodes: integer(item.totalInodes),
    freeInodes: integer(item.freeInodes),
    mountOptions: list(item.mountOptions ?? [], text),
    isManagedFstab: flag(item.isManagedFstab),
    managedFstabOptions: nullableText(item.managedFstabOptions),
  };
}

function parseManagedFstabEntry(value: unknown): DesktopHostManagedFstabEntry {
  const item = record(value);
  return {
    fsUuid: text(item.fsUuid),
    mountPoint: text(item.mountPoint),
    fileSystemType: text(item.fileSystemType),
    options: text(item.options),
    dump: integer(item.dump),
    pass: integer(item.pass),
  };
}

function parseBlockNode(value: unknown): DesktopHostBlockNode {
  const item = record(value);
  return {
    devicePath: text(item.devicePath),
    name: text(item.name),
    kind: text(item.kind),
    parentDevicePath: nullableText(item.parentDevicePath),
    identity: parseBlockIdentity(item.identity),
    safetyState: parseSafetyState(item.safetyState),
    protectionReasons: list(item.protectionReasons ?? [], text),
    holderDevices: list(item.holderDevices ?? [], text),
    slaveDevices: list(item.slaveDevices ?? [], text),
    dependentMountPoints: list(item.dependentMountPoints ?? [], text),
    protocol: text(item.protocol),
    mediaKind: text(item.mediaKind),
    model: nullableText(item.model),
    vendor: nullableText(item.vendor),
    serial: nullableText(item.serial),
    firmware: nullableText(item.firmware),
    wwn: nullableText(item.wwn),
    usbId: nullableText(item.usbId),
    rotationalRpm: integer(item.rotationalRpm),
    removable: flag(item.removable),
    readOnly: flag(item.readOnly),
    capacityBytes: integer(item.capacityBytes),
    allocatedBytes: integer(item.allocatedBytes),
    unallocatedBytes: integer(item.unallocatedBytes),
    partitionTableType: nullableText(item.partitionTableType),
    fileSystemType: nullableText(item.fileSystemType),
    fileSystemUuid: nullableText(item.fileSystemUuid),
    label: nullableText(item.label),
    partLabel: nullableText(item.partLabel),
    canGrowPartition: flag(item.canGrowPartition),
    maxGrowableBytes: integer(item.maxGrowableBytes),
    raidArrayPath: nullableText(item.raidArrayPath),
    luksUuid: nullableText(item.luksUuid),
    mapperName: nullableText(item.mapperName),
    mounts: list(item.mounts ?? [], parseMountUsage),
    freeRegions: list(item.freeRegions ?? [], parseFreeRegion),
    children: list(item.children ?? [], parseBlockNode),
  };
}

function parseRaidMember(value: unknown): DesktopHostMdRaidMember {
  const item = record(value);
  return {
    devicePath: text(item.devicePath),
    slotIndex: nullableInteger(item.slotIndex),
    role: text(item.role),
    stateText: text(item.stateText),
    memberUuid: nullableText(item.memberUuid),
    events: nullableInteger(item.events),
    diskSequence: integer(item.diskSequence),
    capacityBytes: integer(item.capacityBytes),
    canSafelyFaultOrRemove: flag(item.canSafelyFaultOrRemove),
  };
}

function parseRaidArray(value: unknown): DesktopHostMdRaidArray {
  const item = record(value);
  return {
    devicePath: text(item.devicePath),
    name: text(item.name),
    arrayUuid: nullableText(item.arrayUuid),
    metadataVersion: nullableText(item.metadataVersion),
    level: text(item.level),
    layout: nullableText(item.layout),
    arrayState: text(item.arrayState),
    isDegraded: flag(item.isDegraded),
    redundancyMargin: integer(item.redundancyMargin),
    raidDisks: integer(item.raidDisks),
    activeDisks: integer(item.activeDisks),
    workingDisks: integer(item.workingDisks),
    failedDisks: integer(item.failedDisks),
    spareDisks: integer(item.spareDisks),
    chunkBytes: integer(item.chunkBytes),
    capacityBytes: integer(item.capacityBytes),
    syncAction: text(item.syncAction),
    syncCompletedPercent: nullableNumber(item.syncCompletedPercent),
    syncSpeedKibPerSec: nullableInteger(item.syncSpeedKibPerSec),
    syncEtaSeconds: nullableInteger(item.syncEtaSeconds),
    mismatchCount: integer(item.mismatchCount),
    syncSpeedMinKib: nullableInteger(item.syncSpeedMinKib),
    syncSpeedMaxKib: nullableInteger(item.syncSpeedMaxKib),
    isManagedConfig: flag(item.isManagedConfig),
    identity: parseBlockIdentity(item.identity),
    safetyState: parseSafetyState(item.safetyState),
    protectionReasons: list(item.protectionReasons ?? [], text),
    members: list(item.members ?? [], parseRaidMember),
    mounts: list(item.mounts ?? [], parseMountUsage),
  };
}

function parseLuksKeySlot(value: unknown): DesktopHostLuksKeySlot {
  const item = record(value);
  return {
    slotIndex: integer(item.slotIndex),
    state: text(item.state),
    boundToDataSegment: flag(item.boundToDataSegment),
    kdfType: text(item.kdfType),
    kdfMemoryKib: nullableInteger(item.kdfMemoryKib),
    kdfIterationsOrTime: nullableInteger(item.kdfIterationsOrTime),
    kdfParallel: nullableInteger(item.kdfParallel),
  };
}

function parseLuksVolume(value: unknown): DesktopHostLuksVolume {
  const item = record(value);
  return {
    backingDevicePath: text(item.backingDevicePath),
    backingIdentity: parseBlockIdentity(item.backingIdentity),
    luksUuid: text(item.luksUuid),
    version: integer(item.version),
    cipher: nullableText(item.cipher),
    cipherMode: nullableText(item.cipherMode),
    sectorSize: integer(item.sectorSize),
    isUnlocked: flag(item.isUnlocked),
    activeMapperName: nullableText(item.activeMapperName),
    activeMapperPath: nullableText(item.activeMapperPath),
    activeHolderMatches: flag(item.activeHolderMatches),
    usableKeySlotCount: integer(item.usableKeySlotCount),
    keySlots: list(item.keySlots ?? [], parseLuksKeySlot),
    innerFileSystemType: nullableText(item.innerFileSystemType),
    innerFileSystemUuid: nullableText(item.innerFileSystemUuid),
    mounts: list(item.mounts ?? [], parseMountUsage),
    safetyState: parseSafetyState(item.safetyState),
    protectionReasons: list(item.protectionReasons ?? [], text),
  };
}

function parsePermissions(value: unknown): DesktopHostDiskPermissions {
  const item = record(value);
  return {
    canSmart: flag(item.canSmart),
    canSmartTest: flag(item.canSmartTest),
    canMount: flag(item.canMount),
    canPartition: flag(item.canPartition),
    canFormat: flag(item.canFormat),
    canRaid: flag(item.canRaid),
    canRaidDestroy: flag(item.canRaidDestroy),
    canLuksUnlock: flag(item.canLuksUnlock),
    canLuksKeyslot: flag(item.canLuksKeyslot),
    canLuksHeaderExport: flag(item.canLuksHeaderExport),
    canLuksAutoUnlock: flag(item.canLuksAutoUnlock),
    canSettings: flag(item.canSettings),
  };
}

function parseCapabilities(value: unknown): DesktopHostDiskToolCapabilities {
  const item = record(value);
  return {
    hostAgentConnected: flag(item.hostAgentConnected),
    sfdiskAvailable: flag(item.sfdiskAvailable),
    partxAvailable: flag(item.partxAvailable),
    udevadmAvailable: flag(item.udevadmAvailable),
    blkidAvailable: flag(item.blkidAvailable),
    wipefsAvailable: flag(item.wipefsAvailable),
    findmntAvailable: flag(item.findmntAvailable),
    mkfsExt4Available: flag(item.mkfsExt4Available),
    e2fsckAvailable: flag(item.e2fsckAvailable),
    resize2fsAvailable: flag(item.resize2fsAvailable),
    mkfsXfsAvailable: flag(item.mkfsXfsAvailable),
    xfsGrowfsAvailable: flag(item.xfsGrowfsAvailable),
    mkfsVfatAvailable: flag(item.mkfsVfatAvailable),
    mdadmAvailable: flag(item.mdadmAvailable),
    cryptsetupAvailable: flag(item.cryptsetupAvailable),
    smartctlFallbackAvailable: flag(item.smartctlFallbackAvailable),
    nvmeIoctlSupported: flag(item.nvmeIoctlSupported),
    sgIoSupported: flag(item.sgIoSupported),
    mdKernelSupported: flag(item.mdKernelSupported),
    dmCryptKernelSupported: flag(item.dmCryptKernelSupported),
  };
}

export function parseOperationRecord(value: unknown): DesktopHostDiskOperationRecord {
  const item = record(value);
  return {
    id: text(item.id),
    idempotencyKey: text(item.idempotencyKey),
    operationKind: choice(item.operationKind, ...operationKinds),
    status: choice(item.status, ...operationStates),
    targetDeviceSummary: text(item.targetDeviceSummary),
    targetIdentityDigest: text(item.targetIdentityDigest),
    irreversiblePointReached: flag(item.irreversiblePointReached),
    createdDeviceOrPath: nullableText(item.createdDeviceOrPath),
    errorCode: nullableText(item.errorCode),
    errorMessage: nullableText(item.errorMessage),
    recoveryGuidance: nullableText(item.recoveryGuidance),
    actorDisplayName: text(item.actorDisplayName),
    createdAt: text(item.createdAt),
    completedAt: nullableText(item.completedAt),
  };
}

export function parseOperationRecords(value: unknown): DesktopHostDiskOperationRecord[] {
  return list(value, parseOperationRecord);
}

export function parseTopology(value: unknown): DesktopHostDiskTopology {
  const item = record(value);
  return {
    hostAgentConnected: flag(item.hostAgentConnected),
    topologyComplete: flag(item.topologyComplete),
    topologyVersion: text(item.topologyVersion),
    bootId: text(item.bootId),
    sampledAt: text(item.sampledAt),
    incompleteReason: nullableText(item.incompleteReason),
    sudoPermitted: flag(item.sudoPermitted),
    sudoElevated: flag(item.sudoElevated),
    permissions: parsePermissions(item.permissions),
    capabilities: parseCapabilities(item.capabilities),
    disks: list(item.disks ?? [], parseBlockNode),
    raidArrays: list(item.raidArrays ?? [], parseRaidArray),
    luksVolumes: list(item.luksVolumes ?? [], parseLuksVolume),
    managedMounts: list(item.managedMounts ?? [], parseManagedFstabEntry),
    activeOperations: list(item.activeOperations ?? [], parseOperationRecord),
  };
}

export function parsePreviewResult(value: unknown): DesktopHostDiskPreviewResult {
  const item = record(value);
  return {
    canExecute: flag(item.canExecute),
    kind: choice(item.kind, ...operationKinds),
    targetDevicePath: text(item.targetDevicePath),
    targetIdentity: item.targetIdentity == null ? null : parseBlockIdentity(item.targetIdentity),
    targetIdentityDigest: text(item.targetIdentityDigest),
    secondaryIdentityDigests: stringMap(item.secondaryIdentityDigests),
    topologyVersion: text(item.topologyVersion),
    safetyState: parseSafetyState(item.safetyState),
    isDestructive: flag(item.isDestructive),
    confirmationCode: text(item.confirmationCode),
    planDigest: text(item.planDigest),
    expiresAtUtc: text(item.expiresAtUtc),
    estimatedUsableBytes: nullableInteger(item.estimatedUsableBytes),
    faultToleranceSummary: nullableText(item.faultToleranceSummary),
    blockingReasons: list(item.blockingReasons ?? [], text),
    warnings: list(item.warnings ?? [], text),
    affectedDevices: list(item.affectedDevices ?? [], text),
    affectedMounts: list(item.affectedMounts ?? [], text),
  };
}

function parseMountOptionFlags(value: unknown): DesktopHostDiskMountOptionFlags {
  if (value == null) return { noAtime: true };
  const item = record(value);
  return {
    readOnly: item.readOnly === undefined ? undefined : flag(item.readOnly),
    noExec: item.noExec === undefined ? undefined : flag(item.noExec),
    noAtime: item.noAtime === undefined ? undefined : flag(item.noAtime),
    relAtime: item.relAtime === undefined ? undefined : flag(item.relAtime),
  };
}

export function parseLuksProfile(value: unknown): DesktopHostLuksProfile {
  const item = record(value);
  return {
    id: text(item.id),
    name: text(item.name),
    luksUuid: text(item.luksUuid),
    mapperName: text(item.mapperName),
    secretReference: text(item.secretReference),
    secretFieldKey: text(item.secretFieldKey),
    expectedInnerFsUuid: nullableText(item.expectedInnerFsUuid),
    expectedFsType: nullableText(item.expectedFsType),
    autoUnlockOnStartup: flag(item.autoUnlockOnStartup),
    autoMountAfterUnlock: flag(item.autoMountAfterUnlock),
    mountPoint: nullableText(item.mountPoint),
    mountOptions: parseMountOptionFlags(item.mountOptions),
    lastAutoUnlockError: nullableText(item.lastAutoUnlockError),
    lastUnlockedAt: nullableText(item.lastUnlockedAt),
    concurrencyVersion: integer(item.concurrencyVersion),
  };
}

function parseSecretOption(value: unknown): DesktopHostLuksSecretOption {
  const item = record(value);
  return {
    reference: text(item.reference),
    name: text(item.name),
    fieldKeys: list(item.fieldKeys ?? [], text),
  };
}

export function parseLuksProfileList(value: unknown): DesktopHostLuksProfileList {
  const item = record(value);
  return {
    profiles: list(item.profiles ?? [], parseLuksProfile),
    secretOptions: list(item.secretOptions ?? [], parseSecretOption),
  };
}

export function parseLuksHeaderTicket(value: unknown): DesktopHostLuksHeaderDownloadTicket {
  const item = record(value);
  const path = text(item.downloadUrl);
  if (
    !/^\/api\/host\/disks\/luks\/header-backup\/[\w.-]+$/.test(path) ||
    path.endsWith("/.") ||
    path.endsWith("/..")
  ) {
    throw new Error("LUKS 头备份下载地址无效");
  }
  return {
    ticket: text(item.ticket),
    downloadUrl: new URL(path, window.location.origin).href,
    fileName: text(item.fileName),
    expiresAt: text(item.expiresAt),
  };
}

export function parseDeletion(value: unknown): DesktopHostDiskDeletion {
  const item = record(value);
  return {
    deleted: choice(item.deleted, true),
    id: text(item.id),
  };
}

function parseDecodedAttribute(value: unknown): DesktopHostSmartDecodedAttribute {
  const item = record(value);
  return {
    attributeId: nullableInteger(item.attributeId),
    key: text(item.key),
    englishName: text(item.englishName),
    chineseName: text(item.chineseName),
    category: text(item.category),
    unitLabel: nullableText(item.unitLabel),
    chineseDescription: text(item.chineseDescription),
    decodedDisplayValue: text(item.decodedDisplayValue),
    rawValueDecimal: text(item.rawValueDecimal),
    rawBytesHex: text(item.rawBytesHex),
    currentValue: nullableInteger(item.currentValue),
    worstValue: nullableInteger(item.worstValue),
    threshold: nullableInteger(item.threshold),
    preFail: flag(item.preFail),
    severity: choice(item.severity, "normal", "attention", "warning", "critical"),
  };
}

function parseDiskAssetItem(value: unknown): DesktopHostDiskAssetItem {
  const item = record(value);
  return {
    id: text(item.id),
    hardwareKey: text(item.hardwareKey),
    hardwareKeyReliable: flag(item.hardwareKeyReliable),
    currentDevicePath: text(item.currentDevicePath),
    protocol: text(item.protocol),
    mediaKind: text(item.mediaKind),
    vendor: nullableText(item.vendor),
    model: nullableText(item.model),
    serialNumber: nullableText(item.serialNumber),
    firmwareVersion: nullableText(item.firmwareVersion),
    capacityBytes: integer(item.capacityBytes),
    assessment: choice(item.assessment, ...smartAssessments),
    healthGrade: text(item.healthGrade),
    statusMessage: nullableText(item.statusMessage),
    latestTemperatureC: nullableInteger(item.latestTemperatureC),
    latestAvailableSparePercent: nullableInteger(item.latestAvailableSparePercent),
    latestLifeUsedPercent: nullableInteger(item.latestLifeUsedPercent),
    latestPowerOnHours: nullableInteger(item.latestPowerOnHours),
    reallocatedCount: nullableInteger(item.reallocatedCount),
    pendingCount: nullableInteger(item.pendingCount),
    uncorrectableCount: nullableInteger(item.uncorrectableCount),
    mediaErrorCountDecimal: nullableText(item.mediaErrorCountDecimal),
    dataWrittenBytesDecimal: nullableText(item.dataWrittenBytesDecimal),
    dataReadBytesDecimal: nullableText(item.dataReadBytesDecimal),
    firstSeenAt: text(item.firstSeenAt),
    lastSampledAt: text(item.lastSampledAt),
    latestAttributes: list(item.latestAttributes ?? [], parseDecodedAttribute),
  };
}

function parseAlertItem(value: unknown): DesktopHostDiskAlertItem {
  const item = record(value);
  return {
    id: text(item.id),
    targetKey: text(item.targetKey),
    ruleKey: text(item.ruleKey),
    severity: choice(item.severity, "warning", "critical"),
    summary: text(item.summary),
    lastObservedValue: nullableText(item.lastObservedValue),
    firstDetectedAt: text(item.firstDetectedAt),
    lastDetectedAt: text(item.lastDetectedAt),
    isActive: flag(item.isActive),
  };
}

export function parseInspectionSettings(value: unknown): DesktopHostDiskInspectionSettings {
  const item = record(value);
  return {
    enabled: flag(item.enabled),
    scheduleKind: choice(item.scheduleKind, "interval", "cron"),
    intervalMinutes: integer(item.intervalMinutes),
    cronExpression: nullableText(item.cronExpression),
    timeZoneId: text(item.timeZoneId),
    standbyPolicy: choice(item.standbyPolicy, "SkipSleeping", "AllowWake"),
    ssdTempWarnCelsius: integer(item.ssdTempWarnCelsius),
    hddTempWarnCelsius: integer(item.hddTempWarnCelsius),
    snapshotRetentionDays: integer(item.snapshotRetentionDays),
    autoRaidCheckMonthly: flag(item.autoRaidCheckMonthly),
    concurrencyVersion: integer(item.concurrencyVersion),
  };
}

export function parseSmartOverview(value: unknown): DesktopHostSmartOverview {
  const item = record(value);
  return {
    assets: list(item.assets ?? [], parseDiskAssetItem),
    activeAlerts: list(item.activeAlerts ?? [], parseAlertItem),
    settings: parseInspectionSettings(item.settings),
  };
}

export function parseSmartSnapshots(value: unknown): DesktopHostSmartSnapshotDetail[] {
  return list(value, (raw) => {
    const item = record(raw);
    return {
      id: text(item.id),
      diskAssetId: text(item.diskAssetId),
      triggerSource: text(item.triggerSource),
      assessment: choice(item.assessment, ...smartAssessments),
      healthGrade: text(item.healthGrade),
      temperatureC: nullableInteger(item.temperatureC),
      powerOnHours: nullableInteger(item.powerOnHours),
      lifeUsedPercent: nullableInteger(item.lifeUsedPercent),
      reallocatedCount: nullableInteger(item.reallocatedCount),
      pendingCount: nullableInteger(item.pendingCount),
      uncorrectableCount: nullableInteger(item.uncorrectableCount),
      mediaErrorCountDecimal: nullableText(item.mediaErrorCountDecimal),
      dataWrittenBytesDecimal: nullableText(item.dataWrittenBytesDecimal),
      sampledAt: text(item.sampledAt),
      attributes: list(item.attributes ?? [], parseDecodedAttribute),
    };
  });
}

export function parseSmartSelfTestResult(value: unknown): DesktopHostSmartSelfTestResult {
  const item = record(value);
  return {
    devicePath: text(item.devicePath),
    mode: text(item.mode),
    accepted: flag(item.accepted),
    message: text(item.message),
  };
}

export function parseSmartDictionaryItem(value: unknown): DesktopHostSmartDictionaryItem {
  const item = record(value);
  return {
    id: text(item.id),
    protocol: text(item.protocol),
    attributeKey: text(item.attributeKey),
    vendorPattern: nullableText(item.vendorPattern),
    modelPattern: nullableText(item.modelPattern),
    englishName: text(item.englishName),
    chineseName: text(item.chineseName),
    category: text(item.category),
    rawDecodeKind: text(item.rawDecodeKind),
    severityRule: text(item.severityRule),
    unitLabel: nullableText(item.unitLabel),
    chineseDescription: text(item.chineseDescription),
    isBuiltIn: flag(item.isBuiltIn),
    concurrencyVersion: integer(item.concurrencyVersion),
  };
}

export function parseSmartDictionaryPage(value: unknown): DesktopHostSmartDictionaryPage {
  const item = record(value);
  return {
    items: list(item.items ?? [], parseSmartDictionaryItem),
    total: integer(item.total),
    page: integer(item.page),
    pageSize: integer(item.pageSize),
  };
}
