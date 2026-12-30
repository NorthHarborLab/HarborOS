import { getCurrentScope, onScopeDispose } from "vue";
import {
  animateElementFromTo,
  clearMotionStyles,
  type MotionHandle,
  type MotionToOptions,
  type MotionValues,
} from "./motionEngine";
import { prefersReducedMotion } from "./useMotion";

export type PageTransitionDirection = "vertical" | "horizontal" | "fade";

export interface AppPageTransitionProps {
  pageKey: string | number;
  direction?: PageTransitionDirection;
  disabled?: boolean;
}

export const PAGE_TRANSITION_ENTER_DURATION = 0.18;
export const PAGE_TRANSITION_LEAVE_DURATION = 0.1;
export const PAGE_TRANSITION_MAX_TOTAL_MS = 220;

export interface PageTransitionControllerOptions {
  direction?: () => PageTransitionDirection;
  disabled?: () => boolean;
}

/**
 * 基于轻量合成层动效引擎的统一页面切换控制器。
 * 入场 180ms power3.out（vertical y: 8->0 / horizontal x: 10->0 / fade），离场 100ms power2.in，
 * 并发重叠总时长 180ms <= 220ms，快速连续切换可立即中断不阻塞，严格尊重 prefers-reduced-motion。
 */
export function createPageTransitionController(options: PageTransitionControllerOptions = {}) {
  const active = new Map<HTMLElement, MotionHandle>();
  let disposed = false;

  const isDisabled = () => Boolean(options.disabled?.()) || prefersReducedMotion();
  const resolveDirection = (): PageTransitionDirection => options.direction?.() ?? "vertical";

  function clear(element: HTMLElement) {
    clearMotionStyles(element, ["transform", "opacity", "willChange"]);
    element.style.pointerEvents = "";
    delete element.dataset.pageMotion;
  }

  function stop(element: Element) {
    if (typeof HTMLElement === "undefined" || !(element instanceof HTMLElement)) return;
    const handle = active.get(element);
    if (handle) {
      handle.kill();
      active.delete(element);
    }
    clear(element);
  }

  function enter(element: Element, done: () => void = () => {}) {
    if (disposed || typeof HTMLElement === "undefined" || !(element instanceof HTMLElement)) {
      done();
      return;
    }
    stop(element);
    if (isDisabled()) {
      done();
      return;
    }
    const direction = resolveDirection();
    const fromVars: MotionValues = { opacity: 0 };
    const toVars: MotionToOptions = {
      opacity: 1,
      duration: PAGE_TRANSITION_ENTER_DURATION,
      ease: "power3.out",
      overwrite: true,
      onComplete: () => {
        active.delete(element);
        clear(element);
        done();
      },
    };
    if (direction === "vertical") {
      fromVars.y = 8;
      toVars.y = 0;
    } else if (direction === "horizontal") {
      fromVars.x = 10;
      toVars.x = 0;
    }
    element.dataset.pageMotion = "enter";
    element.style.willChange = "transform, opacity";
    const handle = animateElementFromTo(element, fromVars, toVars);
    if (handle.active) {
      active.set(element, handle);
    }
  }

  function leave(element: Element, done: () => void = () => {}) {
    if (disposed || typeof HTMLElement === "undefined" || !(element instanceof HTMLElement)) {
      done();
      return;
    }
    stop(element);
    if (isDisabled()) {
      done();
      return;
    }
    element.dataset.pageMotion = "leave";
    element.style.pointerEvents = "none";
    element.style.willChange = "transform, opacity";
    const fromVars: MotionValues = { opacity: 1 };
    const toVars: MotionToOptions = {
      opacity: 0,
      duration: PAGE_TRANSITION_LEAVE_DURATION,
      ease: "power2.in",
      overwrite: true,
      onComplete: () => {
        active.delete(element);
        clear(element);
        done();
      },
    };
    const handle = animateElementFromTo(element, fromVars, toVars);
    if (handle.active) {
      active.set(element, handle);
    }
  }

  function dispose() {
    if (disposed) return;
    disposed = true;
    for (const handle of [...active.values()]) {
      handle.finish();
    }
    active.clear();
  }

  if (getCurrentScope()) {
    onScopeDispose(dispose);
  }

  return {
    enter,
    leave,
    stop,
    dispose,
  };
}
