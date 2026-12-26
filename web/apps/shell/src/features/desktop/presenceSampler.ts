import type { DesktopPresenceActivity, DesktopPresenceSnapshot } from "@desktop/contracts";

export interface PresenceSamplerOptions {
  idleThresholdMs?: number;
  tickIntervalMs?: number;
  now?: () => number;
  target?: Pick<EventTarget, "addEventListener" | "removeEventListener">;
  doc?: Pick<Document, "hidden" | "addEventListener" | "removeEventListener" | "hasFocus">;
  onChange?: (snapshot: DesktopPresenceSnapshot) => void;
}

export interface PresenceSampler {
  start(): void;
  stop(): void;
  setLocked(locked: boolean): void;
  getSnapshot(): DesktopPresenceSnapshot;
  subscribe(listener: (snapshot: DesktopPresenceSnapshot) => void): () => void;
}

/**
 * Privacy-safe local presence sampler.
 * Tracks only pointer activity timestamps,
 * combined with document visibility, window focus, and lock state.
 */
export function createPresenceSampler(options: PresenceSamplerOptions = {}): PresenceSampler {
  const idleThresholdMs = options.idleThresholdMs ?? 120_000;
  const tickIntervalMs = options.tickIntervalMs ?? 15_000;
  const now = options.now ?? (() => Date.now());
  const listeners = new Set<(snapshot: DesktopPresenceSnapshot) => void>();
  if (options.onChange) listeners.add(options.onChange);

  let started = false;
  let locked = false;
  let lastActivityAt = now();
  let windowFocused = true;
  let hidden = false;
  let tickTimer: ReturnType<typeof setInterval> | undefined;
  let lastEmittedState: DesktopPresenceActivity | undefined;
  let lastEmittedFocused: boolean | undefined;

  let target: PresenceSamplerOptions["target"];
  let doc: PresenceSamplerOptions["doc"];

  const computeState = (currentMs: number): DesktopPresenceActivity => {
    if (locked) return "locked";
    if (hidden) return "idle";
    return currentMs - lastActivityAt >= idleThresholdMs ? "idle" : "active";
  };

  const buildSnapshot = (currentMs = now()): DesktopPresenceSnapshot => {
    const idleSeconds = Math.max(0, Math.floor((currentMs - lastActivityAt) / 1000));
    return {
      state: computeState(currentMs),
      idleSeconds,
      windowFocused,
      sampledAt: new Date(currentMs).toISOString(),
    };
  };

  const emitIfChanged = (force = false) => {
    const snapshot = buildSnapshot();
    if (
      !force &&
      snapshot.state === lastEmittedState &&
      snapshot.windowFocused === lastEmittedFocused
    ) {
      return;
    }
    lastEmittedState = snapshot.state;
    lastEmittedFocused = snapshot.windowFocused;
    for (const listener of listeners) {
      listener(snapshot);
    }
  };

  const recordActivityTimestamp = () => {
    lastActivityAt = now();
    emitIfChanged();
  };

  const onVisibilityChange = () => {
    hidden = Boolean(doc?.hidden);
    emitIfChanged();
  };

  const onFocus = () => {
    windowFocused = true;
    emitIfChanged();
  };

  const onBlur = () => {
    windowFocused = false;
    emitIfChanged();
  };

  function start() {
    if (started) return;
    started = true;
    lastActivityAt = now();
    target = options.target ?? (typeof window !== "undefined" ? window : undefined);
    doc = options.doc ?? (typeof document !== "undefined" ? document : undefined);
    hidden = Boolean(doc?.hidden);
    windowFocused = typeof doc?.hasFocus === "function" ? doc.hasFocus() : true;
    target?.addEventListener("mousemove", recordActivityTimestamp, { passive: true });
    target?.addEventListener("pointerdown", recordActivityTimestamp, { passive: true });
    target?.addEventListener("focus", onFocus);
    target?.addEventListener("blur", onBlur);
    doc?.addEventListener("visibilitychange", onVisibilityChange);
    tickTimer = setInterval(() => emitIfChanged(), tickIntervalMs);
    emitIfChanged(true);
  }

  function stop() {
    if (!started) return;
    started = false;
    if (tickTimer !== undefined) {
      clearInterval(tickTimer);
      tickTimer = undefined;
    }
    target?.removeEventListener("mousemove", recordActivityTimestamp);
    target?.removeEventListener("pointerdown", recordActivityTimestamp);
    target?.removeEventListener("focus", onFocus);
    target?.removeEventListener("blur", onBlur);
    doc?.removeEventListener("visibilitychange", onVisibilityChange);
    target = undefined;
    doc = undefined;
  }

  function setLocked(value: boolean) {
    if (locked === value) return;
    locked = value;
    emitIfChanged(true);
  }

  function subscribe(listener: (snapshot: DesktopPresenceSnapshot) => void) {
    listeners.add(listener);
    return () => {
      listeners.delete(listener);
    };
  }

  return {
    start,
    stop,
    setLocked,
    getSnapshot: () => buildSnapshot(),
    subscribe,
  };
}
