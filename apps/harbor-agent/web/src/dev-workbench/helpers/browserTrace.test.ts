import { describe, expect, it } from "vitest";
import { encodePreviewTrace, previewDuration } from "./browserTrace";

describe("preview runtime trace", () => {
  it("emits only fixed names and durations on a relative microsecond clock", () => {
    const first = { name: "navigate" as const, micros: 1200, url: "private" };
    const second = { name: "fill" as const, micros: 300, value: "private" };
    const text = new TextDecoder().decode(encodePreviewTrace([first, second]));
    expect(JSON.parse(text)).toEqual({
      traceEvents: [
        { name: "navigate", cat: "harbor.preview", ph: "X", pid: 1, tid: 1, ts: 0, dur: 1200 },
        { name: "fill", cat: "harbor.preview", ph: "X", pid: 1, tid: 1, ts: 1200, dur: 300 },
      ],
    });
    expect(previewDuration(1200)).toBe("1.20 毫秒");
    expect(previewDuration(1_230_000)).toBe("1.23 秒");
  });
  it("rejects raw content, prototype keys and invalid clocks", () => {
    for (const name of ["private", "constructor", "__proto__"])
      expect(() => encodePreviewTrace([{ name: name as "click", micros: 20 }])).toThrow();
    for (const micros of [-1, NaN, 11.5, 210_000_001])
      expect(() => encodePreviewTrace([{ name: "navigate", micros }])).toThrow();
  });
});
