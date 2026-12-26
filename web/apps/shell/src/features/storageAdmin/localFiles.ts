import type {
  DesktopLocalArchiveEntries,
  DesktopLocalDeleteJob,
  DesktopLocalTrashItem,
  DesktopLocalTrashPolicy,
  DesktopStorageMaintenancePolicy,
  DesktopLocalArchiveEntry,
  DesktopLocalArchiveFormat,
  DesktopLocalArchiveJob,
  DesktopLocalDownloadTicket,
  DesktopLocalFileContent,
  DesktopLocalFileEntry,
  DesktopLocalFileIndexRoot,
  DesktopLocalFileIndexStatus,
  DesktopLocalFileList,
  DesktopLocalFileMediaTicket,
  DesktopLocalFilePlaces,
  DesktopLocalFilePermissionsResult,
  DesktopLocalFileProperties,
  DesktopLocalFileSearchResult,
  DesktopLocalFileSize,
  DesktopLocalFileTransferResult,
  DesktopLocalFileTreeNode,
  DesktopLocalUploadAbortResult,
  DesktopLocalUploadCompleteResult,
  DesktopLocalUploadPartResult,
  DesktopLocalUploadSession,
  DesktopWriteLocalFileContentResult,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("本机文件响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("本机文件响应字段类型无效");
  return value;
}

function asNumber(value: unknown): number {
  if (typeof value !== "number" || !Number.isFinite(value)) {
    throw new Error("本机文件数值字段无效");
  }
  return value;
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("本机文件布尔字段无效");
  return value;
}

export function parseLocalFileEntry(value: unknown): DesktopLocalFileEntry {
  const r = asRecord(value);
  const kind = asString(r.entryKind);
  if (kind !== "file" && kind !== "directory" && kind !== "symlink") {
    throw new Error("本机文件条目类型无效");
  }
  return {
    path: asString(r.path),
    parentPath: asString(r.parentPath),
    name: asString(r.name),
    extension: asString(r.extension),
    entryKind: kind,
    sizeBytes: asNumber(r.sizeBytes),
    sizeIndexed: asBool(r.sizeIndexed),
    recursiveFileCount: asNumber(r.recursiveFileCount),
    recursiveDirectoryCount: asNumber(r.recursiveDirectoryCount),
    unixMode: r.unixMode === null || r.unixMode === undefined ? null : asNumber(r.unixMode),
    modeText: asString(r.modeText),
    modeOctal: asString(r.modeOctal),
    ownerName: asString(r.ownerName),
    groupName: asString(r.groupName),
    isHidden: asBool(r.isHidden),
    isReadOnly: asBool(r.isReadOnly),
    writable: asBool(r.writable),
    symlinkTarget:
      r.symlinkTarget === null || r.symlinkTarget === undefined ? null : asString(r.symlinkTarget),
    contentType: asString(r.contentType),
    modifiedAt: asString(r.modifiedAt),
  };
}

export function parseLocalFilePlaces(value: unknown): DesktopLocalFilePlaces {
  const r = asRecord(value);
  return {
    hostName: asString(r.hostName),
    operatingSystem: asString(r.operatingSystem),
    homePath: asString(r.homePath),
    supportsUnixMode: asBool(r.supportsUnixMode),
    blockedReadPaths: Array.isArray(r.blockedReadPaths) ? r.blockedReadPaths.map(asString) : [],
    blockedWritePaths: Array.isArray(r.blockedWritePaths) ? r.blockedWritePaths.map(asString) : [],
    places: Array.isArray(r.places)
      ? r.places.map((item) => {
          const p = asRecord(item);
          return {
            id: asString(p.id),
            name: asString(p.name),
            path: asString(p.path),
            icon: asString(p.icon),
          };
        })
      : [],
    mounts: Array.isArray(r.mounts)
      ? r.mounts.map((item) => {
          const m = asRecord(item);
          return {
            name: asString(m.name),
            mountPath: asString(m.mountPath),
            fileSystem: asString(m.fileSystem),
            totalBytes: asNumber(m.totalBytes),
            freeBytes: asNumber(m.freeBytes),
            usedBytes: asNumber(m.usedBytes),
          };
        })
      : [],
    ...(typeof r.currentUser === "string" ? { currentUser: r.currentUser } : {}),
    ...(typeof r.currentUid === "number" && Number.isFinite(r.currentUid)
      ? { currentUid: r.currentUid }
      : {}),
    ...(typeof r.allowSudo === "boolean" ? { allowSudo: r.allowSudo } : {}),
    ...(typeof r.sudoElevated === "boolean" ? { sudoElevated: r.sudoElevated } : {}),
    ...(r.sudoElevatedUntil === null || typeof r.sudoElevatedUntil === "string"
      ? { sudoElevatedUntil: r.sudoElevatedUntil }
      : {}),
    ...(typeof r.hostAgentConnected === "boolean"
      ? { hostAgentConnected: r.hostAgentConnected }
      : {}),
  };
}

export function parseLocalFileList(value: unknown): DesktopLocalFileList {
  const r = asRecord(value);
  return {
    currentPath: asString(r.currentPath),
    parentPath: r.parentPath === null || r.parentPath === undefined ? null : asString(r.parentPath),
    writable: asBool(r.writable),
    blockedReason:
      r.blockedReason === null || r.blockedReason === undefined ? null : asString(r.blockedReason),
    indexed: asBool(r.indexed),
    breadcrumbs: Array.isArray(r.breadcrumbs)
      ? r.breadcrumbs.map((b) => {
          const item = asRecord(b);
          return { name: asString(item.name), path: asString(item.path) };
        })
      : [],
    items: Array.isArray(r.items) ? r.items.map(parseLocalFileEntry) : [],
    total: asNumber(r.total),
    page: asNumber(r.page),
    pageSize: asNumber(r.pageSize),
  };
}

export function parseLocalFileTree(value: unknown): DesktopLocalFileTreeNode[] {
  if (!Array.isArray(value)) throw new Error("目录树响应无效");
  return value.map((item) => {
    const r = asRecord(item);
    return {
      name: asString(r.name),
      path: asString(r.path),
      hasChildren: asBool(r.hasChildren),
      isHidden: asBool(r.isHidden),
      isSymlink: asBool(r.isSymlink),
      writable: asBool(r.writable),
    };
  });
}

export function parseLocalFileProperties(value: unknown): DesktopLocalFileProperties {
  const r = asRecord(value);
  return {
    entry: parseLocalFileEntry(r.entry),
    accessedAt: asString(r.accessedAt),
    blockedWriteReason:
      r.blockedWriteReason === null || r.blockedWriteReason === undefined
        ? null
        : asString(r.blockedWriteReason),
    supportsUnixMode: asBool(r.supportsUnixMode),
    directChildCount: asNumber(r.directChildCount),
  };
}

export function parseLocalFileSize(value: unknown): DesktopLocalFileSize {
  const r = asRecord(value);
  return {
    path: asString(r.path),
    totalBytes: asNumber(r.totalBytes),
    fileCount: asNumber(r.fileCount),
    directoryCount: asNumber(r.directoryCount),
    skippedCount: asNumber(r.skippedCount),
    calculatedAt: asString(r.calculatedAt),
  };
}

export function parseLocalFileTransfer(value: unknown): DesktopLocalFileTransferResult {
  const r = asRecord(value);
  return {
    affectedCount: asNumber(r.affectedCount),
    targetPaths: Array.isArray(r.targetPaths) ? r.targetPaths.map(asString) : [],
  };
}

export function parseLocalFilePermissions(value: unknown): DesktopLocalFilePermissionsResult {
  const r = asRecord(value);
  return {
    path: asString(r.path),
    updatedCount: asNumber(r.updatedCount),
    entry: parseLocalFileEntry(r.entry),
  };
}

export function parseLocalFileIndexRoot(value: unknown): DesktopLocalFileIndexRoot {
  const r = asRecord(value);
  return {
    rootPath: asString(r.rootPath),
    status: asString(r.status),
    watchEnabled: asBool(r.watchEnabled),
    totalFiles: asNumber(r.totalFiles),
    totalDirectories: asNumber(r.totalDirectories),
    totalSizeBytes: asNumber(r.totalSizeBytes),
    ...(typeof r.ignoredEntries === "number" && Number.isFinite(r.ignoredEntries)
      ? { ignoredEntries: r.ignoredEntries }
      : {}),
    lastScanStartedAt:
      r.lastScanStartedAt === null || r.lastScanStartedAt === undefined
        ? null
        : asString(r.lastScanStartedAt),
    lastScanCompletedAt:
      r.lastScanCompletedAt === null || r.lastScanCompletedAt === undefined
        ? null
        : asString(r.lastScanCompletedAt),
    lastError: r.lastError === null || r.lastError === undefined ? null : asString(r.lastError),
  };
}

export function parseLocalFileIndexStatus(value: unknown): DesktopLocalFileIndexStatus {
  const r = asRecord(value);
  return {
    databasePath: asString(r.databasePath),
    databaseBytes: asNumber(r.databaseBytes),
    totalEntries: asNumber(r.totalEntries),
    scanningCount: asNumber(r.scanningCount),
    ...(typeof r.ignoreRules === "string" ? { ignoreRules: r.ignoreRules } : {}),
    ...(typeof r.defaultIgnoreRules === "string"
      ? { defaultIgnoreRules: r.defaultIgnoreRules }
      : {}),
    ...(typeof r.respectGitignore === "boolean" ? { respectGitignore: r.respectGitignore } : {}),
    roots: Array.isArray(r.roots) ? r.roots.map(parseLocalFileIndexRoot) : [],
  };
}

export function parseLocalFileSearch(value: unknown): DesktopLocalFileSearchResult {
  const r = asRecord(value);
  return {
    query: asString(r.query),
    rootPath: r.rootPath === null || r.rootPath === undefined ? null : asString(r.rootPath),
    items: Array.isArray(r.items) ? r.items.map(parseLocalFileEntry) : [],
    total: asNumber(r.total),
    page: asNumber(r.page),
    pageSize: asNumber(r.pageSize),
  };
}

export function parseLocalFileContent(value: unknown): DesktopLocalFileContent {
  const r = asRecord(value);
  const isBinary = asBool(r.isBinary);
  const truncated = asBool(r.truncated);
  return {
    path: asString(r.path),
    name: asString(r.name),
    extension: asString(r.extension),
    language: asString(r.language),
    sizeBytes: asNumber(r.sizeBytes),
    truncated,
    isBinary,
    editable: typeof r.editable === "boolean" ? r.editable : !isBinary && !truncated,
    writable: asBool(r.writable),
    canSudoWrite: typeof r.canSudoWrite === "boolean" ? r.canSudoWrite : false,
    modeOctal: asString(r.modeOctal),
    ownerName: asString(r.ownerName),
    groupName: asString(r.groupName),
    modifiedAt: asString(r.modifiedAt),
    sha256: r.sha256 === null || r.sha256 === undefined ? null : asString(r.sha256),
    content: asString(r.content),
  };
}

export function parseWriteLocalFileContentResult(
  value: unknown,
): DesktopWriteLocalFileContentResult {
  const r = asRecord(value);
  return {
    path: asString(r.path),
    sizeBytes: asNumber(r.sizeBytes),
    modifiedAt: asString(r.modifiedAt),
    sha256: asString(r.sha256),
    entry: parseLocalFileEntry(r.entry),
  };
}

const mediaTicketPrefix = "/api/storage/local-files/media/";

export function parseLocalFileMediaTicket(
  value: unknown,
  origin?: string,
): DesktopLocalFileMediaTicket {
  const r = asRecord(value);
  const rawUrl = asString(r.url);
  if (
    !rawUrl.startsWith(mediaTicketPrefix) ||
    rawUrl.length <= mediaTicketPrefix.length ||
    rawUrl.includes("..") ||
    /[?#\\\s\r\n]/.test(rawUrl)
  ) {
    throw new Error("本机文件媒体票据路径无效");
  }
  const mediaKind = asString(r.mediaKind);
  if (mediaKind !== "image" && mediaKind !== "audio" && mediaKind !== "video") {
    throw new Error("本机文件媒体类型分类无效");
  }
  const rawOrigin =
    origin ??
    (typeof window !== "undefined" && typeof window.location?.origin === "string"
      ? window.location.origin
      : "");
  const cleanOrigin = rawOrigin && rawOrigin !== "null" ? rawOrigin.replace(/\/+$/, "") : "";
  return {
    url: cleanOrigin ? `${cleanOrigin}${rawUrl}` : rawUrl,
    mediaKind,
    contentType: asString(r.contentType),
    sizeBytes: asNumber(r.sizeBytes),
    name: asString(r.name),
    expiresAt: asString(r.expiresAt),
  };
}

const downloadTicketPrefix = "/api/storage/local-files/download/";

function parseArchiveFormat(value: unknown): DesktopLocalArchiveFormat {
  const raw = asString(value).toLowerCase();
  if (raw === "zip" || raw === "tar" || raw === "tar.gz") return raw;
  throw new Error(`不支持的归档格式: ${raw}`);
}

function parseArchiveEntry(value: unknown): DesktopLocalArchiveEntry {
  const r = asRecord(value);
  const kind = asString(r.kind).toLowerCase();
  if (kind !== "file" && kind !== "directory") throw new Error("归档条目类型无效");
  return {
    path: asString(r.path),
    kind,
    sizeBytes: r.sizeBytes === undefined ? 0 : asNumber(r.sizeBytes),
    compressedBytes: r.compressedBytes === undefined ? 0 : asNumber(r.compressedBytes),
    updatedAt: r.updatedAt === null || r.updatedAt === undefined ? null : asString(r.updatedAt),
  };
}

export function parseLocalArchiveEntries(value: unknown): DesktopLocalArchiveEntries {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("归档条目列表响应无效");
  return {
    archivePath: asString(r.archivePath),
    format: parseArchiveFormat(r.format),
    totalEntries: asNumber(r.totalEntries),
    totalUncompressedBytes: asNumber(r.totalUncompressedBytes),
    truncated: r.truncated === undefined ? false : asBool(r.truncated),
    items: r.items.map(parseArchiveEntry),
  };
}

export function parseLocalArchiveJob(value: unknown): DesktopLocalArchiveJob {
  const r = asRecord(value);
  const operation = asString(r.operation).toLowerCase();
  if (operation !== "compress" && operation !== "extract") throw new Error("归档作业操作类型无效");
  const status = asString(r.status).toLowerCase();
  if (
    status !== "running" &&
    status !== "completed" &&
    status !== "failed" &&
    status !== "cancelled"
  ) {
    throw new Error("归档作业状态无效");
  }
  return {
    id: asString(r.id),
    operation,
    status,
    targetPath: asString(r.targetPath),
    processedEntries: r.processedEntries === undefined ? 0 : asNumber(r.processedEntries),
    totalEntries: r.totalEntries === undefined ? 0 : asNumber(r.totalEntries),
    processedBytes: r.processedBytes === undefined ? 0 : asNumber(r.processedBytes),
    totalBytes: r.totalBytes === undefined ? 0 : asNumber(r.totalBytes),
    error: r.error === null || r.error === undefined ? null : asString(r.error),
    createdAt: asString(r.createdAt),
    updatedAt: asString(r.updatedAt),
  };
}

function parsePartNumbers(value: unknown): number[] {
  if (!Array.isArray(value)) throw new Error("分片列表响应无效");
  return value.map((item) => {
    const n = asNumber(item);
    if (!Number.isSafeInteger(n) || n < 1) throw new Error("分片序号无效");
    return n;
  });
}

export function parseLocalUploadSession(value: unknown): DesktopLocalUploadSession {
  const r = asRecord(value);
  return {
    sessionId: asString(r.sessionId),
    targetPath: asString(r.targetPath),
    totalBytes: asNumber(r.totalBytes),
    chunkSizeBytes: asNumber(r.chunkSizeBytes),
    totalParts: asNumber(r.totalParts),
    uploadedParts: parsePartNumbers(r.uploadedParts ?? []),
    expiresAt: asString(r.expiresAt),
  };
}

export function parseLocalUploadPartResult(value: unknown): DesktopLocalUploadPartResult {
  const r = asRecord(value);
  return {
    sessionId: asString(r.sessionId),
    partNumber: asNumber(r.partNumber),
    uploadedParts: parsePartNumbers(r.uploadedParts ?? []),
  };
}

export function parseLocalUploadCompleteResult(value: unknown): DesktopLocalUploadCompleteResult {
  const r = asRecord(value);
  return {
    targetPath: asString(r.targetPath),
    sizeBytes: asNumber(r.sizeBytes),
  };
}

export function parseLocalUploadAbortResult(value: unknown): DesktopLocalUploadAbortResult {
  if (value === undefined || value === null) return { aborted: true };
  const r = asRecord(value);
  return {
    aborted: r.aborted === undefined ? true : asBool(r.aborted),
  };
}

export function parseLocalDownloadTicket(
  value: unknown,
  origin?: string,
): DesktopLocalDownloadTicket {
  const r = asRecord(value);
  const rawUrl = asString(r.downloadUrl);
  if (
    !rawUrl.startsWith(downloadTicketPrefix) ||
    rawUrl.length <= downloadTicketPrefix.length ||
    rawUrl.includes("..") ||
    /[?#\\\s\r\n]/.test(rawUrl)
  ) {
    throw new Error("本机文件下载票据路径无效");
  }
  const rawOrigin =
    origin ??
    (typeof window !== "undefined" && typeof window.location?.origin === "string"
      ? window.location.origin
      : "");
  let resolvedUrl = rawUrl;
  if (rawOrigin && rawOrigin !== "null") {
    let base: URL;
    try {
      base = new URL(rawOrigin);
    } catch {
      throw new Error("桌面主源 URL 格式无效");
    }
    if (base.protocol !== "http:" && base.protocol !== "https:") {
      throw new Error("桌面主源协议不支持 HTTP 下载");
    }
    const resolved = new URL(rawUrl, base);
    if (resolved.origin !== base.origin || !resolved.pathname.startsWith(downloadTicketPrefix)) {
      throw new Error("本机文件下载票据路径越界");
    }
    resolvedUrl = resolved.href;
  }
  return {
    ticket: asString(r.ticket),
    downloadUrl: resolvedUrl,
    fileName: asString(r.fileName),
    isArchiveStream: r.isArchiveStream === undefined ? false : asBool(r.isArchiveStream),
    expiresAt: asString(r.expiresAt),
  };
}

export function parseLocalDeleteJob(value: unknown): DesktopLocalDeleteJob {
  const r = asRecord(value);
  const status = r.status;
  if (status !== "queued" && status !== "running" && status !== "failed" && status !== "succeeded")
    throw new Error("文件任务状态无效");
  return {
    id: asString(r.id),
    status,
    permanent: asBool(r.permanent),
    total: asNumber(r.total),
    deletedCount: asNumber(r.deletedCount),
    ...(r.purgeMode === "selected" || r.purgeMode === "all" ? { purgeMode: r.purgeMode } : {}),
    ...(r.restoredCount == null ? {} : { restoredCount: asNumber(r.restoredCount) }),
    failedCount: asNumber(r.failedCount),
    error: r.error == null ? null : asString(r.error),
    createdAt: asString(r.createdAt),
    completedAt: r.completedAt == null ? null : asString(r.completedAt),
  };
}

export function parseLocalTrashItem(value: unknown): DesktopLocalTrashItem {
  const r = asRecord(value);
  return {
    id: asString(r.id),
    originalPath: asString(r.originalPath),
    deletedAt: asString(r.deletedAt),
    isDirectory: asBool(r.isDirectory),
  };
}

export function parseLocalPage<T>(value: unknown, parse: (item: unknown) => T) {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("文件列表响应无效");
  return { items: r.items.map(parse), total: asNumber(r.total) };
}

export function parseTrashPage(value: unknown) {
  const snapshot = asRecord(value).snapshot;
  return {
    ...parseLocalPage(value, parseLocalTrashItem),
    ...(snapshot == null ? {} : { snapshot: asString(snapshot) }),
  };
}

export function parseLocalTrashPolicy(value: unknown): DesktopLocalTrashPolicy {
  const r = asRecord(value);
  const kind = asString(r.scheduleKind);
  if (kind !== "interval" && kind !== "cron") throw new Error("回收站清理触发类型无效");
  return {
    enabled: asBool(r.enabled),
    retentionDays: asNumber(r.retentionDays),
    scheduleKind: kind,
    intervalSeconds: asNumber(r.intervalSeconds),
    cronExpression: r.cronExpression == null ? null : asString(r.cronExpression),
    timeZoneId: asString(r.timeZoneId),
    revision: asString(r.revision),
    updatedAtUtc: asString(r.updatedAtUtc),
    nextRunAt: r.nextRunAt == null ? null : asString(r.nextRunAt),
    lastStatus: r.lastStatus == null ? null : asString(r.lastStatus),
    lastSucceededAt: r.lastSucceededAt == null ? null : asString(r.lastSucceededAt),
    synced: typeof r.synced === "boolean" ? r.synced : undefined,
  };
}

export function parseStorageMaintenancePolicy(value: unknown): DesktopStorageMaintenancePolicy {
  const r = asRecord(value);
  const kind = asString(r.scheduleKind);
  if (kind !== "interval" && kind !== "cron") throw new Error("存储维护触发类型无效");
  return {
    sessionCleanupEnabled: asBool(r.sessionCleanupEnabled),
    scheduleKind: kind,
    intervalSeconds: asNumber(r.intervalSeconds),
    cronExpression: r.cronExpression == null ? null : asString(r.cronExpression),
    timeZoneId: asString(r.timeZoneId),
    revision: asString(r.revision),
    updatedAtUtc: asString(r.updatedAtUtc),
    nextRunAt: r.nextRunAt == null ? null : asString(r.nextRunAt),
    lastStatus: r.lastStatus == null ? null : asString(r.lastStatus),
    lastSucceededAt: r.lastSucceededAt == null ? null : asString(r.lastSucceededAt),
    synced: typeof r.synced === "boolean" ? r.synced : undefined,
  };
}
