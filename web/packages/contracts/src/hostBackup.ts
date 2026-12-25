export type DesktopHostBackupEncryptionMode = "none" | "password" | "tpm2";
export type DesktopHostBackupDestinationKind = "local" | "special-path" | "oss" | "sftp";
export type DesktopHostBackupSymlinkPolicy = "reject" | "skip";
export type DesktopHostBackupTriggerKind =
  | "manual"
  | "scheduled"
  | "device-attached"
  | "path-changed";
export type DesktopHostBackupScheduleKind = "cron" | "interval";

export interface DesktopHostBackupItem {
  id: string;
  name: string;
  fileName: string;
  sizeBytes: number;
  sha256: string;
  includedDatabases: string[];
  includedPaths: string[];
  entryCount: number;
  verified: boolean;
  createdAt: string;
  createdBy: string;
  innerArchiveBytes?: number;
  excludePatterns?: string[];
  encryptionMode?: DesktopHostBackupEncryptionMode;
  destinationKind?: DesktopHostBackupDestinationKind;
  destinationTarget?: string;
  triggerKind?: DesktopHostBackupTriggerKind;
  planId?: string | null;
}

export interface DesktopHostBackupList {
  canManage: boolean;
  backupRootPath: string;
  detectedSqliteDatabases: string[];
  totalSizeBytes: number;
  items: DesktopHostBackupItem[];
  total: number;
  tpmAvailable?: boolean;
  tpmDetails?: string;
  maxSourceBytes?: number;
  plansCount?: number;
  enabledPlansCount?: number;
}

export interface DesktopHostBackupVerification {
  id: string;
  valid: boolean;
  actualSha256: string;
  expectedSha256: string;
  entryCount: number;
  message: string;
}

export interface DesktopHostBackupDownloadTicket {
  ticket: string;
  downloadUrl: string;
  fileName: string;
  sizeBytes: number;
  expiresAt: string;
  decrypted?: boolean;
  encryptionMode?: DesktopHostBackupEncryptionMode;
}

export interface DesktopHostBackupDeletion {
  deleted: true;
  id: string;
}

export interface DesktopCreateHostBackupInput {
  name?: string | null;
  includeDatabases?: boolean;
  extraPaths?: string[];
  retentionKeepLatest?: number | null;
  selectedDatabases?: string[] | null;
  excludePatterns?: string[] | null;
  symlinkPolicy?: DesktopHostBackupSymlinkPolicy;
  encryptionMode?: DesktopHostBackupEncryptionMode;
  password?: string | null;
  destinationKind?: DesktopHostBackupDestinationKind;
  targetPath?: string | null;
  targetDeviceId?: string | null;
  ossBucketKey?: string | null;
  sftpRemoteHostId?: string | null;
}

export interface DesktopVerifyHostBackupInput {
  password?: string | null;
}

export interface DesktopCreateHostBackupTicketInput {
  decrypt?: boolean;
  password?: string | null;
}

export interface DesktopHostBackupBlockDevice {
  devicePath: string;
  diskName: string;
  deviceIds: string[];
  filesystemUuid: string | null;
  label: string | null;
  usbId: string | null;
  vendor: string;
  model: string;
  serial: string | null;
  transport: string;
  isRemovable: boolean;
  sizeBytes: number;
  mountPoint: string | null;
  fileSystem: string | null;
  availableBytes: number | null;
}

export interface DesktopHostBackupOssBucket {
  bucketId: string;
  bucketKey: string;
  name: string;
  profileName: string;
  providerKind: string;
  maxFileBytes: number;
}

export interface DesktopHostBackupSftpTarget {
  id: string;
  name: string;
  host: string;
  port: number;
  username: string;
  fingerprintPinned: boolean;
  defaultPath: string | null;
}

export interface DesktopHostBackupSecretOption {
  reference: string;
  displayName: string;
  keys: string[];
  updatedAt?: string | null;
}

export interface DesktopHostBackupTargets {
  blockDevices: DesktopHostBackupBlockDevice[];
  ossBuckets: DesktopHostBackupOssBucket[];
  sftpHosts: DesktopHostBackupSftpTarget[];
  secretOptions: DesktopHostBackupSecretOption[];
  tpmAvailable: boolean;
  tpmDetails: string;
}

