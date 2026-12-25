import { computed, readonly, ref } from "vue";

export const DEFAULT_DESKTOP_TIME_ZONE = "Asia/Shanghai";

export interface DesktopTimeZoneOption {
  value: string;
  label: string;
  shortLabel?: string;
  offsetLabel?: string;
  keywords?: string;
}

interface TimeZonePresetMeta {
  value: string;
  name: string;
  keywords: string;
}

const DESKTOP_TIME_ZONE_PRESETS: readonly TimeZonePresetMeta[] = [
  {
    value: "Asia/Shanghai",
    name: "北京时间",
    keywords: "beijing china shanghai 中国 北京 上海 cst +8 utc+8",
  },
  {
    value: "UTC",
    name: "协调世界时",
    keywords: "utc gmt zero 世界时 格林威治 utc+0",
  },
  {
    value: "Asia/Hong_Kong",
    name: "香港时间",
    keywords: "hong kong hkt 香港 +8 utc+8",
  },
  {
    value: "Asia/Taipei",
    name: "台北时间",
    keywords: "taipei taiwan 台北 台湾 +8 utc+8",
  },
  {
    value: "Asia/Singapore",
    name: "新加坡时间",
    keywords: "singapore sgt 新加坡 +8 utc+8",
  },
  {
    value: "Asia/Tokyo",
    name: "东京时间",
    keywords: "tokyo japan jst 东京 日本 +9 utc+9",
  },
  {
    value: "Asia/Seoul",
    name: "首尔时间",
    keywords: "seoul korea kst 首尔 韩国 +9 utc+9",
  },
  {
    value: "Europe/London",
    name: "伦敦时间",
    keywords: "london uk gmt bst 伦敦 英国 +0 +1",
  },
  {
    value: "Europe/Berlin",
    name: "柏林时间",
    keywords: "berlin germany cet cest 柏林 德国 +1 +2",
  },
  {
    value: "Europe/Paris",
    name: "巴黎时间",
    keywords: "paris france cet cest 巴黎 法国 +1 +2",
  },
  {
    value: "America/New_York",
    name: "纽约时间",
    keywords: "new york us eastern est edt 纽约 美东 -5 -4",
  },
  {
    value: "America/Chicago",
    name: "芝加哥时间",
    keywords: "chicago us central cst cdt 芝加哥 美中 -6 -5",
  },
  {
    value: "America/Denver",
    name: "丹佛时间",
    keywords: "denver us mountain mst mdt 丹佛 山地 -7 -6",
  },
  {
    value: "America/Los_Angeles",
    name: "洛杉矶时间",
    keywords: "los angeles us pacific pst pdt 洛杉矶 美西 -8 -7",
  },
  {
    value: "Australia/Sydney",
    name: "悉尼时间",
    keywords: "sydney australia aest aedt 悉尼 澳大利亚 +10 +11",
  },
];

const PRESET_NAME_MAP = new Map(DESKTOP_TIME_ZONE_PRESETS.map((item) => [item.value, item]));

export const DESKTOP_TIME_ZONE_OPTIONS: readonly DesktopTimeZoneOption[] = [
  { value: "system", label: "跟随浏览器系统时区" },
  { value: "Asia/Shanghai", label: "北京时间 (Asia/Shanghai, UTC+8)" },
  { value: "UTC", label: "协调世界时 (UTC)" },
  { value: "Asia/Hong_Kong", label: "香港时间 (Asia/Hong_Kong, UTC+8)" },
  { value: "Asia/Taipei", label: "台北时间 (Asia/Taipei, UTC+8)" },
  { value: "Asia/Singapore", label: "新加坡时间 (Asia/Singapore, UTC+8)" },
  { value: "Asia/Tokyo", label: "东京时间 (Asia/Tokyo, UTC+9)" },
  { value: "Asia/Seoul", label: "首尔时间 (Asia/Seoul, UTC+9)" },
  { value: "Europe/London", label: "伦敦时间 (Europe/London)" },
  { value: "Europe/Berlin", label: "柏林时间 (Europe/Berlin)" },
  { value: "Europe/Paris", label: "巴黎时间 (Europe/Paris)" },
  { value: "America/New_York", label: "纽约时间 (America/New_York)" },
  { value: "America/Chicago", label: "芝加哥时间 (America/Chicago)" },
  { value: "America/Denver", label: "丹佛时间 (America/Denver)" },
  { value: "America/Los_Angeles", label: "洛杉矶时间 (America/Los_Angeles)" },
  { value: "Australia/Sydney", label: "悉尼时间 (Australia/Sydney)" },
];

