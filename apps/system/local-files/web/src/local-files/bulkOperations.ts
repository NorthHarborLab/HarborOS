import type {
  DesktopLocalArchiveConflictPolicy,
  DesktopLocalArchiveFormat,
  DesktopLocalArchiveJob,
  DesktopLocalFileEntry,
  DesktopStorageAdmin,
} from "@mistyberry/desktop-sdk";
import { normalizePosixPath, splitPosixParentAndBase } from "./intents";

export const SUDO_BULK_UNSUPPORTED_TITLE = "当前版本仅支持以普通进程用户身份执行压缩解压与分片上传";

export const ARCHIVE_FORMAT_OPTIONS: ReadonlyArray<{
  value: DesktopLocalArchiveFormat;
  label: string;
  extension: string;
}> = [
  { value: "zip", label: "ZIP 归档 (.zip)", extension: ".zip" },
  { value: "tar.gz", label: "GZip 压缩 TAR (.tar.gz)", extension: ".tar.gz" },
  { value: "tar", label: "TAR 归档 (.tar)", extension: ".tar" },
];

export const EXTRACT_CONFLICT_OPTIONS: ReadonlyArray<{
  value: DesktopLocalArchiveConflictPolicy;
  label: string;
}> = [
  { value: "rename", label: "自动重命名（生成副本）" },
  { value: "skip", label: "跳过同名已存在文件" },
  { value: "overwrite", label: "覆盖同名文件" },
];

export function resolveSudoBulkGuard(
  sudoElevatedView: boolean,
  normalTitle: string,
): { disabled: boolean; title: string } {
  return sudoElevatedView
    ? { disabled: true, title: SUDO_BULK_UNSUPPORTED_TITLE }
    : { disabled: false, title: normalTitle };
}

/**
 * Detects whether a file entry is an online-browsable/extractable archive (`.zip`, `.tar`, `.tar.gz`, `.tgz`).
 */
export function isSupportedArchiveEntry(
  entry: Pick<DesktopLocalFileEntry, "name" | "entryKind" | "extension">,
): boolean {
  if (entry.entryKind !== "file") return false;
  return detectArchiveSuffix(entry.name, entry.extension) !== null;
}

export function detectArchiveSuffix(
  fileName: string,
  extension?: string | null,
): ".tar.gz" | ".tgz" | ".zip" | ".tar" | null {
  const lowerName = fileName.trim().toLowerCase();
  if (lowerName.endsWith(".tar.gz")) return ".tar.gz";
  if (lowerName.endsWith(".tgz")) return ".tgz";
  if (lowerName.endsWith(".zip")) return ".zip";
  if (lowerName.endsWith(".tar")) return ".tar";

  const lowerExt = (extension ?? "").trim().toLowerCase();
  const normalizedExt = lowerExt ? (lowerExt.startsWith(".") ? lowerExt : `.${lowerExt}`) : "";
  if (normalizedExt === ".tgz") return ".tgz";
  if (normalizedExt === ".zip") return ".zip";
  if (normalizedExt === ".tar") return ".tar";
  return null;
}

export function stripArchiveSuffix(fileName: string): string {
  const trimmed = fileName.trim();
  const suffix = detectArchiveSuffix(trimmed);
  if (!suffix) return trimmed;
  const stem = trimmed.slice(0, trimmed.length - suffix.length).trim();
  return stem || trimmed;
}

export function archiveExtensionForFormat(format: DesktopLocalArchiveFormat): string {
  switch (format) {
    case "zip":
      return ".zip";
    case "tar":
      return ".tar";
    case "tar.gz":
      return ".tar.gz";
  }
}

export function suggestArchiveFileName(
  sources: ReadonlyArray<Pick<DesktopLocalFileEntry, "name">>,
  currentDirectoryPath: string,
  format: DesktopLocalArchiveFormat,
): string {
  const ext = archiveExtensionForFormat(format);
  if (sources.length === 1 && sources[0]?.name.trim()) {
    const base = stripArchiveSuffix(sources[0].name.trim());
    return `${base || "archive"}${ext}`;
  }
  const split = splitPosixParentAndBase(currentDirectoryPath);
  const folderBase = split.baseName.trim() || "archive";
  return `${folderBase}${ext}`;
}

export function switchArchiveFileNameFormat(
  currentFileName: string,
  nextFormat: DesktopLocalArchiveFormat,
): string {
  const trimmed = currentFileName.trim();
  const nextExt = archiveExtensionForFormat(nextFormat);
  if (!trimmed) return `archive${nextExt}`;
  const stem = stripArchiveSuffix(trimmed);
  return `${stem || "archive"}${nextExt}`;
}

