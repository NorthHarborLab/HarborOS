import type {
  DesktopSftpDeleteResult,
  DesktopSftpDownloadTicket,
  DesktopSftpEntry,
  DesktopSftpEntryKind,
  DesktopSftpEntryList,
  DesktopSftpHost,
  DesktopSftpHostList,
  DesktopSftpPathResult,
  DesktopSftpPermissionsResult,
  DesktopSftpTextFile,
  DesktopSftpTransferDirection,
  DesktopSftpTransferJob,
  DesktopSftpTransferList,
  DesktopSftpTransferStatus,
  DesktopSftpWriteTextResult,
} from "@desktop/contracts";

const downloadPrefix = "/api/host/sftp/download/";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("远程文件响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("远程文件响应字符串字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asIdString(value: unknown): string {
  if (typeof value === "string" && value.length > 0) return value;
  if (typeof value === "number" && Number.isSafeInteger(value)) return String(value);
  throw new Error("远程文件响应标识字段无效");
}

function asNumber(value: unknown): number {
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (typeof value === "string" && /^-?\d+(?:\.\d+)?$/.test(value)) return Number(value);
  throw new Error("远程文件响应数值字段无效");
}

function asNullableNumber(value: unknown): number | null {
  if (value === null || value === undefined) return null;
  return asNumber(value);
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("远程文件响应布尔字段无效");
  return value;
}

function parseHost(value: unknown): DesktopSftpHost {
  const r = asRecord(value);
  const pinnedFingerprint = asNullableString(r.pinnedFingerprint);
  return {
    id: asIdString(r.id),
    name: asString(r.name),
    host: asString(r.host),
    port: r.port === undefined ? 22 : asNumber(r.port),
    username: asString(r.username),
    authType: asString(r.authType),
    defaultCwd: asNullableString(r.defaultCwd),
    pinnedFingerprint,
    hasPinnedFingerprint:
      r.hasPinnedFingerprint === undefined
        ? Boolean(pinnedFingerprint && pinnedFingerprint.trim())
        : asBool(r.hasPinnedFingerprint),
  };
}

export function parseSftpHostList(value: unknown): DesktopSftpHostList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("SFTP 远程主机列表无效");
  return {
    canWrite: r.canWrite === undefined ? false : asBool(r.canWrite),
    canTransfer: r.canTransfer === undefined ? false : asBool(r.canTransfer),
    localHomePath: asNullableString(r.localHomePath),
    items: r.items.map(parseHost),
  };
}

function parseEntryKind(value: unknown): DesktopSftpEntryKind {
  const raw = asString(value).toLowerCase();
  if (raw === "file" || raw === "directory" || raw === "symlink") return raw;
  throw new Error(`不支持的远程目录项类型: ${raw}`);
}

function parseEntry(value: unknown): DesktopSftpEntry {
  const r = asRecord(value);
  const kind = parseEntryKind(r.kind);
  return {
    name: asString(r.name),
    fullPath: asString(r.fullPath),
    kind,
    sizeBytes: r.sizeBytes === undefined || r.sizeBytes === null ? 0 : asNumber(r.sizeBytes),
    permissionsOctal:
      r.permissionsOctal === undefined || r.permissionsOctal === null
        ? ""
        : asString(r.permissionsOctal),
    permissionsSymbolic:
      r.permissionsSymbolic === undefined || r.permissionsSymbolic === null
        ? ""
        : asString(r.permissionsSymbolic),
    ownerUid: asNullableNumber(r.ownerUid),
    groupGid: asNullableNumber(r.groupGid),
    updatedAt: asNullableString(r.updatedAt),
    isSymlink: r.isSymlink === undefined ? kind === "symlink" : asBool(r.isSymlink),
  };
}

export function parseSftpEntryList(value: unknown): DesktopSftpEntryList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("SFTP 目录项列表响应无效");
  return {
    hostId: asIdString(r.hostId),
    currentPath: asString(r.currentPath),
    parentPath: asNullableString(r.parentPath),
    items: r.items.map(parseEntry),
  };
}

export function parseSftpPathResult(value: unknown): DesktopSftpPathResult {
  const r = asRecord(value);
  return { path: asString(r.path) };
}

export function parseSftpDeleteResult(value: unknown): DesktopSftpDeleteResult {
  const r = asRecord(value);
  return {
    deleted: r.deleted === undefined ? true : asBool(r.deleted),
    path: asString(r.path),
  };
}

export function parseSftpPermissionsResult(value: unknown): DesktopSftpPermissionsResult {
  const r = asRecord(value);
  return {
    path: asString(r.path),
    permissionsOctal: asString(r.permissionsOctal),
  };
}

