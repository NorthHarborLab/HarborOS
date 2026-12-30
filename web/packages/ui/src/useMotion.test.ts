import { effectScope } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { prefersReducedMotion, useMotion } from "./useMotion";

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

describe("useMotion with motionEngine", () => {
  let clock = 0;
  let nextFrameId = 1;
  let frameQueue = new Map<number, FrameRequestCallback>();
  let reducedMatches = false;
  let mediaListeners = new Set<() => void>();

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
    mediaListeners = new Set();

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
        addEventListener: (_event: string, listener: () => void) => {
          mediaListeners.add(listener);
        },
        removeEventListener: (_event: string, listener: () => void) => {
          mediaListeners.delete(listener);
        },
      }),
    });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("finishes a leaving node's removal callback when its owner is disposed", () => {
    const scope = effectScope();
    const motion = scope.run(() => useMotion())!;
    const element = createElement();
    const removeLeavingNode = vi.fn();

    motion.leave(element, removeLeavingNode);
    expect(element.dataset.motion).toBe("leave");
    expect(element.style.pointerEvents).toBe("none");
    expect(element.style.willChange).toBe("transform, opacity");
    expect(removeLeavingNode).not.toHaveBeenCalled();

    scope.stop();
    expect(removeLeavingNode).toHaveBeenCalledExactlyOnceWith();
    expect(element.style.transform).toBe("");
    expect(element.style.opacity).toBe("");
    expect(element.style.willChange).toBe("");
    expect(element.style.pointerEvents).toBe("");
    expect(element.dataset.motion).toBeUndefined();
    expect(frameQueue.size).toBe(0);

    scope.stop();
    expect(removeLeavingNode).toHaveBeenCalledTimes(1);
  });

  it("finishes the replacement transition without reviving a cancelled transition", () => {
    const scope = effectScope();
    const motion = scope.run(() => useMotion())!;
    const element = createElement();
    const entered = vi.fn();
    const removed = vi.fn();

    motion.enter(element, entered);
    advance(60);
    motion.leave(element, removed);

    expect(entered).not.toHaveBeenCalled();
    expect(element.dataset.motion).toBe("leave");
    expect(element.style.pointerEvents).toBe("none");

    scope.stop();
    expect(entered).not.toHaveBeenCalled();
    expect(removed).toHaveBeenCalledExactlyOnceWith();
    expect(frameQueue.size).toBe(0);
  });

  it("uses horizontal translateX(24px) for the drawer preset with power3.out enter and power2.in leave", () => {
    const scope = effectScope();
    const motion = scope.run(() => useMotion())!;
    const element = createElement();
    const enterDone = vi.fn();

    motion.enter(element, enterDone, "drawer");
    expect(element.dataset.motion).toBe("enter");
    expect(element.style.opacity).toBe("0");
    expect(element.style.transform).toBe("translate3d(24px, 0px, 0)");

    // 120ms / 240ms = 0.5; power3.out(0.5) = 0.875 => opacity = 0.875, x = 24 * (1 - 0.875) = 3
    advance(120);
    expect(element.style.opacity).toBe("0.875");
    expect(element.style.transform).toBe("translate3d(3px, 0px, 0)");
    expect(enterDone).not.toHaveBeenCalled();

    advance(120);
    expect(enterDone).toHaveBeenCalledExactlyOnceWith();
    expect(element.style.transform).toBe("");
    expect(element.style.opacity).toBe("");
    expect(element.style.willChange).toBe("");
    expect(element.dataset.motion).toBeUndefined();

    const leaveDone = vi.fn();
    motion.leave(element, leaveDone, "drawer");
    expect(element.dataset.motion).toBe("leave");
    expect(element.style.pointerEvents).toBe("none");
    expect(element.style.opacity).toBe("1");
    expect(element.style.transform).toBe("translate3d(0px, 0px, 0)");

    // 90ms / 180ms = 0.5; power2.in(0.5) = 0.25 => opacity = 0.75, x = 24 * 0.25 = 6
    advance(90);
    expect(element.style.opacity).toBe("0.75");
    expect(element.style.transform).toBe("translate3d(6px, 0px, 0)");
    expect(leaveDone).not.toHaveBeenCalled();

    advance(90);
    expect(leaveDone).toHaveBeenCalledExactlyOnceWith();
    expect(element.style.transform).toBe("");
    expect(element.style.opacity).toBe("");
    expect(element.style.pointerEvents).toBe("");
    expect(element.dataset.motion).toBeUndefined();
    scope.stop();
  });

  it("animates the default panel preset with y and scale and clears inline styles on completion", () => {
    const scope = effectScope();
    const motion = scope.run(() => useMotion())!;
    const element = createElement();
    const enterDone = vi.fn();

    motion.enter(element, enterDone, "panel");
    expect(element.style.opacity).toBe("0");
    expect(element.style.transform).toBe("translate3d(0px, 14px, 0) scale(0.98, 0.98)");

    advance(240);
    expect(enterDone).toHaveBeenCalledExactlyOnceWith();
    expect(element.style.transform).toBe("");
    expect(element.style.opacity).toBe("");

    const leaveDone = vi.fn();
    motion.leave(element, leaveDone, "panel");
    // 80ms / 160ms = 0.5; power2.in(0.5) = 0.25 => opacity = 0.75, y = 14 * 0.6 * 0.25 = 2.1, scale = 0.995
    advance(80);
    expect(element.style.opacity).toBe("0.75");
    expect(element.style.transform).toBe("translate3d(0px, 2.1px, 0) scale(0.995, 0.995)");

    advance(80);
    expect(leaveDone).toHaveBeenCalledExactlyOnceWith();
    expect(element.style.transform).toBe("");
    expect(element.style.pointerEvents).toBe("");
    scope.stop();
  });

  it("completes immediately when prefers-reduced-motion is enabled and finishes active motions on change", () => {
    reducedMatches = true;
    expect(prefersReducedMotion()).toBe(true);

    const reducedScope = effectScope();
    const reducedMotion = reducedScope.run(() => useMotion())!;
    const done = vi.fn();
    reducedMotion.enter(createElement(), done, "drawer");

    expect(frameQueue.size).toBe(0);
    expect(done).toHaveBeenCalledExactlyOnceWith();
    reducedScope.stop();

    reducedMatches = false;
    const dynamicScope = effectScope();
    const dynamicMotion = dynamicScope.run(() => useMotion())!;
    const inFlightDone = vi.fn();
    dynamicMotion.leave(createElement(), inFlightDone, "dialog");
    expect(inFlightDone).not.toHaveBeenCalled();

    reducedMatches = true;
    for (const listener of mediaListeners) {
      listener();
    }
    expect(dynamicMotion.reduced.value).toBe(true);
    expect(inFlightDone).toHaveBeenCalledExactlyOnceWith();
    expect(frameQueue.size).toBe(0);
    dynamicScope.stop();
  });
});
