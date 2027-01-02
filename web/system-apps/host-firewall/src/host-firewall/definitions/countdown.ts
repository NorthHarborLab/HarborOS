import type { DesktopHostFirewallApplyResult, DesktopHostFirewallState } from "@mistyberry/desktop-sdk";
import { DEFAULT_ROLLBACK_TIMEOUT_SECONDS } from "./constants";
import type { RollbackCountdownSnapshot } from "./types";

export function createIdleCountdownState(): RollbackCountdownSnapshot {
  return {
    open: false,
    active: false,
    expired: false,
    rollbackToken: null,
    expiresAtMs: null,
    totalSeconds: DEFAULT_ROLLBACK_TIMEOUT_SECONDS,
    remainingSeconds: 0,
    recoveredFromServer: false,
  };
}

function resolveExpiresAtMs(
  expiresAtIso: string | null | undefined,
  fallbackSeconds: number,
  nowMs: number,
): number {
  if (expiresAtIso) {
    const parsed = Date.parse(expiresAtIso);
    if (Number.isFinite(parsed) && parsed > 0) {
      return parsed;
    }
  }
  return nowMs + Math.max(1, fallbackSeconds) * 1_000;
}

function computeRemainingSeconds(expiresAtMs: number | null, nowMs: number): number {
  if (expiresAtMs === null) return 0;
  return Math.max(0, Math.ceil((expiresAtMs - nowMs) / 1_000));
}

export function startCountdownFromApply(
  result: DesktopHostFirewallApplyResult,
  nowMs = Date.now(),
): RollbackCountdownSnapshot {
  const totalSeconds = Math.max(
    5,
    Math.trunc(result.timeoutSeconds || DEFAULT_ROLLBACK_TIMEOUT_SECONDS),
  );
  const expiresAtMs = resolveExpiresAtMs(result.expiresAt, totalSeconds, nowMs);
  const remainingSeconds = Math.min(
    totalSeconds,
    Math.max(1, computeRemainingSeconds(expiresAtMs, nowMs)),
  );

  return {
    open: true,
    active: true,
    expired: false,
    rollbackToken: result.rollbackToken || null,
    expiresAtMs,
    totalSeconds,
    remainingSeconds,
    recoveredFromServer: false,
  };
}

export function recoverCountdownFromState(
  state: DesktopHostFirewallState,
  cachedToken: string | null,
  nowMs = Date.now(),
): RollbackCountdownSnapshot {
  const pending = state.pendingRollback;
  if (!pending || !pending.active) {
    return createIdleCountdownState();
  }

  const fallbackRemaining = Math.max(1, Math.trunc(pending.remainingSeconds || 1));
  const expiresAtMs = resolveExpiresAtMs(pending.expiresAt, fallbackRemaining, nowMs);
  const remainingSeconds = computeRemainingSeconds(expiresAtMs, nowMs);

  if (remainingSeconds <= 0) {
    return createIdleCountdownState();
  }

  const totalSeconds = Math.max(DEFAULT_ROLLBACK_TIMEOUT_SECONDS, remainingSeconds);
  const token = (pending.rollbackToken || cachedToken || "").trim() || null;

  return {
    open: true,
    active: true,
    expired: false,
    rollbackToken: token,
    expiresAtMs,
    totalSeconds,
    remainingSeconds,
    recoveredFromServer: true,
  };
}

export function tickCountdown(
  snapshot: RollbackCountdownSnapshot,
  nowMs = Date.now(),
): RollbackCountdownSnapshot {
  if (!snapshot.open || !snapshot.active) return snapshot;
  const remainingSeconds = computeRemainingSeconds(snapshot.expiresAtMs, nowMs);
  if (remainingSeconds <= 0) {
    return {
      ...snapshot,
      active: false,
      expired: true,
      remainingSeconds: 0,
    };
  }
  if (remainingSeconds === snapshot.remainingSeconds) return snapshot;
  return {
    ...snapshot,
    remainingSeconds,
  };
}

export function computeCountdownProgress(snapshot: RollbackCountdownSnapshot): number {
  if (!snapshot.open || snapshot.totalSeconds <= 0) return 0;
  const ratio = snapshot.remainingSeconds / snapshot.totalSeconds;
  return Math.min(1, Math.max(0, Number(ratio.toFixed(4))));
}
