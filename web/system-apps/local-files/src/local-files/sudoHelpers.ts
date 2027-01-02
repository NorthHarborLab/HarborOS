import type { DesktopSudoStatus } from "@mistyberry/desktop-sdk";

export function computeSudoRemainingSeconds(
  status: Pick<DesktopSudoStatus, "elevated" | "elevatedUntil" | "remainingSeconds"> | undefined,
  nowMs = Date.now(),
): number {
  if (!status || !status.elevated) return 0;
  if (status.elevatedUntil) {
    const parsed = Date.parse(status.elevatedUntil);
    if (Number.isFinite(parsed)) {
      return Math.max(0, Math.ceil((parsed - nowMs) / 1_000));
    }
  }
  return Math.max(0, Math.trunc(status.remainingSeconds));
}

export function formatCountdownMmSs(totalSeconds: number): string {
  const safe = Math.max(0, Math.trunc(totalSeconds));
  const minutes = Math.floor(safe / 60);
  const seconds = safe % 60;
  return `${String(minutes).padStart(2, "0")}:${String(seconds).padStart(2, "0")}`;
}

export function detectLineEnding(text: string): "CRLF" | "LF" {
  return text.includes("\r\n") ? "CRLF" : "LF";
}

export function countTextLines(text: string): number {
  if (!text) return 1;
  let count = 1;
  for (let i = 0; i < text.length; i++) {
    if (text[i] === "\n") count++;
  }
  return count;
}

export function buildSafeSvgDataUri(svgSource: string): string {
  return `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svgSource)}`;
}

export function isUserCancelledError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  return (error as { code?: unknown }).code === "USER_CANCELLED";
}

export function isSudoElevationRequiredError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const record = error as { code?: unknown; status?: unknown; message?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  if (code === "sudo_elevation_required" || code === "sudo-elevation-required") {
    return true;
  }
  const message = typeof record.message === "string" ? record.message.toLowerCase() : "";
  return (
    record.status === 403 &&
    (message.includes("sudo_elevation_required") ||
      message.includes("sudo-elevation-required") ||
      message.includes("sudo 提权"))
  );
}

/**
 * Determines whether a preview/media-ticket read error can be resolved by prompting
 * interactive Sudo elevation and retrying with `sudo: true`.
 */
export function isPreviewSudoRetryableError(
  error: unknown,
  allowSudo: boolean,
  alreadyUsingSudo: boolean,
): boolean {
  if (isSudoElevationRequiredError(error)) {
    return true;
  }
  if (!allowSudo || alreadyUsingSudo || !error || typeof error !== "object") {
    return false;
  }
  const record = error as { code?: unknown; status?: unknown; message?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  if (code === "local-file-os-denied" || code === "local-file-outside-home") {
    return true;
  }
  const message = typeof record.message === "string" ? record.message.toLowerCase() : "";
  return (
    record.status === 403 &&
    (message.includes("local-file-os-denied") ||
      message.includes("local-file-outside-home") ||
      message.includes("拒绝访问"))
  );
}

export function isLocalFileConflictError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const record = error as { code?: unknown; status?: unknown; message?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  if (code === "local-file-conflict" || code === "local_file_conflict" || code === "conflict") {
    return true;
  }
  if (record.status === 409 && code !== "busy") {
    return true;
  }
  const message = typeof record.message === "string" ? record.message.toLowerCase() : "";
  return message.includes("local-file-conflict") || message.includes("并发冲突");
}

export interface LocalSudoRetryOptions<T> {
  sudoMode: boolean;
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
  onElevated?: (status: DesktopSudoStatus) => void;
  reason: string;
  run: (sudo: boolean) => Promise<T>;
}

/**
 * Runs a `storageAdmin.local*` operation with `sudoMode`, and if the backend responds
 * with `403 sudo_elevation_required`, prompts `client.sudo.requestElevation` and retries once
 * with `sudo: true`.
 */
export async function runWithLocalSudoRetry<T>(options: LocalSudoRetryOptions<T>): Promise<T> {
  try {
    return await options.run(options.sudoMode);
  } catch (error) {
    if (isSudoElevationRequiredError(error)) {
      const status = await options.requestElevation(options.reason);
      options.onElevated?.(status);
      return await options.run(true);
    }
    throw error;
  }
}
