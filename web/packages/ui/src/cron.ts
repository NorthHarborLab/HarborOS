import { desktopLocale } from "./locale";
import { cronText } from "./cronText";
import {
  isValidIanaTimeZone,
  parseUtcDate,
  resolveDesktopTimeZone,
  toDesktopZonedParts,
} from "./dateTime";

export type CronDialect = "quartz" | "unix-5-6";

export interface CronPreset {
  id: string;
  label: string;
  expression: string;
}

export interface CronValidationResult {
  valid: boolean;
  error?: string;
  normalized?: string;
  segmentCount?: number;
}

export interface ParsedCronSchedule {
  seconds: Set<number>;
  minutes: Set<number>;
  hours: Set<number>;
  days: Set<number>;
  months: Set<number>;
  weekDays: Set<number>;
  hasDayFilter: boolean;
  hasWeekDayFilter: boolean;
  dayIsLast: boolean;
  years?: Set<number>;
  rawParts: string[];
  dialect: CronDialect;
}

const MONTH_NAMES: Record<string, number> = {
  JAN: 1,
  FEB: 2,
  MAR: 3,
  APR: 4,
  MAY: 5,
  JUN: 6,
  JUL: 7,
  AUG: 8,
  SEP: 9,
  OCT: 10,
  NOV: 11,
  DEC: 12,
};

const WEEKDAY_NAMES_QUARTZ: Record<string, number> = {
  SUN: 1,
  MON: 2,
  TUE: 3,
  WED: 4,
  THU: 5,
  FRI: 6,
  SAT: 7,
};

const WEEKDAY_LABELS_CN = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"] as const;

export function getCronPresets(dialect: CronDialect = "quartz"): CronPreset[] {
  if (dialect === "unix-5-6") {
    return [
      { id: "every-5m", label: cronText("five"), expression: "*/5 * * * *" },
      { id: "every-15m", label: cronText("quarter"), expression: "*/15 * * * *" },
      { id: "every-30m", label: cronText("half"), expression: "*/30 * * * *" },
      { id: "hourly", label: cronText("hourly"), expression: "0 * * * *" },
      { id: "daily-02", label: cronText("dailyTwo"), expression: "0 2 * * *" },
      { id: "daily-03", label: cronText("dailyThree"), expression: "0 3 * * *" },
      { id: "weekly-mon", label: cronText("monday"), expression: "0 3 * * 1" },
      { id: "monthly-1st", label: cronText("first"), expression: "0 3 1 * *" },
    ];
  }
  return [
    { id: "every-5m", label: cronText("five"), expression: "0 */5 * * * ?" },
    { id: "every-15m", label: cronText("quarter"), expression: "0 */15 * * * ?" },
    { id: "every-30m", label: cronText("half"), expression: "0 */30 * * * ?" },
    { id: "hourly", label: cronText("hourly"), expression: "0 0 * * * ?" },
    { id: "daily-02", label: cronText("dailyTwo"), expression: "0 0 2 * * ?" },
    { id: "daily-03", label: cronText("dailyThree"), expression: "0 0 3 * * ?" },
    { id: "weekly-mon", label: cronText("monday"), expression: "0 0 3 ? * MON" },
    { id: "monthly-1st", label: cronText("first"), expression: "0 0 3 1 * ?" },
  ];
}

export const CRON_PRESETS: readonly CronPreset[] = getCronPresets("quartz");

/** 将标准 5 段 Unix Cron 规范化为 Quartz 6 段格式。 */
export function normalizeToQuartzCron(rawExpression: string): string {
  const parts = rawExpression.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 5) {
    const [minute, hour, rawDom, month, rawDow] = parts as [string, string, string, string, string];
    let dayOfMonth = rawDom;
    let dayOfWeek = rawDow;
    if (dayOfMonth === "*" && dayOfWeek === "*") {
      dayOfWeek = "?";
    } else if (dayOfMonth !== "*" && dayOfWeek === "*") {
      dayOfWeek = "?";
    } else if (dayOfMonth === "*" && dayOfWeek !== "*") {
      dayOfMonth = "?";
    }
    return `0 ${minute} ${hour} ${dayOfMonth} ${month} ${dayOfWeek}`;
  }
  return parts.join(" ");
}