export interface DesktopZonedParts {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
  second: number;
  weekdayIndex: number;
}

export interface DesktopDateTimeFormatOptions {
  includeZoneLabel?: boolean;
  includeSeconds?: boolean;
  includeMilliseconds?: boolean;
  timeZone?: string;
  fallback?: string;
}

const NAIVE_UTC_ISO_PATTERN = /^(\d{4}-\d{2}-\d{2})[T ](\d{2}:\d{2}(?::\d{2})?)(?:\.(\d{1,9}))?$/;

const configuredTimeZone = ref<string>(DEFAULT_DESKTOP_TIME_ZONE);
const formatterCache = new Map<string, Intl.DateTimeFormat>();
const weekdayIndexMap: Record<string, number> = {
  Mon: 0,
  Tue: 1,
  Wed: 2,
  Thu: 3,
  Fri: 4,
  Sat: 5,
  Sun: 6,
};

function getCachedFormatter(
  cacheKey: string,
  factory: () => Intl.DateTimeFormat,
): Intl.DateTimeFormat {
  const existing = formatterCache.get(cacheKey);
  if (existing) return existing;
  if (formatterCache.size > 128) formatterCache.clear();
  const created = factory();
  formatterCache.set(cacheKey, created);
  return created;
}

function pad2(value: number): string {
  return String(value).padStart(2, "0");
}

function pad3(value: number): string {
  return String(value).padStart(3, "0");
}

/**
 * 解析 UTC0 时间输入；不带时区后缀的 ISO 日期时间字符串默认按 UTC0 解释，
 * 避免浏览器将其误判为宿主机本地时区。
 */
export function parseUtcDate(value: string | number | Date | null | undefined): Date | null {
  if (value === null || value === undefined) return null;
  if (value instanceof Date) return Number.isNaN(value.getTime()) ? null : value;
  if (typeof value === "number") {
    if (!Number.isFinite(value)) return null;
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? null : date;
  }
  const trimmed = value.trim();
  if (!trimmed) return null;
  const naive = NAIVE_UTC_ISO_PATTERN.exec(trimmed);
  if (naive) {
    const [, datePart, timePart, fraction] = naive;
    const normalizedTime = timePart!.length === 5 ? `${timePart}:00` : timePart!;
    const msPart = fraction ? `.${fraction.slice(0, 3).padEnd(3, "0")}` : "";
    const parsed = new Date(`${datePart}T${normalizedTime}${msPart}Z`);
    return Number.isNaN(parsed.getTime()) ? null : parsed;
  }
  const date = new Date(trimmed);
  return Number.isNaN(date.getTime()) ? null : date;
}

function parseDate(value: string | number | Date): Date | null {
  return parseUtcDate(value);
}

export function isValidDesktopTimeZone(value: string): boolean {
  const trimmed = value.trim();
  if (!trimmed || trimmed.length > 100) return false;
  if (trimmed === "system" || trimmed === "UTC") return true;
  if (!/^[A-Za-z0-9/_+-]+$/.test(trimmed)) return false;
  try {
    new Intl.DateTimeFormat("en-US", { timeZone: trimmed }).format();
    return true;
  } catch {
    return false;
  }
}

/** 校验后端可接受的时区标识（UTC 或有效 IANA 时区，排除仅桌面端使用的 "system"）。 */
export function isValidIanaTimeZone(value: string | null | undefined): boolean {
  if (typeof value !== "string") return false;
  const trimmed = value.trim();
  if (!trimmed || trimmed === "system" || trimmed.length > 100) return false;
  if (trimmed === "UTC") return true;
  if (!/^[A-Za-z0-9/_+-]+$/.test(trimmed)) return false;
  try {
    new Intl.DateTimeFormat("en-US", { timeZone: trimmed }).format();
    return true;
  } catch {
    return false;
  }
}

export function getDesktopTimeZone(): string {
  return configuredTimeZone.value;
}

export function setDesktopTimeZone(timeZone?: string | null): void {
  const trimmed = timeZone?.trim() ?? "";
  configuredTimeZone.value =
    trimmed && isValidDesktopTimeZone(trimmed) ? trimmed : DEFAULT_DESKTOP_TIME_ZONE;
}

export function resolveDesktopTimeZone(preference = configuredTimeZone.value): string {
  const target = preference?.trim() ?? "";
  if (!target || target === "system") {
    const systemZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (systemZone && systemZone !== "system" && isValidDesktopTimeZone(systemZone))
      return systemZone;
    return DEFAULT_DESKTOP_TIME_ZONE;
  }
  return isValidDesktopTimeZone(target) ? target : DEFAULT_DESKTOP_TIME_ZONE;
}

