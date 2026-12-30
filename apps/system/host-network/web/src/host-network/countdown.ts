import type { PendingRollback, RollbackCountdownState } from "./types";

export const DEFAULT_ROLLBACK_WINDOW_SECONDS = 30;

export function createIdleCountdown(): RollbackCountdownState {
  return {
    open: false,
    rollbackToken: null,
    reason: null,
    expiresAtMs: 0,
    remainingSeconds: 0,
    totalSeconds: DEFAULT_ROLLBACK_WINDOW_SECONDS,
    expired: false,
  };
}

export function syncCountdownFromPendingRollback(
  pending: PendingRollback | null | undefined,
  cachedToken: string | null = null,
  nowMs = Date.now(),
): RollbackCountdownState {
  if (!pending) {
    return createIdleCountdown();
  }
  const serverRemaining = Math.max(0, Math.ceil(pending.remainingSeconds || 0));
  const expiresAtMs =
    pending.expiresAtUnixMs &&
    Number.isFinite(pending.expiresAtUnixMs) &&
    pending.expiresAtUnixMs > 0
      ? pending.expiresAtUnixMs
      : nowMs + serverRemaining * 1_000;
  const computedRemaining = Math.max(0, Math.ceil((expiresAtMs - nowMs) / 1_000));
  const remainingSeconds =
    pending.expiresAtUnixMs && pending.expiresAtUnixMs > 0 ? computedRemaining : serverRemaining;
  const totalSeconds = Math.max(DEFAULT_ROLLBACK_WINDOW_SECONDS, remainingSeconds);
  const token = pending.rollbackToken?.trim() || cachedToken?.trim() || null;

  return {
    open: true,
    rollbackToken: token,
    reason: pending.reason?.trim() || null,
    expiresAtMs,
    remainingSeconds,
    totalSeconds,
    expired: remainingSeconds <= 0,
  };
}

export function tickCountdown(
  current: RollbackCountdownState,
  nowMs = Date.now(),
): RollbackCountdownState {
  if (!current.open) return current;
  const remainingSeconds = Math.max(0, Math.ceil((current.expiresAtMs - nowMs) / 1_000));
  return {
    ...current,
    remainingSeconds,
    expired: remainingSeconds <= 0,
  };
}

export function computeCountdownProgress(current: RollbackCountdownState): number {
  if (!current.open || current.totalSeconds <= 0) return 0;
  return Math.min(1, Math.max(0, current.remainingSeconds / current.totalSeconds));
}