export interface DesktopHostBackupFsEntry {
  name: string;
  fullPath: string;
  isDirectory: boolean;
  isSymlink: boolean;
  sizeBytes: number;
  lastModifiedAt: string;
}

export interface DesktopHostBackupFsListing {
  currentPath: string;
  parentPath: string | null;
  entries: DesktopHostBackupFsEntry[];
}

export interface DesktopHostBackupPlan {
  id: string;
  name: string;
  enabled: boolean;
  includeDatabases: boolean;
  selectedDatabases: string[];
  customPaths: string[];
  excludePatterns: string[];
  symlinkPolicy: DesktopHostBackupSymlinkPolicy;
  destinationKind: DesktopHostBackupDestinationKind;
  targetPath: string | null;
  targetDeviceId: string | null;
  ossBucketKey: string | null;
  sftpRemoteHostId: string | null;
  retentionKeepLatest: number | null;
  encryptionMode: DesktopHostBackupEncryptionMode;
  passwordSecretReference: string | null;
  scheduleEnabled: boolean;
  scheduleKind: DesktopHostBackupScheduleKind;
  cronExpression: string | null;
  intervalMinutes: number;
  timeZoneId: string;
  deviceTriggerEnabled: boolean;
  triggerDeviceId: string | null;
  pathChangeTriggerEnabled: boolean;
  quietWindowSeconds: number;
  cooldownSeconds: number;
  guardRequireDeviceOnline: boolean;
  guardMaxCpuPercent: number | null;
  guardMinFreeSpaceMiB: number | null;
  nextRunAt: string | null;
  lastTriggeredAt: string | null;
  lastSucceededAt: string | null;
  lastStatus: string;
  lastErrorMessage: string | null;
  lastPackageId: string | null;
  runCount: number;
  createdAt: string;
  updatedAt: string;
  createdBy: string;
  version: number;
}

export interface DesktopSaveHostBackupPlanInput {
  name: string;
  enabled?: boolean;
  includeDatabases?: boolean;
  selectedDatabases?: string[] | null;
  customPaths?: string[] | null;
  excludePatterns?: string[] | null;
  symlinkPolicy?: DesktopHostBackupSymlinkPolicy;
  destinationKind?: DesktopHostBackupDestinationKind;
  targetPath?: string | null;
  targetDeviceId?: string | null;
  ossBucketKey?: string | null;
  sftpRemoteHostId?: string | null;
  retentionKeepLatest?: number | null;
  encryptionMode?: DesktopHostBackupEncryptionMode;
  passwordSecretReference?: string | null;
  scheduleEnabled?: boolean;
  scheduleKind?: DesktopHostBackupScheduleKind;
  cronExpression?: string | null;
  intervalMinutes?: number;
  timeZoneId?: string;
  deviceTriggerEnabled?: boolean;
  triggerDeviceId?: string | null;
  pathChangeTriggerEnabled?: boolean;
  quietWindowSeconds?: number;
  cooldownSeconds?: number;
  guardRequireDeviceOnline?: boolean;
  guardMaxCpuPercent?: number | null;
  guardMinFreeSpaceMiB?: number | null;
  version?: number | null;
}

export interface DesktopHostBackup {
  list(): Promise<DesktopHostBackupList>;
  listTargets(): Promise<DesktopHostBackupTargets>;
  browseFs(path?: string | null): Promise<DesktopHostBackupFsListing>;
  create(input?: DesktopCreateHostBackupInput): Promise<DesktopHostBackupItem>;
  verify(
    backupId: string,
    input?: DesktopVerifyHostBackupInput,
  ): Promise<DesktopHostBackupVerification>;
  createDownloadTicket(
    backupId: string,
    input?: DesktopCreateHostBackupTicketInput,
  ): Promise<DesktopHostBackupDownloadTicket>;
  delete(backupId: string): Promise<DesktopHostBackupDeletion>;
  listPlans(): Promise<DesktopHostBackupPlan[]>;
  createPlan(input: DesktopSaveHostBackupPlanInput): Promise<DesktopHostBackupPlan>;
  updatePlan(planId: string, input: DesktopSaveHostBackupPlanInput): Promise<DesktopHostBackupPlan>;
  deletePlan(planId: string): Promise<DesktopHostBackupDeletion>;
  runPlan(planId: string): Promise<DesktopHostBackupItem>;
}

export type DesktopHostBackupMethod = `hostBackup.${keyof DesktopHostBackup}`;