/** 响应式订阅当前桌面显示时区。 */
export function useDesktopTimeZone() {
  const resolvedTimeZone = computed(() => resolveDesktopTimeZone(configuredTimeZone.value));
  return {
    timeZone: readonly(configuredTimeZone),
    resolvedTimeZone,
    isIanaZone: isValidIanaTimeZone,
  };
}

export function getDesktopTimeZoneShortLabel(date: Date, timeZone: string): string {
  if (timeZone === "Asia/Shanghai") return "北京时间";
  if (timeZone === "UTC") return "UTC";
  const formatter = getCachedFormatter(
    `zone:${timeZone}`,
    () =>
      new Intl.DateTimeFormat("en-US", {
        timeZone,
        timeZoneName: "shortOffset",
      }),
  );
  const part = formatter.formatToParts(date).find((item) => item.type === "timeZoneName")?.value;
  if (!part) return timeZone;
  return part === "GMT" ? "UTC" : part.replace(/^GMT/, "UTC");
}

function getTimeZoneOffsetBadge(date: Date, timeZone: string): string {
  if (timeZone === "system") {
    return getTimeZoneOffsetBadge(date, resolveDesktopTimeZone("system"));
  }
  if (timeZone === "UTC") return "UTC+0";
  const formatter = getCachedFormatter(
    `zone:${timeZone}`,
    () =>
      new Intl.DateTimeFormat("en-US", {
        timeZone,
        timeZoneName: "shortOffset",
      }),
  );
  const part = formatter.formatToParts(date).find((item) => item.type === "timeZoneName")?.value;
  if (!part || part === "GMT") return "UTC+0";
  return part.replace(/^GMT/, "UTC");
}

export function formatDesktopTimeZoneOptionLabel(
  timeZone: string,
  referenceDate = new Date(),
): string {
  const trimmed = timeZone.trim();
  if (trimmed === "system") {
    const resolved = resolveDesktopTimeZone("system");
    return `跟随浏览器系统时区 (${resolved})`;
  }
  const offset = isValidIanaTimeZone(trimmed) ? getTimeZoneOffsetBadge(referenceDate, trimmed) : "";
  const preset = PRESET_NAME_MAP.get(trimmed);
  if (preset) {
    return trimmed === "UTC"
      ? `${preset.name} (UTC)`
      : `${preset.name} (${trimmed}${offset ? `, ${offset}` : ""})`;
  }
  return offset ? `${trimmed} (${offset})` : trimmed;
}

function enumerateRuntimeTimeZones(): string[] {
  const supportedValuesOf = (
    Intl as typeof Intl & { supportedValuesOf?: (key: string) => string[] }
  ).supportedValuesOf;
  if (typeof supportedValuesOf !== "function") return [];
  try {
    return supportedValuesOf("timeZone").filter((zone) => isValidIanaTimeZone(zone));
  } catch {
    return [];
  }
}

export function listSupportedIanaTimeZones(referenceDate = new Date()): DesktopTimeZoneOption[] {
  const seen = new Set<string>();
  const result: DesktopTimeZoneOption[] = [];
  for (const preset of DESKTOP_TIME_ZONE_PRESETS) {
    if (seen.has(preset.value) || !isValidIanaTimeZone(preset.value)) continue;
    seen.add(preset.value);
    const offsetLabel = getTimeZoneOffsetBadge(referenceDate, preset.value);
    result.push({
      value: preset.value,
      label: formatDesktopTimeZoneOptionLabel(preset.value, referenceDate),
      shortLabel: preset.name,
      offsetLabel,
      keywords: `${preset.value} ${preset.keywords} ${offsetLabel}`.toLowerCase(),
    });
  }
  for (const zone of enumerateRuntimeTimeZones()) {
    if (seen.has(zone)) continue;
    seen.add(zone);
    const offsetLabel = getTimeZoneOffsetBadge(referenceDate, zone);
    result.push({
      value: zone,
      label: offsetLabel ? `${zone} (${offsetLabel})` : zone,
      shortLabel: zone.split("/").at(-1)?.replaceAll("_", " ") ?? zone,
      offsetLabel,
      keywords: `${zone} ${offsetLabel}`.toLowerCase(),
    });
  }
  return result;
}

export function listSupportedDesktopTimeZones(): DesktopTimeZoneOption[] {
  const referenceDate = new Date();
  const seen = new Set(DESKTOP_TIME_ZONE_OPTIONS.map((item) => item.value));
  const extra: DesktopTimeZoneOption[] = [];
  for (const zone of enumerateRuntimeTimeZones()) {
    if (!seen.has(zone)) {
      seen.add(zone);
      extra.push({
        value: zone,
        label: zone,
        offsetLabel: getTimeZoneOffsetBadge(referenceDate, zone),
      });
    }
  }
  return [...DESKTOP_TIME_ZONE_OPTIONS, ...extra];
}

