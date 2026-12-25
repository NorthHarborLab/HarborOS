import { effectScope } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useMotion } from "./useMotion";

const animation = vi.hoisted(() => ({
  calls: [] as Array<{ from: Record<string, unknown>; to: Record<string, unknown> }>,
  tweens: [] as Array<{ kill: ReturnType<typeof vi.fn>; progress: ReturnType<typeof vi.fn> }>,
}));

vi.mock("gsap", () => ({
  gsap: {
    set: vi.fn(),
    fromTo: (
      _element: HTMLElement,
      from: Record<string, unknown>,
      options: Record<string, unknown> & { onComplete(): void },
    ) => {
      animation.calls.push({ from, to: options });
      const tween = {
        kill: vi.fn(),
        progress: vi.fn((value: number) => {
          if (value === 1) options.onComplete();
        }),
      };
      animation.tweens.push(tween);
      return tween;
    },
  },
}));

describe("motion scope disposal", () => {
  beforeEach(() => {
    animation.calls.length = 0;
    animation.tweens.length = 0;
    vi.stubGlobal(
      "HTMLElement",
      class {
        style = { pointerEvents: "", willChange: "" };
        dataset: Record<string, string> = {};
      },
    );
    vi.stubGlobal("window", {
      matchMedia: () => ({
        matches: false,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
      }),
    });
  });

  afterEach(() => vi.unstubAllGlobals());

  it("finishes a leaving node's removal callback when its owner is disposed", () => {
    const scope = effectScope();
    const motion = scope.run(() => useMotion())!;
    const removeLeavingNode = vi.fn();
    motion.leave(new HTMLElement(), removeLeavingNode);

    expect(removeLeavingNode).not.toHaveBeenCalled();
    scope.stop();
    expect(removeLeavingNode).toHaveBeenCalledExactlyOnceWith();
    scope.stop();
    expect(removeLeavingNode).toHaveBeenCalledTimes(1);
  });

  it("finishes the replacement transition without reviving a cancelled transition", () => {
    const scope = effectScope();
    const motion = scope.run(() => useMotion())!;
    const element = new HTMLElement();
    const entered = vi.fn();
    const removed = vi.fn();
    motion.enter(element, entered);
    motion.leave(element, removed);

    scope.stop();
    expect(entered).not.toHaveBeenCalled();
    expect(removed).toHaveBeenCalledExactlyOnceWith();
    expect(animation.tweens[0]!.kill).toHaveBeenCalledOnce();
  });

  it("uses horizontal translateX(24px) for the drawer preset", () => {
    const scope = effectScope();
    const motion = scope.run(() => useMotion())!;
    const element = new HTMLElement();
    motion.enter(element, vi.fn(), "drawer");
    motion.leave(element, vi.fn(), "drawer");

    expect(animation.calls[0]!.from).toMatchObject({ opacity: 0, x: 24 });
    expect(animation.calls[0]!.to).toMatchObject({
      opacity: 1,
      x: 0,
      duration: 0.24,
      ease: "power3.out",
    });
    expect(animation.calls[1]!.from).toMatchObject({ opacity: 1, x: 0 });
    expect(animation.calls[1]!.to).toMatchObject({
      opacity: 0,
      x: 24,
      duration: 0.18,
      ease: "power2.in",
    });
    scope.stop();
  });

  it("completes immediately when prefers-reduced-motion is enabled", () => {
    vi.stubGlobal("window", {
      matchMedia: () => ({
        matches: true,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
      }),
    });
    const scope = effectScope();
    const motion = scope.run(() => useMotion())!;
    const done = vi.fn();
    motion.enter(new HTMLElement(), done, "drawer");

    expect(animation.calls).toHaveLength(0);
    expect(done).toHaveBeenCalledExactlyOnceWith();
    scope.stop();
  });
});
