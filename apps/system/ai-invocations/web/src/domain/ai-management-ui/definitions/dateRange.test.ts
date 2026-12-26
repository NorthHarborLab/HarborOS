import { describe, expect, it } from "vitest";
import { presetDateRange, utcDateRange } from "./dateRange";

describe("invocation date range", () => {
  const now = new Date("2026-10-18T01:30:00.000Z");

  it("uses inclusive Beijing calendar days for the quick ranges", () => {
    expect(presetDateRange("today", now)).toEqual({
      endDate: "2026-10-18",
      preset: "today",
      startDate: "2026-10-18",
    });
    expect(presetDateRange("last-7-days", now)).toEqual({
      endDate: "2026-10-18",
      preset: "last-7-days",
      startDate: "2026-10-12",
    });
  });

  it("converts the inclusive Beijing dates to a UTC half-open interval", () => {
    expect(utcDateRange({ startDate: "2026-10-12", endDate: "2026-10-18" })).toEqual({
      from: "2026-10-11T16:00:00.000Z",
      to: "2026-10-18T16:00:00.000Z",
    });
  });

  it("rejects impossible, reversed and oversized ranges", () => {
    expect(() => utcDateRange({ startDate: "2026-02-30", endDate: "2026-03-01" })).toThrow(
      "请选择有效的开始日期和结束日期",
    );
    expect(() => utcDateRange({ startDate: "2026-10-19", endDate: "2026-10-18" })).toThrow(
      "开始日期不能晚于结束日期",
    );
    expect(() => utcDateRange({ startDate: "2025-10-17", endDate: "2026-10-18" })).toThrow(
      "查询范围不能超过 366 天",
    );
  });
});