export function toDesktopZonedParts(
  value: Date | string | number,
  timeZone?: string,
): DesktopZonedParts | null {
  const date = parseDate(value);
  if (!date) return null;
  const zone = resolveDesktopTimeZone(timeZone);
  const formatter = getCachedFormatter(
    `parts:${zone}`,
    () =>
      new Intl.DateTimeFormat("en-US", {
        timeZone: zone,
        year: "numeric",
        month: "2-digit",
        day: "2-digit",
        weekday: "short",
        hour: "2-digit",
        minute: "2-digit",
        second: "2-digit",
        hourCycle: "h23",
      }),
  );
  const parts = formatter.formatToParts(date);
  const read = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((item) => item.type === type)?.value ?? "";
  const rawHour = Number(read("hour"));
  return {
    year: Number(read("year")),
    month: Number(read("month")),
    day: Number(read("day")),
    hour: rawHour === 24 ? 0 : rawHour,
    minute: Number(read("minute")),
    second: Number(read("second")),
    weekdayIndex: weekdayIndexMap[read("weekday")] ?? 0,
  };
}

/** 将后端 UTC 时间按用户配置的桌面显示时区转换为日期时间字符串。 */
export function formatDesktopDateTime(
  value: string | number | Date,
  options?: DesktopDateTimeFormatOptions,
): string {
  const date = parseDate(value);
  if (!date) return String(value);
  const zone = resolveDesktopTimeZone(options?.timeZone);
  const parts = toDesktopZonedParts(date, zone);
  if (!parts) return String(value);
  const includeSeconds = options?.includeSeconds !== false;
  const includeMilliseconds = options?.includeMilliseconds === true;
  const includeZoneLabel = options?.includeZoneLabel !== false;
  const timePart = includeMilliseconds
    ? `${pad2(parts.hour)}:${pad2(parts.minute)}:${pad2(parts.second)}.${pad3(date.getUTCMilliseconds())}`
    : `${pad2(parts.hour)}:${pad2(parts.minute)}${includeSeconds ? `:${pad2(parts.second)}` : ""}`;
  const base = `${parts.year}-${pad2(parts.month)}-${pad2(parts.day)} ${timePart}`;
  return includeZoneLabel ? `${base} ${getDesktopTimeZoneShortLabel(date, zone)}` : base;
}

export function formatDesktopDate(value: string | number | Date, timeZone?: string): string {
  const date = parseDate(value);
  if (!date) return String(value);
  const parts = toDesktopZonedParts(date, timeZone);
  if (!parts) return String(value);
  return `${parts.year}-${pad2(parts.month)}-${pad2(parts.day)}`;
}

export function formatDesktopTime(
  value: string | number | Date,
  options?: { includeSeconds?: boolean; includeMilliseconds?: boolean; timeZone?: string },
): string {
  const date = parseDate(value);
  if (!date) return String(value);
  const parts = toDesktopZonedParts(date, options?.timeZone);
  if (!parts) return String(value);
  if (options?.includeMilliseconds) {
    return `${pad2(parts.hour)}:${pad2(parts.minute)}:${pad2(parts.second)}.${pad3(date.getUTCMilliseconds())}`;
  }
  const includeSeconds = options?.includeSeconds !== false;
  return `${pad2(parts.hour)}:${pad2(parts.minute)}${includeSeconds ? `:${pad2(parts.second)}` : ""}`;
}

/**
 * 空安全的 UTC0 -> 用户时区日期时间格式化（默认不附带时区后缀，适合表格列、日志和详情行）。
 */
export function formatUtcToDesktopDateTime(
  value: string | number | Date | null | undefined,
  options?: DesktopDateTimeFormatOptions,
): string {
  const fallback = options?.fallback ?? "—";
  if (value === null || value === undefined || value === "") return fallback;
  if (typeof value === "string" && !value.trim()) return fallback;
  const date = parseUtcDate(value);
  if (!date) return typeof value === "string" ? value : fallback;
  return formatDesktopDateTime(date, {
    includeZoneLabel: options?.includeZoneLabel ?? false,
    includeSeconds: options?.includeSeconds ?? true,
    includeMilliseconds: options?.includeMilliseconds ?? false,
    timeZone: options?.timeZone,
  });
}

