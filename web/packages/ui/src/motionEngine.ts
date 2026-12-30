export type MotionEase =
  | "linear"
  | "power2.in"
  | "power2.out"
  | "power2.inOut"
  | "power3.in"
  | "power3.out"
  | "power3.inOut";

export type MotionClearProp = "transform" | "opacity" | "willChange" | "transformOrigin";

export interface MotionValues {
  x?: number;
  y?: number;
  scale?: number;
  scaleX?: number;
  scaleY?: number;
  opacity?: number;
}

export interface MotionToOptions extends MotionValues {
  /** Duration in seconds, matching existing UI motion tokens. */
  duration: number;
  ease?: MotionEase;
  overwrite?: boolean | "auto";
  clearProps?: readonly MotionClearProp[];
  onComplete?: () => void;
}

export interface MotionHandle {
  readonly active: boolean;
  kill(): void;
  finish(): void;
}

interface ElementMotionState {
  x: number;
  y: number;
  scaleX: number;
  scaleY: number;
  opacity: number;
}

interface ActiveMotion {
  element: HTMLElement;
  state: ElementMotionState;
  startTime: number;
  durationMs: number;
  ease: (progress: number) => number;
  from: ElementMotionState;
  to: ElementMotionState;
  animatesTransform: boolean;
  animatesOpacity: boolean;
  clearProps?: readonly MotionClearProp[];
  onComplete?: () => void;
  active: boolean;
  handle: MotionHandle;
}

const DEFAULT_CLEAR_PROPS: readonly MotionClearProp[] = ["transform", "opacity", "willChange"];

const EASING_FUNCTIONS: Record<MotionEase, (progress: number) => number> = {
  linear: (t) => t,
  "power2.in": (t) => t * t,
  "power2.out": (t) => 1 - (1 - t) * (1 - t),
  "power2.inOut": (t) => (t < 0.5 ? 2 * t * t : 1 - Math.pow(-2 * t + 2, 2) / 2),
  "power3.in": (t) => t * t * t,
  "power3.out": (t) => 1 - Math.pow(1 - t, 3),
  "power3.inOut": (t) => (t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2),
};

const elementStates = new WeakMap<HTMLElement, ElementMotionState>();
const elementMotions = new WeakMap<HTMLElement, Set<ActiveMotion>>();
const runningMotions = new Set<ActiveMotion>();

let scheduledFrameId: number | undefined;
let scheduledRafFn: ((callback: FrameRequestCallback) => number) | undefined;
let scheduledTimeoutId: ReturnType<typeof setTimeout> | undefined;

function now(): number {
  if (typeof performance !== "undefined" && typeof performance.now === "function") {
    return performance.now();
  }
  return Date.now();
}

function getOrCreateState(element: HTMLElement): ElementMotionState {
  let state = elementStates.get(element);
  if (!state) {
    state = { x: 0, y: 0, scaleX: 1, scaleY: 1, opacity: 1 };
    elementStates.set(element, state);
  }
  return state;
}

function roundValue(value: number): number {
  const rounded = Math.round(value * 10000) / 10000;
  return Object.is(rounded, -0) ? 0 : rounded;
}

function hasTransformKeys(values: MotionValues): boolean {
  return (
    values.x !== undefined ||
    values.y !== undefined ||
    values.scale !== undefined ||
    values.scaleX !== undefined ||
    values.scaleY !== undefined
  );
}

function resolveTargetState(base: ElementMotionState, values: MotionValues): ElementMotionState {
  const scaleX = values.scaleX ?? values.scale ?? base.scaleX;
  const scaleY = values.scaleY ?? values.scale ?? base.scaleY;
  return {
    x: values.x ?? base.x,
    y: values.y ?? base.y,
    scaleX,
    scaleY,
    opacity: values.opacity ?? base.opacity,
  };
}

function applyMotionState(
  element: HTMLElement,
  state: ElementMotionState,
  applyTransform: boolean,
  applyOpacity: boolean,
): void {
  if (applyTransform) {
    const x = roundValue(state.x);
    const y = roundValue(state.y);
    const sx = roundValue(state.scaleX);
    const sy = roundValue(state.scaleY);
    const translate = `translate3d(${x}px, ${y}px, 0)`;
    element.style.transform = sx === 1 && sy === 1 ? translate : `${translate} scale(${sx}, ${sy})`;
  }
  if (applyOpacity) {
    element.style.opacity = String(roundValue(state.opacity));
  }
}