export function resolveCompressTargetPath(
  currentDirectoryPath: string,
  rawNameOrPath: string,
  format: DesktopLocalArchiveFormat,
): { ok: true; targetPath: string } | { ok: false; reason: string } {
  const trimmed = rawNameOrPath.trim();
  if (!trimmed || /[\0\r\n]/.test(trimmed)) {
    return { ok: false, reason: "请输入有效的目标归档文件名称" };
  }

  const expectedExt = archiveExtensionForFormat(format);
  const ensureExtension = (value: string): string => {
    const lower = value.toLowerCase();
    if (format === "tar.gz" && (lower.endsWith(".tar.gz") || lower.endsWith(".tgz"))) {
      return value;
    }
    if (lower.endsWith(expectedExt)) {
      return value;
    }
    return `${value}${expectedExt}`;
  };

  if (trimmed.startsWith("/")) {
    const normalized = normalizePosixPath(trimmed);
    if (!normalized || normalized === "/") {
      return { ok: false, reason: "目标归档文件路径不能为根目录" };
    }
    return { ok: true, targetPath: ensureExtension(normalized) };
  }

  if (trimmed.includes("/") || trimmed.includes("\\") || trimmed === "." || trimmed === "..") {
    return { ok: false, reason: "归档文件名不能包含路径分隔符或 '..'，或直接输入完整绝对路径" };
  }

  const cleanDir = normalizePosixPath(currentDirectoryPath) || "/";
  const fileName = ensureExtension(trimmed);
  const joined = cleanDir === "/" ? `/${fileName}` : `${cleanDir}/${fileName}`;
  return { ok: true, targetPath: joined };
}

export function suggestExtractTargetDirectory(
  archiveEntry: Pick<DesktopLocalFileEntry, "name" | "parentPath">,
  fallbackDirectoryPath: string,
): string {
  const baseDir =
    normalizePosixPath(archiveEntry.parentPath || fallbackDirectoryPath) ||
    normalizePosixPath(fallbackDirectoryPath) ||
    "/";
  const folderName = stripArchiveSuffix(archiveEntry.name) || "extracted";
  return baseDir === "/" ? `/${folderName}` : `${baseDir}/${folderName}`;
}

export function computeArchiveJobProgressPercent(
  job: Pick<
    DesktopLocalArchiveJob,
    "status" | "processedBytes" | "totalBytes" | "processedEntries" | "totalEntries"
  >,
): number {
  if (job.status === "completed") return 100;
  if (job.totalBytes > 0) {
    return Math.min(99, Math.max(0, Math.round((job.processedBytes / job.totalBytes) * 100)));
  }
  if (job.totalEntries > 0) {
    return Math.min(99, Math.max(0, Math.round((job.processedEntries / job.totalEntries) * 100)));
  }
  return job.status === "running" ? 5 : 0;
}

export interface PollArchiveJobOptions {
  initialJob: DesktopLocalArchiveJob;
  fetchJob: (jobId: string) => Promise<DesktopLocalArchiveJob>;
  onUpdate?: (job: DesktopLocalArchiveJob) => void;
  intervalMs?: number;
  shouldStop?: () => boolean;
}

function delayMs(ms: number): Promise<void> {
  return new Promise((resolve) => {
    globalThis.setTimeout(resolve, ms);
  });
}

export async function pollArchiveJobUntilSettled(
  options: PollArchiveJobOptions,
): Promise<DesktopLocalArchiveJob> {
  let current = options.initialJob;
  options.onUpdate?.(current);
  const interval = Math.max(50, options.intervalMs ?? 400);

  while (current.status === "running") {
    if (options.shouldStop?.()) {
      return current;
    }
    await delayMs(interval);
    if (options.shouldStop?.()) {
      return current;
    }
    current = await options.fetchJob(current.id);
    options.onUpdate?.(current);
  }

  return current;
}

export interface UploadFileCandidate {
  file: File;
  relativePath: string;
}

export function normalizeUploadRelativePath(
  rawRelativePath: string | null | undefined,
  fallbackFileName: string,
): string {
  const candidate = (rawRelativePath && rawRelativePath.trim()) || fallbackFileName.trim();
  if (!candidate || /[\0\r\n]/.test(candidate)) {
    throw new Error("上传文件名称无效");
  }
  const segments = candidate
    .replaceAll("\\", "/")
    .split("/")
    .map((part) => part.trim())
    .filter((part) => part.length > 0 && part !== ".");

  if (segments.length === 0 || segments.some((part) => part === "..")) {
    throw new Error(`上传相对路径不合法: ${candidate}`);
  }
  return segments.join("/");
}

