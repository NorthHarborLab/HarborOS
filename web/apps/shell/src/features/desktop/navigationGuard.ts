import type { DesktopNavigationDirection } from "@desktop/contracts";

const GUARD_STATE_KEY = "__mistyberryNavGuard";
const RECENTER_TIMEOUT_MS = 300;

type GuardSlot = -1 | 0 | 1;

interface GuardHistoryState {
  [GUARD_STATE_KEY]: string;
  slot: GuardSlot;
}

export interface DesktopNavigationGuardOptions {
  /** Invoked whenever the user triggers back or forward via mouse side buttons, browser history, or Alt+Arrow. */
  onNavigate: (direction: DesktopNavigationDirection) => void;
  /** Optional window-like target for testing. Defaults to globalThis.window. */
  targetWindow?: Window;
  /** Optional delay scheduler before dispatching onNavigate after popstate; defaults to queueMicrotask. */
  scheduleDispatch?: (callback: () => void) => void;
}

export interface DesktopNavigationGuard {
  /**
   * Advances the step-by-step sentinel staging when a user gesture occurs
   * (including gestures propagated from cross-origin app iframes via window.focus).
   */
  notifyUserInteraction: () => void;
  /** Stops listening and clears internal timers. */
  stop: () => void;
}

function isGuardState(value: unknown, guardId: string): value is GuardHistoryState {
  if (!value || typeof value !== "object") return false;
  const candidate = value as Record<string, unknown>;
  return (
    candidate[GUARD_STATE_KEY] === guardId &&
    (candidate.slot === -1 || candidate.slot === 0 || candidate.slot === 1)
  );
}

function isShortcutBlockedTarget(target: EventTarget | null): boolean {
  if (!target || typeof Element === "undefined" || !(target instanceof Element)) return false;
  if (
    target.closest(
      "input, textarea, select, [contenteditable=''], [contenteditable='true'], .xterm, .monaco-editor",
    )
  ) {
    return true;
  }
  return target instanceof HTMLElement && target.isContentEditable;
}

function hasUserActivation(win: Window): boolean {
  const nav = win.navigator as Navigator & { userActivation?: { hasBeenActive?: boolean } };
  return Boolean(nav?.userActivation?.hasBeenActive);
}

/**
 * Installs a Chromium-safe History API sentinel on the MistyBerry desktop Shell.
 *
 * Why staged activation matters:
 * Chromium's History Manipulation Intervention marks any history entry that was pushed without
 * a real user gesture occurring *while staying on the preceding entry* as skippable on Back.
 * Therefore we NEVER push multiple entries in a single synchronous burst:
 *   Stage 0 (mount):          replaceState(slot: -1)  -> current entry is the back sentinel.
 *   Stage 1 (1st gesture):    pushState(slot: 0)      -> slot -1 is now non-skippable; stay on center.
 *   Stage 2 (2nd gesture):    pushState(slot: +1), go(-1) -> slot 0 is non-skippable; forward sentinel ready.
 */
export function installDesktopNavigationGuard(
  options: DesktopNavigationGuardOptions,
): DesktopNavigationGuard {
  const win = options.targetWindow ?? window;
  const schedule = options.scheduleDispatch ?? ((fn) => queueMicrotask(fn));
  const guardId = `mistyberry-nav-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`;

  // 0 = sitting on -1 (back sentinel), 1 = sitting on 0 (back armed), 2 = sitting on 0 (back + forward armed)
  let stage: 0 | 1 | 2 = 0;
  let stopped = false;
  let recentering = false;
  let recenterTimer: ReturnType<typeof setTimeout> | undefined;

  function currentUrl(): string {
    const loc = win.location;
    return `${loc.pathname}${loc.search}${loc.hash}` || "/";
  }

  function makeState(slot: GuardSlot): GuardHistoryState {
    return { [GUARD_STATE_KEY]: guardId, slot };
  }

  function clearRecenterTimer(): void {
    if (recenterTimer !== undefined) {
      clearTimeout(recenterTimer);
      recenterTimer = undefined;
    }
  }

  function markRecentering(): void {
    recentering = true;
    clearRecenterTimer();
    recenterTimer = setTimeout(() => {
      recentering = false;
      recenterTimer = undefined;
    }, RECENTER_TIMEOUT_MS);
  }

  function initBackSlot(): void {
    const history = win.history;
    if (!history || typeof history.replaceState !== "function") return;
    try {
      history.replaceState(makeState(-1), "", currentUrl());
      stage = 0;
    } catch {
      // Ignore restricted history APIs.
    }
  }

  function advanceStage(): void {
    if (stopped || recentering || stage >= 2) return;
    const history = win.history;
    if (!history || typeof history.pushState !== "function") return;
    const url = currentUrl();
    try {
      if (stage === 0) {
        // Entry -1 has now received a real user gesture -> Chromium marks it non-skippable.
        history.pushState(makeState(0), "", url);
        stage = 1;
        return;
      }
      if (stage === 1) {
        // Entry 0 has now received a real user gesture -> push forward sentinel and step back to 0.
        history.pushState(makeState(1), "", url);
        stage = 2;
        markRecentering();
        history.go(-1);
      }
    } catch {
      recentering = false;
      clearRecenterTimer();
    }
  }

  function handlePopState(event: PopStateEvent): void {
    if (stopped) return;
    const state = event.state;

    if (isGuardState(state, guardId)) {
      if (state.slot === 0) {
        recentering = false;
        clearRecenterTimer();
        return;
      }
      const direction: DesktopNavigationDirection = state.slot < 0 ? "back" : "forward";
      const delta = -state.slot;
      markRecentering();
      try {
        win.history.go(delta);
      } catch {
        recentering = false;
        clearRecenterTimer();
      }
      schedule(() => {
        if (!stopped) options.onNavigate(direction);
      });
      return;
    }

    // Fallback if a same-document entry outside this guard was reached.
    if (!recentering) {
      initBackSlot();
      if (hasUserActivation(win)) advanceStage();
      schedule(() => {
        if (!stopped) options.onNavigate("back");
      });
    }
  }

  function notifyUserInteraction(): void {
    if (stopped || recentering || stage >= 2) return;
    advanceStage();
  }

  function handleKeyDown(event: KeyboardEvent): void {
    if (stopped) return;
    notifyUserInteraction();
    if (
      event.altKey &&
      !event.ctrlKey &&
      !event.metaKey &&
      !event.shiftKey &&
      !event.repeat &&
      !event.defaultPrevented &&
      (event.key === "ArrowLeft" || event.key === "ArrowRight") &&
      !isShortcutBlockedTarget(event.target)
    ) {
      event.preventDefault();
      options.onNavigate(event.key === "ArrowLeft" ? "back" : "forward");
    }
  }

  win.addEventListener("popstate", handlePopState);
  win.addEventListener("pointerdown", notifyUserInteraction, true);
  win.addEventListener("keydown", handleKeyDown, true);

  initBackSlot();
  if (hasUserActivation(win)) {
    // User already interacted before DesktopView mounted (e.g., clicked Login button).
    advanceStage();
  }

  function stop(): void {
    if (stopped) return;
    stopped = true;
    recentering = false;
    clearRecenterTimer();
    win.removeEventListener("popstate", handlePopState);
    win.removeEventListener("pointerdown", notifyUserInteraction, true);
    win.removeEventListener("keydown", handleKeyDown, true);
  }

  return { notifyUserInteraction, stop };
}
