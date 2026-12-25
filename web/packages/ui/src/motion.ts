import gsap from "gsap";
import type { Attachment } from "svelte/attachments";

export interface MotionEnterOptions {
  readonly y?: number;
  readonly scale?: number;
  readonly duration?: number;
}

/**
 * Svelte 5 Attachment: 基于 gsap.context() 执行合成层入场动画，尊重 prefers-reduced-motion 并在卸载时自动 revert。
 */
export function fluentEnter(options: MotionEnterOptions = {}): Attachment<HTMLElement> {
  return (node: HTMLElement) => {
    if (
      typeof window !== "undefined" &&
      window.matchMedia?.("(prefers-reduced-motion: reduce)").matches
    ) {
      return;
    }

    const ctx = gsap.context(() => {
      gsap.fromTo(
        node,
        {
          opacity: 0,
          y: options.y ?? 8,
          scale: options.scale ?? 0.985,
        },
        {
          opacity: 1,
          y: 0,
          scale: 1,
          duration: Math.min(options.duration ?? 0.2, 0.26),
          ease: "power2.out",
          clearProps: "transform,opacity",
        },
      );
    }, node);

    return () => {
      ctx.revert();
    };
  };
}
