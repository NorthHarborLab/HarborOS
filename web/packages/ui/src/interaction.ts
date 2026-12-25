import { gsap } from "gsap";
import type { Directive } from "vue";

const cleanup = new WeakMap<HTMLElement, () => void>();
/** Use only on icon surfaces, so dragging coordinates and button hit areas remain stable. */
export const vInteractive: Directive<HTMLElement> = {
  mounted(element) {
    const media = window.matchMedia("(prefers-reduced-motion: reduce)");
    const target =
      element.querySelector<HTMLElement>(
        ".shortcut-icon, .small-app-icon, .harbor-app-icon, svg",
      ) ?? element;
    const animate = (y: number, scale: number, clearOnComplete = false) => {
      if (media.matches) return;
      gsap.to(target, {
        y,
        scale,
        duration: 0.16,
        ease: "power2.out",
        overwrite: true,
        ...(clearOnComplete ? { clearProps: "transform" } : {}),
      });
    };
    const enter = () => animate(-3, 1.035);
    const leave = () => animate(0, 1, true);
    const down = () => animate(0, 0.95);
    const stop = () => {
      gsap.killTweensOf(target);
      gsap.set(target, { clearProps: "transform" });
    };
    const events = {
      pointerenter: enter,
      pointerleave: leave,
      pointerdown: down,
      pointerup: leave,
      pointercancel: leave,
      blur: leave,
      dragstart: stop,
    };
    for (const [event, listener] of Object.entries(events))
      element.addEventListener(event, listener);
    media.addEventListener("change", stop);
    cleanup.set(element, () => {
      stop();
      media.removeEventListener("change", stop);
      for (const [event, listener] of Object.entries(events))
        element.removeEventListener(event, listener);
    });
  },
  unmounted(element) {
    cleanup.get(element)?.();
    cleanup.delete(element);
  },
};
