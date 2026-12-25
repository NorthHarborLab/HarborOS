export type DesktopHostDiskSafetyState =
  | "Unknown"
  | "Protected"
  | "InUse"
  | "Reserved"
  | "Available";

export type DesktopHostDiskOperationKind =
  | "Mount"
  | "Unmount"
  | "SyncFstab"
  | "InitPartitionTable"
  | "CreatePartition"
  | "ResizePartition"
  | "DeletePartition"
  | "FormatFilesystem"
  | "CheckFilesystem"
  | "EraseSignatures"
  | "CreateRaid"
  | "ManageRaidMember"
  | "GrowRaid"
  | "ScrubRaid"
  | "SetRaidSpeed"
  | "AssembleRaid"
  | "StopRaid"
  | "EraseRaidSuperblocks"
  | "LuksFormat"
  | "LuksOpen"
  | "LuksClose"
  | "LuksAddKeySlot"
  | "LuksRemoveKeySlot";

export type DesktopHostDiskOperationState =
  | "Requested"
  | "Executing"
  | "Succeeded"
  | "FailedBeforeWrite"
  | "PartiallyApplied"
  | "OutcomeUnknown"
  | "RequiresRecovery"
  | "Rejected";

export type DesktopHostSmartAssessment =
  | "Unknown"
  | "Passed"
  | "Failed"
  | "Unsupported"
  | "SkippedSleeping"
  | "TimedOut"
  | "InvalidData"
  | "Unavailable";

export interface DesktopHostDiskPermissions {
  canSmart: boolean;
  canSmartTest: boolean;
  canMount: boolean;
  canPartition: boolean;
  canFormat: boolean;
  canRaid: boolean;
  canRaidDestroy: boolean;
  canLuksUnlock: boolean;
  canLuksKeyslot: boolean;
  canLuksHeaderExport: boolean;
  canLuksAutoUnlock: boolean;
  canSettings: boolean;
}

export interface DesktopHostDiskToolCapabilities {
  hostAgentConnected: boolean;
  sfdiskAvailable: boolean;
  partxAvailable: boolean;
  udevadmAvailable: boolean;
  blkidAvailable: boolean;
  wipefsAvailable: boolean;
  findmntAvailable: boolean;
  mkfsExt4Available: boolean;
  e2fsckAvailable: boolean;
  resize2fsAvailable: boolean;
  mkfsXfsAvailable: boolean;
  xfsGrowfsAvailable: boolean;
  mkfsVfatAvailable: boolean;
  mdadmAvailable: boolean;
  cryptsetupAvailable: boolean;
  smartctlFallbackAvailable: boolean;
  nvmeIoctlSupported: boolean;
  sgIoSupported: boolean;
  mdKernelSupported: boolean;
  dmCryptKernelSupported: boolean;
}

export interface DesktopHostBlockDeviceIdentity {
  bootId: string;
  devicePath: string;
  canonicalByDiskSeqPath: string | null;
  major: number;
  minor: number;
  diskSequence: number;
  parentDevicePath: string | null;
  parentMajor: number | null;
  parentMinor: number | null;
  parentDiskSequence: number | null;
  capacityBytes: number;
  logicalSectorBytes: number;
  physicalSectorBytes: number;
  partitionNumber: number | null;
  partitionStartBytes: number | null;
  partitionLengthBytes: number | null;
  partitionTableUuid: string | null;
  partitionUuid: string | null;
  existingSignatures: string[];
  model: string | null;
  serial: string | null;
  wwn: string | null;
  observedTopologyVersion: string;
}

export interface DesktopHostDiskFreeRegion {
  startBytes: number;
  lengthBytes: number;
  endExclusiveBytes: number;
  alignedStartBytes: number;
  alignedLengthBytes: number;
}

export interface DesktopHostDiskMountUsage {
  mountId: number;
  mountPoint: string;
  mountSource: string;
  fileSystemType: string;
  isReadOnly: boolean;
  totalBytes: number;
  usedBytes: number;
  availableBytes: number;
  rootFreeBytes: number;
  usagePercent: number;
  totalInodes: number;
  freeInodes: number;
  mountOptions: string[];
  isManagedFstab: boolean;
  managedFstabOptions: string | null;
}

export interface DesktopHostManagedFstabEntry {
  fsUuid: string;
  mountPoint: string;
  fileSystemType: string;
  options: string;
  dump: number;
  pass: number;
}

