import { expect, it } from "vitest";
import { dayKey } from "./discover";
import {
  dateTarget,
  keyLength,
  keyOffset,
  sectionAt,
  thumbSize,
  timeMarks,
  trackFraction,
} from "./time-rail";

const group = (key: string, top: number) => ({ key, top, title: key });
const dates = [group("2026-03-31", 0), group("2026-02-28", 200), group("2025-12-31", 1800)];

it("locates the exact virtual section, including the first, the last and a very tall day", () => {
  expect(sectionAt(dates, -30)).toBe(0);
  expect(sectionAt(dates, 199.5)).toBe(0);
  expect(sectionAt(dates, 200)).toBe(1);
  expect(sectionAt(dates, 1799.5)).toBe(1);
  expect(sectionAt(dates, 1800)).toBe(2);
  expect(sectionAt([dates[0]!], 99999)).toBe(0);
});

it("limits rendered marks to the available height even with 10,000 day groups", () => {
  const days = Array.from({ length: 10000 }, (_, i) =>
    group(new Date(Date.UTC(2026, 11, 31 - i)).toISOString().slice(0, 10), 200 * i),
  );
  const height = 248;
  const marks = timeMarks(days, days.at(-1)!.top, height);
  expect(marks[0]?.position).toBe(0);
  expect(marks.length).toBeLessThanOrEqual(1 + height / 32);
  expect(marks.length).toBeGreaterThan(1);
  expect(marks[0]?.year).toBe("2026");
  for (let i = 1; i < marks.length; i++) {
    expect((marks[i]!.position - marks[i - 1]!.position) * height).toBeGreaterThanOrEqual(32);
  }
});

it("sizes the handle to the viewport, with room to drag even on a short track", () => {
  const metrics = { top: 0, range: 0, viewport: 600, inset: 100 };
  expect(thumbSize(400, metrics)).toBe(0);
  expect(thumbSize(400, { ...metrics, range: 3400 })).toBe(60);
  expect(thumbSize(400, { ...metrics, range: 1000000 })).toBe(40);
  expect(thumbSize(64, { ...metrics, range: 50 })).toBe(32);
});

it("preserves the grip offset and reaches both ends without snapping to a date", () => {
  for (const grab of [0, 3, 20, 39, 40]) {
    expect(trackFraction(90 + grab, 400, 40, grab)).toBe(0.25);
    expect(trackFraction(-10, 400, 40, grab)).toBe(0);
    expect(trackFraction(415, 400, 40, grab)).toBe(1);
  }
  expect(trackFraction(200, 400, 40)).toBe(0.5);
  expect(trackFraction(0, 400, 0)).toBe(0);
});

it("aligns date labels with the toolbar inset and clamps headings sharing the last screen", () => {
  const marks = timeMarks(
    [dates[0]!, group("2025-12-31", 200), group("2024-12-31", 1800), group("2023-12-31", 1950)],
    1500,
    360,
    100,
  );
  expect(marks.map((mark) => mark.position)).toEqual([0, 0.2, 1]);
  expect(marks.at(-1)?.year).toBe("2024");
});

it("labels only year boundaries, even when multiple months and days fit", () => {
  expect(timeMarks(dates, 2000, 800).map((m) => [m.index, m.year])).toEqual([
    [0, "2026"],
    [2, "2025"],
  ]);
  expect(timeMarks([group("2024", 0), group("2025", 400)], 800, 200).map((m) => m.year)).toEqual([
    "2024",
    "2025",
  ]);
});

it("steps by date or by viewport inside a long date and leaves unrelated keys alone", () => {
  const jump = (key: string, y: number) => keyOffset(key, dates, y, 400, 1800);
  expect(jump("ArrowDown", 0)).toBe(200);
  expect(jump("ArrowUp", 200)).toBe(0);
  expect(jump("ArrowDown", 200)).toBe(600);
  expect(jump("ArrowUp", 1800)).toBe(1400);
  expect(jump("PageUp", 100)).toBe(0);
  expect(jump("PageDown", 1750)).toBe(1800);
  expect(jump("Home", 1400)).toBe(0);
  expect(jump("End", 1400)).toBe(1800);
  expect(jump("Tab", 1400)).toBeUndefined();
});

it("uses the library time zone at midnight for day, month and year", () => {
  const stamp = Date.UTC(2025, 11, 31, 17);
  const local = dayKey(stamp, "Asia/Shanghai");
  expect(local.slice(0, keyLength.year)).toBe("2026");
  expect(local.slice(0, keyLength.month)).toBe("2026-01");
  expect(local.slice(0, keyLength.day)).toBe("2026-01-01");
  expect(dayKey(stamp, "America/Los_Angeles")).toBe("2025-12-31");
});

it("finds exact dates in either display order and stops at exhausted or repeated cursors", () => {
  const seen = new Set(["first"]);
  expect(dateTarget(dates, "2026-03-31", "2025-12-31", null, seen)).toBe(0);
  const months = dates.map((date) => ({ ...date, key: date.key.slice(0, 7) })).reverse();
  expect(dateTarget(months, "2026-02", "2025-12-31", "first", seen)).toBe(200);
  expect(dateTarget(dates, "2024-03-04", "2025-12-31", "second", seen)).toBe("next");
  expect(dateTarget(dates, "2024-03-04", "2025-12-31", "first", seen)).toBe("stalled");
  expect(dateTarget(dates, "2024-03-04", "2025-12-31", null, seen)).toBe("missing");
});

it("continues through a partial filtered date, but never past an absent one", () => {
  const seen = new Set<string>();
  expect(dateTarget([], "2025-03", "2025-03-01", "cursor", seen)).toBe("next");
  expect(dateTarget([], "2025-03", "2025-02-28", "cursor", seen)).toBe("missing");
  expect(dateTarget([], "2025", "2024-12-31", "cursor", seen)).toBe("missing");
  expect(dateTarget(dates, "2026-02-01", "2025-12-31", "cursor", seen)).toBe("missing");
});
