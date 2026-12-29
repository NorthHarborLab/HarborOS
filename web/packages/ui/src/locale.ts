import { computed, readonly, ref } from "vue";
import {
  parseUtcDate,
  resolveDesktopTimeZone,
  useDesktopTimeZone,
  type DesktopDateTimeFormatOptions,
} from "./dateTime";
import { formatBytes } from "./formatters";

export type DesktopLocaleCode = "zh-CN" | "en-US";
export type DesktopLocaleMessage = { "zh-CN": string; "en-US": string };
export type TranslationParamValue = string | number | boolean | null | undefined;

type ExtractPlaceholders<S extends string> = string extends S
  ? string
  : S extends `${string}{${infer Param}}${infer Rest}`
    ? (Param extends "" ? never : Param) | ExtractPlaceholders<Rest>
    : never;

export type TranslationParamsFor<Entry extends DesktopLocaleMessage> = [
  ExtractPlaceholders<Entry["zh-CN"] | Entry["en-US"]>,
] extends [never]
  ? Record<string, TranslationParamValue>
  : Record<ExtractPlaceholders<Entry["zh-CN"] | Entry["en-US"]>, TranslationParamValue>;

const locale = ref<DesktopLocaleCode>("zh-CN");
export const desktopLocale = readonly(locale);

export function setDesktopLocale(value?: string) {
  locale.value = value?.toLowerCase().startsWith("en") ? "en-US" : "zh-CN";
}

/**
 * 仅接受成对提供的中英文双语字典项，保留当前窗口的响应式语言偏好；
 * 同时支持无参调用 `t("key")` 与类型安全占位符插值 `t("key", { count: 5 })`。
 */
export function createTranslator<const M extends Record<string, DesktopLocaleMessage>>(
  messages: M,
) {
  return <Key extends keyof M & string>(
    key: Key,
    params?: TranslationParamsFor<M[Key]>,
  ): string => {
    const entry = messages[key];
    if (!entry) return String(key);
    const template = entry[locale.value];
    if (!params) return template;
    return template.replace(/\{([a-zA-Z0-9_.-]+)\}/g, (match, token: string) => {
      if (!Object.prototype.hasOwnProperty.call(params, token)) return match;
      const value = (params as Record<string, TranslationParamValue>)[token];
      return value === null || value === undefined ? "" : String(value);
    });
  };
}

export const clipboardMessage = createTranslator({
  copyFailed: {
    "zh-CN": "无法访问剪贴板，请手动复制",
    "en-US": "Clipboard unavailable. Please copy manually.",
  },
});

const numberFormatterCache = new Map<string, Intl.NumberFormat>();
const dateFormatterCache = new Map<string, Intl.DateTimeFormat>();
const relativeFormatterCache = new Map<string, Intl.RelativeTimeFormat>();

function getNumberFormatter(loc: string, options?: Intl.NumberFormatOptions): Intl.NumberFormat {
  const key = `${loc}:${options ? JSON.stringify(options) : ""}`;
  const cached = numberFormatterCache.get(key);
  if (cached) return cached;
  if (numberFormatterCache.size > 128) numberFormatterCache.clear();
  const created = new Intl.NumberFormat(loc, options);
  numberFormatterCache.set(key, created);
  return created;
}

function getDateFormatter(loc: string, options: Intl.DateTimeFormatOptions): Intl.DateTimeFormat {
  const key = `${loc}:${JSON.stringify(options)}`;
  const cached = dateFormatterCache.get(key);
  if (cached) return cached;
  if (dateFormatterCache.size > 128) dateFormatterCache.clear();
  const created = new Intl.DateTimeFormat(loc, options);
  dateFormatterCache.set(key, created);
  return created;
}

function getRelativeFormatter(
  loc: string,
  options: Intl.RelativeTimeFormatOptions,
): Intl.RelativeTimeFormat {
  const key = `${loc}:${JSON.stringify(options)}`;
  const cached = relativeFormatterCache.get(key);
  if (cached) return cached;
  if (relativeFormatterCache.size > 64) relativeFormatterCache.clear();
  const created = new Intl.RelativeTimeFormat(loc, options);
  relativeFormatterCache.set(key, created);
  return created;
}

/**
 * 结合当前窗口响应式 `locale` 与 `timeZone` 提供基于 `Intl` 的数值、百分比、货币与日期时间格式化器。
 */
