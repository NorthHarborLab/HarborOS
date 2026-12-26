import { describe, expect, it } from "vitest";
import {
  calendarMonth,
  calendarPosition,
  inCalendarBounds,
  localToday,
  matchDateRangePreset,
  orderedRange,
  resolveDateRangePreset,
  validCalendarValue,
  type DateRangePreset,
} from "./calendarPicker";

describe("calendar picker", () => {
  it("fills six Sunday-first weeks across New Year with unique current-month endpoints", () => {
    const left = calendarMonth("2026-12", 0);
    const right = calendarMonth("2026-12", 1);
    expect(left.days).toHaveLength(42);
    expect(left.days[0]).toMatchObject({ value: "2026-11-29", outside: true });
    expect(left.days.at(-1)?.value).toBe("2027-01-09");
    expect(right.title).toBe("2027 年 1 月");
    expect(right.days[0]?.value).toBe("2026-12-27");
    const days = [...left.days, ...right.days].filter((day) => !day.outside);
    expect(days.filter((day) => day.last).map((day) => day.value)).toEqual([
      "2026-12-31",
      "2027-01-31",
    ]);
    expect(
      days.filter((day) => day.value >= "2026-12-01" && day.value <= "2027-01-19"),
    ).toHaveLength(50);
  });
  it("handles leap years, negative offsets and local dates", () => {
    expect(calendarMonth("2025-02", -12).days.filter((day) => !day.outside)).toHaveLength(29);
    expect(calendarMonth("2027-01", -1).key).toBe("2026-12");
    expect(localToday(new Date(2026, 0, 1, 0, 5))).toBe("2026-01-01");
    expect(validCalendarValue("2025-02-29", false)).toBe(false);
    expect(validCalendarValue("2024-02-29", false)).toBe(true);
  });
  it("orders a reverse preview, same day and same-day times", () => {
    expect(orderedRange("2027-01-01", "2026-12-30")).toEqual(["2026-12-30", "2027-01-01"]);
    expect(orderedRange("2026-12-24", "2026-12-24")).toEqual(["2026-12-24", "2026-12-24"]);
    expect(orderedRange("2026-12-24T12:00", "2026-12-24T09:30")[0]).toBe("2026-12-24T09:30");
  });
  it("keeps boundary days selectable but checks exact minutes before commit", () => {
    const min = "2026-12-01T10:15",
      max = "2027-01-01";
    expect(inCalendarBounds("2026-12-01", min, max)).toBe(true);
    expect(validCalendarValue("2026-12-01T10:14", true, min, max)).toBe(false);
    expect(validCalendarValue(min, true, min, max)).toBe(true);
    expect(validCalendarValue("2027-01-01T23:59", true, min, max)).toBe(true);
    expect(validCalendarValue("2027-01-01T24:00", true, min, max)).toBe(false);
    expect(validCalendarValue("2027-01-02T00:00", true, min, max)).toBe(false);
  });
  it("flips above the trigger and keeps both viewport margins", () => {
    const panel = { width: 590, height: 314 };
    expect(calendarPosition({ left: 620, top: 510, bottom: 542 }, panel, 800, 600)).toEqual({
      left: "202px",
      top: "190px",
    });
    expect(calendarPosition({ left: 0, top: 10, bottom: 42 }, panel, 800, 600)).toEqual({
      left: "8px",
      top: "48px",
    });
  });
  it("resolves static and lazy presets and matches active id or date bounds", () => {
    const presets: DateRangePreset[] = [
      { id: "today", label: "今天", range: ["2026-12-26", "2026-12-26"] },
      { id: "last-7-days", label: "近 7 天", range: () => ["2026-12-26", "2026-12-20"] },
    ];
    expect(resolveDateRangePreset(presets[0]!)).toEqual(["2026-12-26", "2026-12-26"]);
    expect(resolveDateRangePreset(presets[1]!)).toEqual(["2026-12-20", "2026-12-26"]);
    expect(matchDateRangePreset(presets, "2026-12-20", "2026-12-26")?.id).toBe("last-7-days");
    expect(matchDateRangePreset(presets, "2026-12-20", "2026-12-26", "today")?.id).toBe("today");
    expect(matchDateRangePreset(presets, "2026-12-01", "2026-12-10")).toBeUndefined();
    expect(matchDateRangePreset(undefined, "2026-12-26", "2026-12-26")).toBeUndefined();
  });
});
