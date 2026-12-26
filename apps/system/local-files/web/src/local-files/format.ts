export type PermissionRole = "owner" | "group" | "other";
export type PermissionBit = "r" | "w" | "x";

export interface PermissionMatrix {
  owner: { r: boolean; w: boolean; x: boolean };
  group: { r: boolean; w: boolean; x: boolean };
  other: { r: boolean; w: boolean; x: boolean };
}

export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return "—";
  if (bytes === 0) return "0 B";
  const units = ["B", "KB", "MB", "GB", "TB", "PB"];
  const exponent = Math.min(Math.floor(Math.log(bytes) / Math.log(1024)), units.length - 1);
  const value = bytes / 1024 ** exponent;
  return `${exponent === 0 ? Math.round(value) : value.toFixed(value >= 100 ? 0 : value >= 10 ? 1 : 2)} ${units[exponent]}`;
}

export function modeToMatrix(mode: number): PermissionMatrix {
  const safe = Math.max(0, Math.min(0o777, Math.trunc(mode)));
  return {
    owner: { r: (safe & 0o400) !== 0, w: (safe & 0o200) !== 0, x: (safe & 0o100) !== 0 },
    group: { r: (safe & 0o040) !== 0, w: (safe & 0o020) !== 0, x: (safe & 0o010) !== 0 },
    other: { r: (safe & 0o004) !== 0, w: (safe & 0o002) !== 0, x: (safe & 0o001) !== 0 },
  };
}

export function matrixToMode(matrix: PermissionMatrix): number {
  let mode = 0;
  if (matrix.owner.r) mode |= 0o400;
  if (matrix.owner.w) mode |= 0o200;
  if (matrix.owner.x) mode |= 0o100;
  if (matrix.group.r) mode |= 0o040;
  if (matrix.group.w) mode |= 0o020;
  if (matrix.group.x) mode |= 0o010;
  if (matrix.other.r) mode |= 0o004;
  if (matrix.other.w) mode |= 0o002;
  if (matrix.other.x) mode |= 0o001;
  return mode;
}

export function formatOctal(mode: number): string {
  const safe = Math.max(0, Math.min(0o777, Math.trunc(mode)));
  return `0${safe.toString(8).padStart(3, "0")}`;
}

export function parseOctal(raw: string): number | null {
  const trimmed = raw.trim();
  if (!/^0?[0-7]{3}$/.test(trimmed)) return null;
  const value = Number.parseInt(trimmed, 8);
  return value >= 0 && value <= 0o777 ? value : null;
}

export function formatSymbolic(
  mode: number,
  entryKind: "file" | "directory" | "symlink" = "file",
): string {
  const prefix = entryKind === "symlink" ? "l" : entryKind === "directory" ? "d" : "-";
  const m = modeToMatrix(mode);
  const seg = (s: { r: boolean; w: boolean; x: boolean }) =>
    `${s.r ? "r" : "-"}${s.w ? "w" : "-"}${s.x ? "x" : "-"}`;
  return `${prefix}${seg(m.owner)}${seg(m.group)}${seg(m.other)}`;
}

const IMAGE_EXTENSIONS = new Set([
  ".png",
  ".jpg",
  ".jpeg",
  ".gif",
  ".webp",
  ".svg",
  ".bmp",
  ".ico",
  ".avif",
]);

const VIDEO_EXTENSIONS = new Set([".mp4", ".mkv", ".avi", ".mov", ".webm", ".ogv"]);

const AUDIO_EXTENSIONS = new Set([".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".opus"]);

const ARCHIVE_EXTENSIONS = new Set([
  ".zip",
  ".tar",
  ".gz",
  ".bz2",
  ".xz",
  ".7z",
  ".rar",
  ".tgz",
  ".deb",
  ".rpm",
]);

const CODE_EXTENSIONS = new Set([
  ".ts",
  ".tsx",
  ".mts",
  ".cts",
  ".js",
  ".jsx",
  ".mjs",
  ".cjs",
  ".vue",
  ".cs",
  ".csx",
  ".py",
  ".pyi",
  ".go",
  ".rs",
  ".java",
  ".kt",
  ".kts",
  ".c",
  ".cpp",
  ".cc",
  ".h",
  ".hpp",
  ".sql",
  ".sh",
  ".bash",
  ".zsh",
  ".fish",
  ".ps1",
  ".json",
  ".jsonc",
  ".jsonl",
  ".yaml",
  ".yml",
  ".toml",
  ".ini",
  ".conf",
  ".cfg",
  ".properties",
  ".service",
  ".socket",
  ".timer",
  ".env",
  ".xml",
  ".xaml",
  ".plist",
  ".csproj",
  ".slnx",
  ".props",
  ".targets",
  ".html",
  ".htm",
  ".css",
  ".scss",
  ".less",
]);

const DOCUMENT_EXTENSIONS = new Set([
  ".pdf",
  ".doc",
  ".docx",
  ".xls",
  ".xlsx",
  ".ppt",
  ".pptx",
  ".md",
  ".mdx",
  ".txt",
  ".log",
  ".out",
  ".err",
  ".csv",
  ".tsv",
]);

export function classifyFileKind(
  entryKind: "file" | "directory" | "symlink",
  extension: string,
  name?: string,
): "folder" | "symlink" | "image" | "video" | "audio" | "archive" | "code" | "document" | "file" {
  if (entryKind === "directory") return "folder";
  if (entryKind === "symlink") return "symlink";

  if (name) {
    const lowerName = name.toLowerCase();
    if (
      lowerName === "dockerfile" ||
      lowerName === "containerfile" ||
      lowerName === "makefile" ||
      lowerName === "cmakelists.txt" ||
      lowerName === ".gitignore" ||
      lowerName === ".gitattributes" ||
      lowerName === ".env" ||
      lowerName.startsWith(".env.")
    ) {
      return "code";
    }
    if (lowerName === "readme" || lowerName === "license") {
      return "document";
    }
  }

  const rawExt = extension.trim().toLowerCase();
  const ext = rawExt ? (rawExt.startsWith(".") ? rawExt : `.${rawExt}`) : "";
  if (IMAGE_EXTENSIONS.has(ext)) return "image";
  if (VIDEO_EXTENSIONS.has(ext)) return "video";
  if (AUDIO_EXTENSIONS.has(ext)) return "audio";
  if (ARCHIVE_EXTENSIONS.has(ext)) return "archive";
  if (CODE_EXTENSIONS.has(ext)) return "code";
  if (DOCUMENT_EXTENSIONS.has(ext)) return "document";
  return "file";
}

export function errorMessage(error: unknown, fallback = "操作失败"): string {
  if (error instanceof Error && error.message) return error.message;
  if (error && typeof error === "object" && "message" in error) {
    const msg = (error as { message?: unknown }).message;
    if (typeof msg === "string" && msg.trim()) return msg;
  }
  return fallback;
}
