import {
  formatUtcToDesktopDateTime,
  parseAppIntent,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import {
  DEFAULT_SFTP_DOCK_HEIGHT,
  DEFAULT_SPLIT_RATIO,
  MAX_INLINE_TEXT_BYTES,
  MAX_SFTP_DOCK_HEIGHT_FALLBACK,
  MAX_SPLIT_RATIO,
  MIN_SFTP_DOCK_HEIGHT,
  MIN_SPLIT_RATIO,
} from "./definitions/constants";
import type {
  ChmodMatrixState,
  ChmodRoleBits,
  DesktopLocalFileEntry,
  DesktopSftpEntry,
  DesktopSftpHost,
  DesktopSftpTransferDirection,
  DesktopSftpTransferJob,
  DesktopSftpTransferStatus,
  LocalPaneRow,
  PaneSide,
  PosixBreadcrumb,
  RemoteFilesResolvedIntent,
  SftpDragPayload,
  TransferStatusMeta,
} from "./definitions/types";

export interface VxeSortDescriptor {
  field?: string | null;
  order?: string | null;
}

export interface VxeSortQueryInput {
  sort?: VxeSortDescriptor;
  sorts?: readonly VxeSortDescriptor[];
}

export function clampSplitRatio(raw: number): number {
  if (!Number.isFinite(raw)) return DEFAULT_SPLIT_RATIO;
  return Math.min(MAX_SPLIT_RATIO, Math.max(MIN_SPLIT_RATIO, raw));
}

export function clampSftpDockHeight(
  raw: number,
  maxHeight = MAX_SFTP_DOCK_HEIGHT_FALLBACK,
): number {
  if (!Number.isFinite(raw))
    return Math.min(DEFAULT_SFTP_DOCK_HEIGHT, Math.max(MIN_SFTP_DOCK_HEIGHT, maxHeight));
  const safeMax = Math.max(MIN_SFTP_DOCK_HEIGHT, Math.trunc(maxHeight));
  return Math.min(safeMax, Math.max(MIN_SFTP_DOCK_HEIGHT, Math.round(raw)));
}

export function normalizePosixPath(rawPath: string | null | undefined, fallback = "/"): string {
  const trimmed = (rawPath ?? "").trim();
  if (!trimmed || /[\0\r\n]/.test(trimmed)) {
    return fallback;
  }
  const withSlash = trimmed.startsWith("/") ? trimmed : `/${trimmed}`;
  const segments: string[] = [];
  for (const part of withSlash.split("/")) {
    if (!part || part === ".") continue;
    if (part === "..") {
      segments.pop();
      continue;
    }
    segments.push(part);
  }
  return segments.length === 0 ? "/" : `/${segments.join("/")}`;
}

export function joinPosixPath(baseDir: string, nameOrSubpath: string): string {
  const cleanBase = normalizePosixPath(baseDir, "/");
  const cleanChild = nameOrSubpath.trim().replace(/^\/+/, "");
  if (!cleanChild) return cleanBase;
  return cleanBase === "/"
    ? normalizePosixPath(`/${cleanChild}`)
    : normalizePosixPath(`${cleanBase}/${cleanChild}`);
}

export function getParentPosixPath(path: string): string | null {
  const normalized = normalizePosixPath(path, "/");
  if (normalized === "/") return null;
  const lastSlash = normalized.lastIndexOf("/");
  if (lastSlash <= 0) return "/";
  return normalized.slice(0, lastSlash);
}

export function extractPosixBasename(path: string): string {
  const normalized = normalizePosixPath(path, "/");
  if (normalized === "/") return "";
  const lastSlash = normalized.lastIndexOf("/");
  return lastSlash >= 0 ? normalized.slice(lastSlash + 1) : normalized;
}

export function buildPosixBreadcrumbs(path: string): PosixBreadcrumb[] {
  const normalized = normalizePosixPath(path, "/");
  const crumbs: PosixBreadcrumb[] = [{ name: "/", path: "/" }];
  if (normalized === "/") return crumbs;

  const segments = normalized.split("/").filter(Boolean);
  let cursor = "";
  for (const segment of segments) {
    cursor = `${cursor}/${segment}`;
    crumbs.push({ name: segment, path: cursor });
  }
  return crumbs;
}

export function validateSingleEntryName(
  rawName: string,
  label = "名称",
): { ok: true; name: string } | { ok: false; reason: string } {
  const trimmed = rawName.trim();
  if (!trimmed) {
    return { ok: false, reason: `请输入${label}` };
  }
  if (trimmed === "." || trimmed === "..") {
    return { ok: false, reason: `${label}不能为 . 或 ..` };
  }
  if (trimmed.includes("/") || trimmed.includes("\\") || /[\0\r\n]/.test(trimmed)) {
    return { ok: false, reason: `${label}不能包含路径分隔符或控制字符` };
  }
  if (trimmed.length > 255) {
    return { ok: false, reason: `${label}长度不能超过 255 个字符` };
  }
  return { ok: true, name: trimmed };
}

export function validateAbsolutePosixPath(
  rawPath: string,
  label = "绝对路径",
): { ok: true; path: string } | { ok: false; reason: string } {
  const trimmed = rawPath.trim();
  if (!trimmed) {
    return { ok: false, reason: `请输入${label}` };
  }
  if (!trimmed.startsWith("/")) {
    return { ok: false, reason: `${label}必须以 '/' 开头` };
  }
  if (/[\0\r\n]/.test(trimmed) || trimmed.length > 4096) {
    return { ok: false, reason: `${label}包含非法字符或超过最大长度` };
  }
  return { ok: true, path: normalizePosixPath(trimmed, "/") };
}

export function resolveIncomingRemoteFilesIntent(
  params?: DesktopOpenParams | null,
): RemoteFilesResolvedIntent | null {
  const parsed = parseAppIntent(params);
  if (!parsed || parsed.intent !== "open-remote-files") {
    return null;
  }

  const hostId = parsed.hostId?.trim();
  const remotePath = parsed.remotePath ? normalizePosixPath(parsed.remotePath, "/") : undefined;
  const localPath = parsed.localPath ? normalizePosixPath(parsed.localPath, "/") : undefined;

  return {
    kind: "open-remote-files",
    ...(hostId ? { hostId } : {}),
    ...(remotePath ? { remotePath } : {}),
    ...(localPath ? { localPath } : {}),
  };
}

export function buildTransferTargetPaths(options: {
  direction: DesktopSftpTransferDirection;
  sourcePath: string;
  targetDirectory: string;
}): { localPath: string; remotePath: string } | null {
  const normalizedSource = normalizePosixPath(options.sourcePath, "");
  if (!normalizedSource || normalizedSource === "/") {
    return null;
  }
  const entryName = extractPosixBasename(normalizedSource);
  if (!entryName) {
    return null;
  }
  const normalizedTargetDir = normalizePosixPath(options.targetDirectory, "/");
  const destinationPath = joinPosixPath(normalizedTargetDir, entryName);

  if (options.direction === "upload") {
    return {
      localPath: normalizedSource,
      remotePath: destinationPath,
    };
  }

  return {
    localPath: destinationPath,
    remotePath: normalizedSource,
  };
}

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes === null || bytes === undefined || !Number.isFinite(bytes) || bytes < 0) {
    return "0 B";
  }
  if (bytes < 1024) {
    return `${Math.trunc(bytes)} B`;
  }
  const units = ["KiB", "MiB", "GiB", "TiB"];
  let value = bytes / 1024;
  let unitIndex = 0;
  while (value >= 1024 && unitIndex < units.length - 1) {
    value /= 1024;
    unitIndex += 1;
  }
  const digits = value >= 100 ? 0 : value >= 10 ? 1 : 2;
  return `${value.toFixed(digits)} ${units[unitIndex] ?? "TiB"}`;
}