export function useDesktopFormatters() {
  const { timeZone, resolvedTimeZone } = useDesktopTimeZone();
  const currentLocale = computed(() => locale.value);

  function formatNumber(
    value: number | bigint | null | undefined,
    options?: Intl.NumberFormatOptions & { fallback?: string },
  ): string {
    const fallback = options?.fallback ?? "—";
    if (value === null || value === undefined) return fallback;
    if (typeof value === "number" && !Number.isFinite(value)) return fallback;
    const { fallback: _ignored, ...intlOptions } = options ?? {};
    void _ignored;
    return getNumberFormatter(locale.value, intlOptions).format(value);
  }

  function formatPercent(
    value: number | null | undefined,
    options?: Intl.NumberFormatOptions & { fallback?: string },
  ): string {
    const fallback = options?.fallback ?? "—";
    if (value === null || value === undefined || !Number.isFinite(value)) return fallback;
    const { fallback: _ignored, ...intlOptions } = options ?? {};
    void _ignored;
    return getNumberFormatter(locale.value, {
      style: "percent",
      maximumFractionDigits: 1,
      ...intlOptions,
    }).format(value);
  }

  function formatCurrency(
    value: number | null | undefined,
    currency = "USD",
    options?: Intl.NumberFormatOptions & { fallback?: string },
  ): string {
    const fallback = options?.fallback ?? "—";
    if (value === null || value === undefined || !Number.isFinite(value)) return fallback;
    const { fallback: _ignored, ...intlOptions } = options ?? {};
    void _ignored;
    return getNumberFormatter(locale.value, {
      style: "currency",
      currency,
      ...intlOptions,
    }).format(value);
  }

  function formatDateTime(
    value: string | number | Date | null | undefined,
    options?: DesktopDateTimeFormatOptions & Intl.DateTimeFormatOptions,
  ): string {
    const fallback = options?.fallback ?? "—";
    if (value === null || value === undefined || value === "") return fallback;
    const date = parseUtcDate(value);
    if (!date) return typeof value === "string" ? value : fallback;
    const zone = options?.timeZone
      ? resolveDesktopTimeZone(options.timeZone)
      : resolvedTimeZone.value;
    const {
      fallback: _fb,
      includeZoneLabel,
      includeSeconds,
      includeMilliseconds: _ms,
      timeZone: _tz,
      ...intlOptions
    } = options ?? {};
    void _fb;
    void _ms;
    void _tz;
    const hasCustomStyle =
      intlOptions.dateStyle !== undefined ||
      intlOptions.timeStyle !== undefined ||
      intlOptions.year !== undefined ||
      intlOptions.month !== undefined ||
      intlOptions.day !== undefined ||
      intlOptions.hour !== undefined;
    const effectiveOptions: Intl.DateTimeFormatOptions = hasCustomStyle
      ? { timeZone: zone, ...intlOptions }
      : {
          timeZone: zone,
          year: "numeric",
          month: "2-digit",
          day: "2-digit",
          hour: "2-digit",
          minute: "2-digit",
          ...(includeSeconds === false ? {} : { second: "2-digit" }),
          ...(includeZoneLabel ? { timeZoneName: "shortOffset" } : {}),
          hourCycle: "h23",
        };
    return getDateFormatter(locale.value, effectiveOptions).format(date);
  }

  function formatDate(
    value: string | number | Date | null | undefined,
    options?: Intl.DateTimeFormatOptions & { timeZone?: string; fallback?: string },
  ): string {
    const fallback = options?.fallback ?? "—";
    if (value === null || value === undefined || value === "") return fallback;
    const date = parseUtcDate(value);
    if (!date) return typeof value === "string" ? value : fallback;
    const zone = options?.timeZone
      ? resolveDesktopTimeZone(options.timeZone)
      : resolvedTimeZone.value;
    const { fallback: _fb, timeZone: _tz, ...intlOptions } = options ?? {};
    void _fb;
    void _tz;
    const hasCustom =
      intlOptions.dateStyle !== undefined ||
      intlOptions.year !== undefined ||
      intlOptions.month !== undefined ||
      intlOptions.day !== undefined;
    return getDateFormatter(
      locale.value,
      hasCustom
        ? { timeZone: zone, ...intlOptions }
        : { timeZone: zone, year: "numeric", month: "2-digit", day: "2-digit" },
    ).format(date);
  }

  function formatTime(
    value: string | number | Date | null | undefined,
    options?: Intl.DateTimeFormatOptions & { timeZone?: string; fallback?: string },
  ): string {
    const fallback = options?.fallback ?? "—";
    if (value === null || value === undefined || value === "") return fallback;
    const date = parseUtcDate(value);
    if (!date) return typeof value === "string" ? value : fallback;
    const zone = options?.timeZone
      ? resolveDesktopTimeZone(options.timeZone)
      : resolvedTimeZone.value;
    const { fallback: _fb, timeZone: _tz, ...intlOptions } = options ?? {};
    void _fb;
    void _tz;
    const hasCustom =
      intlOptions.timeStyle !== undefined ||
      intlOptions.hour !== undefined ||
      intlOptions.minute !== undefined;
    return getDateFormatter(
      locale.value,
      hasCustom
        ? { timeZone: zone, ...intlOptions }
        : { timeZone: zone, hour: "2-digit", minute: "2-digit", second: "2-digit", hourCycle: "h23" },
    ).format(date);
  }

  function formatRelativeTime(
    value: string | number | Date | null | undefined,
    options?: {
      now?: number | Date;
      style?: Intl.RelativeTimeFormatStyle;
      numeric?: Intl.RelativeTimeFormatNumeric;
      fallback?: string;
    },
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
    const diffSeconds = Math.round((date.getTime() - nowMs) / 1000);
    const abs = Math.abs(diffSeconds);
    const rtf = getRelativeFormatter(locale.value, {
      style: options?.style ?? "long",
      numeric: options?.numeric ?? "auto",
    });
    if (abs < 60) return rtf.format(diffSeconds, "second");
    const diffMinutes = Math.round(diffSeconds / 60);
    if (Math.abs(diffMinutes) < 60) return rtf.format(diffMinutes, "minute");
    const diffHours = Math.round(diffSeconds / 3600);
    if (Math.abs(diffHours) < 24) return rtf.format(diffHours, "hour");
    const diffDays = Math.round(diffSeconds / 86400);
    if (Math.abs(diffDays) < 30) return rtf.format(diffDays, "day");
    const diffMonths = Math.round(diffDays / 30);
    if (Math.abs(diffMonths) < 12) return rtf.format(diffMonths, "month");
    return rtf.format(Math.round(diffDays / 365), "year");
  }

  return {
    locale: currentLocale,
    timeZone,
    resolvedTimeZone,
    formatNumber,
    formatPercent,
    formatCurrency,
    formatDateTime,
    formatDate,
    formatTime,
    formatRelativeTime,
    formatBytes,
  };
}
