import type { DesktopBucketAccessLevel } from "./buckets";

export type DesktopStorageAdminKind = "local-files" | "object-storage";

export interface DesktopStoragePageQuery {
  page: number;
  pageSize: number;
  search?: string;
}

export interface DesktopStoragePage<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

export type DesktopStorageProviderKind =
  | "alibaba-oss"
  | "cloudflare-r2"
  | "local"
  | "s3-compatible"
  | "tencent-cos";
export type DesktopStorageProviderAccessMode = "private" | "public-read" | "public-read-write";
export type DesktopStorageBucketDefaultAccess = "private" | "all-users-read";

export interface DesktopStorageProfile {
  name: string;
  provider: string;
}

export interface DesktopStorageProvider {
  id: string;
  key: string;
  name: string;
  kind: DesktopStorageProviderKind;
  endpoint: string | null;
  region: string | null;
  bucket: string | null;
  rootPath: string | null;
  forcePathStyle: boolean;
  accessMode: DesktopStorageProviderAccessMode;
  secretReference: string | null;
  credentialsConfigured: boolean;
  enabled: boolean;
  createdAt: string;
  updatedAt: string;
  version: string;
}

export interface DesktopStorageProviderCreate {
  key: string;
  name: string;
  kind: DesktopStorageProviderKind;
  endpoint: string | null;
  region: string | null;
  bucket: string | null;
  rootPath: string | null;
  forcePathStyle: boolean;
  accessMode: DesktopStorageProviderAccessMode;
  secretReference: string | null;
  enabled: boolean;
}

export interface DesktopStorageProviderUpdate extends Omit<DesktopStorageProviderCreate, "key"> {
  version: string;
}

export interface DesktopStorageProviderTestResult {
  succeeded: boolean;
  testedAt: string;
}

export interface DesktopStorageBucket {
  id: string;
  key: string;
  name: string;
  description: string | null;
  profileName: string;
  provider: string | null;
  maxFileBytes: string;
  defaultGrantSeconds: number;
  maximumGrantSeconds: number;
  defaultAccess: DesktopStorageBucketDefaultAccess;
  allowBackupTarget: boolean;
  permissionCount: number;
  enabled: boolean;
  createdAt: string;
  updatedAt: string;
  version: string;
}

export interface DesktopStorageBucketCreate {
  key: string;
  name: string;
  description?: string | null;
  profileName: string;
  maxFileBytes: string;
  defaultGrantSeconds: number;
  maximumGrantSeconds: number;
  defaultAccess: DesktopStorageBucketDefaultAccess;
  allowBackupTarget: boolean;
  enabled: boolean;
}

export interface DesktopStorageBucketUpdate {
  name: string;
  description?: string | null;
  profileName: string;
  maxFileBytes: string;
  defaultGrantSeconds: number;
  maximumGrantSeconds: number;
  defaultAccess: DesktopStorageBucketDefaultAccess;
  allowBackupTarget: boolean;
  enabled: boolean;
  version: string;
}

export interface DesktopStorageAccountOption {
  accountId: string;
  username: string;
  displayName: string;
}

export interface DesktopStorageBucketPermissionRule {
  accountId: string;
  username: string;
  displayName: string;
  accessLevel: DesktopBucketAccessLevel;
  allowDelete: boolean;
  updatedAt: string;
}

export interface DesktopStorageBucketPermissions {
  bucketId: string;
  bucketKey: string;
  bucketName: string;
  defaultAccess: DesktopStorageBucketDefaultAccess;
  version: string;
  rules: DesktopStorageBucketPermissionRule[];
}

export interface DesktopStorageBucketPermissionRuleInput {
  accountId: string;
  accessLevel: DesktopBucketAccessLevel;
  allowDelete: boolean;
}

export interface DesktopStorageBucketPermissionsUpdate {
  defaultAccess: DesktopStorageBucketDefaultAccess;
  version: string;
  rules: DesktopStorageBucketPermissionRuleInput[];
}

export interface DesktopStorageBucketPermissionsResult {
  bucketId: string;
  defaultAccess: DesktopStorageBucketDefaultAccess;
  version: string;
  ruleCount: number;
}

export interface DesktopStorageCacheStatus {
  enabled: boolean;
  blobCount: number;
  blobBytes: string;
  maxTotalBytes: string;
  maxSingleFileBytes: string;
  hitCount: number;
  missCount: number;
}