export function formatTransferSpeed(speedBytesPerSec: number | null | undefined): string {
  if (
    speedBytesPerSec === null ||
    speedBytesPerSec === undefined ||
    !Number.isFinite(speedBytesPerSec) ||
    speedBytesPerSec <= 0
  ) {
    return "—";
  }
  return `${formatBytes(speedBytesPerSec)}/s`;
}

export function computeTransferProgressPercent(
  job: Pick<DesktopSftpTransferJob, "status" | "transferredBytes" | "totalBytes">,
): number {
  if (job.status === "completed") {
    return 100;
  }
  if (!Number.isFinite(job.totalBytes) || job.totalBytes <= 0) {
    return 0;
  }
  const safeTransferred = Math.max(0, Math.min(job.totalBytes, job.transferredBytes));
  return Math.min(100, Math.max(0, Math.round((safeTransferred / job.totalBytes) * 100)));
}

export function formatResumedOffsetLabel(
  resumedFromBytes: number | null | undefined,
): string | null {
  if (
    resumedFromBytes === null ||
    resumedFromBytes === undefined ||
    !Number.isFinite(resumedFromBytes) ||
    resumedFromBytes <= 0
  ) {
    return null;
  }
  return `断点续传 +${formatBytes(resumedFromBytes)}`;
}

