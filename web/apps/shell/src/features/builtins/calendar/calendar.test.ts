import { dayLabel } from "./dayLabel";
import { describe, expect, it } from "vitest";
import {
  createMonthDays,
  dateKey,
  formatChineseDate,
  parseDateKey,
  reminderDateKey,
  reminderTime,
  shiftMonth,
  weekdayIndex,
  yearPageStart,
} from "./calendar";

describe("built-in calendar", () => {
  it("shows lunar days, month starts, solar terms and holidays in the flyout", () => {
    const labels = createMonthDays(2026, 12).map(dayLabel);
    expect(labels[1]).toBe("廿三");
    expect(labels[9]).toBe("冬月");
    expect(labels[22]).toBe("冬至");
    expect(labels[25]).toBe("圣诞节");
    expect(labels[32]).toBe("元旦");
    expect(labels[39]).toBe("腊月");
    expect(dayLabel({ year: 2026, month: 2, day: 17 })).toBe("春节");
  });

  it("builds a Monday-first six-week month grid across year boundaries", () => {
    const days = createMonthDays(2026, 1);
    expect(days).toHaveLength(42);
    expect(days[0]).toMatchObject({ year: 2025, month: 12, day: 29, weekday: 0 });
    expect(days.at(-1)).toMatchObject({ year: 2026, month: 2, day: 8, weekday: 6 });
    expect(shiftMonth({ year: 2026, month: 1 }, -1)).toEqual({ year: 2025, month: 12 });
    expect(shiftMonth({ year: 2026, month: 12 }, 1)).toEqual({ year: 2027, month: 1 });
  });

  it("handles leap years and formats dates from local calendar fields", () => {
    const leapDay = createMonthDays(2024, 2).find((day) => day.inCurrentMonth && day.day === 29);
    expect(leapDay).toBeDefined();
    expect(dateKey(leapDay!)).toBe("2024-02-29");
    expect(weekdayIndex(leapDay!)).toBe(3);
    expect(formatChineseDate(leapDay!)).toBe("2024年2月29日 星期四");
    expect(createMonthDays(2023, 2).filter((day) => day.inCurrentMonth)).toHaveLength(28);
  });

  it("uses configured display timezone for reminder dates and rejects invalid timestamps", () => {
    const utcInstant = "2025-12-31T20:15:00.000Z";
    expect(reminderDateKey(utcInstant, "UTC")).toBe("2025-12-31");
    expect(reminderDateKey(utcInstant, "Asia/Shanghai")).toBe("2026-01-01");
    expect(reminderDateKey("not-a-date")).toBeNull();
    expect(reminderDateKey(null)).toBeNull();
    expect(reminderTime("2025-12-31T23:05:00.000Z", "Asia/Shanghai")).toBe("07:05");
    expect(reminderTime("2025-12-31T23:05:00.000Z", "UTC")).toBe("23:05");
  });

  it("parses only real zero-padded local calendar dates", () => {
    expect(parseDateKey("2024-02-29")).toEqual({ year: 2024, month: 2, day: 29 });
    expect(parseDateKey("2023-02-29")).toBeNull();
    expect(parseDateKey("2024-2-09")).toBeNull();
    expect(parseDateKey(undefined)).toBeNull();
  });

  it("creates stable twelve-year picker pages across zero", () => {
    expect(yearPageStart(2026)).toBe(2016);
    expect(yearPageStart(2031)).toBe(2028);
    expect(yearPageStart(-1)).toBe(-12);
  });
});
