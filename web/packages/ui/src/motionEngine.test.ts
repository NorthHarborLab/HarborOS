import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  animateElement,
  animateElementFromTo,
  clearMotionStyles,
  finishElementMotion,
  killElementMotion,
} from "./motionEngine";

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

describe("motionEngine", () => {
  let clock = 0;
  let nextFrameId = 1;
  let frameQueue = new Map<number, FrameRequestCallback>();

  function advance(ms: number) {
    clock += ms;
    const callbacks = [...frameQueue.values()];
    frameQueue.clear();
    for (const callback of callbacks) {
      callback(clock);
    }
  }

  beforeEach(() => {
    clock = 0;
    nextFrameId = 1;
    frameQueue = new Map();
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
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("interpolates transform and opacity with power3.out and clears props on completion", () => {
    const element = new FakeElement() as unknown as HTMLElement;
    const onComplete = vi.fn();

    const handle = animateElementFromTo(
      element,
      { opacity: 0, y: 16, scale: 0.96 },
      {
        opacity: 1,
        y: 0,
        scale: 1,
        duration: 0.2,
        ease: "power3.out",
        clearProps: ["transform", "opacity", "willChange"],
        onComplete,
      },
    );

    expect(handle.active).toBe(true);
    expect(element.style.opacity).toBe("0");
    expect(element.style.transform).toBe("translate3d(0px, 16px, 0) scale(0.96, 0.96)");

    advance(100);
    // power3.out(0.5) = 1 - 0.5^3 = 0.875 => y = 2, opacity = 0.875, scale = 0.995
    expect(element.style.opacity).toBe("0.875");
    expect(element.style.transform).toBe("translate3d(0px, 2px, 0) scale(0.995, 0.995)");
    expect(onComplete).not.toHaveBeenCalled();

    advance(100);
    expect(handle.active).toBe(false);
    expect(onComplete).toHaveBeenCalledExactlyOnceWith();
    expect(element.style.transform).toBe("");
    expect(element.style.opacity).toBe("");
    expect(frameQueue.size).toBe(0);
  });

  it("does not touch transform when animating opacity-only fade", () => {
    const element = new FakeElement() as unknown as HTMLElement;
    animateElementFromTo(element, { opacity: 0 }, { opacity: 1, duration: 0.1, ease: "linear" });

    expect(element.style.transform).toBe("");
    expect(element.style.opacity).toBe("0");

    advance(50);
    expect(element.style.transform).toBe("");
    expect(element.style.opacity).toBe("0.5");

    advance(50);
    expect(element.style.transform).toBe("");
    expect(element.style.opacity).toBe("1");
    expect(frameQueue.size).toBe(0);
  });

  it("smoothly continues from mid-flight state when animateElement overwrites an active motion", () => {
    const element = new FakeElement() as unknown as HTMLElement;
    const firstComplete = vi.fn();
    const secondComplete = vi.fn();

    animateElement(element, {
      y: -4,
      scale: 1.04,
      duration: 0.2,
      ease: "linear",
      onComplete: firstComplete,
    });
    advance(100);
    expect(element.style.transform).toBe("translate3d(0px, -2px, 0) scale(1.02, 1.02)");

    animateElement(element, {
      y: 0,
      scale: 1,
      duration: 0.2,
      ease: "linear",
      clearProps: ["transform"],
      onComplete: secondComplete,
    });
    expect(firstComplete).not.toHaveBeenCalled();

    advance(100);
    expect(element.style.transform).toBe("translate3d(0px, -1px, 0) scale(1.01, 1.01)");

    advance(100);
    expect(secondComplete).toHaveBeenCalledExactlyOnceWith();
    expect(element.style.transform).toBe("");
  });

  it("distinguishes killElementMotion from finishElementMotion and stays idempotent", () => {
    const element = new FakeElement() as unknown as HTMLElement;
    const killedDone = vi.fn();
    animateElementFromTo(
      element,
      { opacity: 0 },
      { opacity: 1, duration: 0.2, onComplete: killedDone },
    );

    killElementMotion(element);
    expect(killedDone).not.toHaveBeenCalled();
    expect(frameQueue.size).toBe(0);

    const finishedDone = vi.fn();
    const handle = animateElementFromTo(
      element,
      { opacity: 1, x: 0 },
      {
        opacity: 0,
        x: 24,
        duration: 0.2,
        clearProps: ["transform", "opacity", "willChange"],
        onComplete: finishedDone,
      },
    );

    finishElementMotion(element);
    handle.finish();
    expect(finishedDone).toHaveBeenCalledExactlyOnceWith();
    expect(element.style.opacity).toBe("");
    expect(element.style.transform).toBe("");
  });

  it("supports overwrite='auto' without cancelling unrelated properties", () => {
    const element = new FakeElement() as unknown as HTMLElement;
    const opacityDone = vi.fn();
    const transformDone = vi.fn();

    animateElementFromTo(
      element,
      { opacity: 0 },
      { opacity: 1, duration: 0.2, ease: "linear", onComplete: opacityDone },
    );
    animateElementFromTo(
      element,
      { x: 20, y: 10, scaleX: 0.5, scaleY: 0.5 },
      {
        x: 0,
        y: 0,
        scaleX: 1,
        scaleY: 1,
        duration: 0.2,
        ease: "linear",
        overwrite: "auto",
        onComplete: transformDone,
      },
    );

    advance(200);
    expect(opacityDone).toHaveBeenCalledOnce();
    expect(transformDone).toHaveBeenCalledOnce();
  });

  it("clears specified inline styles and resets cached state", () => {
    const element = new FakeElement() as unknown as HTMLElement;
    element.style.transformOrigin = "0 0";
    element.style.willChange = "transform";
    animateElement(element, { y: -3, duration: 0.1, ease: "linear" });
    advance(100);
    expect(element.style.transform).toBe("translate3d(0px, -3px, 0)");

    clearMotionStyles(element, ["transform", "transformOrigin", "willChange"]);
    expect(element.style.transform).toBe("");
    expect(element.style.transformOrigin).toBe("");
    expect(element.style.willChange).toBe("");

    // Next animateElement starts from clean y=0, not -3.
    animateElement(element, { y: -6, duration: 0.2, ease: "linear" });
    advance(100);
    expect(element.style.transform).toBe("translate3d(0px, -3px, 0)");
    killElementMotion(element);
  });
});