export function classifyTransferStatusMeta(status: DesktopSftpTransferStatus): TransferStatusMeta {
  switch (status) {
    case "queued":
      return {
        label: "排队中",
        tone: "info",
        isActive: true,
        canCancel: true,
        canRetryResume: false,
      };
    case "running":
      return {
        label: "传输中",
        tone: "accent",
        isActive: true,
        canCancel: true,
        canRetryResume: false,
      };
    case "completed":
      return {
        label: "已完成",
        tone: "success",
        isActive: false,
        canCancel: false,
        canRetryResume: false,
      };
    case "cancelled":
      return {
        label: "已取消",
        tone: "warning",
        isActive: false,
        canCancel: false,
        canRetryResume: true,
      };
    case "failed":
      return {
        label: "失败",
        tone: "danger",
        isActive: false,
        canCancel: false,
        canRetryResume: true,
      };
  }
}

export function hasActiveTransferJobs(jobs: readonly DesktopSftpTransferJob[]): boolean {
  return jobs.some((job) => job.status === "queued" || job.status === "running");
}

export function countActiveTransferJobs(jobs: readonly DesktopSftpTransferJob[]): number {
  let count = 0;
  for (const job of jobs) {
    if (job.status === "queued" || job.status === "running") {
      count += 1;
    }
  }
  return count;
}

export function formatDateTimeCompact(iso: string | null | undefined): string {
  return formatUtcToDesktopDateTime(iso, { includeSeconds: false });
}

export function canEditRemoteTextEntry(
  entry: Pick<DesktopSftpEntry, "kind" | "sizeBytes">,
): boolean {
  return entry.kind === "file" && entry.sizeBytes >= 0 && entry.sizeBytes <= MAX_INLINE_TEXT_BYTES;
}

export function describeEditDisabledReason(
  entry: Pick<DesktopSftpEntry, "kind" | "sizeBytes">,
): string {
  if (entry.kind !== "file") {
    return "仅支持在线编辑远程普通文本文件";
  }
  if (entry.sizeBytes > MAX_INLINE_TEXT_BYTES) {
    return `文件大小 ${formatBytes(entry.sizeBytes)} 超过 2 MiB 在线文本编辑上限，请传回本机后编辑`;
  }
  return "在线读取并编辑远程文本文件（带 ETag 乐观并发校验）";
}

function readErrorRecord(error: unknown): { code: string; status: number | null; message: string } {
  if (!error || typeof error !== "object") {
    return { code: "", status: null, message: typeof error === "string" ? error : "" };
  }
  const raw = error as { code?: unknown; status?: unknown; message?: unknown };
  return {
    code: typeof raw.code === "string" ? raw.code.trim().toLowerCase() : "",
    status: typeof raw.status === "number" && Number.isFinite(raw.status) ? raw.status : null,
    message: typeof raw.message === "string" ? raw.message.trim() : "",
  };
}

export function isUntrustedFingerprintError(error: unknown): boolean {
  const { code, status, message } = readErrorRecord(error);
  if (code === "sftp_host_fingerprint_untrusted" || code === "ssh_host_key_untrusted") return true;
  if (status === 428) return true;
  const lower = message.toLowerCase();
  return (
    lower.includes("sftp_host_fingerprint_untrusted") || lower.includes("尚未完成首次公钥指纹确认")
  );
}

export function isFingerprintMismatchError(error: unknown): boolean {
  const { code, status, message } = readErrorRecord(error);
  if (code === "sftp_host_fingerprint_mismatch" || code === "ssh_host_key_mismatch") return true;
  const lower = message.toLowerCase();
  return (
    lower.includes("sftp_host_fingerprint_mismatch") ||
    (status === 409 && lower.includes("公钥指纹校验失败"))
  );
}

export function isFileConflictError(error: unknown): boolean {
  const { code, status, message } = readErrorRecord(error);
  if (code === "sftp_file_conflict") return true;
  const lower = message.toLowerCase();
  return lower.includes("sftp_file_conflict") || (status === 409 && lower.includes("etag"));
}