export function parseSftpTextFile(value: unknown): DesktopSftpTextFile {
  const r = asRecord(value);
  return {
    path: asString(r.path),
    content: r.content === undefined || r.content === null ? "" : asString(r.content),
    etag: r.etag === undefined || r.etag === null ? "" : asString(r.etag),
    sizeBytes: r.sizeBytes === undefined ? 0 : asNumber(r.sizeBytes),
    isBinary: r.isBinary === undefined ? false : asBool(r.isBinary),
    isTooLarge: r.isTooLarge === undefined ? false : asBool(r.isTooLarge),
  };
}

export function parseSftpWriteTextResult(value: unknown): DesktopSftpWriteTextResult {
  const r = asRecord(value);
  return {
    path: asString(r.path),
    etag: asString(r.etag),
    sizeBytes: asNumber(r.sizeBytes),
  };
}

export function resolveSftpDownloadUrl(rawUrl: string, origin?: string): string {
  if (
    !rawUrl.startsWith(downloadPrefix) ||
    rawUrl.length <= downloadPrefix.length ||
    rawUrl.includes("..") ||
    /[?#\\\s\r\n]/.test(rawUrl)
  ) {
    throw new Error("远程文件下载票据路径无效");
  }
  const effectiveOrigin =
    origin ??
    (typeof window !== "undefined" && typeof window.location?.origin === "string"
      ? window.location.origin
      : "");
  if (!effectiveOrigin || effectiveOrigin === "null") {
    throw new Error("无法解析当前桌面主源以生成远程文件下载地址");
  }
  let base: URL;
  try {
    base = new URL(effectiveOrigin);
  } catch {
    throw new Error("桌面主源 URL 格式无效");
  }
  if (base.protocol !== "http:" && base.protocol !== "https:") {
    throw new Error("桌面主源协议不支持 HTTP 下载");
  }
  const resolved = new URL(rawUrl, base);
  if (resolved.origin !== base.origin || !resolved.pathname.startsWith(downloadPrefix)) {
    throw new Error("远程文件下载票据路径越界");
  }
  return resolved.href;
}

export function parseSftpDownloadTicket(
  value: unknown,
  origin?: string,
): DesktopSftpDownloadTicket {
  const r = asRecord(value);
  const rawUrl = asString(r.downloadUrl);
  return {
    ticket: asString(r.ticket),
    downloadUrl: resolveSftpDownloadUrl(rawUrl, origin),
    fileName: asString(r.fileName),
    sizeBytes: asNumber(r.sizeBytes),
    expiresAt: asString(r.expiresAt),
  };
}

function parseDirection(value: unknown): DesktopSftpTransferDirection {
  const raw = asString(value).toLowerCase();
  if (raw === "upload" || raw === "download") return raw;
  throw new Error(`未知的 SFTP 传输方向: ${raw}`);
}

function parseStatus(value: unknown): DesktopSftpTransferStatus {
  const raw = asString(value).toLowerCase();
  if (
    raw === "queued" ||
    raw === "running" ||
    raw === "completed" ||
    raw === "failed" ||
    raw === "cancelled"
  )
    return raw;
  throw new Error(`未知的 SFTP 传输状态: ${raw}`);
}

export function parseSftpTransferJob(value: unknown): DesktopSftpTransferJob {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    hostId: asIdString(r.hostId),
    hostName: r.hostName === undefined || r.hostName === null ? "" : asString(r.hostName),
    direction: parseDirection(r.direction),
    localPath: asString(r.localPath),
    remotePath: asString(r.remotePath),
    status: parseStatus(r.status),
    totalBytes: r.totalBytes === undefined ? 0 : asNumber(r.totalBytes),
    transferredBytes: r.transferredBytes === undefined ? 0 : asNumber(r.transferredBytes),
    filesTotal: r.filesTotal === undefined ? 0 : asNumber(r.filesTotal),
    filesCompleted: r.filesCompleted === undefined ? 0 : asNumber(r.filesCompleted),
    speedBytesPerSec: r.speedBytesPerSec === undefined ? 0 : asNumber(r.speedBytesPerSec),
    resumedFromBytes: r.resumedFromBytes === undefined ? 0 : asNumber(r.resumedFromBytes),
    error: asNullableString(r.error),
    createdAt: r.createdAt === undefined || r.createdAt === null ? "" : asString(r.createdAt),
    updatedAt: r.updatedAt === undefined || r.updatedAt === null ? "" : asString(r.updatedAt),
  };
}

export function parseSftpTransferList(value: unknown): DesktopSftpTransferList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("SFTP 传输队列响应无效");
  return {
    items: r.items.map(parseSftpTransferJob),
  };
}