export interface DesktopHostBlockNode {
  devicePath: string;
  name: string;
  kind: string;
  parentDevicePath: string | null;
  identity: DesktopHostBlockDeviceIdentity;
  safetyState: DesktopHostDiskSafetyState;
  protectionReasons: string[];
  holderDevices: string[];
  slaveDevices: string[];
  dependentMountPoints: string[];
  protocol: string;
  mediaKind: string;
  model: string | null;
  vendor: string | null;
  serial: string | null;
  firmware: string | null;
  wwn: string | null;
  usbId: string | null;
  rotationalRpm: number;
  removable: boolean;
  readOnly: boolean;
  capacityBytes: number;
  allocatedBytes: number;
  unallocatedBytes: number;
  partitionTableType: string | null;
  fileSystemType: string | null;
  fileSystemUuid: string | null;
  label: string | null;
  partLabel: string | null;
  canGrowPartition: boolean;
  maxGrowableBytes: number;
  raidArrayPath: string | null;
  luksUuid: string | null;
  mapperName: string | null;
  mounts: DesktopHostDiskMountUsage[];
  freeRegions: DesktopHostDiskFreeRegion[];
  children: DesktopHostBlockNode[];
}

export interface DesktopHostMdRaidMember {
  devicePath: string;
  slotIndex: number | null;
  role: string;
  stateText: string;
  memberUuid: string | null;
  events: number | null;
  diskSequence: number;
  capacityBytes: number;
  canSafelyFaultOrRemove: boolean;
}

export interface DesktopHostMdRaidArray {
  devicePath: string;
  name: string;
  arrayUuid: string | null;
  metadataVersion: string | null;
  level: string;
  layout: string | null;
  arrayState: string;
  isDegraded: boolean;
  redundancyMargin: number;
  raidDisks: number;
  activeDisks: number;
  workingDisks: number;
  failedDisks: number;
  spareDisks: number;
  chunkBytes: number;
  capacityBytes: number;
  syncAction: string;
  syncCompletedPercent: number | null;
  syncSpeedKibPerSec: number | null;
  syncEtaSeconds: number | null;
  mismatchCount: number;
  syncSpeedMinKib: number | null;
  syncSpeedMaxKib: number | null;
  isManagedConfig: boolean;
  identity: DesktopHostBlockDeviceIdentity;
  safetyState: DesktopHostDiskSafetyState;
  protectionReasons: string[];
  members: DesktopHostMdRaidMember[];
  mounts: DesktopHostDiskMountUsage[];
}

export interface DesktopHostLuksKeySlot {
  slotIndex: number;
  state: string;
  boundToDataSegment: boolean;
  kdfType: string;
  kdfMemoryKib: number | null;
  kdfIterationsOrTime: number | null;
  kdfParallel: number | null;
}

export interface DesktopHostLuksVolume {
  backingDevicePath: string;
  backingIdentity: DesktopHostBlockDeviceIdentity;
  luksUuid: string;
  version: number;
  cipher: string | null;
  cipherMode: string | null;
  sectorSize: number;
  isUnlocked: boolean;
  activeMapperName: string | null;
  activeMapperPath: string | null;
  activeHolderMatches: boolean;
  usableKeySlotCount: number;
  keySlots: DesktopHostLuksKeySlot[];
  innerFileSystemType: string | null;
  innerFileSystemUuid: string | null;
  mounts: DesktopHostDiskMountUsage[];
  safetyState: DesktopHostDiskSafetyState;
  protectionReasons: string[];
}

export interface DesktopHostDiskOperationRecord {
  id: string;
  idempotencyKey: string;
  operationKind: DesktopHostDiskOperationKind;
  status: DesktopHostDiskOperationState;
  targetDeviceSummary: string;
  targetIdentityDigest: string;
  irreversiblePointReached: boolean;
  createdDeviceOrPath: string | null;
  errorCode: string | null;
  errorMessage: string | null;
  recoveryGuidance: string | null;
  actorDisplayName: string;
  createdAt: string;
  completedAt: string | null;
}

