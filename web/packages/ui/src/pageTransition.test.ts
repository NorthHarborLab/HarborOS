import { effectScope } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  createPageTransitionController,
  PAGE_TRANSITION_ENTER_DURATION,
  PAGE_TRANSITION_LEAVE_DURATION,
  PAGE_TRANSITION_MAX_TOTAL_MS,
  type PageTransitionDirection,
} from "./pageTransition";

const animation = vi.hoisted(() => ({
  calls: [] as Array<{
    element: unknown;
    from: Record<string, unknown>;
    to: Record<string, unknown> & { onComplete(): void };
  }>,
  sets: [] as Array<{ element: unknown; vars: Record<string, unknown> }>,
  tweens: [] as Array<{ kill: ReturnType<typeof vi.fn>; progress: ReturnType<typeof vi.fn> }>,
}));

vi.mock("gsap", () => ({
  gsap: {
    set: vi.fn((element: unknown, vars: Record<string, unknown>) => {
      animation.sets.push({ element, vars });
    }),
    fromTo: (
      element: unknown,
      from: Record<string, unknown>,
      to: Record<string, unknown> & { onComplete(): void },
    ) => {
      animation.calls.push({ element, from, to });
      const tween = {
        kill: vi.fn(),
        progress: vi.fn((value: number) => {
          if (value === 1) to.onComplete();
        }),
      };
      animation.tweens.push(tween);
      return tween;
    },
  },
}));

describe("AppPageTransition GSAP controller", () => {
  beforeEach(() => {
    animation.calls.length = 0;
    animation.sets.length = 0;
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

  it("animates composite-only vertical/horizontal/fade transitions within <= 220ms and clears props", () => {
    expect(
      Math.max(PAGE_TRANSITION_ENTER_DURATION, PAGE_TRANSITION_LEAVE_DURATION) * 1000,
    ).toBeLessThanOrEqual(PAGE_TRANSITION_MAX_TOTAL_MS);

    let dir: PageTransitionDirection = "vertical";
    const controller = createPageTransitionController({ direction: () => dir });

    const entering = new HTMLElement();
    const enterDone = vi.fn();
    controller.enter(entering, enterDone);
    expect(animation.calls[0]?.from).toEqual({ opacity: 0, y: 8 });
    expect(animation.calls[0]?.to).toMatchObject({
      opacity: 1,
      y: 0,
      duration: 0.18,
      ease: "power3.out",
    });
    animation.calls[0]!.to.onComplete();
    expect(enterDone).toHaveBeenCalledOnce();
    expect(animation.sets.at(-1)?.vars).toEqual({
      clearProps: "transform,opacity,willChange",
    });

    dir = "horizontal";
    controller.enter(new HTMLElement(), vi.fn());
    expect(animation.calls[1]?.from).toEqual({ opacity: 0, x: 10 });
    expect(animation.calls[1]?.to).toMatchObject({
      opacity: 1,
      x: 0,
      duration: 0.18,
      ease: "power3.out",
    });

    dir = "fade";
    controller.enter(new HTMLElement(), vi.fn());
    expect(animation.calls[2]?.from).toEqual({ opacity: 0 });
    expect(animation.calls[2]?.to.x).toBeUndefined();
    expect(animation.calls[2]?.to.y).toBeUndefined();

    const leaving = new HTMLElement();
    const leaveDone = vi.fn();
    controller.leave(leaving, leaveDone);
    expect(leaving.style.pointerEvents).toBe("none");
    expect(animation.calls[3]?.from).toEqual({ opacity: 1 });
    expect(animation.calls[3]?.to).toMatchObject({
      opacity: 0,
      duration: 0.1,
      ease: "power2.in",
    });
    animation.calls[3]!.to.onComplete();
    expect(leaveDone).toHaveBeenCalledOnce();
    expect(leaving.style.pointerEvents).toBe("");
  });

  it("interrupts rapid consecutive switches without blocking and completes leaving tweens on scope dispose", () => {
    const scope = effectScope();
    const controller = scope.run(() => createPageTransitionController())!;
    const pane = new HTMLElement();
    const firstEnterDone = vi.fn();
    const leaveDone = vi.fn();

    controller.enter(pane, firstEnterDone);
    controller.leave(pane, leaveDone);
    expect(animation.tweens[0]?.kill).toHaveBeenCalledOnce();
    expect(firstEnterDone).not.toHaveBeenCalled();

    scope.stop();
    expect(leaveDone).toHaveBeenCalledOnce();
  });

  it("skips motion immediately when prefers-reduced-motion or disabled is active", () => {
    vi.stubGlobal("window", {
      matchMedia: () => ({
        matches: true,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
      }),
    });
    const controller = createPageTransitionController();
    const done = vi.fn();
    controller.enter(new HTMLElement(), done);
    expect(animation.calls).toHaveLength(0);
    expect(done).toHaveBeenCalledOnce();
  });
});
