import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createPresenceSampler } from "./presenceSampler";

function createFakeDoc() {
  const target = new EventTarget();
  let hidden = false;
  let focused = true;
  return {
    get hidden() {
      return hidden;
    },
    setHidden(value: boolean) {
      hidden = value;
      target.dispatchEvent(new Event("visibilitychange"));
    },
    hasFocus: () => focused,
    setHasFocus(value: boolean) {
      focused = value;
    },
    addEventListener: target.addEventListener.bind(target),
    removeEventListener: target.removeEventListener.bind(target),
  };
}

describe("presenceSampler", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-26T10:00:00.000Z"));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("transitions between active, idle, and locked cleanly", () => {
    const target = new EventTarget();
    const doc = createFakeDoc();
    const events: string[] = [];
    const sampler = createPresenceSampler({
      target,
      doc,
      idleThresholdMs: 60_000,
      tickIntervalMs: 10_000,
      onChange: (snapshot) => events.push(`${snapshot.state}:${snapshot.windowFocused}`),
    });

    sampler.start();
    expect(sampler.getSnapshot().state).toBe("active");

    vi.advanceTimersByTime(60_000);
    expect(sampler.getSnapshot().state).toBe("idle");
    expect(sampler.getSnapshot().idleSeconds).toBe(60);

    target.dispatchEvent(new Event("mousemove"));
    expect(sampler.getSnapshot().state).toBe("active");
    expect(sampler.getSnapshot().idleSeconds).toBe(0);

    target.dispatchEvent(new Event("blur"));
    expect(sampler.getSnapshot().windowFocused).toBe(false);

    target.dispatchEvent(new Event("focus"));
    expect(sampler.getSnapshot().windowFocused).toBe(true);

    doc.setHidden(true);
    expect(sampler.getSnapshot().state).toBe("idle");

    doc.setHidden(false);
    expect(sampler.getSnapshot().state).toBe("active");

    sampler.setLocked(true);
    expect(sampler.getSnapshot().state).toBe("locked");
    target.dispatchEvent(new Event("mousemove"));
    expect(sampler.getSnapshot().state).toBe("locked");

    sampler.setLocked(false);
    expect(sampler.getSnapshot().state).toBe("active");
    expect(events).toContain("idle:true");
    expect(events).toContain("locked:true");

    sampler.stop();
    const before = sampler.getSnapshot().idleSeconds;
    vi.advanceTimersByTime(120_000);
    expect(sampler.getSnapshot().idleSeconds).toBeGreaterThanOrEqual(before + 120);
  });

  it("ignores keyboard activity and removes listeners and timers on stop", () => {
    const target = new EventTarget();
    const doc = createFakeDoc();
    const sampler = createPresenceSampler({
      target,
      doc,
      idleThresholdMs: 30_000,
      tickIntervalMs: 5_000,
    });
    sampler.start();

    vi.advanceTimersByTime(35_000);
    expect(sampler.getSnapshot().state).toBe("idle");

    for (const type of ["keydown", "keyup", "keypress", "input"]) {
      target.dispatchEvent(new Event(type));
    }
    const snapshot = sampler.getSnapshot();
    expect(Object.keys(snapshot).sort()).toEqual([
      "idleSeconds",
      "sampledAt",
      "state",
      "windowFocused",
    ]);
    expect(snapshot.state).toBe("idle");
    expect(snapshot.idleSeconds).toBe(35);
    target.dispatchEvent(new Event("pointerdown"));
    expect(sampler.getSnapshot().state).toBe("active");
    sampler.start();
    expect(vi.getTimerCount()).toBe(1);
    sampler.stop();
    expect(vi.getTimerCount()).toBe(0);
    vi.advanceTimersByTime(5000);
    target.dispatchEvent(new Event("mousemove"));
    target.dispatchEvent(new Event("pointerdown"));
    target.dispatchEvent(new Event("blur"));
    doc.setHidden(true);
    expect(sampler.getSnapshot()).toMatchObject({
      state: "active",
      windowFocused: true,
      idleSeconds: 5,
    });
  });
});