export interface DesktopStorageCacheClearResult {
  removedCount: number;
  freedBytes: string;
}

export interface DesktopLocalToBucketTransferInput {
  localPaths: string[];
  targetBucketKey: string;
  targetParentId?: string | null;
  moveSource?: boolean;
  sudo?: boolean;
}

export interface DesktopBucketToLocalTransferInput {
  sourceBucketKey: string;
  entryIds: string[];
  targetLocalDirectory: string;
  moveSource?: boolean;
  sudo?: boolean;
}

export interface DesktopStorageTransferJob {
  jobId: string;
  direction: "local-to-bucket" | "bucket-to-local";
  bucketKey: string;
  status: "queued" | "running" | "completed" | "failed" | "cancelled";
  totalFiles: number;
  completedFiles: number;
  totalBytes: number;
  transferredBytes: number;
  currentItem: string | null;
  errorMessage: string | null;
  createdAtUtc: string;
  completedAtUtc: string | null;
}

export interface DesktopLocalFilePlace {
  id: string;
  name: string;
  path: string;
  icon: string;
}

export interface DesktopLocalFileMount {
  name: string;
  mountPath: string;
  fileSystem: string;
  totalBytes: number;
  freeBytes: number;
  usedBytes: number;
}

export interface DesktopLocalFilePlaces {
  hostName: string;
  operatingSystem: string;
  homePath: string;
  supportsUnixMode: boolean;
  blockedReadPaths: string[];
  blockedWritePaths: string[];
  places: DesktopLocalFilePlace[];
  mounts: DesktopLocalFileMount[];
  currentUser?: string;
  currentUid?: number;
  allowSudo?: boolean;
  sudoElevated?: boolean;
  sudoElevatedUntil?: string | null;
  hostAgentConnected?: boolean;
}

export interface DesktopLocalFileBreadcrumb {
  name: string;
  path: string;
}

export interface DesktopLocalFileEntry {
  path: string;
  parentPath: string;
  name: string;
  extension: string;
  entryKind: "file" | "directory" | "symlink";
  sizeBytes: number;
  sizeIndexed: boolean;
  recursiveFileCount: number;
  recursiveDirectoryCount: number;
  unixMode: number | null;
  modeText: string;
  modeOctal: string;
  ownerName: string;
  groupName: string;
  isHidden: boolean;
  isReadOnly: boolean;
  writable: boolean;
  symlinkTarget: string | null;
  contentType: string;
  modifiedAt: string;
}

export interface DesktopLocalFileListQuery {
  path?: string;
  showHidden?: boolean;
  search?: string;
  sortBy?: "name" | "size" | "modifiedAt" | "kind";
  sortOrder?: "asc" | "desc";
  page: number;
  pageSize: number;
  sudo?: boolean;
}

export interface DesktopLocalFileList {
  currentPath: string;
  parentPath: string | null;
  writable: boolean;
  blockedReason: string | null;
  indexed: boolean;
  breadcrumbs: DesktopLocalFileBreadcrumb[];
  items: DesktopLocalFileEntry[];
  total: number;
  page: number;
  pageSize: number;
}

export interface DesktopLocalFileTreeNode {
  name: string;
  path: string;
  hasChildren: boolean;
  isHidden: boolean;
  isSymlink: boolean;
  writable: boolean;
}

export interface DesktopLocalFileProperties {
  entry: DesktopLocalFileEntry;
  accessedAt: string;
  blockedWriteReason: string | null;
  supportsUnixMode: boolean;
  directChildCount: number;
}

export interface DesktopLocalFileSize {
  path: string;
  totalBytes: number;
  fileCount: number;
  directoryCount: number;
  skippedCount: number;
  calculatedAt: string;
}

export interface DesktopLocalFileTransferInput {
  sourcePaths: string[];
  destinationDirectory: string;
  conflictPolicy?: "fail" | "overwrite" | "rename";
  sudo?: boolean;
}

export interface DesktopLocalFileTransferResult {
  affectedCount: number;
  targetPaths: string[];
}

export interface DesktopLocalFilePermissionsInput {
  path: string;
  unixMode?: number | null;
  recursive?: boolean;
  readOnly?: boolean | null;
  sudo?: boolean;
}

export interface DesktopLocalFilePermissionsResult {
  path: string;
  updatedCount: number;
  entry: DesktopLocalFileEntry;
}

