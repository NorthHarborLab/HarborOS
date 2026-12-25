import { effectScope, computed } from "vue";
import { afterEach, expect, it } from "vitest";
import {
  DEFAULT_DESKTOP_TIME_ZONE,
  formatDesktopDate,
  formatDesktopDateTime,
  formatDesktopRelativeTime,
  formatDesktopTime,
  formatUtcToDatetimeLocal,
  formatUtcToDesktopDate,
  formatUtcToDesktopDateTime,
  formatUtcToDesktopTime,
  getDesktopTimeZone,
  isValidDesktopTimeZone,
  isValidIanaTimeZone,
  listSupportedIanaTimeZones,
  parseDatetimeLocalToUtcIso,
  parseUtcDate,
  resolveDesktopTimeZone,
  setDesktopTimeZone,
  toDesktopZonedParts,
  useDesktopTimeZone,
} from "./dateTime";

afterEach(() => {
  setDesktopTimeZone(DEFAULT_DESKTOP_TIME_ZONE);
});

it("uses Beijing time by default including midnight regardless of the browser timezone", () => {
  expect(formatDesktopDateTime("2026-10-06T16:00:00Z")).toBe("2026-10-07 00:00:00 北京时间");
  expect(formatDesktopDateTime("2026-10-07T06:01:00Z")).toBe("2026-10-07 14:01:00 北京时间");
  expect(formatDesktopDateTime("invalid")).toBe("invalid");
});

it("treats naive ISO date-time strings without timezone offset as UTC0", () => {
  expect(parseUtcDate("2026-10-06T16:00:00")?.toISOString()).toBe("2026-10-06T16:00:00.000Z");
  expect(parseUtcDate("2026-10-06 16:00:00.25")?.toISOString()).toBe("2026-10-06T16:00:00.250Z");
  expect(formatUtcToDesktopDateTime("2026-10-06T16:00:00")).toBe("2026-10-07 00:00:00");
  expect(formatUtcToDesktopDateTime(null)).toBe("—");
  expect(formatUtcToDesktopDate("2026-10-06T16:00:00")).toBe("2026-10-07");
  expect(formatUtcToDesktopTime("2026-10-06T16:00:05.123", { includeMilliseconds: true })).toBe(
    "00:00:05.123",
  );
  expect(formatUtcToDesktopTime(undefined, { fallback: "N/A" })).toBe("N/A");
});

it("round-trips datetime-local values through the configured desktop timezone", () => {
  setDesktopTimeZone("Asia/Shanghai");
  expect(formatUtcToDatetimeLocal("2026-10-06T00:30:00.000Z")).toBe("2026-10-06T08:30");
  expect(parseDatetimeLocalToUtcIso("2026-10-06T08:30")).toBe("2026-10-06T00:30:00.000Z");
  expect(parseDatetimeLocalToUtcIso("2026-10-06T08:30:15")).toBe("2026-10-06T00:30:15.000Z");
  expect(parseDatetimeLocalToUtcIso("")).toBeNull();
  expect(parseDatetimeLocalToUtcIso("invalid")).toBeNull();

  setDesktopTimeZone("UTC");
  expect(parseDatetimeLocalToUtcIso("2026-10-06T08:30")).toBe("2026-10-06T08:30:00.000Z");
  expect(parseDatetimeLocalToUtcIso("2026-10-06T08:30", "America/New_York")).toBe(
    "2026-10-06T12:30:00.000Z",
  );
});

it("formats relative times and exposes reactive timezone state", () => {
  const now = Date.parse("2026-10-06T12:00:00Z");
  expect(formatDesktopRelativeTime("2026-10-06T11:59:55Z", { now })).toBe("刚刚");
  expect(formatDesktopRelativeTime("2026-10-06T11:55:00Z", { now })).toBe("5 分钟前");
  expect(formatDesktopRelativeTime("2026-10-06T14:00:00Z", { now })).toBe("2 小时后");
  expect(isValidIanaTimeZone("system")).toBe(false);
  expect(isValidIanaTimeZone("UTC")).toBe(true);
  expect(isValidIanaTimeZone("Asia/Shanghai")).toBe(true);
  expect(listSupportedIanaTimeZones().some((item) => item.value === "system")).toBe(false);
  const { resolvedTimeZone } = useDesktopTimeZone();
  expect(resolvedTimeZone.value).toBe("Asia/Shanghai");
  setDesktopTimeZone("UTC");
  expect(resolvedTimeZone.value).toBe("UTC");
});

it("reactively switches formatted date and time across configured timezones", () => {
  const scope = effectScope();
  const formatted = scope.run(() => computed(() => formatDesktopDateTime("2026-01-15T00:30:45Z")))!;
  const compact = scope.run(() =>
    computed(() => formatDesktopDateTime("2026-01-15T00:30:45Z", { includeZoneLabel: false })),
  )!;
  expect(formatted.value).toBe("2026-01-15 08:30:45 北京时间");
  expect(compact.value).toBe("2026-01-15 08:30:45");

  setDesktopTimeZone("UTC");
  expect(getDesktopTimeZone()).toBe("UTC");
  expect(formatted.value).toBe("2026-01-15 00:30:45 UTC");
  expect(compact.value).toBe("2026-01-15 00:30:45");
  expect(formatDesktopDate("2026-01-15T00:30:45Z")).toBe("2026-01-15");
  expect(formatDesktopTime("2026-01-15T00:30:45Z", { includeSeconds: false })).toBe("00:30");

  setDesktopTimeZone("America/New_York");
  expect(formatted.value).toBe("2026-01-14 19:30:45 UTC-5");
  expect(formatDesktopDate("2026-01-15T00:30:45Z")).toBe("2026-01-14");
  expect(toDesktopZonedParts("2026-01-15T00:30:45Z")).toEqual({
    year: 2026,
    month: 1,
    day: 14,
    hour: 19,
    minute: 30,
    second: 45,
    weekdayIndex: 2,
  });

  setDesktopTimeZone("system");
  expect(isValidDesktopTimeZone("system")).toBe(true);
  expect(resolveDesktopTimeZone("system").length).toBeGreaterThan(0);

  setDesktopTimeZone("Invalid/Zone");
  expect(getDesktopTimeZone()).toBe(DEFAULT_DESKTOP_TIME_ZONE);
  scope.stop();
});
