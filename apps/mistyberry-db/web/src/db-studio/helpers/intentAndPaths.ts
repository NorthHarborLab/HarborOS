import { parseAppIntent, type DesktopOpenParams } from "@mistyberry/desktop-sdk";

// Incoming paths are only hints for the OS dialog. Only grant tokens reach the backend.
export function sqliteDialogHint(raw: string): { ok: boolean; filePath: string } {
  const filePath = typeof raw === "string" ? raw.trim() : "";
  return { ok: !!filePath && filePath.length <= 4096 && !/[\0\r\n]/.test(filePath), filePath };
}

export function resolveOpenSqliteFileIntent(
  params?: DesktopOpenParams | null,
): { filePath: string } | null {
  const parsed = parseAppIntent(params);
  if (!parsed || parsed.intent !== "open-sqlite-file") {
    return null;
  }
  const check = sqliteDialogHint(parsed.filePath);
  if (!check.ok) {
    return null;
  }
  return { filePath: check.filePath };
}

export function parentDirectory(filePath: string): string | undefined {
  const end = Math.max(filePath.lastIndexOf("/"), filePath.lastIndexOf("\\"));
  if (end < 0) return undefined;
  return filePath.slice(0, end === 0 || (end === 2 && filePath[1] === ":") ? end + 1 : end);
}

export function extractFileNameFromPath(filePath: string): string {
  const normalized = filePath.replace(/\\/g, "/").replace(/\/+$/, "");
  const slashIndex = normalized.lastIndexOf("/");
  return slashIndex >= 0 ? normalized.slice(slashIndex + 1) || normalized : normalized;
}

export function formatByteSize(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return "0 B";
  if (bytes < 1024) return `${Math.round(bytes)} B`;
  const kib = bytes / 1024;
  if (kib < 1024) return `${kib.toFixed(1)} KiB`;
  const mib = kib / 1024;
  if (mib < 1024) return `${mib.toFixed(2)} MiB`;
  const gib = mib / 1024;
  return `${gib.toFixed(2)} GiB`;
}
