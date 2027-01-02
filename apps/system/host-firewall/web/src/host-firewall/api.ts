import type { DesktopSudoStatus } from "@mistyberry/desktop-sdk";
import { ROLLBACK_TOKEN_STORAGE_KEY } from "./definitions/constants";

export function computeSudoRemainingSeconds(
  status: DesktopSudoStatus | undefined,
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

export function isUserCancelledError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const code = (error as { code?: unknown }).code;
  return code === "USER_CANCELLED";
}

export function isSudoElevationRequiredError(error: unknown): boolean {
  if (!error || typeof error !== "object") return false;
  const record = error as { code?: unknown; status?: unknown; message?: unknown };
  const code = typeof record.code === "string" ? record.code.toLowerCase() : "";
  if (code === "sudo_elevation_required" || code === "sudo-elevation-required") {
    return true;
  }
  const message = typeof record.message === "string" ? record.message.toLowerCase() : "";
  if (
    record.status === 403 &&
    (message.includes("sudo_elevation_required") ||
      message.includes("sudo-elevation-required") ||
      message.includes("sudo 提权"))
  ) {
    return true;
  }
  return false;
}

export function errorMessage(error: unknown, fallback: string): string {
  if (error instanceof Error && error.message.trim()) return error.message;
  return fallback;
}

export interface SudoAutoElevateOptions<T> {
  isCurrentlyElevated: () => boolean;
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
  onElevated?: (status: DesktopSudoStatus) => void;
  reason: string;
  operation: () => Promise<T>;
}

export async function executeWithSudoAutoElevation<T>(
  options: SudoAutoElevateOptions<T>,
): Promise<T> {
  let elevatedInThisTurn = false;

  if (!options.isCurrentlyElevated()) {
    const status = await options.requestElevation(options.reason);
    options.onElevated?.(status);
    elevatedInThisTurn = true;
  }

  try {
    return await options.operation();
  } catch (error) {
    if (!elevatedInThisTurn && isSudoElevationRequiredError(error)) {
      const status = await options.requestElevation(options.reason);
      options.onElevated?.(status);
      return await options.operation();
    }
    throw error;
  }
}

export function saveCachedRollbackToken(token: string, expiresAt: string | null): void {
  try {
    if (typeof sessionStorage === "undefined") return;
    sessionStorage.setItem(
      ROLLBACK_TOKEN_STORAGE_KEY,
      JSON.stringify({ token, expiresAt, savedAt: Date.now() }),
    );
  } catch {
    // Ignore storage restriction inside sandboxed test runners
  }
}

export function readCachedRollbackToken(nowMs = Date.now()): string | null {
  try {
    if (typeof sessionStorage === "undefined") return null;
    const raw = sessionStorage.getItem(ROLLBACK_TOKEN_STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as { token?: unknown; expiresAt?: unknown };
    if (typeof parsed.token !== "string" || !parsed.token.trim()) return null;
    if (typeof parsed.expiresAt === "string") {
      const exp = Date.parse(parsed.expiresAt);
      if (Number.isFinite(exp) && exp <= nowMs) {
        sessionStorage.removeItem(ROLLBACK_TOKEN_STORAGE_KEY);
        return null;
      }
    }
    return parsed.token.trim();
  } catch {
    return null;
  }
}

export function clearCachedRollbackToken(): void {
  try {
    if (typeof sessionStorage === "undefined") return;
    sessionStorage.removeItem(ROLLBACK_TOKEN_STORAGE_KEY);
  } catch {
    // Ignore storage restriction
  }
}
