import { isEntityId } from "@desktop/contracts";
import type {
  DesktopBucketAccessLevel,
  DesktopBucketToLocalTransferInput,
  DesktopLocalArchiveFormat,
  DesktopLocalCompressInput,
  DesktopLocalExtractInput,
  DesktopLocalFileListQuery,
  DesktopLocalFilePermissionsInput,
  DesktopLocalFileSearchQuery,
  DesktopLocalFileTransferInput,
  DesktopLocalToBucketTransferInput,
  DesktopLocalUploadSessionInput,
  DesktopStorageAdmin,
  DesktopStorageAdminMethod,
  DesktopStorageBucketCreate,
  DesktopStorageBucketDefaultAccess,
  DesktopStorageBucketPermissionsUpdate,
  DesktopStorageBucketUpdate,
  DesktopStoragePageQuery,
  DesktopStorageProviderCreate,
  DesktopStorageProviderKind,
  DesktopStorageProviderUpdate,
  DesktopWriteLocalFileContentInput,
} from "@desktop/contracts";

const versionPattern = /^[1-9][0-9]{0,18}$/;
const maximumVersion = "9223372036854775807";
/** Matches the 8 MiB server-side chunk ceiling (the gateway allows 9 MiB per PUT). */
const maxUploadChunkBytes = 8 * 1024 * 1024;
const archiveFormats = new Set<DesktopLocalArchiveFormat>(["zip", "tar", "tar.gz"]);
const defaultAccessModes = new Set<DesktopStorageBucketDefaultAccess>([
  "private",
  "all-users-read",
]);
const bucketAccessLevels = new Set<DesktopBucketAccessLevel>([
  "none",
  "read",
  "write",
  "read-write",
]);

/** Opaque server-issued identifier such as archive job and upload session ids. */
function token(value: unknown): string {
  if (typeof value !== "string" || !/^[A-Za-z0-9_-]{1,128}$/.test(value)) throw invalid();
  return value;
}
function pathList(value: unknown, max = 200): string[] {
  if (!Array.isArray(value) || value.length < 1 || value.length > max) throw invalid();
  return value.map((item) => string(item, 2048) as string);
}
function uploadRelativePath(value: unknown): string {
  const result = string(value, 1024) as string;
  if (
    /[\0\r\n\\]/.test(result) ||
    result.startsWith("/") ||
    result.split("/").some((part) => !part || part === "." || part === "..")
  )
    throw invalid();
  return result;
}