export interface DesktopHostDiskTopology {
  hostAgentConnected: boolean;
  topologyComplete: boolean;
  topologyVersion: string;
  bootId: string;
  sampledAt: string;
  incompleteReason: string | null;
  sudoPermitted: boolean;
  sudoElevated: boolean;
  permissions: DesktopHostDiskPermissions;
  capabilities: DesktopHostDiskToolCapabilities;
  disks: DesktopHostBlockNode[];
  raidArrays: DesktopHostMdRaidArray[];
  luksVolumes: DesktopHostLuksVolume[];
  managedMounts: DesktopHostManagedFstabEntry[];
  activeOperations: DesktopHostDiskOperationRecord[];
}

export interface DesktopHostDiskMountOptionFlags {
  readOnly?: boolean;
  noExec?: boolean;
  noAtime?: boolean;
  relAtime?: boolean;
}

export interface DesktopHostDiskPreviewInput {
  kind: DesktopHostDiskOperationKind;
  targetDevicePath: string;
  secondaryDevicePaths?: string[];
  mountPoint?: string | null;
  fileSystemType?: string | null;
  allowOverwriteExistingSignatures?: boolean;
  raidLevel?: string | null;
  targetKeySlot?: number | null;
  survivorKeySlot?: number | null;
}

export interface DesktopHostDiskPreviewResult {
  canExecute: boolean;
  kind: DesktopHostDiskOperationKind;
  targetDevicePath: string;
  targetIdentity: DesktopHostBlockDeviceIdentity | null;
  targetIdentityDigest: string;
  secondaryIdentityDigests: Record<string, string>;
  topologyVersion: string;
  safetyState: DesktopHostDiskSafetyState;
  isDestructive: boolean;
  confirmationCode: string;
  planDigest: string;
  expiresAtUtc: string;
  estimatedUsableBytes: number | null;
  faultToleranceSummary: string | null;
  blockingReasons: string[];
  warnings: string[];
  affectedDevices: string[];
  affectedMounts: string[];
}

export interface DesktopHostDiskSubmitInput {
  idempotencyKey: string;
  kind: DesktopHostDiskOperationKind;
  targetDevicePath: string;
  expectedIdentityDigest: string;
  expectedSecondaryDigests?: Record<string, string>;
  expectedTopologyVersion?: string | null;
  confirmationCode?: string | null;
  allowOverwriteExistingSignatures?: boolean;
  partitionTableType?: string | null;
  partitionStartBytes?: number | null;
  partitionSizeBytes?: number | null;
  partitionLabel?: string | null;
  partitionTypeRole?: string | null;
  fileSystemType?: string | null;
  volumeLabel?: string | null;
  mountPoint?: string | null;
  persistFstab?: boolean;
  mountOptions?: DesktopHostDiskMountOptionFlags | null;
  raidName?: string | null;
  raidLevel?: string | null;
  raidChunkKib?: number | null;
  raidSpareDevices?: string[];
  raidMemberAction?: string | null;
  raidMemberDevice?: string | null;
  raidReplacementDevice?: string | null;
  raidGrowTargetDisks?: number | null;
  raidScrubAction?: string | null;
  raidSpeedMinKib?: number | null;
  raidSpeedMaxKib?: number | null;
  expectedRaidUuid?: string | null;
  luksMapperName?: string | null;
  expectedLuksUuid?: string | null;
  luksPassphrase?: string | null;
  luksNewPassphrase?: string | null;
  luksTargetKeySlot?: number | null;
  luksVerifiedSurvivorSlot?: number | null;
  luksSurvivorSecretReference?: string | null;
  luksSurvivorSecretField?: string | null;
}

export interface DesktopHostLuksSecretOption {
  reference: string;
  name: string;
  fieldKeys: string[];
}

export interface DesktopHostLuksProfile {
  id: string;
  name: string;
  luksUuid: string;
  mapperName: string;
  secretReference: string;
  secretFieldKey: string;
  expectedInnerFsUuid: string | null;
  expectedFsType: string | null;
  autoUnlockOnStartup: boolean;
  autoMountAfterUnlock: boolean;
  mountPoint: string | null;
  mountOptions: DesktopHostDiskMountOptionFlags;
  lastAutoUnlockError: string | null;
  lastUnlockedAt: string | null;
  concurrencyVersion: number;
}

export interface DesktopHostLuksProfileList {
  profiles: DesktopHostLuksProfile[];
  secretOptions: DesktopHostLuksSecretOption[];
}