/** 空安全的 UTC0 -> 用户时区日期格式化（YYYY-MM-DD）。 */
export function formatUtcToDesktopDate(
  value: string | number | Date | null | undefined,
  options?: { timeZone?: string; fallback?: string },
): string {
  const fallback = options?.fallback ?? "—";
  if (value === null || value === undefined || value === "") return fallback;
  if (typeof value === "string" && !value.trim()) return fallback;
  const date = parseUtcDate(value);
  if (!date) return typeof value === "string" ? value : fallback;
  return formatDesktopDate(date, options?.timeZone);
}

/** 空安全的 UTC0 -> 用户时区时间格式化（HH:mm / HH:mm:ss / HH:mm:ss.SSS）。 */
export function formatUtcToDesktopTime(
  value: string | number | Date | null | undefined,
  options?: {
    includeSeconds?: boolean;
    includeMilliseconds?: boolean;
    timeZone?: string;
    fallback?: string;
  },
): string {
  const fallback = options?.fallback ?? "—";
  if (value === null || value === undefined || value === "") return fallback;
  if (typeof value === "string" && !value.trim()) return fallback;
  const date = parseUtcDate(value);
  if (!date) return typeof value === "string" ? value : fallback;
  return formatDesktopTime(date, options);
}

/** 将 UTC0 时间转换为相对当前时刻的中文摘要（如“3 分钟前”、“2 小时后”）。 */
export function formatDesktopRelativeTime(
  value: string | number | Date | null | undefined,
  options?: { now?: number | Date; fallback?: string },
): string {
  const fallback = options?.fallback ?? "—";
  if (value === null || value === undefined || value === "") return fallback;
  const date = parseUtcDate(value);
  if (!date) return typeof value === "string" ? value : fallback;
  const nowMs =
    options?.now instanceof Date
      ? options.now.getTime()
      : typeof options?.now === "number"
        ? options.now
        : Date.now();
  const diffSeconds = Math.round((nowMs - date.getTime()) / 1000);
  const abs = Math.abs(diffSeconds);
  if (abs < 10) return "刚刚";
  const suffix = diffSeconds >= 0 ? "前" : "后";
  if (abs < 60) return `${abs} 秒${suffix}`;
  const minutes = Math.floor(abs / 60);
  if (minutes < 60) return `${minutes} 分钟${suffix}`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours} 小时${suffix}`;
  const days = Math.floor(hours / 24);
  if (days < 30) return `${days} 天${suffix}`;
  const months = Math.floor(days / 30);
  if (months < 12) return `${months} 个月${suffix}`;
  return `${Math.floor(days / 365)} 年${suffix}`;
}

/** 将 UTC0 时间格式化为 `<input type="datetime-local">` 所需的时区本地值。 */
export function formatUtcToDatetimeLocal(
  value: string | number | Date | null | undefined,
  timeZone?: string,
  options?: { includeSeconds?: boolean },
): string {
  if (value === null || value === undefined || value === "") return "";
  const parts = toDesktopZonedParts(value, timeZone);
  if (!parts) return "";
  const base = `${parts.year}-${pad2(parts.month)}-${pad2(parts.day)}T${pad2(parts.hour)}:${pad2(parts.minute)}`;
  return options?.includeSeconds ? `${base}:${pad2(parts.second)}` : base;
}

/**
 * 将 `<input type="datetime-local">` 录入值按指定时区（默认当前桌面时区）精确反解为 UTC0 ISO 字符串。
 * 若输入为空或无效（含夏令时不存在时刻），返回 null。
 */
export function parseDatetimeLocalToUtcIso(
  value: string | null | undefined,
  timeZone?: string,
): string | null {
  if (typeof value !== "string") return null;
  const trimmed = value.trim();
  if (!trimmed) return null;
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})(?::(\d{2}))?$/.exec(trimmed);
  if (!match) return null;
  const year = Number(match[1]);
  const month = Number(match[2]);
  const day = Number(match[3]);
  const hour = Number(match[4]);
  const minute = Number(match[5]);
  const second = match[6] ? Number(match[6]) : 0;
  const hasSeconds = match[6] !== undefined;
  const targetUtcMs = Date.UTC(year, month - 1, day, hour, minute, second);
  let candidateMs = targetUtcMs;
  for (let attempt = 0; attempt < 3; attempt += 1) {
    const parts = toDesktopZonedParts(candidateMs, timeZone);
    if (!parts) return null;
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
  const iso = new Date(candidateMs).toISOString();
  const roundTrip = formatUtcToDatetimeLocal(iso, timeZone, { includeSeconds: hasSeconds });
  if (roundTrip !== trimmed) return null;
  return iso;
}
