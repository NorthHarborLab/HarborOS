import gsap from "gsap";
import type { Attachment } from "svelte/attachments";
import type { MotionLevel } from "@harbor/app-sdk";
import { harborEnv } from "@harbor/app-sdk/svelte";

export interface MotionEnterOptions {
  readonly x?: number;
  readonly y?: number;
  readonly scale?: number;
  readonly duration?: number;
  readonly ease?: string;
}

export function getEffectiveMotionLevel(): MotionLevel {
  return harborEnv.effectiveMotion;
}

export function scaledDuration(baseSeconds: number, level: MotionLevel = getEffectiveMotionLevel()): number {
  if (level === "off") {
    return 0;
  }
  if (level === "reduced") {
    return Math.min(baseSeconds * 0.5, 0.12);
  }
  return Math.min(baseSeconds, 0.28);
}

/**
 * Svelte 5 Attachment: 基于 gsap.context() 执行合成层入场动画，
 * 严格遵循系统动画级别设置 (full | reduced | off) 与 prefers-reduced-motion，并在卸载时自动 revert。
 * 注意：仅作用于不依靠 inline style.transform 定位的元素，或使用独立 translate/scale 属性避免覆盖 left/top 定位。
 */
export function fluentEnter(options: MotionEnterOptions = {}): Attachment<HTMLElement> {
  return (node: HTMLElement) => {
    const level = getEffectiveMotionLevel();
    if (level === "off") {
      return;
    }

    const duration = scaledDuration(options.duration ?? 0.2, level);
    const startX = level === "reduced" ? 0 : (options.x ?? 0);
    const startY = level === "reduced" ? Math.min(options.y ?? 0, 4) : (options.y ?? 8);
    const startScale = level === "reduced" ? 1 : (options.scale ?? 0.985);

    const ctx = gsap.context(() => {
      gsap.fromTo(
        node,
        {
          opacity: 0,
          x: startX,
          y: startY,
          scale: startScale,
        },
        {
          opacity: 1,
          x: 0,
          y: 0,
          scale: 1,
          duration,
          ease: options.ease ?? "power2.out",
          clearProps: "transform,opacity",
        },
      );
    }, node);

    return () => {
      ctx.revert();
    };
  };
}

/**
 * 执行一次性的退出动画并在完成后触发回调（动画关闭时立即执行回调）。
 */
export function animateExit(
  node: HTMLElement | null | undefined,
  options: MotionEnterOptions,
  onDone: () => void,
): void {
  const level = getEffectiveMotionLevel();
  if (!node || level === "off") {
    onDone();
    return;
  }
  gsap.killTweensOf(node);
  const duration = scaledDuration(options.duration ?? 0.16, level);
  gsap.to(node, {
    opacity: 0,
    x: level === "reduced" ? 0 : (options.x ?? 0),
    y: level === "reduced" ? 0 : (options.y ?? 6),
    scale: level === "reduced" ? 1 : (options.scale ?? 0.96),
    duration,
    ease: "power2.in",
    onComplete: onDone,
  });
}

/**
 * 执行 FLIP 风格的窗口几何形态过渡动画（仅动画 transform 合成层，不触碰 left/top/width/height）。
 */
export function animateWindowFlip(
  node: HTMLElement | null | undefined,
  fromRect: { x: number; y: number; width: number; height: number },
  toRect: { x: number; y: number; width: number; height: number },
  durationSeconds = 0.2,
): void {
  const level = getEffectiveMotionLevel();
  if (!node || level === "off" || toRect.width <= 0 || toRect.height <= 0) {
    return;
  }
  const dx = fromRect.x - toRect.x;
  const dy = fromRect.y - toRect.y;
  const sx = fromRect.width / toRect.width;
  const sy = fromRect.height / toRect.height;
  if (Math.abs(dx) < 1 && Math.abs(dy) < 1 && Math.abs(sx - 1) < 0.01 && Math.abs(sy - 1) < 0.01) {
    return;
  }
  gsap.killTweensOf(node);
  gsap.fromTo(
    node,
    {
      transformOrigin: "0 0",
      x: dx,
      y: dy,
      scaleX: level === "reduced" ? 1 : sx,
      scaleY: level === "reduced" ? 1 : sy,
    },
    {
      x: 0,
      y: 0,
      scaleX: 1,
      scaleY: 1,
      duration: scaledDuration(durationSeconds, level),
      ease: "power3.out",
      clearProps: "transform,transformOrigin",
    },
  );
}
