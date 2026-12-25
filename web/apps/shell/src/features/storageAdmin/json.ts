import { isEntityId } from "@desktop/contracts";
import type {
  DesktopBucketAccessLevel,
  DesktopStorageAccountOption,
  DesktopStorageBucket,
  DesktopStorageBucketDefaultAccess,
  DesktopStorageBucketPermissions,
  DesktopStorageBucketPermissionsResult,
  DesktopStorageCacheClearResult,
  DesktopStorageCacheStatus,
  DesktopStoragePage,
  DesktopStorageProfile,
  DesktopStorageProvider,
  DesktopStorageProviderTestResult,
  DesktopStorageTransferJob,
} from "@desktop/contracts";

const invalid = (field: string) => new Error(`存储管理响应字段 ${field} 格式错误`);
function record(value: unknown, field = "response"): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid(field);
  return value as Record<string, unknown>;
}
function string(source: Record<string, unknown>, key: string): string {
  if (typeof source[key] !== "string") throw invalid(key);
  return source[key];
}
function nullableString(source: Record<string, unknown>, key: string): string | null {
  const value = source[key];
  if (value === null || value === undefined) return null;
  if (typeof value !== "string") throw invalid(key);
  return value;
}
function boolean(source: Record<string, unknown>, key: string): boolean {
  if (typeof source[key] !== "boolean") throw invalid(key);
  return source[key];
}
function integer(source: Record<string, unknown>, key: string): number {
  if (!Number.isSafeInteger(source[key]) || (source[key] as number) < 0) throw invalid(key);
  return source[key] as number;
}
function timestamp(source: Record<string, unknown>, key: string): string {
  const value = string(source, key);
  if (!Number.isFinite(Date.parse(value))) throw invalid(key);
  return value;
}
function guid(source: Record<string, unknown>, key: string): string {
  const value = string(source, key);
  if (!isEntityId(value)) throw invalid(key);
  return value;
}
function array(value: unknown, field: string): unknown[] {
  if (!Array.isArray(value)) throw invalid(field);
  return value;
}

function parsePage<T>(value: unknown, item: (value: unknown) => T): DesktopStoragePage<T> {
  const source = record(value);
  return {
    items: array(source.items, "items").map(item),
    total: integer(source, "total"),
    page: integer(source, "page"),
    pageSize: integer(source, "pageSize"),
  };
}

function parseBucket(value: unknown): DesktopStorageBucket {
  const source = record(value, "bucket");
  const defaultAccess = string(source, "defaultAccess") as DesktopStorageBucketDefaultAccess;
  if (defaultAccess !== "private" && defaultAccess !== "all-users-read")
    throw invalid("defaultAccess");
  return {
    id: guid(source, "id"),
    key: string(source, "key"),
    name: string(source, "name"),
    description: nullableString(source, "description"),
    profileName: string(source, "profileName"),
    provider: nullableString(source, "provider"),
    maxFileBytes: string(source, "maxFileBytes"),
    defaultGrantSeconds: integer(source, "defaultGrantSeconds"),
    maximumGrantSeconds: integer(source, "maximumGrantSeconds"),
    defaultAccess,
    allowBackupTarget: boolean(source, "allowBackupTarget"),
    permissionCount: integer(source, "permissionCount"),
    enabled: boolean(source, "enabled"),
    createdAt: timestamp(source, "createdAt"),
    updatedAt: timestamp(source, "updatedAt"),
    version: string(source, "version"),
  };
}

export const parseStorageBuckets = (value: unknown) => parsePage(value, parseBucket);
export const parseStorageBucket = parseBucket;

export function parseStorageProfiles(value: unknown): DesktopStorageProfile[] {
  return array(value, "profiles").map((item) => {
    const source = record(item);
    return { name: string(source, "name"), provider: string(source, "provider") };
  });
}

function parseProvider(value: unknown): DesktopStorageProvider {
  const source = record(value, "provider");
  const kind = string(source, "kind");
  if (!["alibaba-oss", "cloudflare-r2", "local", "s3-compatible", "tencent-cos"].includes(kind))
    throw invalid("kind");
  const accessMode = string(source, "accessMode");
  if (!["private", "public-read", "public-read-write"].includes(accessMode))
    throw invalid("accessMode");
  return {
    id: guid(source, "id"),
    key: string(source, "key"),
    name: string(source, "name"),
    kind: kind as DesktopStorageProvider["kind"],
    endpoint: nullableString(source, "endpoint"),
    region: nullableString(source, "region"),
    bucket: nullableString(source, "bucket"),
    rootPath: nullableString(source, "rootPath"),
    forcePathStyle: boolean(source, "forcePathStyle"),
    accessMode: accessMode as DesktopStorageProvider["accessMode"],
    secretReference: nullableString(source, "secretReference"),
    credentialsConfigured: boolean(source, "credentialsConfigured"),
    enabled: boolean(source, "enabled"),
    createdAt: timestamp(source, "createdAt"),
    updatedAt: timestamp(source, "updatedAt"),
    version: string(source, "version"),
  };
}

