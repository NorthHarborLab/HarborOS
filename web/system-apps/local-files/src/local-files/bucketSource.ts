import type {
  DesktopBucketAccessSummary,
  DesktopBucketEntry,
  DesktopBucketSummary,
  DesktopLocalFileEntry,
  DesktopLocalFileMediaKind,
} from "@mistyberry/desktop-sdk";

const BUCKET_PREFIX = "bucket://";

export interface ParsedBucketPath {
  bucketKey: string;
  entryId: string | null;
}

export function isBucketPath(path: string | null | undefined): boolean {
  return typeof path === "string" && path.startsWith(BUCKET_PREFIX);
}

export function parseBucketPath(path: string | null | undefined): ParsedBucketPath | null {
  if (!isBucketPath(path)) return null;
  const rest = path!.slice(BUCKET_PREFIX.length).replace(/\/+$/, "");
  if (!rest) return null;
  const slash = rest.indexOf("/");
  if (slash < 0) {
    return { bucketKey: rest, entryId: null };
  }
  const bucketKey = rest.slice(0, slash);
  const entryId = rest.slice(slash + 1).trim();
  if (!bucketKey) return null;
  return { bucketKey, entryId: entryId || null };
}

export function formatBucketPath(bucketKey: string, entryId?: string | null): string {
  return entryId ? `${BUCKET_PREFIX}${bucketKey}/${entryId}` : `${BUCKET_PREFIX}${bucketKey}`;
}

export function extractFileExtension(name: string): string {
  const dot = name.lastIndexOf(".");
  if (dot <= 0 || dot === name.length - 1) return "";
  return name.slice(dot).toLowerCase();
}

export function bucketEntryToLocalRow(
  bucketKey: string,
  entry: DesktopBucketEntry,
  canWrite: boolean,
): DesktopLocalFileEntry {
  const isFolder = entry.kind === "folder";
  return {
    path: formatBucketPath(bucketKey, entry.id),
    parentPath: formatBucketPath(bucketKey, entry.parentId),
    name: entry.name,
    extension: isFolder ? "" : extractFileExtension(entry.name),
    entryKind: isFolder ? "directory" : "file",
    sizeBytes: isFolder ? 0 : Number(entry.size ?? 0) || 0,
    sizeIndexed: false,
    recursiveFileCount: 0,
    recursiveDirectoryCount: 0,
    unixMode: null,
    modeText: isFolder ? "目录" : "对象",
    modeOctal: "",
    ownerName: "",
    groupName: "",
    isHidden: false,
    isReadOnly: !canWrite,
    writable: canWrite,
    symlinkTarget: null,
    contentType: entry.contentType ?? (isFolder ? "inode/directory" : "application/octet-stream"),
    modifiedAt: entry.updatedAt,
  };
}

export function bucketAccessBadge(access: DesktopBucketAccessSummary): string {
  if (access.writeOnlyDropBox) return "仅上传";
  if (access.canRead && access.canWrite && access.canDelete) return "完全控制";
  if (access.canRead && access.canWrite) return "读写";
  if (access.canRead) return "只读";
  return "无权限";
}

export function bucketProviderLabel(kind: string): string {
  switch (kind) {
    case "local":
      return "本地存储";
    case "cloudflare-r2":
      return "Cloudflare R2";
    case "tencent-cos":
      return "腾讯云 COS";
    case "alibaba-oss":
      return "阿里云 OSS";
    case "s3-compatible":
      return "S3 兼容";
    default:
      return kind;
  }
}

export function detectBucketMediaKind(
  contentType: string | null,
  name: string,
): DesktopLocalFileMediaKind {
  const mime = (contentType ?? "").toLowerCase();
  if (mime.startsWith("video/")) return "video";
  if (mime.startsWith("audio/")) return "audio";
  if (mime.startsWith("image/")) return "image";
  const ext = extractFileExtension(name);
  if ([".mp4", ".webm", ".mkv", ".mov", ".m4v", ".ogv"].includes(ext)) return "video";
  if ([".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".opus"].includes(ext)) return "audio";
  return "image";
}

export function normalizeMountedBucketKeys(
  stored: unknown,
  available: readonly DesktopBucketSummary[],
): string[] {
  const valid = new Set(available.map((item) => item.key));
  if (!Array.isArray(stored)) {
    return available.map((item) => item.key);
  }
  const filtered = stored.filter(
    (item): item is string => typeof item === "string" && valid.has(item),
  );
  return [...new Set(filtered)];
}