function invalid(): Error {
  return Object.assign(new Error("存储管理请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}
function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}
function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}
function string(value: unknown, maximum = 300, nullable = false): string | null {
  if (nullable && value === null) return null;
  if (typeof value !== "string" || !value.trim() || value.length > maximum) throw invalid();
  return value.trim();
}
function optionalString(value: unknown, maximum = 300): string | undefined {
  return value === undefined ? undefined : (string(value, maximum) as string);
}
function optionalNullableText(value: unknown, maximum: number): string | null | undefined {
  if (value === undefined) return undefined;
  if (value === null || value === "") return null;
  return string(value, maximum);
}
function guid(value: unknown): string {
  const result = string(value, 36) as string;
  if (!isEntityId(result)) throw invalid();
  return result;
}
function optionalGuid(value: unknown): string | null | undefined {
  return value === undefined || value === null || value === "" ? null : guid(value);
}
function version(value: unknown): string {
  const result = string(value, 19) as string;
  if (
    !versionPattern.test(result) ||
    (result.length === maximumVersion.length && result > maximumVersion)
  )
    throw invalid();
  return result;
}
function boolean(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalid();
  return value;
}
function integer(value: unknown, minimum: number, maximum: number): number {
  if (!Number.isSafeInteger(value) || (value as number) < minimum || (value as number) > maximum)
    throw invalid();
  return value as number;
}
function byteString(value: unknown): string {
  const result = string(value, 19) as string;
  if (
    !/^[1-9][0-9]{0,18}$/.test(result) ||
    (result.length === maximumVersion.length && result > maximumVersion)
  )
    throw invalid();
  return result;
}
function page(value: unknown): DesktopStoragePageQuery {
  const source = record(value);
  exact(source, ["page", "pageSize", "search"]);
  return {
    page: integer(source.page, 1, 1_000_000),
    pageSize: integer(source.pageSize, 1, 100),
    ...(source.search === undefined ? {} : { search: optionalString(source.search, 200) }),
  };
}

function bucketCreate(value: unknown): DesktopStorageBucketCreate {
  const source = record(value);
  exact(source, [
    "allowBackupTarget",
    "defaultAccess",
    "defaultGrantSeconds",
    "description",
    "enabled",
    "key",
    "maxFileBytes",
    "maximumGrantSeconds",
    "name",
    "profileName",
  ]);
  const defaultAccess = string(source.defaultAccess, 40) as DesktopStorageBucketDefaultAccess;
  if (!defaultAccessModes.has(defaultAccess)) throw invalid();
  return {
    key: string(source.key, 80) as string,
    name: string(source.name, 120) as string,
    ...(source.description === undefined
      ? {}
      : { description: optionalNullableText(source.description, 300) ?? null }),
    profileName: string(source.profileName, 100) as string,
    maxFileBytes: byteString(source.maxFileBytes),
    defaultGrantSeconds: integer(source.defaultGrantSeconds, 1, 86_400),
    maximumGrantSeconds: integer(source.maximumGrantSeconds, 1, 86_400),
    defaultAccess,
    allowBackupTarget: boolean(source.allowBackupTarget),
    enabled: boolean(source.enabled),
  };
}

function bucketUpdate(value: unknown): DesktopStorageBucketUpdate {
  const source = record(value);
  exact(source, [
    "allowBackupTarget",
    "defaultAccess",
    "defaultGrantSeconds",
    "description",
    "enabled",
    "maxFileBytes",
    "maximumGrantSeconds",
    "name",
    "profileName",
    "version",
  ]);
  const defaultAccess = string(source.defaultAccess, 40) as DesktopStorageBucketDefaultAccess;
  if (!defaultAccessModes.has(defaultAccess)) throw invalid();
  return {
    name: string(source.name, 120) as string,
    ...(source.description === undefined
      ? {}
      : { description: optionalNullableText(source.description, 300) ?? null }),
    profileName: string(source.profileName, 100) as string,
    maxFileBytes: byteString(source.maxFileBytes),
    defaultGrantSeconds: integer(source.defaultGrantSeconds, 1, 86_400),
    maximumGrantSeconds: integer(source.maximumGrantSeconds, 1, 86_400),
    defaultAccess,
    allowBackupTarget: boolean(source.allowBackupTarget),
    enabled: boolean(source.enabled),
    version: version(source.version),
  };
}

function bucketPermissionsUpdate(value: unknown): DesktopStorageBucketPermissionsUpdate {
  const source = record(value);
  exact(source, ["defaultAccess", "version", "rules"]);
  const defaultAccess = string(source.defaultAccess, 40) as DesktopStorageBucketDefaultAccess;
  if (!defaultAccessModes.has(defaultAccess)) throw invalid();
  if (!Array.isArray(source.rules) || source.rules.length > 500) throw invalid();
  const rules = source.rules.map((item) => {
    const row = record(item);
    exact(row, ["accountId", "accessLevel", "allowDelete"]);
    const accessLevel = string(row.accessLevel, 20) as DesktopBucketAccessLevel;
    if (!bucketAccessLevels.has(accessLevel)) throw invalid();
    return {
      accountId: guid(row.accountId),
      accessLevel,
      allowDelete: boolean(row.allowDelete),
    };
  });
  return {
    defaultAccess,
    version: version(source.version),
    rules,
  };
}

const providerKinds = new Set<DesktopStorageProviderKind>([
  "alibaba-oss",
  "cloudflare-r2",
  "local",
  "s3-compatible",
  "tencent-cos",
]);
const providerAccessModes = new Set(["private", "public-read", "public-read-write"] as const);
function nullableText(value: unknown, maximum: number): null | string {
  return value === null ? null : (string(value, maximum) as string);
}
const secretRecordPathPattern =
  /^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u;
function secretRecordPath(value: unknown): string | null {
  if (value === null || value === "") return null;
  if (
    typeof value !== "string" ||
    value.length > 512 ||
    !secretRecordPathPattern.test(value) ||
    value.split("/").some((segment) => !segment || segment === "." || segment === "..")
  )
    throw invalid();
  return value;
}
function providerCreate(value: unknown): DesktopStorageProviderCreate {
  const source = record(value);
  exact(source, [
    "accessMode",
    "bucket",
    "enabled",
    "endpoint",
    "forcePathStyle",
    "key",
    "kind",
    "name",
    "region",
    "rootPath",
    "secretReference",
  ]);
  const kind = string(source.kind, 40) as DesktopStorageProviderKind;
  const accessMode = string(source.accessMode, 40) as DesktopStorageProviderCreate["accessMode"];
  if (!providerKinds.has(kind) || !providerAccessModes.has(accessMode)) throw invalid();
  return {
    key: string(source.key, 100) as string,
    name: string(source.name, 120) as string,
    kind,
    endpoint: nullableText(source.endpoint, 500),
    region: nullableText(source.region, 100),
    bucket: nullableText(source.bucket, 100),
    rootPath: nullableText(source.rootPath, 500),
    forcePathStyle: boolean(source.forcePathStyle),
    accessMode,
    secretReference: secretRecordPath(source.secretReference),
    enabled: boolean(source.enabled),
  };
}
function providerUpdate(value: unknown): DesktopStorageProviderUpdate {
  const source = record(value);
  exact(source, [
    "accessMode",
    "bucket",
    "enabled",
    "endpoint",
    "forcePathStyle",
    "kind",
    "name",
    "region",
    "rootPath",
    "secretReference",
    "version",
  ]);
  const { version: currentVersion, ...createSource } = source;
  const parsed = providerCreate({ ...createSource, key: "update" });
  return {
    accessMode: parsed.accessMode,
    bucket: parsed.bucket,
    enabled: parsed.enabled,
    endpoint: parsed.endpoint,
    forcePathStyle: parsed.forcePathStyle,
    kind: parsed.kind,
    name: parsed.name,
    region: parsed.region,
    rootPath: parsed.rootPath,
    secretReference: parsed.secretReference,
    version: version(currentVersion),
  };
}

export async function dispatchStorageAdmin(
  method: DesktopStorageAdminMethod,
  raw: unknown,
  capability?: DesktopStorageAdmin,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明存储管理能力"), { code: "FORBIDDEN", status: 403 });
  const params = record(raw);
  const noArgs = () => exact(params, []);
  const id = () => {
    exact(params, ["id"]);
    return guid(params.id);
  };
  const idVersion = () => {
    exact(params, ["id", "version"]);
    return [guid(params.id), version(params.version)] as const;
  };
  switch (method) {
    case "storageAdmin.cacheStatus":
      noArgs();
      return capability.cacheStatus();
    case "storageAdmin.clearCache":
      noArgs();
      return capability.clearCache();
    case "storageAdmin.providers":
      exact(params, ["query"]);
      return capability.providers(page(params.query));
    case "storageAdmin.providerSecretRecords":
      noArgs();
      return capability.providerSecretRecords();
    case "storageAdmin.createProvider":
      exact(params, ["input"]);
      return capability.createProvider(providerCreate(params.input));
    case "storageAdmin.updateProvider":
      exact(params, ["id", "input"]);
      return capability.updateProvider(guid(params.id), providerUpdate(params.input));
    case "storageAdmin.deleteProvider": {
      const [target, current] = idVersion();
      return capability.deleteProvider(target, current);
    }
    case "storageAdmin.testProvider":
      return capability.testProvider(id());
    case "storageAdmin.profiles":
      noArgs();
      return capability.profiles();
    case "storageAdmin.buckets":
      exact(params, ["query"]);
      return capability.buckets(page(params.query));
    case "storageAdmin.createBucket":
      exact(params, ["input"]);
      return capability.createBucket(bucketCreate(params.input));
    case "storageAdmin.updateBucket":
      exact(params, ["id", "input"]);
      return capability.updateBucket(guid(params.id), bucketUpdate(params.input));
    case "storageAdmin.deleteBucket": {
      const [target, current] = idVersion();
      return capability.deleteBucket(target, current);
    }
    case "storageAdmin.bucketAccountOptions":
      noArgs();
      return capability.bucketAccountOptions();
    case "storageAdmin.bucketPermissions":
      exact(params, ["bucketId"]);
      return capability.bucketPermissions(guid(params.bucketId));
    case "storageAdmin.updateBucketPermissions":
      exact(params, ["bucketId", "input"]);
      return capability.updateBucketPermissions(
        guid(params.bucketId),
        bucketPermissionsUpdate(params.input),
      );
    case "storageAdmin.transferLocalToBucket": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["localPaths", "targetBucketKey", "targetParentId", "moveSource", "sudo"]);
      const input: DesktopLocalToBucketTransferInput = {
        localPaths: pathList(source.localPaths, 200),
        targetBucketKey: string(source.targetBucketKey, 80) as string,
      };
      if (source.targetParentId !== undefined)
        input.targetParentId = optionalGuid(source.targetParentId) ?? null;
      if (source.moveSource !== undefined) input.moveSource = boolean(source.moveSource);
      if (source.sudo !== undefined) input.sudo = boolean(source.sudo);
      return capability.transferLocalToBucket(input);
    }
    case "storageAdmin.transferBucketToLocal": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["sourceBucketKey", "entryIds", "targetLocalDirectory", "moveSource", "sudo"]);
      if (
        !Array.isArray(source.entryIds) ||
        source.entryIds.length < 1 ||
        source.entryIds.length > 200
      )
        throw invalid();
      const input: DesktopBucketToLocalTransferInput = {
        sourceBucketKey: string(source.sourceBucketKey, 80) as string,
        entryIds: source.entryIds.map((item) => guid(item)),
        targetLocalDirectory: string(source.targetLocalDirectory, 4096) as string,
      };
      if (source.moveSource !== undefined) input.moveSource = boolean(source.moveSource);
      if (source.sudo !== undefined) input.sudo = boolean(source.sudo);
      return capability.transferBucketToLocal(input);
    }
    case "storageAdmin.transferJobStatus":
      exact(params, ["jobId"]);
      return capability.transferJobStatus(token(params.jobId));
    case "storageAdmin.cancelTransferJob":
      exact(params, ["jobId"]);
      return capability.cancelTransferJob(token(params.jobId));
    case "storageAdmin.localPlaces":
      exact(params, ["sudo"]);
      return params.sudo === undefined
        ? capability.localPlaces()
        : capability.localPlaces(boolean(params.sudo));
    case "storageAdmin.localEntries": {
      exact(params, ["query"]);
      const source = record(params.query);
      exact(source, [
        "path",
        "showHidden",
        "search",
        "sortBy",
        "sortOrder",
        "page",
        "pageSize",
        "sudo",
      ]);
      const query: DesktopLocalFileListQuery = {
        page: integer(source.page, 1, 1_000_000),
        pageSize: integer(source.pageSize, 1, 200),
      };
      if (source.path !== undefined) query.path = optionalString(source.path, 2048);
      if (source.showHidden !== undefined) query.showHidden = boolean(source.showHidden);
      if (source.search !== undefined && source.search !== "") {
        if (typeof source.search !== "string" || source.search.length > 256) throw invalid();
        query.search = source.search;
      }
      if (source.sortBy !== undefined) {
        if (!["name", "size", "modifiedAt", "kind"].includes(String(source.sortBy)))
          throw invalid();
        query.sortBy = source.sortBy as DesktopLocalFileListQuery["sortBy"];
      }
      if (source.sortOrder !== undefined) {
        if (source.sortOrder !== "asc" && source.sortOrder !== "desc") throw invalid();
        query.sortOrder = source.sortOrder;
      }
      if (source.sudo !== undefined) query.sudo = boolean(source.sudo);
      return capability.localEntries(query);
    }
    case "storageAdmin.localTree": {
      exact(params, ["path", "showHidden", "sudo"]);
      const path = string(params.path, 2048) as string;
      const showHidden = params.showHidden === undefined ? undefined : boolean(params.showHidden);
      const sudo = params.sudo === undefined ? undefined : boolean(params.sudo);
      return sudo !== undefined
        ? capability.localTree(path, showHidden, sudo)
        : showHidden !== undefined
          ? capability.localTree(path, showHidden)
          : capability.localTree(path);
    }
    case "storageAdmin.localProperties": {
      exact(params, ["path", "sudo"]);
      const path = string(params.path, 2048) as string;
      return params.sudo === undefined
        ? capability.localProperties(path)
        : capability.localProperties(path, boolean(params.sudo));
    }
    case "storageAdmin.localSearch": {
      exact(params, ["query"]);
      const source = record(params.query);
      exact(source, [
        "query",
        "rootPath",
        "entryKind",
        "extension",
        "minBytes",
        "maxBytes",
        "showHidden",
        "sortBy",
        "sortOrder",
        "page",
        "pageSize",
        "sudo",
      ]);
      const query: DesktopLocalFileSearchQuery = {
        page: integer(source.page, 1, 1_000_000),
        pageSize: integer(source.pageSize, 1, 100),
      };
      if (source.query !== undefined) {
        if (typeof source.query !== "string" || source.query.length > 256) throw invalid();
        query.query = source.query;
      }
      if (source.rootPath !== undefined) query.rootPath = optionalString(source.rootPath, 2048);
      if (source.entryKind !== undefined) {
        if (!["file", "directory", "symlink"].includes(String(source.entryKind))) throw invalid();
        query.entryKind = source.entryKind as DesktopLocalFileSearchQuery["entryKind"];
      }
      if (source.extension !== undefined) query.extension = optionalString(source.extension, 64);
      if (source.minBytes !== undefined) query.minBytes = integer(source.minBytes, 0, 1e15);
      if (source.maxBytes !== undefined) query.maxBytes = integer(source.maxBytes, 0, 1e15);
      if (source.showHidden !== undefined) query.showHidden = boolean(source.showHidden);
      if (source.sortBy !== undefined) {
        if (!["name", "size", "modifiedAt", "kind"].includes(String(source.sortBy)))
          throw invalid();
        query.sortBy = source.sortBy as DesktopLocalFileSearchQuery["sortBy"];
      }
      if (source.sortOrder !== undefined) {
        if (source.sortOrder !== "asc" && source.sortOrder !== "desc") throw invalid();
        query.sortOrder = source.sortOrder;
      }
      if (source.sudo !== undefined) query.sudo = boolean(source.sudo);
      return capability.localSearch(query);
    }
    case "storageAdmin.localCalculateSize": {
      exact(params, ["path", "sudo"]);
      const path = string(params.path, 2048) as string;
      return params.sudo === undefined
        ? capability.localCalculateSize(path)
        : capability.localCalculateSize(path, boolean(params.sudo));
    }
    case "storageAdmin.localCreateDirectory": {
      exact(params, ["parentPath", "name", "sudo"]);
      const parentPath = string(params.parentPath, 2048) as string;
      const name = string(params.name, 255) as string;
      return params.sudo === undefined
        ? capability.localCreateDirectory(parentPath, name)
        : capability.localCreateDirectory(parentPath, name, boolean(params.sudo));
    }
    case "storageAdmin.localCopy":
    case "storageAdmin.localMove": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["sourcePaths", "destinationDirectory", "conflictPolicy", "sudo"]);
      if (
        !Array.isArray(source.sourcePaths) ||
        source.sourcePaths.length < 1 ||
        source.sourcePaths.length > 200
      )
        throw invalid();
      const input: DesktopLocalFileTransferInput = {
        sourcePaths: source.sourcePaths.map((item) => string(item, 2048) as string),
        destinationDirectory: string(source.destinationDirectory, 2048) as string,
      };
      if (source.conflictPolicy !== undefined) {
        if (!["fail", "overwrite", "rename"].includes(String(source.conflictPolicy)))
          throw invalid();
        input.conflictPolicy =
          source.conflictPolicy as DesktopLocalFileTransferInput["conflictPolicy"];
      }
      if (source.sudo !== undefined) input.sudo = boolean(source.sudo);
      return method === "storageAdmin.localCopy"
        ? capability.localCopy(input)
        : capability.localMove(input);
    }
    case "storageAdmin.localRename": {
      exact(params, ["path", "newName", "sudo"]);
      const path = string(params.path, 2048) as string;
      const newName = string(params.newName, 255) as string;
      return params.sudo === undefined
        ? capability.localRename(path, newName)
        : capability.localRename(path, newName, boolean(params.sudo));
    }
    case "storageAdmin.localStartDelete": {
      exact(params, ["paths", "permanent", "sudo"]);
      if (!Array.isArray(params.paths) || params.paths.length < 1 || params.paths.length > 5000)
        throw invalid();
      return capability.localStartDelete(
        params.paths.map((item) => string(item, 2048) as string),
        boolean(params.permanent),
        boolean(params.sudo),
      );
    }
    case "storageAdmin.localDeleteStatus":
      exact(params, ["jobId"]);
      return capability.localDeleteStatus(token(params.jobId));
    case "storageAdmin.localTrashList":
      exact(params, ["page", "pageSize"]);
      return capability.localTrashList(
        integer(params.page, 1, 1000000),
        integer(params.pageSize, 1, 100),
      );
    case "storageAdmin.localStartPurge":
    case "storageAdmin.localStartRestore": {
      const purge = method === "storageAdmin.localStartPurge";
      if ("snapshot" in params) {
        exact(params, ["snapshot"]);
        const selection = { snapshot: token(params.snapshot) };
        return purge
          ? capability.localStartPurge(selection)
          : capability.localStartRestore(selection);
      }
      exact(params, ["ids"]);
      if (!Array.isArray(params.ids) || params.ids.length < 1 || params.ids.length > 5000)
        throw invalid();
      const selection = { ids: params.ids.map((item) => token(item)) };
      return purge
        ? capability.localStartPurge(selection)
        : capability.localStartRestore(selection);
    }
    case "storageAdmin.localSetPermissions": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["path", "unixMode", "recursive", "readOnly", "sudo"]);
      const input: DesktopLocalFilePermissionsInput = {
        path: string(source.path, 2048) as string,
      };
      if (source.unixMode !== undefined) {
        input.unixMode = source.unixMode === null ? null : integer(source.unixMode, 0, 511);
      }
      if (source.recursive !== undefined) input.recursive = boolean(source.recursive);
      if (source.readOnly !== undefined) {
        input.readOnly = source.readOnly === null ? null : boolean(source.readOnly);
      }
      if (source.sudo !== undefined) input.sudo = boolean(source.sudo);
      return capability.localSetPermissions(input);
    }
    case "storageAdmin.localReadContent": {
      exact(params, ["path", "sudo"]);
      const path = string(params.path, 2048) as string;
      return params.sudo === undefined
        ? capability.localReadContent(path)
        : capability.localReadContent(path, boolean(params.sudo));
    }
    case "storageAdmin.localWriteContent": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["path", "content", "expectedSha256", "sudo"]);
      if (typeof source.content !== "string" || source.content.length > 5 * 1024 * 1024)
        throw invalid();
      const input: DesktopWriteLocalFileContentInput = {
        path: string(source.path, 2048) as string,
        content: source.content,
      };
      if (source.expectedSha256 !== undefined) {
        if (source.expectedSha256 === null) {
          input.expectedSha256 = null;
        } else {
          if (typeof source.expectedSha256 !== "string" || source.expectedSha256.length > 128)
            throw invalid();
          input.expectedSha256 = source.expectedSha256.trim() || null;
        }
      }
      if (source.sudo !== undefined) input.sudo = boolean(source.sudo);
      return capability.localWriteContent(input);
    }
    case "storageAdmin.localCreateMediaTicket": {
      exact(params, ["path", "sudo"]);
      const path = string(params.path, 2048) as string;
      return params.sudo === undefined
        ? capability.localCreateMediaTicket(path)
        : capability.localCreateMediaTicket(path, boolean(params.sudo));
    }
    case "storageAdmin.localIndexStatus":
      exact(params, ["sudo"]);
      return params.sudo === undefined
        ? capability.localIndexStatus()
        : capability.localIndexStatus(boolean(params.sudo));
    case "storageAdmin.localUpdateIndexIgnoreRules": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["ignoreRules", "respectGitignore", "sudo"]);
      if (typeof source.ignoreRules !== "string" || source.ignoreRules.length > 65536)
        throw invalid();
      const input = {
        ignoreRules: source.ignoreRules,
        respectGitignore: boolean(source.respectGitignore),
        ...(source.sudo === undefined ? {} : { sudo: boolean(source.sudo) }),
      };
      return capability.localUpdateIndexIgnoreRules(input);
    }
    case "storageAdmin.localScanIndex": {
      exact(params, ["rootPath", "watchEnabled", "sudo"]);
      const rootPath = string(params.rootPath, 2048) as string;
      const watchEnabled =
        params.watchEnabled === undefined ? undefined : boolean(params.watchEnabled);
      const sudo = params.sudo === undefined ? undefined : boolean(params.sudo);
      return sudo !== undefined
        ? capability.localScanIndex(rootPath, watchEnabled, sudo)
        : watchEnabled !== undefined
          ? capability.localScanIndex(rootPath, watchEnabled)
          : capability.localScanIndex(rootPath);
    }
    case "storageAdmin.localRemoveIndexRoot": {
      exact(params, ["rootPath", "sudo"]);
      const rootPath = string(params.rootPath, 2048) as string;
      return params.sudo === undefined
        ? capability.localRemoveIndexRoot(rootPath)
        : capability.localRemoveIndexRoot(rootPath, boolean(params.sudo));
    }
    case "storageAdmin.localArchiveEntries":
      exact(params, ["path"]);
      return capability.localArchiveEntries(string(params.path, 2048) as string);
    case "storageAdmin.localCompress": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["sourcePaths", "targetPath", "format", "overwrite"]);
      if (!archiveFormats.has(source.format as DesktopLocalArchiveFormat)) throw invalid();
      const input: DesktopLocalCompressInput = {
        sourcePaths: pathList(source.sourcePaths),
        targetPath: string(source.targetPath, 2048) as string,
        format: source.format as DesktopLocalArchiveFormat,
      };
      if (source.overwrite !== undefined) input.overwrite = boolean(source.overwrite);
      return capability.localCompress(input);
    }
    case "storageAdmin.localExtract": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["archivePath", "targetDirectory", "conflictPolicy"]);
      const input: DesktopLocalExtractInput = {
        archivePath: string(source.archivePath, 2048) as string,
        targetDirectory: string(source.targetDirectory, 2048) as string,
      };
      if (source.conflictPolicy !== undefined) {
        if (!["skip", "overwrite", "rename"].includes(String(source.conflictPolicy)))
          throw invalid();
        input.conflictPolicy = source.conflictPolicy as DesktopLocalExtractInput["conflictPolicy"];
      }
      return capability.localExtract(input);
    }
    case "storageAdmin.localArchiveJob":
      exact(params, ["jobId"]);
      return capability.localArchiveJob(token(params.jobId));
    case "storageAdmin.localCancelArchiveJob":
      exact(params, ["jobId"]);
      return capability.localCancelArchiveJob(token(params.jobId));
    case "storageAdmin.localCreateUploadSession": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, ["directoryPath", "relativePath", "totalBytes", "chunkSizeBytes", "overwrite"]);
      const input: DesktopLocalUploadSessionInput = {
        directoryPath: string(source.directoryPath, 2048) as string,
        relativePath: uploadRelativePath(source.relativePath),
        totalBytes: integer(source.totalBytes, 0, Number.MAX_SAFE_INTEGER),
      };
      if (source.chunkSizeBytes !== undefined)
        input.chunkSizeBytes = integer(source.chunkSizeBytes, 1, maxUploadChunkBytes);
      if (source.overwrite !== undefined) input.overwrite = boolean(source.overwrite);
      return capability.localCreateUploadSession(input);
    }
    case "storageAdmin.localGetUploadSession":
      exact(params, ["sessionId"]);
      return capability.localGetUploadSession(token(params.sessionId));
    case "storageAdmin.localUploadPart": {
      exact(params, ["sessionId", "partNumber", "chunk"]);
      if (
        !ArrayBuffer.isView(params.chunk) ||
        Object.prototype.toString.call(params.chunk) !== "[object Uint8Array]" ||
        (params.chunk as Uint8Array).byteLength < 1 ||
        (params.chunk as Uint8Array).byteLength > maxUploadChunkBytes
      )
        throw invalid();
      return capability.localUploadPart(
        token(params.sessionId),
        integer(params.partNumber, 1, 1_000_000),
        params.chunk as Uint8Array,
      );
    }
    case "storageAdmin.localCompleteUploadSession":
      exact(params, ["sessionId"]);
      return capability.localCompleteUploadSession(token(params.sessionId));
    case "storageAdmin.localAbortUploadSession":
      exact(params, ["sessionId"]);
      return capability.localAbortUploadSession(token(params.sessionId));
    case "storageAdmin.localDownload":
      exact(params, ["paths"]);
      return capability.localDownload(pathList(params.paths));
    case "storageAdmin.localCreateDownloadTicket":
      exact(params, ["paths"]);
      return capability.localCreateDownloadTicket(pathList(params.paths));
    case "storageAdmin.localTrashPolicy":
      exact(params, []);
      return capability.localTrashPolicy();
    case "storageAdmin.updateLocalTrashPolicy": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, [
        "enabled",
        "retentionDays",
        "scheduleKind",
        "intervalSeconds",
        "cronExpression",
        "timeZoneId",
        "revision",
      ]);
      if (source.scheduleKind !== "interval" && source.scheduleKind !== "cron") throw invalid();
      const cronExpression =
        source.cronExpression === null || source.cronExpression === ""
          ? null
          : (string(source.cronExpression, 200) as string);
      const revision =
        source.revision === undefined || source.revision === null || source.revision === ""
          ? null
          : (string(source.revision, 40) as string);
      return capability.updateLocalTrashPolicy({
        enabled: boolean(source.enabled),
        retentionDays: integer(source.retentionDays, 1, 3650),
        scheduleKind: source.scheduleKind,
        intervalSeconds: integer(source.intervalSeconds, 60, 31_536_000),
        cronExpression,
        timeZoneId: string(source.timeZoneId, 100) as string,
        revision,
      });
    }
    case "storageAdmin.maintenancePolicy":
      exact(params, []);
      return capability.maintenancePolicy();
    case "storageAdmin.updateMaintenancePolicy": {
      exact(params, ["input"]);
      const source = record(params.input);
      exact(source, [
        "sessionCleanupEnabled",
        "scheduleKind",
        "intervalSeconds",
        "cronExpression",
        "timeZoneId",
        "revision",
      ]);
      if (source.scheduleKind !== "interval" && source.scheduleKind !== "cron") throw invalid();
      const cronExpression =
        source.cronExpression === null || source.cronExpression === ""
          ? null
          : (string(source.cronExpression, 200) as string);
      const revision =
        source.revision === undefined || source.revision === null || source.revision === ""
          ? null
          : (string(source.revision, 40) as string);
      return capability.updateMaintenancePolicy({
        sessionCleanupEnabled: boolean(source.sessionCleanupEnabled),
        scheduleKind: source.scheduleKind,
        intervalSeconds: integer(source.intervalSeconds, 60, 31_536_000),
        cronExpression,
        timeZoneId: string(source.timeZoneId, 100) as string,
        revision,
      });
    }
    default:
      throw invalid();
  }
}