export interface DesktopSaveHostLuksProfileInput {
  id?: string | null;
  name: string;
  luksUuid: string;
  mapperName: string;
  secretReference: string;
  secretFieldKey: string;
  expectedInnerFsUuid?: string | null;
  expectedFsType?: string | null;
  autoUnlockOnStartup: boolean;
  autoMountAfterUnlock: boolean;
  mountPoint?: string | null;
  mountOptions?: DesktopHostDiskMountOptionFlags | null;
  concurrencyVersion?: number | null;
}

export interface DesktopCreateHostLuksBackupTicketInput {
  devicePath: string;
  expectedIdentityDigest: string;
  expectedLuksUuid: string;
  confirmationCode: string;
}

export interface DesktopHostLuksHeaderDownloadTicket {
  ticket: string;
  downloadUrl: string;
  fileName: string;
  expiresAt: string;
}

export interface DesktopHostDiskDeletion {
  deleted: true;
  id: string;
}

export interface DesktopHostSmartDecodedAttribute {
  attributeId: number | null;
  key: string;
  englishName: string;
  chineseName: string;
  category: string;
  unitLabel: string | null;
  chineseDescription: string;
  decodedDisplayValue: string;
  rawValueDecimal: string;
  rawBytesHex: string;
  currentValue: number | null;
  worstValue: number | null;
  threshold: number | null;
  preFail: boolean;
  severity: "normal" | "attention" | "warning" | "critical";
}

export interface DesktopHostDiskAssetItem {
  id: string;
  hardwareKey: string;
  hardwareKeyReliable: boolean;
  currentDevicePath: string;
  protocol: string;
  mediaKind: string;
  vendor: string | null;
  model: string | null;
  serialNumber: string | null;
  firmwareVersion: string | null;
  capacityBytes: number;
  assessment: DesktopHostSmartAssessment;
  healthGrade: string;
  statusMessage: string | null;
  latestTemperatureC: number | null;
  latestAvailableSparePercent: number | null;
  latestLifeUsedPercent: number | null;
  latestPowerOnHours: number | null;
  reallocatedCount: number | null;
  pendingCount: number | null;
  uncorrectableCount: number | null;
  mediaErrorCountDecimal: string | null;
  dataWrittenBytesDecimal: string | null;
  dataReadBytesDecimal: string | null;
  firstSeenAt: string;
  lastSampledAt: string;
  latestAttributes: DesktopHostSmartDecodedAttribute[];
}

export interface DesktopHostDiskAlertItem {
  id: string;
  targetKey: string;
  ruleKey: string;
  severity: "warning" | "critical";
  summary: string;
  lastObservedValue: string | null;
  firstDetectedAt: string;
  lastDetectedAt: string;
  isActive: boolean;
}

export interface DesktopHostDiskInspectionSettings {
  enabled: boolean;
  scheduleKind: "interval" | "cron";
  intervalMinutes: number;
  cronExpression: string | null;
  timeZoneId: string;
  standbyPolicy: "SkipSleeping" | "AllowWake";
  ssdTempWarnCelsius: number;
  hddTempWarnCelsius: number;
  snapshotRetentionDays: number;
  autoRaidCheckMonthly: boolean;
  concurrencyVersion: number;
}

export interface DesktopSaveHostDiskInspectionSettingsInput {
  enabled: boolean;
  scheduleKind: "interval" | "cron";
  intervalMinutes: number;
  cronExpression?: string | null;
  timeZoneId: string;
  standbyPolicy: "SkipSleeping" | "AllowWake";
  ssdTempWarnCelsius: number;
  hddTempWarnCelsius: number;
  snapshotRetentionDays: number;
  autoRaidCheckMonthly: boolean;
  concurrencyVersion?: number | null;
}

export interface DesktopHostSmartOverview {
  assets: DesktopHostDiskAssetItem[];
  activeAlerts: DesktopHostDiskAlertItem[];
  settings: DesktopHostDiskInspectionSettings;
}

export interface DesktopHostSmartSnapshotDetail {
  id: string;
  diskAssetId: string;
  triggerSource: string;
  assessment: DesktopHostSmartAssessment;
  healthGrade: string;
  temperatureC: number | null;
  powerOnHours: number | null;
  lifeUsedPercent: number | null;
  reallocatedCount: number | null;
  pendingCount: number | null;
  uncorrectableCount: number | null;
  mediaErrorCountDecimal: string | null;
  dataWrittenBytesDecimal: string | null;
  sampledAt: string;
  attributes: DesktopHostSmartDecodedAttribute[];
}