function parseNumberOrAlias(token: string, aliases?: Record<string, number>): number | null {
  const upper = token.trim().toUpperCase();
  if (/^\d+$/.test(upper)) return Number(upper);
  if (aliases && upper in aliases) return aliases[upper]!;
  return null;
}

function normalizeWeekDayValue(raw: number, isQuartzDow: boolean): number {
  if (isQuartzDow) {
    // Quartz: 1=SUN, 2=MON, ..., 7=SAT -> JS 0=SUN, 1=MON, ..., 6=SAT
    return raw === 7 ? 6 : raw - 1;
  }
  // Unix: 0 or 7=SUN, 1=MON, ..., 6=SAT -> JS 0=SUN
  return raw === 7 ? 0 : raw;
}

function parseCronField(
  token: string,
  min: number,
  max: number,
  options: {
    label: string;
    allowQuestion?: boolean;
    allowLast?: boolean;
    aliases?: Record<string, number>;
    isQuartzDow?: boolean;
    isUnixDow?: boolean;
  },
): { values: Set<number>; isWildcard: boolean; isLast: boolean; error?: string } {
  const cleaned = token.trim().toUpperCase();
  if (!cleaned) {
    return {
      values: new Set(),
      isWildcard: false,
      isLast: false,
      error: cronText("missing", options.label),
    };
  }
  if (cleaned === "?") {
    if (!options.allowQuestion) {
      return {
        values: new Set(),
        isWildcard: false,
        isLast: false,
        error: cronText("unsupported", options.label),
      };
    }
    return { values: new Set(), isWildcard: true, isLast: false };
  }
  if (cleaned === "L" && options.allowLast) {
    return { values: new Set(), isWildcard: false, isLast: true };
  }

  const values = new Set<number>();
  const items = cleaned.split(",").filter(Boolean);
  if (!items.length) {
    return {
      values: new Set(),
      isWildcard: false,
      isLast: false,
      error: cronText("badFormat", options.label),
    };
  }

  for (const part of items) {
    const slashParts = part.split("/");
    if (slashParts.length > 2) {
      return {
        values: new Set(),
        isWildcard: false,
        isLast: false,
        error: cronText("badStep", options.label, part),
      };
    }
    const rangeExpr = slashParts[0]!;
    let step = 1;
    if (slashParts.length === 2) {
      if (!/^\d+$/.test(slashParts[1]!) || Number(slashParts[1]!) <= 0) {
        return {
          values: new Set(),
          isWildcard: false,
          isLast: false,
          error: cronText("positive", options.label, part),
        };
      }
      step = Number(slashParts[1]!);
    }

    let start: number;
    let end: number;
    if (rangeExpr === "*") {
      start = min;
      end = max;
    } else if (rangeExpr.includes("-")) {
      const bounds = rangeExpr.split("-");
      if (bounds.length !== 2) {
        return {
          values: new Set(),
          isWildcard: false,
          isLast: false,
          error: cronText("badRange", options.label, part),
        };
      }
      const parsedStart = parseNumberOrAlias(bounds[0]!, options.aliases);
      const parsedEnd = parseNumberOrAlias(bounds[1]!, options.aliases);
      if (parsedStart === null || parsedEnd === null) {
        return {
          values: new Set(),
          isWildcard: false,
          isLast: false,
          error: cronText("badValue", options.label, part),
        };
      }
      start = parsedStart;
      end = parsedEnd;
    } else {
      const parsed = parseNumberOrAlias(rangeExpr, options.aliases);
      if (parsed === null) {
        return {
          values: new Set(),
          isWildcard: false,
          isLast: false,
          error: cronText("badValue", options.label, part),
        };
      }
      start = parsed;
      end = slashParts.length === 2 ? max : parsed;
    }

    if (start < min || end > max || start > end) {
      return {
        values: new Set(),
        isWildcard: false,
        isLast: false,
        error: cronText("outside", options.label, min, max, part),
      };
    }

    if (options?.isQuartzDow) {
      for (let value = start; value <= end; value += step) {
        values.add(normalizeWeekDayValue(value, true));
      }
    } else if (options?.isUnixDow) {
      for (let value = start; value <= end; value += step) {
        values.add(normalizeWeekDayValue(value, false));
      }
    } else {
      for (let value = start; value <= end; value += step) {
        values.add(value);
      }
    }
  }

  return {
    values,
    isWildcard: cleaned === "*",
    isLast: false,
  };
}