export const parseStorageProviders = (value: unknown) => parsePage(value, parseProvider);
export const parseStorageProvider = parseProvider;

export function parseStorageProviderTest(value: unknown): DesktopStorageProviderTestResult {
  const source = record(value);
  return { succeeded: boolean(source, "succeeded"), testedAt: timestamp(source, "testedAt") };
}

export function parseStorageAccountOptions(value: unknown): DesktopStorageAccountOption[] {
  const source = record(value);
  return array(source.items, "items").map((item) => {
    const row = record(item, "account");
    return {
      accountId: guid(row, "accountId"),
      username: string(row, "username"),
      displayName: string(row, "displayName"),
    };
  });
}

export function parseStorageBucketPermissions(value: unknown): DesktopStorageBucketPermissions {
  const source = record(value);
  const defaultAccess = string(source, "defaultAccess") as DesktopStorageBucketDefaultAccess;
  if (defaultAccess !== "private" && defaultAccess !== "all-users-read")
    throw invalid("defaultAccess");
  return {
    bucketId: guid(source, "bucketId"),
    bucketKey: string(source, "bucketKey"),
    bucketName: string(source, "bucketName"),
    defaultAccess,
    version: string(source, "version"),
    rules: array(source.rules, "rules").map((item) => {
      const row = record(item, "rule");
      const accessLevel = string(row, "accessLevel") as DesktopBucketAccessLevel;
      if (!["none", "read", "write", "read-write"].includes(accessLevel))
        throw invalid("accessLevel");
      return {
        accountId: guid(row, "accountId"),
        username: string(row, "username"),
        displayName: string(row, "displayName"),
        accessLevel,
        allowDelete: boolean(row, "allowDelete"),
        updatedAt: timestamp(row, "updatedAt"),
      };
    }),
  };
}

export function parseStorageBucketPermissionsResult(
  value: unknown,
): DesktopStorageBucketPermissionsResult {
  const source = record(value);
  const defaultAccess = string(source, "defaultAccess") as DesktopStorageBucketDefaultAccess;
  if (defaultAccess !== "private" && defaultAccess !== "all-users-read")
    throw invalid("defaultAccess");
  return {
    bucketId: guid(source, "bucketId"),
    defaultAccess,
    version: string(source, "version"),
    ruleCount: integer(source, "ruleCount"),
  };
}

export function parseStorageCacheStatus(value: unknown): DesktopStorageCacheStatus {
  const source = record(value);
  return {
    enabled: boolean(source, "enabled"),
    blobCount: integer(source, "blobCount"),
    blobBytes: string(source, "blobBytes"),
    maxTotalBytes: string(source, "maxTotalBytes"),
    maxSingleFileBytes: string(source, "maxSingleFileBytes"),
    hitCount: integer(source, "hitCount"),
    missCount: integer(source, "missCount"),
  };
}

export function parseStorageCacheClearResult(value: unknown): DesktopStorageCacheClearResult {
  const source = record(value);
  return {
    removedCount: integer(source, "removedCount"),
    freedBytes: string(source, "freedBytes"),
  };
}

export function parseStorageTransferJob(value: unknown): DesktopStorageTransferJob {
  const source = record(value);
  const direction = string(source, "direction");
  if (direction !== "local-to-bucket" && direction !== "bucket-to-local")
    throw invalid("direction");
  const status = string(source, "status");
  if (!["queued", "running", "completed", "failed", "cancelled"].includes(status))
    throw invalid("status");
  return {
    jobId: string(source, "jobId"),
    direction,
    bucketKey: string(source, "bucketKey"),
    status: status as DesktopStorageTransferJob["status"],
    totalFiles: integer(source, "totalFiles"),
    completedFiles: integer(source, "completedFiles"),
    totalBytes: integer(source, "totalBytes"),
    transferredBytes: integer(source, "transferredBytes"),
    currentItem: nullableString(source, "currentItem"),
    errorMessage: nullableString(source, "errorMessage"),
    createdAtUtc: timestamp(source, "createdAtUtc"),
    completedAtUtc:
      source.completedAtUtc === null || source.completedAtUtc === undefined
        ? null
        : timestamp(source, "completedAtUtc"),
  };
}

export {
  parseLocalArchiveEntries,
  parseLocalArchiveJob,
  parseLocalDownloadTicket,
  parseLocalUploadAbortResult,
  parseLocalUploadCompleteResult,
  parseLocalUploadPartResult,
  parseLocalUploadSession,
} from "./localFiles";
