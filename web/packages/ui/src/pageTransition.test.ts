import { effectScope } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  createPageTransitionController,
  PAGE_TRANSITION_ENTER_DURATION,
  PAGE_TRANSITION_LEAVE_DURATION,
  PAGE_TRANSITION_MAX_TOTAL_MS,
  type PageTransitionDirection,
} from "./pageTransition";

class FakeElement {
  style = {
    transform: "",
    opacity: "",
    willChange: "",
    transformOrigin: "",
    pointerEvents: "",
  };
  dataset: Record<string, string> = {};
}

describe("AppPageTransition motionEngine controller", () => {
  let clock = 0;
  let nextFrameId = 1;
  let frameQueue = new Map<number, FrameRequestCallback>();
  let reducedMatches = false;

  function advance(ms: number) {
    clock += ms;
    const callbacks = [...frameQueue.values()];
    frameQueue.clear();
    for (const callback of callbacks) {
      callback(clock);
    }
  }

  function createElement(): HTMLElement {
    return new FakeElement() as unknown as HTMLElement;
  }

  beforeEach(() => {
    clock = 0;
    nextFrameId = 1;
    frameQueue = new Map();
    reducedMatches = false;

    vi.stubGlobal("HTMLElement", FakeElement);
    vi.stubGlobal("performance", { now: () => clock });
    vi.stubGlobal("requestAnimationFrame", (callback: FrameRequestCallback) => {
      const id = nextFrameId++;
      frameQueue.set(id, callback);
      return id;
    });
    vi.stubGlobal("cancelAnimationFrame", (id: number) => {
      frameQueue.delete(id);
    });
    vi.stubGlobal("window", {
      matchMedia: () => ({
        get matches() {
          return reducedMatches;
        },
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
      }),
    });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("animates composite-only vertical/horizontal/fade transitions within <= 220ms and clears props", () => {
    expect(
      Math.max(PAGE_TRANSITION_ENTER_DURATION, PAGE_TRANSITION_LEAVE_DURATION) * 1000,
    ).toBeLessThanOrEqual(PAGE_TRANSITION_MAX_TOTAL_MS);

    let dir: PageTransitionDirection = "vertical";
    const controller = createPageTransitionController({ direction: () => dir });

    const verticalEl = createElement();
    const enterDone = vi.fn();
    controller.enter(verticalEl, enterDone);
    expect(verticalEl.dataset.pageMotion).toBe("enter");
    expect(verticalEl.style.willChange).toBe("transform, opacity");
    expect(verticalEl.style.opacity).toBe("0");
    expect(verticalEl.style.transform).toBe("translate3d(0px, 8px, 0)");

    // 90ms / 180ms = 0.5; power3.out(0.5) = 0.875 => opacity = 0.875, y = 1
    advance(90);
    expect(verticalEl.style.opacity).toBe("0.875");
    expect(verticalEl.style.transform).toBe("translate3d(0px, 1px, 0)");
    expect(enterDone).not.toHaveBeenCalled();

    advance(90);
    expect(enterDone).toHaveBeenCalledExactlyOnceWith();
    expect(verticalEl.style.transform).toBe("");
    expect(verticalEl.style.opacity).toBe("");
    expect(verticalEl.style.willChange).toBe("");
    expect(verticalEl.dataset.pageMotion).toBeUndefined();

    dir = "horizontal";
    const horizontalEl = createElement();
    const horizontalDone = vi.fn();
    controller.enter(horizontalEl, horizontalDone);
    expect(horizontalEl.style.opacity).toBe("0");
    expect(horizontalEl.style.transform).toBe("translate3d(10px, 0px, 0)");

    // 90ms / 180ms = 0.5; power3.out(0.5) = 0.875 => opacity = 0.875, x = 1.25
    advance(90);
    expect(horizontalEl.style.opacity).toBe("0.875");
    expect(horizontalEl.style.transform).toBe("translate3d(1.25px, 0px, 0)");

    advance(90);
    expect(horizontalDone).toHaveBeenCalledExactlyOnceWith();
    expect(horizontalEl.style.transform).toBe("");
    expect(horizontalEl.style.opacity).toBe("");

    dir = "fade";
    const fadeEl = createElement();
    const fadeDone = vi.fn();
    controller.enter(fadeEl, fadeDone);
    expect(fadeEl.style.opacity).toBe("0");
    expect(fadeEl.style.transform).toBe("");

    advance(90);
    expect(fadeEl.style.opacity).toBe("0.875");
    expect(fadeEl.style.transform).toBe("");

    advance(90);
    expect(fadeDone).toHaveBeenCalledExactlyOnceWith();
    expect(fadeEl.style.opacity).toBe("");
    expect(fadeEl.style.transform).toBe("");

    const leaving = createElement();
    const leaveDone = vi.fn();
    controller.leave(leaving, leaveDone);
    expect(leaving.dataset.pageMotion).toBe("leave");
    expect(leaving.style.pointerEvents).toBe("none");
    expect(leaving.style.opacity).toBe("1");
    expect(leaving.style.transform).toBe("");

    // 50ms / 100ms = 0.5; power2.in(0.5) = 0.25 => opacity = 0.75
    advance(50);
    expect(leaving.style.opacity).toBe("0.75");
    expect(leaveDone).not.toHaveBeenCalled();

    advance(50);
    expect(leaveDone).toHaveBeenCalledExactlyOnceWith();
    expect(leaving.style.pointerEvents).toBe("");
    expect(leaving.style.opacity).toBe("");
    expect(leaving.style.willChange).toBe("");
    expect(leaving.dataset.pageMotion).toBeUndefined();
    expect(frameQueue.size).toBe(0);
    controller.dispose();
  });

  it("interrupts rapid consecutive switches without blocking and completes leaving motions on scope dispose", () => {
    const scope = effectScope();
    const controller = scope.run(() => createPageTransitionController())!;
    const pane = createElement();
    const firstEnterDone = vi.fn();
    const leaveDone = vi.fn();

    controller.enter(pane, firstEnterDone);
    advance(50);
    controller.leave(pane, leaveDone);

    expect(firstEnterDone).not.toHaveBeenCalled();
    expect(pane.dataset.pageMotion).toBe("leave");
    expect(pane.style.pointerEvents).toBe("none");

    scope.stop();
    expect(firstEnterDone).not.toHaveBeenCalled();
    expect(leaveDone).toHaveBeenCalledExactlyOnceWith();
    expect(pane.style.pointerEvents).toBe("");
    expect(pane.style.opacity).toBe("");
    expect(pane.dataset.pageMotion).toBeUndefined();
    expect(frameQueue.size).toBe(0);
  });

  it("skips motion immediately when prefers-reduced-motion or disabled is active", () => {
    reducedMatches = true;
    const reducedController = createPageTransitionController();
    const reducedDone = vi.fn();
    reducedController.enter(createElement(), reducedDone);
    expect(frameQueue.size).toBe(0);
    expect(reducedDone).toHaveBeenCalledExactlyOnceWith();
    reducedController.dispose();

    reducedMatches = false;
    const disabledController = createPageTransitionController({ disabled: () => true });
    const disabledDone = vi.fn();
    disabledController.leave(createElement(), disabledDone);
    expect(frameQueue.size).toBe(0);
    expect(disabledDone).toHaveBeenCalledExactlyOnceWith();
    disabledController.dispose();
  });
});