function parseCronInternal(
  rawExpression: string,
  dialect: CronDialect = "quartz",
): { parsed?: ParsedCronSchedule; error?: string; normalized?: string; segmentCount?: number } {
  const trimmed = rawExpression?.trim() ?? "";
  if (!trimmed) {
    return { error: cronText("empty") };
  }
  const parts = trimmed.split(/\s+/).filter(Boolean);
  if (dialect === "unix-5-6") {
    if (parts.length !== 5 && parts.length !== 6) {
      return { error: cronText("unixCount") };
    }
    const offset = parts.length === 6 ? 1 : 0;
    const secResult =
      offset === 1
        ? parseCronField(parts[0]!, 0, 59, { label: cronText("second") })
        : { values: new Set([0]), isWildcard: false, isLast: false };
    if (secResult.error) return { error: secResult.error };
    const minResult = parseCronField(parts[offset]!, 0, 59, { label: cronText("minute") });
    if (minResult.error) return { error: minResult.error };
    const hourResult = parseCronField(parts[offset + 1]!, 0, 23, { label: cronText("hour") });
    if (hourResult.error) return { error: hourResult.error };
    const dayResult = parseCronField(parts[offset + 2]!, 1, 31, { label: cronText("day") });
    if (dayResult.error) return { error: dayResult.error };
    const monthResult = parseCronField(parts[offset + 3]!, 1, 12, { label: cronText("month") });
    if (monthResult.error) return { error: monthResult.error };
    const dowResult = parseCronField(parts[offset + 4]!, 0, 7, {
      label: cronText("weekday"),
      isUnixDow: true,
    });
    if (dowResult.error) return { error: dowResult.error };
    return {
      segmentCount: parts.length,
      normalized: parts.join(" "),
      parsed: {
        seconds: secResult.values,
        minutes: minResult.values,
        hours: hourResult.values,
        days: dayResult.values,
        months: monthResult.values,
        weekDays: dowResult.values,
        hasDayFilter: !dayResult.isWildcard,
        hasWeekDayFilter: !dowResult.isWildcard,
        dayIsLast: false,
        rawParts: parts,
        dialect,
      },
    };
  }

  if (parts.length !== 5 && parts.length !== 6 && parts.length !== 7) {
    return { error: cronText("quartzCount") };
  }

  const isFivePart = parts.length === 5;
  const quartzParts = isFivePart ? normalizeToQuartzCron(trimmed).split(/\s+/) : parts;
  const secResult = parseCronField(quartzParts[0]!, 0, 59, { label: cronText("second") });
  if (secResult.error) return { error: secResult.error };
  const minResult = parseCronField(quartzParts[1]!, 0, 59, { label: cronText("minute") });
  if (minResult.error) return { error: minResult.error };
  const hourResult = parseCronField(quartzParts[2]!, 0, 23, { label: cronText("hour") });
  if (hourResult.error) return { error: hourResult.error };
  const dayResult = parseCronField(quartzParts[3]!, 1, 31, {
    label: cronText("day"),
    allowQuestion: true,
    allowLast: true,
  });
  if (dayResult.error) return { error: dayResult.error };
  const monthResult = parseCronField(quartzParts[4]!, 1, 12, {
    label: cronText("month"),
    aliases: MONTH_NAMES,
  });
  if (monthResult.error) return { error: monthResult.error };
  const dowResult = parseCronField(quartzParts[5]!, 1, 7, {
    label: cronText("weekday"),
    allowQuestion: true,
    allowLast: true,
    aliases: WEEKDAY_NAMES_QUARTZ,
    isQuartzDow: true,
  });
  if (dowResult.error) return { error: dowResult.error };

  let years: Set<number> | undefined;
  if (quartzParts.length === 7) {
    const yearResult = parseCronField(quartzParts[6]!, 1970, 2099, { label: cronText("year") });
    if (yearResult.error) return { error: yearResult.error };
    years = yearResult.values;
  }

  if (quartzParts[3] === "?" && quartzParts[5] === "?") {
    return { error: cronText("bothUnknown") };
  }

  return {
    segmentCount: parts.length,
    normalized: quartzParts.join(" "),
    parsed: {
      seconds: secResult.values,
      minutes: minResult.values,
      hours: hourResult.values,
      days: dayResult.values,
      months: monthResult.values,
      weekDays: dowResult.values,
      hasDayFilter: quartzParts[3] !== "*" && quartzParts[3] !== "?",
      hasWeekDayFilter: quartzParts[5] !== "*" && quartzParts[5] !== "?",
      dayIsLast: dayResult.isLast,
      years,
      rawParts: parts,
      dialect,
    },
  };
}

