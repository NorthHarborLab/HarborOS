export interface SharedChartTheme {
  accent: string;
  success: string;
  warning: string;
  danger: string;
  info: string;
  border: string;
  text: string;
  textMuted: string;
  surface: string;
  surfaceElevated: string;
}

type FrameCallback = (nowPerf: number) => boolean;
type ThemeListener = () => void;

const activeCallbacks = new Set<FrameCallback>();
const themeListeners = new Set<ThemeListener>();

let rafId: number | undefined;
let cachedTheme: SharedChartTheme | undefined;
let themeObserver: MutationObserver | undefined;
let motionQuery: MediaQueryList | undefined;
let reducedMotion = false;
let initializedGlobals = false;

function readToken(styles: CSSStyleDeclaration, name: string, fallback = "currentColor"): string {
  return styles.getPropertyValue(name).trim() || fallback;
}

function refreshThemeCache(): void {
  if (typeof document === "undefined" || typeof getComputedStyle !== "function") return;
  const styles = getComputedStyle(document.documentElement);
  cachedTheme = {
    accent: readToken(styles, "--accent"),
    success: readToken(styles, "--success"),
    warning: readToken(styles, "--warning"),
    danger: readToken(styles, "--danger"),
    info: readToken(styles, "--info"),
    border: readToken(styles, "--border"),
    text: readToken(styles, "--text"),
    textMuted: readToken(styles, "--text-muted"),
    surface: readToken(styles, "--surface"),
    surfaceElevated: readToken(styles, "--surface-elevated"),
  };
}

function notifyThemeListeners(): void {
  refreshThemeCache();
  for (const listener of themeListeners) {
    listener();
  }
}

function onMotionChange(event: MediaQueryListEvent): void {
  reducedMotion = event.matches;
  notifyThemeListeners();
}

function onVisibilityChange(): void {
  if (typeof document === "undefined") return;
  if (document.hidden) {
    if (rafId !== undefined) {
      cancelAnimationFrame(rafId);
      rafId = undefined;
    }
    return;
  }
  for (const listener of themeListeners) {
    listener();
  }
  ensureFrameLoop();
}

function ensureGlobalObservers(): void {
  if (initializedGlobals || typeof window === "undefined" || typeof document === "undefined") {
    return;
  }
  initializedGlobals = true;
  refreshThemeCache();

  if (typeof MutationObserver !== "undefined") {
    themeObserver = new MutationObserver(() => {
      notifyThemeListeners();
    });
    themeObserver.observe(document.documentElement, {
      attributeFilter: ["data-theme", "style", "class"],
    });
  }

  if (typeof window.matchMedia === "function") {
    motionQuery = window.matchMedia("(prefers-reduced-motion: reduce)");
    reducedMotion = motionQuery.matches;
    motionQuery.addEventListener("change", onMotionChange);
  }

  document.addEventListener("visibilitychange", onVisibilityChange);
}

function stepFrame(nowPerf: number): void {
  rafId = undefined;
  if (typeof document !== "undefined" && document.hidden) {
    return;
  }
  for (const callback of [...activeCallbacks]) {
    const keepGoing = callback(nowPerf);
    if (!keepGoing) {
      activeCallbacks.delete(callback);
    }
  }
  if (activeCallbacks.size > 0) {
    rafId = requestAnimationFrame(stepFrame);
  }
}

function ensureFrameLoop(): void {
  if (
    rafId !== undefined ||
    activeCallbacks.size === 0 ||
    typeof requestAnimationFrame !== "function" ||
    (typeof document !== "undefined" && document.hidden)
  ) {
    return;
  }
  rafId = requestAnimationFrame(stepFrame);
}

export function getSharedChartTheme(): SharedChartTheme {
  ensureGlobalObservers();
  if (!cachedTheme) {
    refreshThemeCache();
  }
  return (
    cachedTheme ?? {
      accent: "currentColor",
      success: "currentColor",
      warning: "currentColor",
      danger: "currentColor",
      info: "currentColor",
      border: "currentColor",
      text: "currentColor",
      textMuted: "currentColor",
      surface: "transparent",
      surfaceElevated: "transparent",
    }
  );
}

export function isReducedMotionPreferred(): boolean {
  ensureGlobalObservers();
  return reducedMotion;
}

export function scheduleChartAnimation(callback: FrameCallback): void {
  ensureGlobalObservers();
  activeCallbacks.add(callback);
  ensureFrameLoop();
}

export function unscheduleChartAnimation(callback: FrameCallback): void {
  activeCallbacks.delete(callback);
  if (activeCallbacks.size === 0 && rafId !== undefined) {
    cancelAnimationFrame(rafId);
    rafId = undefined;
  }
}

export function subscribeChartThemeOrVisibility(listener: ThemeListener): () => void {
  ensureGlobalObservers();
  themeListeners.add(listener);
  return () => {
    themeListeners.delete(listener);
  };
}