export function extractUploadCandidatesFromFiles(files: ArrayLike<File>): UploadFileCandidate[] {
  const results: UploadFileCandidate[] = [];
  for (let index = 0; index < files.length; index += 1) {
    const file = files[index];
    if (!file) continue;
    const webkitRel = (file as File & { webkitRelativePath?: string }).webkitRelativePath;
    const relativePath = normalizeUploadRelativePath(webkitRel, file.name);
    results.push({ file, relativePath });
  }
  return results;
}

interface WebkitFileSystemEntry {
  isFile: boolean;
  isDirectory: boolean;
  name: string;
  file?: (success: (file: File) => void, error?: (err: unknown) => void) => void;
  createReader?: () => {
    readEntries: (
      success: (entries: WebkitFileSystemEntry[]) => void,
      error?: (err: unknown) => void,
    ) => void;
  };
}

function readEntryFile(entry: WebkitFileSystemEntry): Promise<File> {
  return new Promise((resolve, reject) => {
    if (!entry.file) {
      reject(new Error(`无法读取拖拽文件 ${entry.name}`));
      return;
    }
    entry.file(resolve, reject);
  });
}

async function readAllDirectoryEntries(
  entry: WebkitFileSystemEntry,
): Promise<WebkitFileSystemEntry[]> {
  if (!entry.createReader) return [];
  const reader = entry.createReader();
  const all: WebkitFileSystemEntry[] = [];
  while (true) {
    const batch = await new Promise<WebkitFileSystemEntry[]>((resolve, reject) => {
      reader.readEntries(resolve, reject);
    });
    if (!batch.length) break;
    all.push(...batch);
  }
  return all;
}

async function collectEntriesRecursively(
  entry: WebkitFileSystemEntry,
  prefix: string,
  sink: UploadFileCandidate[],
): Promise<void> {
  const currentRel = prefix ? `${prefix}/${entry.name}` : entry.name;
  if (entry.isFile) {
    const file = await readEntryFile(entry);
    sink.push({
      file,
      relativePath: normalizeUploadRelativePath(currentRel, file.name),
    });
    return;
  }
  if (entry.isDirectory) {
    const children = await readAllDirectoryEntries(entry);
    for (const child of children) {
      await collectEntriesRecursively(child, currentRel, sink);
    }
  }
}

/**
 * Extracts files and nested directory hierarchies from a browser drag-and-drop `DataTransfer`.
 */
export async function extractUploadCandidatesFromDataTransfer(
  dataTransfer: DataTransfer | null | undefined,
): Promise<UploadFileCandidate[]> {
  if (!dataTransfer) return [];

  const rootEntries: WebkitFileSystemEntry[] = [];
  if (dataTransfer.items && dataTransfer.items.length > 0) {
    for (let i = 0; i < dataTransfer.items.length; i += 1) {
      const item = dataTransfer.items[i] as DataTransferItem & {
        webkitGetAsEntry?: () => WebkitFileSystemEntry | null;
      };
      if (item?.kind === "file" && typeof item.webkitGetAsEntry === "function") {
        const entry = item.webkitGetAsEntry();
        if (entry) {
          rootEntries.push(entry);
        }
      }
    }
  }

  if (rootEntries.length > 0) {
    const collected: UploadFileCandidate[] = [];
    for (const entry of rootEntries) {
      await collectEntriesRecursively(entry, "", collected);
    }
    if (collected.length > 0) {
      return collected;
    }
  }

  return extractUploadCandidatesFromFiles(dataTransfer.files ?? []);
}

export function computeUploadedBytesFromParts(
  uploadedParts: readonly number[],
  chunkSizeBytes: number,
  totalBytes: number,
): number {
  if (totalBytes <= 0 || chunkSizeBytes <= 0) return 0;
  const totalParts = Math.ceil(totalBytes / chunkSizeBytes);
  const seen = new Set<number>();
  let sum = 0;
  for (const part of uploadedParts) {
    if (!Number.isInteger(part) || part < 1 || part > totalParts || seen.has(part)) continue;
    seen.add(part);
    const start = (part - 1) * chunkSizeBytes;
    const end = Math.min(totalBytes, start + chunkSizeBytes);
    if (end > start) {
      sum += end - start;
    }
  }
  return Math.min(totalBytes, sum);
}

export type ResumableUploadApi = Pick<
  DesktopStorageAdmin,
  | "localCreateUploadSession"
  | "localUploadPart"
  | "localCompleteUploadSession"
  | "localAbortUploadSession"