export function isSftpUnsupportedError(error: unknown): boolean {
  const { code, status, message } = readErrorRecord(error);
  if (code === "sftp_subsystem_unsupported") return true;
  if (status === 501) return true;
  const lower = message.toLowerCase();
  return (
    lower.includes("sftp_subsystem_unsupported") ||
    lower.includes("未启用或不支持 sftp") ||
    lower.includes("不支持 sftp 子系统")
  );
}

export function isForbiddenError(error: unknown): boolean {
  const { code, status } = readErrorRecord(error);
  return status === 403 || code === "forbidden" || code === "permission_denied";
}

export function errorMessage(error: unknown, fallback: string): string {
  const { message } = readErrorRecord(error);
  if (message) return message;
  if (error instanceof Error && error.message.trim()) return error.message.trim();
  return fallback;
}

export function formatHostOptionLabel(host: DesktopSftpHost): string {
  const endpoint = `${host.username}@${host.host}:${host.port}`;
  const pinTag = host.hasPinnedFingerprint ? "已钉扎指纹" : "未信任指纹";
  return `${host.name} (${endpoint}) · ${pinTag}`;
}

function digitToRoleBits(digit: number): ChmodRoleBits {
  const safe = digit & 0b111;
  return {
    read: Boolean(safe & 0b100),
    write: Boolean(safe & 0b010),
    execute: Boolean(safe & 0b001),
  };
}

function roleBitsToDigit(bits: ChmodRoleBits): number {
  return (bits.read ? 4 : 0) + (bits.write ? 2 : 0) + (bits.execute ? 1 : 0);
}

export function normalizeOctalPermissions(raw: string): string | null {
  const trimmed = raw.trim().replace(/^0o/i, "");
  if (!/^[0-7]{3,4}$/.test(trimmed)) {
    return null;
  }
  return trimmed.length === 3 ? `0${trimmed}` : trimmed;
}

export function octalToChmodMatrix(rawOctal: string): ChmodMatrixState | null {
  const normalized = normalizeOctalPermissions(rawOctal);
  if (!normalized) return null;
  const special = Number(normalized[0] ?? "0");
  const owner = Number(normalized[1] ?? "0");
  const group = Number(normalized[2] ?? "0");
  const other = Number(normalized[3] ?? "0");
  return {
    specialDigit: special,
    owner: digitToRoleBits(owner),
    group: digitToRoleBits(group),
    other: digitToRoleBits(other),
  };
}

export function chmodMatrixToOctal(matrix: ChmodMatrixState): string {
  const special = Math.max(0, Math.min(7, Math.trunc(matrix.specialDigit))) & 0b111;
  const owner = roleBitsToDigit(matrix.owner);
  const group = roleBitsToDigit(matrix.group);
  const other = roleBitsToDigit(matrix.other);
  return `${special}${owner}${group}${other}`;
}

export function formatSymbolicFromMatrix(matrix: ChmodMatrixState): string {
  const setuid = Boolean(matrix.specialDigit & 0b100);
  const setgid = Boolean(matrix.specialDigit & 0b010);
  const sticky = Boolean(matrix.specialDigit & 0b001);

  const ownerExec = matrix.owner.execute ? (setuid ? "s" : "x") : setuid ? "S" : "-";
  const groupExec = matrix.group.execute ? (setgid ? "s" : "x") : setgid ? "S" : "-";
  const otherExec = matrix.other.execute ? (sticky ? "t" : "x") : sticky ? "T" : "-";

  return [
    matrix.owner.read ? "r" : "-",
    matrix.owner.write ? "w" : "-",
    ownerExec,
    matrix.group.read ? "r" : "-",
    matrix.group.write ? "w" : "-",
    groupExec,
    matrix.other.read ? "r" : "-",
    matrix.other.write ? "w" : "-",
    otherExec,
  ].join("");
}

export function encodeDragPayload(payload: SftpDragPayload): string {
  return JSON.stringify(payload);
}

