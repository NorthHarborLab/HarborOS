import { formatDesktopDate, toDesktopZonedParts } from "@mistyberry/desktop-sdk/ui/dateTime";
import { t } from "../i18n";

export type DatePreset = "custom" | "last-30-days" | "last-7-days" | "today" | "yesterday";

export interface LocalDateRange {
  endDate: string;
  preset: DatePreset;
  startDate: string;
}

export interface UtcDateRange {
  from: string;
  to: string;
}

const DAY_MS = 86_400_000;
const DATE_PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/;

export function presetDateRange(
  preset: Exclude<DatePreset, "custom">,
  now = new Date(),
  timeZone?: string,
): LocalDateRange {
  const today = formatDesktopDate(now, timeZone);
  if (preset === "today") return { endDate: today, preset, startDate: today };
  if (preset === "yesterday") {
    const yesterday = addDays(today, -1);
    return { endDate: yesterday, preset, startDate: yesterday };
  }
  const days = preset === "last-7-days" ? 7 : 30;
  return { endDate: today, preset, startDate: addDays(today, 1 - days) };
}

export function utcDateRange(
  range: Pick<LocalDateRange, "endDate" | "startDate">,
  timeZone?: string,
): UtcDateRange {
  const start = localDateTimestamp(range.startDate);
  const end = localDateTimestamp(range.endDate);
  if (start === undefined || end === undefined) throw new Error(t("dateRange.invalidSelect"));
  if (start > end) throw new Error(t("dateRange.startAfterEnd"));
  if ((end - start) / DAY_MS >= 366) throw new Error(t("dateRange.exceedMaxDays"));
  return {
    from: zonedMidnightUtcIso(range.startDate, timeZone),
    to: zonedMidnightUtcIso(addDays(range.endDate, 1), timeZone),
  };
}

export function rangeLabel(range: Pick<LocalDateRange, "endDate" | "startDate">): string {
  return range.startDate === range.endDate
    ? range.startDate
    : t("dateRange.fromTo", { start: range.startDate, end: range.endDate });
}

function zonedMidnightUtcIso(dateString: string, timeZone?: string): string {
  const targetUtcMs = localDateTimestamp(dateString);
  if (targetUtcMs === undefined) throw new Error(t("dateRange.invalidFormat"));
  let candidateMs = targetUtcMs;
  for (let attempt = 0; attempt < 2; attempt += 1) {
    const parts = toDesktopZonedParts(candidateMs, timeZone);
    if (!parts) break;
    const zonedUtcMs = Date.UTC(
      parts.year,
      parts.month - 1,
      parts.day,
      parts.hour,
      parts.minute,
      parts.second,
    );
    const delta = targetUtcMs - zonedUtcMs;
    if (delta === 0) break;
    candidateMs += delta;
  }
  return new Date(candidateMs).toISOString();
}

function addDays(value: string, days: number): string {
  const timestamp = localDateTimestamp(value);
  if (timestamp === undefined) throw new Error(t("dateRange.invalidFormat"));
  return new Date(timestamp + days * DAY_MS).toISOString().slice(0, 10);
}

function localDateTimestamp(value: string): number | undefined {
  const match = DATE_PATTERN.exec(value);
  if (!match) return;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const timestamp = Date.UTC(year, month - 1, day);
  const normalized = new Date(timestamp).toISOString().slice(0, 10);
  return normalized === value ? timestamp : undefined;
}