function unregisterMotion(motion: ActiveMotion): void {
  motion.active = false;
  runningMotions.delete(motion);
  const perElement = elementMotions.get(motion.element);
  if (perElement) {
    perElement.delete(motion);
    if (perElement.size === 0) {
      elementMotions.delete(motion.element);
    }
  }
  if (runningMotions.size === 0) {
    cancelScheduledTick();
  }
}

function cancelScheduledTick(): void {
  if (scheduledFrameId !== undefined) {
    if (typeof cancelAnimationFrame === "function") {
      cancelAnimationFrame(scheduledFrameId);
    }
    scheduledFrameId = undefined;
    scheduledRafFn = undefined;
  }
  if (scheduledTimeoutId !== undefined) {
    clearTimeout(scheduledTimeoutId);
    scheduledTimeoutId = undefined;
  }
}

function completeMotion(motion: ActiveMotion): void {
  if (!motion.active) return;
  if (motion.animatesTransform) {
    motion.state.x = motion.to.x;
    motion.state.y = motion.to.y;
    motion.state.scaleX = motion.to.scaleX;
    motion.state.scaleY = motion.to.scaleY;
  }
  if (motion.animatesOpacity) {
    motion.state.opacity = motion.to.opacity;
  }
  applyMotionState(motion.element, motion.state, motion.animatesTransform, motion.animatesOpacity);
  unregisterMotion(motion);
  if (motion.clearProps && motion.clearProps.length > 0) {
    clearMotionStyles(motion.element, motion.clearProps);
  }
  motion.onComplete?.();
}

function stepMotions(timestamp: number): void {
  scheduledFrameId = undefined;
  scheduledRafFn = undefined;
  scheduledTimeoutId = undefined;

  const snapshot = [...runningMotions];
  for (const motion of snapshot) {
    if (!motion.active) continue;
    const elapsed = Math.max(0, timestamp - motion.startTime);
    const rawProgress = motion.durationMs <= 0 ? 1 : Math.min(1, elapsed / motion.durationMs);
    if (rawProgress >= 1) {
      completeMotion(motion);
      continue;
    }
    const eased = motion.ease(rawProgress);
    if (motion.animatesTransform) {
      motion.state.x = motion.from.x + (motion.to.x - motion.from.x) * eased;
      motion.state.y = motion.from.y + (motion.to.y - motion.from.y) * eased;
      motion.state.scaleX = motion.from.scaleX + (motion.to.scaleX - motion.from.scaleX) * eased;
      motion.state.scaleY = motion.from.scaleY + (motion.to.scaleY - motion.from.scaleY) * eased;
    }
    if (motion.animatesOpacity) {
      motion.state.opacity =
        motion.from.opacity + (motion.to.opacity - motion.from.opacity) * eased;
    }
    applyMotionState(
      motion.element,
      motion.state,
      motion.animatesTransform,
      motion.animatesOpacity,
    );
  }

  if (runningMotions.size > 0) {
    scheduleNextTick();
  }
}

function scheduleNextTick(): void {
  if (typeof requestAnimationFrame === "function") {
    if (scheduledFrameId !== undefined && scheduledRafFn === requestAnimationFrame) return;
    scheduledRafFn = requestAnimationFrame;
    scheduledFrameId = requestAnimationFrame((timestamp) => {
      // Some environments pass a monotonic clock offset relative to performance.now().
      const current = now();
      const frameTime = Math.abs(timestamp - current) > 1000 ? current : timestamp;
      stepMotions(frameTime);
    });
  } else {
    scheduledFrameId = undefined;
    scheduledRafFn = undefined;
    if (scheduledTimeoutId !== undefined) return;
    scheduledTimeoutId = setTimeout(() => {
      stepMotions(now());
    }, 16);
  }
}