export interface DesktopLocalFileIndexRoot {
  rootPath: string;
  status: string;
  watchEnabled: boolean;
  totalFiles: number;
  totalDirectories: number;
  totalSizeBytes: number;
  ignoredEntries?: number;
  lastScanStartedAt: string | null;
  lastScanCompletedAt: string | null;
  lastError: string | null;
}

export interface DesktopLocalFileIndexStatus {
  databasePath: string;
  databaseBytes: number;
  totalEntries: number;
  scanningCount: number;
  ignoreRules?: string;
  defaultIgnoreRules?: string;
  respectGitignore?: boolean;
  roots: DesktopLocalFileIndexRoot[];
}

export interface DesktopLocalFileIgnoreRulesUpdate {
  ignoreRules: string;
  respectGitignore: boolean;
  sudo?: boolean;
}

export interface DesktopLocalFileSearchQuery {
  query?: string;
  rootPath?: string;
  entryKind?: "file" | "directory" | "symlink";
  extension?: string;
  minBytes?: number;
  maxBytes?: number;
  showHidden?: boolean;
  sortBy?: "name" | "size" | "modifiedAt" | "kind";
  sortOrder?: "asc" | "desc";
  page: number;
  pageSize: number;
  sudo?: boolean;
}

export interface DesktopLocalFileSearchResult {
  query: string;
  rootPath: string | null;
  items: DesktopLocalFileEntry[];
  total: number;
  page: number;
  pageSize: number;
}

export interface DesktopLocalFileContent {
  path: string;
  name: string;
  extension: string;
  language: string;
  sizeBytes: number;
  truncated: boolean;
  isBinary: boolean;
  editable: boolean;
  writable: boolean;
  canSudoWrite: boolean;
  modeOctal: string;
  ownerName: string;
  groupName: string;
  modifiedAt: string;
  sha256: string | null;
  content: string;
}

export interface DesktopWriteLocalFileContentInput {
  path: string;
  content: string;
  expectedSha256?: string | null;
  sudo?: boolean;
}

export interface DesktopWriteLocalFileContentResult {
  path: string;
  sizeBytes: number;
  modifiedAt: string;
  sha256: string;
  entry: DesktopLocalFileEntry;
}

export type DesktopLocalFileMediaKind = "audio" | "image" | "video";

export interface DesktopLocalFileMediaTicket {
  url: string;
  mediaKind: DesktopLocalFileMediaKind;
  contentType: string;
  sizeBytes: number;
  name: string;
  expiresAt: string;
}

export type DesktopLocalArchiveFormat = "zip" | "tar" | "tar.gz";

export interface DesktopLocalArchiveEntry {
  path: string;
  kind: "file" | "directory";
  sizeBytes: number;
  compressedBytes: number;
  updatedAt: string | null;
}

export interface DesktopLocalArchiveEntries {
  archivePath: string;
  format: DesktopLocalArchiveFormat;
  totalEntries: number;
  totalUncompressedBytes: number;
  /** True when only the first preview entries are returned. */
  truncated: boolean;
  items: DesktopLocalArchiveEntry[];
}

export interface DesktopLocalCompressInput {
  sourcePaths: string[];
  targetPath: string;
  format: DesktopLocalArchiveFormat;
  overwrite?: boolean;
}

export type DesktopLocalArchiveConflictPolicy = "skip" | "overwrite" | "rename";

export interface DesktopLocalExtractInput {
  archivePath: string;
  targetDirectory: string;
  conflictPolicy?: DesktopLocalArchiveConflictPolicy;
}

