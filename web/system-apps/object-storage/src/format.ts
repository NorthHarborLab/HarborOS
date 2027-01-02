import type {
  DesktopBucketAccessLevel,
  DesktopStorageBucketDefaultAccess,
  DesktopStorageProvider,
} from "@mistyberry/desktop-sdk";

export function errorMessage(error: unknown, fallback: string): string {
  if (error instanceof Error && error.message.trim()) return error.message;
  return fallback;
}

export function bytesToMiB(bytes: string | number | null | undefined): number {
  const n = Number(bytes ?? 0);
  if (!Number.isFinite(n) || n <= 0) return 256;
  return Math.max(1, Math.round(n / (1024 * 1024)));
}

export function mibToByteString(mib: number): string {
  const safe = Math.max(1, Math.min(5120, Math.round(mib)));
  return String(safe * 1024 * 1024);
}

export function defaultAccessLabel(mode: DesktopStorageBucketDefaultAccess): string {
  return mode === "all-users-read" ? "全员只读" : "仅授权用户";
}

export function accessLevelLabel(level: DesktopBucketAccessLevel): string {
  switch (level) {
    case "read":
      return "只读";
    case "write":
      return "仅上传（投递箱）";
    case "read-write":
      return "读写";
    case "none":
      return "显式拒绝";
  }
}

export function providerLocationSummary(row: DesktopStorageProvider): string {
  if (row.kind === "local") return row.rootPath ?? "—";
  const parts = [row.bucket, row.endpoint].filter(Boolean);
  return parts.length ? parts.join(" · ") : "—";
}