export interface DesktopHostSmartProbeInput {
  devicePath?: string | null;
  allowWake?: boolean;
}

export interface DesktopHostSmartSelfTestInput {
  devicePath: string;
  mode: "short" | "extended" | "abort";
}

export interface DesktopHostSmartSelfTestResult {
  devicePath: string;
  mode: string;
  accepted: boolean;
  message: string;
}

export interface DesktopHostSmartDictionaryQuery {
  page?: number;
  pageSize?: number;
  protocol?: string | null;
  category?: string | null;
  keyword?: string | null;
}

export interface DesktopHostSmartDictionaryItem {
  id: string;
  protocol: string;
  attributeKey: string;
  vendorPattern: string | null;
  modelPattern: string | null;
  englishName: string;
  chineseName: string;
  category: string;
  rawDecodeKind: string;
  severityRule: string;
  unitLabel: string | null;
  chineseDescription: string;
  isBuiltIn: boolean;
  concurrencyVersion: number;
}

export interface DesktopHostSmartDictionaryPage {
  items: DesktopHostSmartDictionaryItem[];
  total: number;
  page: number;
  pageSize: number;
}

export interface DesktopSaveHostSmartDictionaryInput {
  id?: string | null;
  protocol: string;
  attributeKey: string;
  vendorPattern?: string | null;
  modelPattern?: string | null;
  englishName: string;
  chineseName: string;
  category: string;
  rawDecodeKind: string;
  severityRule: string;
  unitLabel?: string | null;
  chineseDescription: string;
  concurrencyVersion?: number | null;
}

export interface DesktopHostDisks {
  getTopology(): Promise<DesktopHostDiskTopology>;
  listOperations(): Promise<DesktopHostDiskOperationRecord[]>;
  getOperation(operationId: string): Promise<DesktopHostDiskOperationRecord>;
  previewOperation(input: DesktopHostDiskPreviewInput): Promise<DesktopHostDiskPreviewResult>;
  mountVolume(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  unmountVolume(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  syncFstab(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  initPartitionTable(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  createPartition(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  resizePartition(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  deletePartition(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  formatFilesystem(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  checkFilesystem(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  eraseSignatures(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  createRaid(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  manageRaidMember(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  scrubRaid(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  setRaidSpeed(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  assembleRaid(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  growRaid(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  stopRaid(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  eraseRaidSuperblocks(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  listLuksProfiles(): Promise<DesktopHostLuksProfileList>;
  saveLuksProfile(input: DesktopSaveHostLuksProfileInput): Promise<DesktopHostLuksProfile>;
  deleteLuksProfile(profileId: string): Promise<DesktopHostDiskDeletion>;
  unlockWithProfile(profileId: string): Promise<DesktopHostDiskOperationRecord>;
  formatLuks(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  openLuks(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  closeLuks(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  addLuksKeySlot(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  removeLuksKeySlot(input: DesktopHostDiskSubmitInput): Promise<DesktopHostDiskOperationRecord>;
  createLuksHeaderBackupTicket(
    input: DesktopCreateHostLuksBackupTicketInput,
  ): Promise<DesktopHostLuksHeaderDownloadTicket>;
  getSmartOverview(): Promise<DesktopHostSmartOverview>;
  listSmartSnapshots(assetId: string, limit?: number): Promise<DesktopHostSmartSnapshotDetail[]>;
  probeSmart(input?: DesktopHostSmartProbeInput): Promise<DesktopHostSmartOverview>;
  triggerSmartSelfTest(
    input: DesktopHostSmartSelfTestInput,
  ): Promise<DesktopHostSmartSelfTestResult>;
  listSmartDictionary(
    query?: DesktopHostSmartDictionaryQuery,
  ): Promise<DesktopHostSmartDictionaryPage>;
  saveSmartDictionaryEntry(
    input: DesktopSaveHostSmartDictionaryInput,
  ): Promise<DesktopHostSmartDictionaryItem>;
  updateInspectionSettings(
    input: DesktopSaveHostDiskInspectionSettingsInput,
  ): Promise<DesktopHostDiskInspectionSettings>;
}

export type DesktopHostDisksMethod = `hostDisks.${keyof DesktopHostDisks}`;
