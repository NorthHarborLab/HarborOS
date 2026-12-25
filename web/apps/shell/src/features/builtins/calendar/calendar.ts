import { toDesktopZonedParts } from "@desktop/ui/dateTime";

export interface LocalDateValue {
  year: number;
  month: number;
  day: number;
}

export interface CalendarDay extends LocalDateValue {
  key: string;
  inCurrentMonth: boolean;
  weekday: number;
}

export const WEEKDAY_LABELS = ["一", "二", "三", "四", "五", "六", "日"] as const;
export const WEEKDAY_NAMES = [
  "星期一",
  "星期二",
  "星期三",
  "星期四",
  "星期五",
  "星期六",
  "星期日",
] as const;

export function toLocalDate(date: Date, timeZone?: string): LocalDateValue {
  const parts = toDesktopZonedParts(date, timeZone);
  if (parts) {
    return { year: parts.year, month: parts.month, day: parts.day };
  }
  return { year: date.getFullYear(), month: date.getMonth() + 1, day: date.getDate() };
}

export function dateKey(date: LocalDateValue) {
  return `${date.year}-${String(date.month).padStart(2, "0")}-${String(date.day).padStart(2, "0")}`;
}

export function parseDateKey(value: string | undefined): LocalDateValue | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value ?? "");
  if (!match) return null;
  const date = { year: Number(match[1]), month: Number(match[2]), day: Number(match[3]) };
  const utc = new Date(Date.UTC(date.year, date.month - 1, date.day, 12));
  const check = {
    year: utc.getUTCFullYear(),
    month: utc.getUTCMonth() + 1,
    day: utc.getUTCDate(),
  };
  return dateKey(check) === value ? date : null;
}

export function sameLocalDate(left: LocalDateValue, right: LocalDateValue) {
  return left.year === right.year && left.month === right.month && left.day === right.day;
}

export function weekdayIndex(date: LocalDateValue) {
  return (new Date(Date.UTC(date.year, date.month - 1, date.day, 12)).getUTCDay() + 6) % 7;
}

export function shiftMonth(month: Pick<LocalDateValue, "year" | "month">, offset: number) {
  const absolute = month.year * 12 + month.month - 1 + offset;
  return { year: Math.floor(absolute / 12), month: (((absolute % 12) + 12) % 12) + 1 };
}

export function reminderDateKey(
  value: string | null | undefined,
  timeZone?: string,
): string | null {
  if (!value) return null;
  const parts = toDesktopZonedParts(value, timeZone);
  return parts ? dateKey(parts) : null;
}

export function reminderTime(value: string | null | undefined, timeZone?: string): string {
  if (!value) return "";
  const parts = toDesktopZonedParts(value, timeZone);
  if (!parts) return "";
  return `${String(parts.hour).padStart(2, "0")}:${String(parts.minute).padStart(2, "0")}`;
}

export function yearPageStart(year: number) {
  return Math.floor(year / 12) * 12;
}

export function createMonthDays(year: number, month: number): CalendarDay[] {
  const leading = weekdayIndex({ year, month, day: 1 });
  return Array.from({ length: 42 }, (_, index) => {
    const utc = new Date(Date.UTC(year, month - 1, index - leading + 1, 12));
    const value: LocalDateValue = {
      year: utc.getUTCFullYear(),
      month: utc.getUTCMonth() + 1,
      day: utc.getUTCDate(),
    };
    return {
      ...value,
      key: dateKey(value),
      inCurrentMonth: value.year === year && value.month === month,
      weekday: weekdayIndex(value),
    };
  });
}

export function formatChineseDate(date: LocalDateValue) {
  return `${date.year}年${date.month}月${date.day}日 ${WEEKDAY_NAMES[weekdayIndex(date)]}`;
}