export function decodeDragPayload(raw: string | null | undefined): SftpDragPayload | null {
  if (!raw) return null;
  try {
    const parsed = JSON.parse(raw) as Partial<SftpDragPayload>;
    if (!parsed || typeof parsed !== "object") return null;
    if (parsed.side !== "local" && parsed.side !== "remote") return null;
    if (typeof parsed.path !== "string" || !parsed.path.startsWith("/")) return null;
    if (typeof parsed.name !== "string" || !parsed.name.trim()) return null;
    if (
      parsed.entryKind !== "file" &&
      parsed.entryKind !== "directory" &&
      parsed.entryKind !== "symlink"
    ) {
      return null;
    }
    return {
      side: parsed.side,
      path: normalizePosixPath(parsed.path, "/"),
      name: parsed.name.trim(),
      entryKind: parsed.entryKind,
      ...(typeof parsed.hostId === "string" && parsed.hostId.trim()
        ? { hostId: parsed.hostId.trim() }
        : {}),
    };
  } catch {
    return null;
  }
}

export function canAcceptPaneDrop(
  targetPane: PaneSide,
  payload: SftpDragPayload | null,
  canTransfer: boolean,
  activeHostId: string | null,
): boolean {
  if (!canTransfer || !activeHostId || !payload) return false;
  if (payload.side === targetPane) return false;
  if (payload.path === "/") return false;
  return true;
}

export function mapLocalEntryToPaneRow(entry: DesktopLocalFileEntry): LocalPaneRow {
  return {
    path: entry.path,
    parentPath: entry.parentPath,
    name: entry.name,
    entryKind: entry.entryKind,
    sizeBytes: entry.sizeBytes,
    modeOctal: entry.modeOctal,
    modeText: entry.modeText,
    modifiedAt: entry.modifiedAt || null,
    isHidden: entry.isHidden,
    isManualStaged: false,
  };
}

function entryKindRank(kind: "file" | "directory" | "symlink"): number {
  if (kind === "directory") return 0;
  if (kind === "symlink") return 1;
  return 2;
}

export function sortLocalPaneRows(
  items: readonly LocalPaneRow[],
  sortInput: VxeSortQueryInput = {},
): LocalPaneRow[] {
  const descriptor = sortInput.sorts?.[0] ?? sortInput.sort;
  const field = descriptor?.field?.trim();
  const order = descriptor?.order?.trim().toLowerCase();
  const factor = order === "desc" ? -1 : 1;

  return [...items].sort((left, right) => {
    const kindDiff = entryKindRank(left.entryKind) - entryKindRank(right.entryKind);
    if (kindDiff !== 0) return kindDiff;

    if (!field || (order !== "asc" && order !== "desc")) {
      return left.name.localeCompare(right.name, undefined, { numeric: true, sensitivity: "base" });
    }

    let cmp = 0;
    switch (field) {
      case "sizeBytes":
        cmp = left.sizeBytes - right.sizeBytes;
        break;
      case "modifiedAt":
        cmp = (left.modifiedAt ?? "").localeCompare(right.modifiedAt ?? "");
        break;
      case "name":
      default:
        cmp = left.name.localeCompare(right.name, undefined, {
          numeric: true,
          sensitivity: "base",
        });
        break;
    }
    if (cmp !== 0) return cmp * factor;
    return left.name.localeCompare(right.name, undefined, { numeric: true, sensitivity: "base" });
  });
}

export function sortRemoteEntries(
  items: readonly DesktopSftpEntry[],
  sortInput: VxeSortQueryInput = {},
): DesktopSftpEntry[] {
  const descriptor = sortInput.sorts?.[0] ?? sortInput.sort;
  const field = descriptor?.field?.trim();
  const order = descriptor?.order?.trim().toLowerCase();
  const factor = order === "desc" ? -1 : 1;

  return [...items].sort((left, right) => {
    const kindDiff = entryKindRank(left.kind) - entryKindRank(right.kind);
    if (kindDiff !== 0) return kindDiff;

    if (!field || (order !== "asc" && order !== "desc")) {
      return left.name.localeCompare(right.name, undefined, { numeric: true, sensitivity: "base" });
    }

    let cmp = 0;
    switch (field) {
      case "sizeBytes":
        cmp = left.sizeBytes - right.sizeBytes;
        break;
      case "permissionsOctal":
        cmp = left.permissionsOctal.localeCompare(right.permissionsOctal);
        break;
      case "updatedAt":
        cmp = (left.updatedAt ?? "").localeCompare(right.updatedAt ?? "");
        break;
      case "name":
      default:
        cmp = left.name.localeCompare(right.name, undefined, {
          numeric: true,
          sensitivity: "base",
        });
        break;
    }
    if (cmp !== 0) return cmp * factor;
    return left.name.localeCompare(right.name, undefined, { numeric: true, sensitivity: "base" });
  });
}