export interface DesktopLocalArchiveJob {
  id: string;
  operation: "compress" | "extract";
  status: "running" | "completed" | "failed" | "cancelled";
  targetPath: string;
  processedEntries: number;
  totalEntries: number;
  processedBytes: number;
  totalBytes: number;
  error: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface DesktopLocalUploadSessionInput {
  directoryPath: string;
  /** File name or nested relative path such as "folder/sub/app.bin"; never contains "..". */
  relativePath: string;
  totalBytes: number;
  chunkSizeBytes?: number;
  overwrite?: boolean;
}

export interface DesktopLocalUploadSession {
  sessionId: string;
  targetPath: string;
  totalBytes: number;
  chunkSizeBytes: number;
  totalParts: number;
  uploadedParts: number[];
  expiresAt: string;
}

export interface DesktopLocalUploadPartResult {
  sessionId: string;
  partNumber: number;
  uploadedParts: number[];
}

export interface DesktopLocalUploadCompleteResult {
  targetPath: string;
  sizeBytes: number;
}

export interface DesktopLocalUploadAbortResult {
  aborted: boolean;
}

export interface DesktopLocalDownloadTicket {
  ticket: string;
  /** Absolute URL resolved against the Shell origin. */
  downloadUrl: string;
  fileName: string;
  /** True when directories or multiple paths are streamed as one ZIP. */
  isArchiveStream: boolean;
  expiresAt: string;
}

export interface DesktopLocalDeleteJob {
  id: string;
  status: "queued" | "running" | "succeeded" | "failed";
  permanent: boolean;
  total: number;
  deletedCount: number;
  restoredCount?: number;
  purgeMode?: "selected" | "all";
  failedCount: number;
  error: string | null;
  createdAt: string;
  completedAt: string | null;
}

export interface DesktopLocalTrashItem {
  id: string;
  originalPath: string;
  deletedAt: string;
  isDirectory: boolean;
}

export interface DesktopLocalTrashPolicy {
  enabled: boolean;
  retentionDays: number;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  revision: string;
  updatedAtUtc: string;
  nextRunAt?: string | null;
  lastStatus?: string | null;
  lastSucceededAt?: string | null;
  synced?: boolean;
}

export interface DesktopLocalTrashPolicyUpdate {
  enabled: boolean;
  retentionDays: number;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  revision?: string | null;
}

export interface DesktopStorageMaintenancePolicy {
  sessionCleanupEnabled: boolean;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  revision: string;
  updatedAtUtc: string;
  nextRunAt?: string | null;
  lastStatus?: string | null;
  lastSucceededAt?: string | null;
  synced?: boolean;
}

export interface DesktopStorageMaintenancePolicyUpdate {
  sessionCleanupEnabled: boolean;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  revision?: string | null;
}

export interface DesktopStorageAdmin {
  maintenancePolicy(): Promise<DesktopStorageMaintenancePolicy>;
  updateMaintenancePolicy(
    input: DesktopStorageMaintenancePolicyUpdate,
  ): Promise<DesktopStorageMaintenancePolicy>;
  cacheStatus(): Promise<DesktopStorageCacheStatus>;
  clearCache(): Promise<DesktopStorageCacheClearResult>;
  providers(query: DesktopStoragePageQuery): Promise<DesktopStoragePage<DesktopStorageProvider>>;
  providerSecretRecords(): Promise<string[]>;
  createProvider(input: DesktopStorageProviderCreate): Promise<DesktopStorageProvider>;
  updateProvider(id: string, input: DesktopStorageProviderUpdate): Promise<DesktopStorageProvider>;
  deleteProvider(id: string, version: string): Promise<void>;
  testProvider(id: string): Promise<DesktopStorageProviderTestResult>;
  profiles(): Promise<DesktopStorageProfile[]>;
  buckets(query: DesktopStoragePageQuery): Promise<DesktopStoragePage<DesktopStorageBucket>>;
  createBucket(input: DesktopStorageBucketCreate): Promise<DesktopStorageBucket>;
  updateBucket(id: string, input: DesktopStorageBucketUpdate): Promise<DesktopStorageBucket>;
  deleteBucket(id: string, version: string): Promise<void>;
  bucketAccountOptions(): Promise<DesktopStorageAccountOption[]>;
  bucketPermissions(bucketId: string): Promise<DesktopStorageBucketPermissions>;
  updateBucketPermissions(
    bucketId: string,
    input: DesktopStorageBucketPermissionsUpdate,
  ): Promise<DesktopStorageBucketPermissionsResult>;
  transferLocalToBucket(
    input: DesktopLocalToBucketTransferInput,
  ): Promise<DesktopStorageTransferJob>;
  transferBucketToLocal(
    input: DesktopBucketToLocalTransferInput,
  ): Promise<DesktopStorageTransferJob>;
  transferJobStatus(jobId: string): Promise<DesktopStorageTransferJob>;
  cancelTransferJob(jobId: string): Promise<DesktopStorageTransferJob>;
  localPlaces(sudo?: boolean): Promise<DesktopLocalFilePlaces>;
  localEntries(query: DesktopLocalFileListQuery): Promise<DesktopLocalFileList>;
  localTree(
    path: string,
    showHidden?: boolean,
    sudo?: boolean,
  ): Promise<DesktopLocalFileTreeNode[]>;
  localProperties(path: string, sudo?: boolean): Promise<DesktopLocalFileProperties>;
  localSearch(query: DesktopLocalFileSearchQuery): Promise<DesktopLocalFileSearchResult>;
  localCalculateSize(path: string, sudo?: boolean): Promise<DesktopLocalFileSize>;
  localCreateDirectory(
    parentPath: string,
    name: string,
    sudo?: boolean,
  ): Promise<DesktopLocalFileEntry>;
  localCopy(input: DesktopLocalFileTransferInput): Promise<DesktopLocalFileTransferResult>;
  localMove(input: DesktopLocalFileTransferInput): Promise<DesktopLocalFileTransferResult>;
  localRename(path: string, newName: string, sudo?: boolean): Promise<DesktopLocalFileEntry>;
  localStartDelete(
    paths: string[],
    permanent: boolean,
    sudo: boolean,
  ): Promise<DesktopLocalDeleteJob>;
  localDeleteStatus(jobId: string): Promise<DesktopLocalDeleteJob>;
  localTrashList(
    page: number,
    pageSize: number,
  ): Promise<{ items: DesktopLocalTrashItem[]; total: number; snapshot?: string }>;
  localTrashPolicy(): Promise<DesktopLocalTrashPolicy>;
  updateLocalTrashPolicy(input: DesktopLocalTrashPolicyUpdate): Promise<DesktopLocalTrashPolicy>;
  localStartPurge(
    selection: { ids: string[] } | { snapshot: string },
  ): Promise<DesktopLocalDeleteJob>;
  localStartRestore(
    selection: { ids: string[] } | { snapshot: string },
  ): Promise<DesktopLocalDeleteJob>;
  localSetPermissions(
    input: DesktopLocalFilePermissionsInput,
  ): Promise<DesktopLocalFilePermissionsResult>;
  localReadContent(path: string, sudo?: boolean): Promise<DesktopLocalFileContent>;
  localWriteContent(
    input: DesktopWriteLocalFileContentInput,
  ): Promise<DesktopWriteLocalFileContentResult>;
  localCreateMediaTicket(path: string, sudo?: boolean): Promise<DesktopLocalFileMediaTicket>;
  localIndexStatus(sudo?: boolean): Promise<DesktopLocalFileIndexStatus>;
  localUpdateIndexIgnoreRules(
    input: DesktopLocalFileIgnoreRulesUpdate,
  ): Promise<DesktopLocalFileIndexStatus>;
  localScanIndex(
    rootPath: string,
    watchEnabled?: boolean,
    sudo?: boolean,
  ): Promise<DesktopLocalFileIndexRoot>;
  localRemoveIndexRoot(rootPath: string, sudo?: boolean): Promise<{ removed: boolean }>;
  localArchiveEntries(path: string): Promise<DesktopLocalArchiveEntries>;
  localCompress(input: DesktopLocalCompressInput): Promise<DesktopLocalArchiveJob>;
  localExtract(input: DesktopLocalExtractInput): Promise<DesktopLocalArchiveJob>;
  localArchiveJob(jobId: string): Promise<DesktopLocalArchiveJob>;
  localCancelArchiveJob(jobId: string): Promise<DesktopLocalArchiveJob>;
  localCreateUploadSession(
    input: DesktopLocalUploadSessionInput,
  ): Promise<DesktopLocalUploadSession>;
  localGetUploadSession(sessionId: string): Promise<DesktopLocalUploadSession>;
  localUploadPart(
    sessionId: string,
    partNumber: number,
    chunk: Uint8Array,
  ): Promise<DesktopLocalUploadPartResult>;
  localCompleteUploadSession(sessionId: string): Promise<DesktopLocalUploadCompleteResult>;
  localAbortUploadSession(sessionId: string): Promise<DesktopLocalUploadAbortResult>;
  localDownload(paths: string[]): Promise<void>;
  localCreateDownloadTicket(paths: string[]): Promise<DesktopLocalDownloadTicket>;
}

export type DesktopStorageAdminMethod = `storageAdmin.${keyof DesktopStorageAdmin}`;