export function validateCronExpression(
  expression: string | null | undefined,
  options?: { dialect?: CronDialect },
): CronValidationResult {
  const result = parseCronInternal(expression ?? "", options?.dialect ?? "quartz");
  if (result.error) {
    return { valid: false, error: result.error };
  }
  return {
    valid: true,
    normalized: result.normalized,
    segmentCount: result.segmentCount,
  };
}

function pad2(n: number): string {
  return String(n).padStart(2, "0");
}

function formatWeekDaysLabel(weekDays: Set<number>): string {
  const order = [1, 2, 3, 4, 5, 6, 0];
  const sorted = order.filter((day) => weekDays.has(day));
  if (sorted.length === 7) return cronText("daily");
  if (sorted.length === 5 && sorted.every((d) => d >= 1 && d <= 5)) return cronText("weekdays");
  if (sorted.length === 2 && weekDays.has(0) && weekDays.has(6)) return cronText("weekend");
  if (desktopLocale.value === "en-US")
    return sorted.map((d) => ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"][d]).join(", ");
  return `每${sorted.map((d) => WEEKDAY_LABELS_CN[d]!).join("、")}`;
}

/** 将合法的 Cron 表达式描述为简洁易读的中文语义。 */
export function describeCronExpression(
  expression: string | null | undefined,
  options?: { dialect?: CronDialect },
): string {
  const dialect = options?.dialect ?? "quartz";
  const result = parseCronInternal(expression ?? "", dialect);
  if (result.error || !result.parsed) return result.error ?? cronText("invalid");
  const { parsed } = result;
  const quartzParts =
    dialect === "unix-5-6"
      ? parsed.rawParts.length === 6
        ? parsed.rawParts
        : ["0", ...parsed.rawParts]
      : normalizeToQuartzCron(expression ?? "").split(/\s+/);
  const [sec, min, hour, dom, mon, dow] = quartzParts as [
    string,
    string,
    string,
    string,
    string,
    string,
  ];
  const isZeroSec = sec === "0";
  const stepMin = /^\*\/(\d+)$/.exec(min);
  const stepHour = /^\*\/(\d+)$/.exec(hour);

  if (
    stepMin &&
    hour === "*" &&
    (dom === "*" || dom === "?") &&
    mon === "*" &&
    (dow === "*" || dow === "?") &&
    isZeroSec
  ) {
    return cronText("minuteStep", stepMin[1]);
  }
  if (
    min === "0" &&
    stepHour &&
    (dom === "*" || dom === "?") &&
    mon === "*" &&
    (dow === "*" || dow === "?") &&
    isZeroSec
  ) {
    return cronText("hourStep", stepHour[1]);
  }
  if (
    stepHour &&
    /^\d+$/.test(min) &&
    (dom === "*" || dom === "?") &&
    mon === "*" &&
    (dow === "*" || dow === "?") &&
    isZeroSec
  ) {
    return cronText("atMinute", stepHour[1], min);
  }
  if (
    min === "0" &&
    hour === "*" &&
    (dom === "*" || dom === "?") &&
    mon === "*" &&
    (dow === "*" || dow === "?") &&
    isZeroSec
  ) {
    return cronText("everyHour");
  }

  const singleTime =
    parsed.hours.size === 1 && parsed.minutes.size === 1 && parsed.seconds.size === 1
      ? `${pad2([...parsed.hours][0]!)}:${pad2([...parsed.minutes][0]!)}${parsed.seconds.has(0) ? "" : `:${pad2([...parsed.seconds][0]!)}`}`
      : null;

  if (singleTime && mon === "*" && !parsed.hasDayFilter && !parsed.hasWeekDayFilter) {
    return cronText("atTime", singleTime);
  }
  if (singleTime && mon === "*" && !parsed.hasDayFilter && parsed.hasWeekDayFilter) {
    return cronText("onDays", formatWeekDaysLabel(parsed.weekDays), singleTime);
  }
  if (singleTime && mon === "*" && parsed.dayIsLast && !parsed.hasWeekDayFilter) {
    return cronText("lastOfMonth", singleTime);
  }
  if (
    singleTime &&
    mon === "*" &&
    parsed.hasDayFilter &&
    !parsed.hasWeekDayFilter &&
    parsed.days.size === 1
  ) {
    return cronText("dayOfMonth", [...parsed.days][0], singleTime);
  }
  if (singleTime && /^\d+$/.test(mon) && /^\d+$/.test(dom) && !parsed.hasWeekDayFilter) {
    return cronText("yearly", mon, dom, singleTime);
  }
  if (singleTime && /^\d+$/.test(mon) && parsed.hasDayFilter) {
    return cronText("yearlyDays", mon, singleTime);
  }

  const summaryParts: string[] = [];
  if (mon !== "*") summaryParts.push(cronText("months", mon));
  if (parsed.dayIsLast) summaryParts.push(cronText("last"));
  else if (parsed.hasDayFilter) summaryParts.push(cronText("days", dom));
  if (parsed.hasWeekDayFilter) summaryParts.push(formatWeekDaysLabel(parsed.weekDays));
  if (singleTime) summaryParts.push(singleTime);
  else {
    if (hour !== "*") summaryParts.push(cronText("hours", hour));
    if (min !== "*") summaryParts.push(cronText("minutes", min));
    if (!isZeroSec) summaryParts.push(cronText("seconds", sec));
  }
  return summaryParts.length ? cronText("summary", summaryParts.join(" ")) : cronText("custom");
}

function getDaysInMonth(year: number, month: number): number {
  return new Date(Date.UTC(year, month, 0)).getUTCDate();
}

function wallClockToUtcMs(
  year: number,
  month: number,
  day: number,
  hour: number,
  minute: number,
  second: number,
  timeZone: string,
): number {
  const targetUtcMs = Date.UTC(year, month - 1, day, hour, minute, second);
  let candidate = targetUtcMs;
  for (let i = 0; i < 3; i += 1) {
    const parts = toDesktopZonedParts(candidate, timeZone);
    if (!parts) return candidate;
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
    candidate += delta;
  }
  return candidate;
}

function matchesDay(parsed: ParsedCronSchedule, year: number, month: number, day: number): boolean {
  const dayMatch = parsed.dayIsLast ? day === getDaysInMonth(year, month) : parsed.days.has(day);
  // JS weekday: 0=SUN, 1=MON, ..., 6=SAT; toDesktopZonedParts weekdayIndex: 0=MON, ..., 6=SUN
  const partsWeekday = new Date(Date.UTC(year, month - 1, day)).getUTCDay();
  const dowMatch = parsed.weekDays.has(partsWeekday);
  if (parsed.hasDayFilter && parsed.hasWeekDayFilter) {
    return parsed.dialect === "unix-5-6" ? dayMatch || dowMatch : dayMatch && dowMatch;
  }
  if (parsed.hasDayFilter) return dayMatch;
  if (parsed.hasWeekDayFilter) return dowMatch;
  return true;
}

function findNextSorted(values: number[], current: number): number | null {
  for (const value of values) {
    if (value >= current) return value;
  }
  return null;
}

/**
 * 按指定执行时区计算接下来 count 次触发的 UTC Date 列表。
 */
export function getNextCronOccurrences(
  expression: string | null | undefined,
  options?: {
    timeZone?: string | null;
    count?: number;
    after?: Date | number | string;
    dialect?: CronDialect;
  },
): Date[] {
  const result = parseCronInternal(expression ?? "", options?.dialect ?? "quartz");
  if (result.error || !result.parsed) return [];
  const parsed = result.parsed;
  const count = Math.max(1, Math.min(10, Math.trunc(options?.count ?? 3)));
  const zone =
    options?.timeZone && isValidIanaTimeZone(options.timeZone)
      ? options.timeZone.trim()
      : resolveDesktopTimeZone();
  const baseDate = options?.after ? (parseUtcDate(options.after) ?? new Date()) : new Date();
  let cursorMs = Math.floor(baseDate.getTime() / 1000) * 1000 + 1000;

  const months = [...parsed.months].sort((a, b) => a - b);
  const hours = [...parsed.hours].sort((a, b) => a - b);
  const minutes = [...parsed.minutes].sort((a, b) => a - b);
  const seconds = [...parsed.seconds].sort((a, b) => a - b);
  if (!months.length || !hours.length || !minutes.length || !seconds.length) return [];

  const occurrences: Date[] = [];
  const startYear = (toDesktopZonedParts(cursorMs, zone) ?? { year: baseDate.getUTCFullYear() })
    .year;
  const maxYear = startYear + 10;

  while (occurrences.length < count) {
    const wall = toDesktopZonedParts(cursorMs, zone);
    if (!wall || wall.year > maxYear) break;

    const { year, month, day, hour, minute, second } = wall;
    if (parsed.years && !parsed.years.has(year)) {
      const nextYear = [...parsed.years].sort((a, b) => a - b).find((y) => y > year);
      if (!nextYear || nextYear > maxYear) break;
      cursorMs = wallClockToUtcMs(
        nextYear,
        months[0]!,
        1,
        hours[0]!,
        minutes[0]!,
        seconds[0]!,
        zone,
      );
      continue;
    }

    const nextMonth = findNextSorted(months, month);
    if (nextMonth === null) {
      cursorMs = wallClockToUtcMs(
        year + 1,
        months[0]!,
        1,
        hours[0]!,
        minutes[0]!,
        seconds[0]!,
        zone,
      );
      continue;
    }
    if (nextMonth > month) {
      cursorMs = wallClockToUtcMs(year, nextMonth, 1, hours[0]!, minutes[0]!, seconds[0]!, zone);
      continue;
    }

    if (!matchesDay(parsed, year, month, day)) {
      const daysInMonth = getDaysInMonth(year, month);
      if (day < daysInMonth) {
        cursorMs = wallClockToUtcMs(
          year,
          month,
          day + 1,
          hours[0]!,
          minutes[0]!,
          seconds[0]!,
          zone,
        );
      } else {
        const followingMonth = findNextSorted(months, month + 1);
        if (followingMonth !== null) {
          cursorMs = wallClockToUtcMs(
            year,
            followingMonth,
            1,
            hours[0]!,
            minutes[0]!,
            seconds[0]!,
            zone,
          );
        } else {
          cursorMs = wallClockToUtcMs(
            year + 1,
            months[0]!,
            1,
            hours[0]!,
            minutes[0]!,
            seconds[0]!,
            zone,
          );
        }
      }
      continue;
    }

    const nextHour = findNextSorted(hours, hour);
    if (nextHour === null) {
      const daysInMonth = getDaysInMonth(year, month);
      if (day < daysInMonth) {
        cursorMs = wallClockToUtcMs(
          year,
          month,
          day + 1,
          hours[0]!,
          minutes[0]!,
          seconds[0]!,
          zone,
        );
      } else {
        cursorMs = wallClockToUtcMs(
          month === 12 ? year + 1 : year,
          month === 12 ? 1 : month + 1,
          1,
          hours[0]!,
          minutes[0]!,
          seconds[0]!,
          zone,
        );
      }
      continue;
    }
    if (nextHour > hour) {
      cursorMs = wallClockToUtcMs(year, month, day, nextHour, minutes[0]!, seconds[0]!, zone);
      continue;
    }

    const nextMinute = findNextSorted(minutes, minute);
    if (nextMinute === null) {
      if (hour < 23) {
        cursorMs = wallClockToUtcMs(year, month, day, hour + 1, minutes[0]!, seconds[0]!, zone);
      } else {
        const daysInMonth = getDaysInMonth(year, month);
        if (day < daysInMonth) {
          cursorMs = wallClockToUtcMs(
            year,
            month,
            day + 1,
            hours[0]!,
            minutes[0]!,
            seconds[0]!,
            zone,
          );
        } else {
          cursorMs = wallClockToUtcMs(
            month === 12 ? year + 1 : year,
            month === 12 ? 1 : month + 1,
            1,
            hours[0]!,
            minutes[0]!,
            seconds[0]!,
            zone,
          );
        }
      }
      continue;
    }
    if (nextMinute > minute) {
      cursorMs = wallClockToUtcMs(year, month, day, hour, nextMinute, seconds[0]!, zone);
      continue;
    }

    const nextSecond = findNextSorted(seconds, second);
    if (nextSecond === null) {
      if (minute < 59) {
        cursorMs = wallClockToUtcMs(year, month, day, hour, minute + 1, seconds[0]!, zone);
      } else {
        cursorMs = cursorMs + (60 - second) * 1000;
      }
      continue;
    }
    if (nextSecond > second) {
      cursorMs = wallClockToUtcMs(year, month, day, hour, minute, nextSecond, zone);
      continue;
    }

    occurrences.push(new Date(cursorMs));
    cursorMs += 1000;
  }

  return occurrences;
}

export function extractCronSegments(
  expression: string | null | undefined,
  dialect: CronDialect = "quartz",
): string[] {
  const parts = (expression ?? "").trim().split(/\s+/).filter(Boolean);
  if (dialect === "unix-5-6") {
    if (parts.length === 6) return parts;
    if (parts.length === 5) return ["0", ...parts];
    return ["0", "0", "2", "*", "*", "*"];
  }
  if (parts.length === 6 || parts.length === 7) return parts.slice(0, 6);
  if (parts.length === 5) return normalizeToQuartzCron(parts.join(" ")).split(/\s+/);
  return ["0", "0", "2", "*", "*", "?"];
}

export function buildCronFromWeekDays(
  weekDays: readonly number[],
  hour: number,
  minute: number,
  dialect: CronDialect = "quartz",
): string {
  const cleanHour = Math.max(0, Math.min(23, Math.trunc(hour)));
  const cleanMinute = Math.max(0, Math.min(59, Math.trunc(minute)));
  const unique = [...new Set(weekDays.filter((d) => d >= 0 && d <= 6))];
  const order = [1, 2, 3, 4, 5, 6, 0];
  const sorted = order.filter((d) => unique.includes(d));
  const finalDays = sorted.length ? sorted : [1];
  if (dialect === "unix-5-6") {
    return `${cleanMinute} ${cleanHour} * * ${finalDays.join(",")}`;
  }
  const quartzNames = ["SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT"] as const;
  return `0 ${cleanMinute} ${cleanHour} ? * ${finalDays.map((d) => quartzNames[d]!).join(",")}`;
}

export function buildCronForMonthDay(
  day: number,
  hour: number,
  minute: number,
  dialect: CronDialect = "quartz",
): string {
  const cleanDay = Math.max(1, Math.min(31, Math.trunc(day)));
  const cleanHour = Math.max(0, Math.min(23, Math.trunc(hour)));
  const cleanMinute = Math.max(0, Math.min(59, Math.trunc(minute)));
  return dialect === "unix-5-6"
    ? `${cleanMinute} ${cleanHour} ${cleanDay} * *`
    : `0 ${cleanMinute} ${cleanHour} ${cleanDay} * ?`;
}

export function buildCronForDaily(
  hour: number,
  minute: number,
  dialect: CronDialect = "quartz",
): string {
  const cleanHour = Math.max(0, Math.min(23, Math.trunc(hour)));
  const cleanMinute = Math.max(0, Math.min(59, Math.trunc(minute)));
  return dialect === "unix-5-6"
    ? `${cleanMinute} ${cleanHour} * * *`
    : `0 ${cleanMinute} ${cleanHour} * * ?`;
}

export function buildCronForInterval(
  unit: "minute" | "hour",
  step: number,
  dialect: CronDialect = "quartz",
): string {
  const maxStep = unit === "minute" ? 59 : 23;
  const cleanStep = Math.max(1, Math.min(maxStep, Math.trunc(step)));
  if (unit === "minute") {
    return dialect === "unix-5-6" ? `*/${cleanStep} * * * *` : `0 */${cleanStep} * * * ?`;
  }
  return dialect === "unix-5-6" ? `0 */${cleanStep} * * *` : `0 0 */${cleanStep} * * ?`;
}

export { WEEKDAY_LABELS_CN };
