import { gsap } from "gsap";
import { onScopeDispose, ref } from "vue";

export type MotionPreset = "panel" | "window" | "dialog" | "toast" | "drawer";
interface MotionOffset {
  x?: number;
  y?: number;
  scale?: number;
  leaveMultiplier?: number;
  leaveDuration?: number;
}
const offsets: Record<MotionPreset, MotionOffset> = {
  panel: { y: 14, scale: 0.98 },
  window: { y: 18, scale: 0.97 },
  dialog: { y: 12, scale: 0.97 },
  toast: { y: 10, scale: 0.98 },
  drawer: { x: 24, leaveMultiplier: 1, leaveDuration: 0.18 },
};

/** Check whether the OS or document currently requests reduced motion. */
export function prefersReducedMotion(): boolean {
  if (typeof document !== "undefined" && document.documentElement?.dataset?.reducedMotion === "true") {
    return true;
  }
  if (typeof window === "undefined" || typeof window.matchMedia !== "function") {
    return false;
  }
  return Boolean(window.matchMedia("(prefers-reduced-motion: reduce)").matches);
}

/** Scope all tweens to their component and finish transitions when reduced motion is enabled. */
export function useMotion() {
  const media =
    typeof window !== "undefined" && typeof window.matchMedia === "function"
      ? window.matchMedia("(prefers-reduced-motion: reduce)")
      : undefined;
  const reduced = ref(prefersReducedMotion());
  const active = new Map<HTMLElement, gsap.core.Tween>();
  let disposed = false;
  function clear(element: HTMLElement) {
    gsap.set(element, { clearProps: "transform,opacity,willChange" });
    element.style.pointerEvents = "";
    delete element.dataset.motion;
  }
  function stop(element: Element) {
    if (!(element instanceof HTMLElement)) return;
    active.get(element)?.kill();
    active.delete(element);
    clear(element);
  }
  function transition(
    element: Element,
    showing: boolean,
    done: () => void,
    preset: MotionPreset = "panel",
  ) {
    if (disposed || !(element instanceof HTMLElement)) {
      done();
      return;
    }
    stop(element);
    if (reduced.value) {
      done();
      return;
    }
    const offset = offsets[preset];
    const leaveMultiplier = offset.leaveMultiplier ?? 0.6;
    const fromVars: gsap.TweenVars = { opacity: showing ? 0 : 1 };
    const toVars: gsap.TweenVars = {
      opacity: showing ? 1 : 0,
      duration: showing ? 0.24 : (offset.leaveDuration ?? 0.16),
      ease: showing ? "power3.out" : "power2.in",
      overwrite: true,
      onComplete: () => {
        active.delete(element);
        clear(element);
        done();
      },
    };
    if (offset.x !== undefined) {
      fromVars.x = showing ? offset.x : 0;
      toVars.x = showing ? 0 : offset.x * leaveMultiplier;
    }
    if (offset.y !== undefined) {
      fromVars.y = showing ? offset.y : 0;
      toVars.y = showing ? 0 : offset.y * leaveMultiplier;
    }
    if (offset.scale !== undefined) {
      fromVars.scale = showing ? offset.scale : 1;
      toVars.scale = showing ? 1 : offset.scale;
    }
    element.dataset.motion = showing ? "enter" : "leave";
    element.style.willChange = "transform, opacity";
    if (!showing) element.style.pointerEvents = "none";
    const tween = gsap.fromTo(element, fromVars, toVars);
    active.set(element, tween);
  }
  function change() {
    reduced.value = prefersReducedMotion();
    if (reduced.value) for (const tween of [...active.values()]) tween.progress(1);
  }
  media?.addEventListener("change", change);
  onScopeDispose(() => {
    disposed = true;
    media?.removeEventListener("change", change);
    // Vue removes leaving Teleport nodes in done(); killing their tween strands the nodes.
    for (const tween of [...active.values()]) tween.progress(1);
    active.clear();
  });
  return {
    reduced,
    stop,
    enter: (element: Element, done: () => void = () => {}, preset?: MotionPreset) =>
      transition(element, true, done, preset),
    leave: (element: Element, done: () => void = () => {}, preset?: MotionPreset) =>
      transition(element, false, done, preset),
  };
}
