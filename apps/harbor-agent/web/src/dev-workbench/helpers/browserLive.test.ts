import { describe, expect, it } from "vitest";
import { browserPoint, verifyLiveStep, browserLogEntry } from "./browserLive";
describe("实时预览", () => {
  it("用实际缩放比例映射视口并拒绝边界外点击", () => {
    const rect = { left: 10, top: 20, width: 640, height: 400 };
    expect(browserPoint(330, 220, rect)).toEqual({ x: 640, y: 400 });
    expect(browserPoint(649.95, 419.99, rect)).toEqual({ x: 1279, y: 799 });
    expect(browserPoint(650, 419, rect)).toBeUndefined();
    expect(browserPoint(15, 15, rect)).toBeUndefined();
    expect(browserPoint(NaN, 25, rect)).toBeUndefined();
    expect(browserPoint(15, 25, { ...rect, width: 0 })).toBeUndefined();
  });
  it("只接受对应操作的下一帧且暂停不能泄露画面", () => {
    const frame = { completed: 0, total: 2, image: "masked", paused: false, rejected: false };
    const first = { controlId: "id", sequence: 1, frame, report: null };
    const next = { ...first, sequence: 2, frame: { ...frame, completed: 1 } };
    const paused = { ...first, sequence: 2, frame: { ...frame, image: null, paused: true } };
    expect(() => verifyLiveStep(first, next, { kind: "next" })).not.toThrow();
    expect(() => verifyLiveStep(first, next, { kind: "click", x: 5, y: 4 })).toThrow();
    expect(() => verifyLiveStep(first, paused, { kind: "pause" })).not.toThrow();
    expect(() =>
      verifyLiveStep(
        first,
        { ...paused, frame: { ...paused.frame, image: "leak" } },
        { kind: "pause" },
      ),
    ).toThrow();
    expect(() => verifyLiveStep(paused, { ...first, sequence: 3 }, { kind: "frame" })).toThrow();
    expect(() =>
      verifyLiveStep(paused, { ...first, sequence: 3 }, { kind: "resume" }),
    ).not.toThrow();
    expect(() => verifyLiveStep(paused, { ...next, sequence: 3 }, { kind: "next" })).toThrow();
    expect(() =>
      verifyLiveStep(first, { ...next, controlId: "wrong" }, { kind: "next" }),
    ).toThrow();
  });
  it("记录只包含动作类别、耗时和步骤计数", () => {
    expect(browserLogEntry({ kind: "fill", text: "private" }, 1, 45.8, false)).toEqual({
      kind: "fill",
      completed: 1,
      elapsedMs: 46,
      rejected: false,
    });
    expect(browserLogEntry({ kind: "click", x: 10, y: 4 }, 2, 1, true)).not.toHaveProperty("x");
  });
});