function applyOverwrite(
  element: HTMLElement,
  overwrite: boolean | "auto",
  animatesTransform: boolean,
  animatesOpacity: boolean,
): void {
  if (!overwrite) return;
  const active = elementMotions.get(element);
  if (!active || active.size === 0) return;
  for (const existing of [...active]) {
    if (
      overwrite === true ||
      (animatesTransform && existing.animatesTransform) ||
      (animatesOpacity && existing.animatesOpacity)
    ) {
      existing.handle.kill();
    }
  }
}

function startMotion(
  element: HTMLElement,
  fromValues: MotionValues | undefined,
  options: MotionToOptions,
): MotionHandle {
  const animatesTransform =
    hasTransformKeys(options) || (fromValues !== undefined && hasTransformKeys(fromValues));
  const animatesOpacity = options.opacity !== undefined || fromValues?.opacity !== undefined;

  applyOverwrite(element, options.overwrite ?? true, animatesTransform, animatesOpacity);

  const state = getOrCreateState(element);
  if (fromValues) {
    const start = resolveTargetState(state, fromValues);
    if (animatesTransform) {
      state.x = start.x;
      state.y = start.y;
      state.scaleX = start.scaleX;
      state.scaleY = start.scaleY;
    }
    if (animatesOpacity) {
      state.opacity = start.opacity;
    }
    applyMotionState(element, state, animatesTransform, animatesOpacity);
  }

  const from: ElementMotionState = { ...state };
  const to = resolveTargetState(from, options);
  const durationMs = Math.max(0, options.duration * 1000);
  const ease = EASING_FUNCTIONS[options.ease ?? "power2.out"];

  const motion: ActiveMotion = {
    element,
    state,
    startTime: now(),
    durationMs,
    ease,
    from,
    to,
    animatesTransform,
    animatesOpacity,
    clearProps: options.clearProps,
    onComplete: options.onComplete,
    active: true,
    handle: {
      get active() {
        return motion.active;
      },
      kill() {
        if (!motion.active) return;
        unregisterMotion(motion);
      },
      finish() {
        completeMotion(motion);
      },
    },
  };

  if (durationMs === 0) {
    completeMotion(motion);
    return motion.handle;
  }

  let perElement = elementMotions.get(element);
  if (!perElement) {
    perElement = new Set();
    elementMotions.set(element, perElement);
  }
  perElement.add(motion);
  runningMotions.add(motion);
  scheduleNextTick();
  return motion.handle;
}

/** Clear inline composite styles and reset cached coordinates for cleared properties. */
export function clearMotionStyles(
  element: HTMLElement,
  props: readonly MotionClearProp[] = DEFAULT_CLEAR_PROPS,
): void {
  const state = elementStates.get(element);
  for (const prop of props) {
    if (prop === "transform") {
      element.style.transform = "";
      if (state) {
        state.x = 0;
        state.y = 0;
        state.scaleX = 1;
        state.scaleY = 1;
      }
    } else if (prop === "opacity") {
      element.style.opacity = "";
      if (state) {
        state.opacity = 1;
      }
    } else if (prop === "willChange") {
      element.style.willChange = "";
    } else if (prop === "transformOrigin") {
      element.style.transformOrigin = "";
    }
  }
}

/** Animate an element's compositor properties from its current motion state to target values. */
export function animateElement(element: HTMLElement, options: MotionToOptions): MotionHandle {
  return startMotion(element, undefined, options);
}

/** Animate an element's compositor properties from explicit initial values to target values. */
export function animateElementFromTo(
  element: HTMLElement,
  from: MotionValues,
  options: MotionToOptions,
): MotionHandle {
  return startMotion(element, from, options);
}

/** Cancel all active animations on an element without firing completion callbacks. */
export function killElementMotion(element: HTMLElement): void {
  const active = elementMotions.get(element);
  if (!active) return;
  for (const motion of [...active]) {
    motion.handle.kill();
  }
}

/** Immediately jump all active animations on an element to completion and invoke callbacks. */
export function finishElementMotion(element: HTMLElement): void {
  const active = elementMotions.get(element);
  if (!active) return;
  for (const motion of [...active]) {
    motion.handle.finish();
  }
}