>;

export interface UploadProgressSnapshot {
  sessionId: string;
  targetPath: string;
  chunkSizeBytes: number;
  totalBytes: number;
  uploadedBytes: number;
  totalParts: number;
  uploadedPartsCount: number;
  resumedSkippedParts: number;
}

export interface RunResumableUploadOptions {
  directoryPath: string;
  relativePath: string;
  blob: Blob;
  overwrite?: boolean;
  chunkSizeBytes?: number;
  api: ResumableUploadApi;
  signal?: AbortSignal;
  onProgress?: (snapshot: UploadProgressSnapshot) => void;
}

export function isUploadCancelledError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  return (error as { code?: unknown }).code === "UPLOAD_CANCELLED";
}

function createUploadCancelledError(): Error & { code: string } {
  return Object.assign(new Error("上传已取消"), { code: "UPLOAD_CANCELLED" });
}

/**
 * Executes chunked upload via `Blob.slice(...).arrayBuffer() -> Uint8Array`,
 * automatically skipping `session.uploadedParts` returned by the server for seamless resume.
 * When cancelled via `signal`, aborts the server session; when an IO/network error occurs,
 * leaves the server session intact so subsequent retry resumes from remaining parts.
 */
export async function runResumableUploadTask(
  options: RunResumableUploadOptions,
): Promise<{ targetPath: string; sizeBytes: number; resumedSkippedParts: number }> {
  if (options.signal?.aborted) {
    throw createUploadCancelledError();
  }

  const cleanRel = normalizeUploadRelativePath(options.relativePath, "upload.bin");
  const totalBytes = options.blob.size;
  const session = await options.api.localCreateUploadSession({
    directoryPath: options.directoryPath,
    relativePath: cleanRel,
    totalBytes,
    ...(options.chunkSizeBytes !== undefined ? { chunkSizeBytes: options.chunkSizeBytes } : {}),
    overwrite: options.overwrite ?? true,
  });

  const abortOnCancel = async (): Promise<never> => {
    try {
      await options.api.localAbortUploadSession(session.sessionId);
    } catch {
      // Best-effort cleanup of server partial upload session on user cancellation.
    }
    throw createUploadCancelledError();
  };

  if (options.signal?.aborted) {
    return await abortOnCancel();
  }

  const uploadedSet = new Set<number>(
    session.uploadedParts.filter((part) => part >= 1 && part <= session.totalParts),
  );
  const resumedSkippedParts = uploadedSet.size;

  const emitProgress = (): void => {
    const partsArray = Array.from(uploadedSet);
    options.onProgress?.({
      sessionId: session.sessionId,
      targetPath: session.targetPath,
      chunkSizeBytes: session.chunkSizeBytes,
      totalBytes,
      uploadedBytes:
        totalBytes === 0
          ? 0
          : computeUploadedBytesFromParts(partsArray, session.chunkSizeBytes, totalBytes),
      totalParts: session.totalParts,
      uploadedPartsCount: uploadedSet.size,
      resumedSkippedParts,
    });
  };

  emitProgress();

  for (let partNumber = 1; partNumber <= session.totalParts; partNumber += 1) {
    if (options.signal?.aborted) {
      return await abortOnCancel();
    }
    if (uploadedSet.has(partNumber)) {
      continue;
    }

    const start = (partNumber - 1) * session.chunkSizeBytes;
    const end = Math.min(totalBytes, start + session.chunkSizeBytes);
    const sliceBuffer = await options.blob.slice(start, end).arrayBuffer();

    if (options.signal?.aborted) {
      return await abortOnCancel();
    }

    const partResult = await options.api.localUploadPart(
      session.sessionId,
      partNumber,
      new Uint8Array(sliceBuffer),
    );
    uploadedSet.add(partNumber);
    for (const reported of partResult.uploadedParts) {
      if (reported >= 1 && reported <= session.totalParts) {
        uploadedSet.add(reported);
      }
    }
    emitProgress();
  }

  if (options.signal?.aborted) {
    return await abortOnCancel();
  }

  const completed = await options.api.localCompleteUploadSession(session.sessionId);
  options.onProgress?.({
    sessionId: session.sessionId,
    targetPath: completed.targetPath,
    chunkSizeBytes: session.chunkSizeBytes,
    totalBytes,
    uploadedBytes: totalBytes,
    totalParts: session.totalParts,
    uploadedPartsCount: session.totalParts,
    resumedSkippedParts,
  });

  return {
    targetPath: completed.targetPath,
    sizeBytes: completed.sizeBytes,
    resumedSkippedParts,
  };
}
