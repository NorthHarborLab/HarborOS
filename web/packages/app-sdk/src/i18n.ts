/**
 * HarborOS 零框架绑定国际化 (i18n) 与时区格式化原语。
 */

export type LocaleCode = "zh-CN" | "en-US" | (string & {});

export interface LocaleOption {
  readonly code: LocaleCode;
  readonly nativeName: string;
  readonly shortLabel: string;
}

export const BUILTIN_LOCALES: readonly LocaleOption[] = [
  { code: "zh-CN", nativeName: "简体中文", shortLabel: "中文" },
  { code: "en-US", nativeName: "English", shortLabel: "EN" },
] as const;

export type TranslationParams = Record<string, string | number>;
export type LocaleMessages = Record<string, string>;
export type TranslationCatalog = Record<string, LocaleMessages>;

/**
 * 规范化任意浏览器或后端语言标签至受支持的规范代码。
 */
export function normalizeLocale(raw?: string | null): LocaleCode {
  if (!raw) {
    return "zh-CN";
  }
  const lower = raw.trim().toLowerCase();
  if (lower.startsWith("en")) {
    return "en-US";
  }
  if (lower.startsWith("zh")) {
    return "zh-CN";
  }
  return raw.trim();
}

/**
 * 从浏览器环境推断初始首选语言（优先读取本地缓存，其次 navigator.language，默认 zh-CN）。
 */
export function detectInitialLocale(): LocaleCode {
  if (typeof localStorage !== "undefined") {
    try {
      const saved = localStorage.getItem("harbor.locale");
      if (saved) {
        return normalizeLocale(saved);
      }
    } catch {
      // Ignore storage access errors in sandboxed contexts
    }
  }
  if (typeof navigator !== "undefined" && navigator.language) {
    return normalizeLocale(navigator.language);
  }
  return "zh-CN";
}

/**
 * 按回退链 (当前语言 -> zh-CN -> en-US -> key) 查找模板并替换 {param} 占位符。
 */
export function translateMessage(
  catalog: TranslationCatalog,
  locale: LocaleCode,
  key: string,
  params?: TranslationParams,
): string {
  const normalized = normalizeLocale(locale);
  const template =
    catalog[normalized]?.[key] ??
    catalog["zh-CN"]?.[key] ??
    catalog["en-US"]?.[key] ??
    key;

  if (!params) {
    return template;
  }
  return template.replace(/\{([a-zA-Z0-9_]+)\}/g, (full, token: string) => {
    const val = params[token];
    return val === undefined ? full : String(val);
  });
}

function resolveEffectiveTimeZone(timeZoneId?: string): string | undefined {
  if (!timeZoneId || timeZoneId === "system") {
    return undefined;
  }
  return timeZoneId;
}

/**
 * 按当前语言与桌面偏好时区格式化 UTC 毫秒时间戳为完整日期时间。
 */
export function formatDesktopDateTime(
  utcMs: number,
  locale: LocaleCode,
  timeZoneId = "Asia/Shanghai",
): string {
  try {
    return new Intl.DateTimeFormat(normalizeLocale(locale), {
      timeZone: resolveEffectiveTimeZone(timeZoneId),
      year: "numeric",
      month: "2-digit",
      day: "2-digit",
      hour: "2-digit",
      minute: "2-digit",
      second: "2-digit",
      hour12: false,
    }).format(new Date(utcMs));
  } catch {
    return new Date(utcMs).toISOString();
  }
}

/**
 * 按当前语言与桌面偏好时区格式化任务栏时钟文本 (HH:mm)。
 */
export function formatDesktopClock(
  utcMs: number,
  locale: LocaleCode,
  timeZoneId = "Asia/Shanghai",
): { time: string; date: string } {
  const d = new Date(utcMs);
  const tz = resolveEffectiveTimeZone(timeZoneId);
  try {
    const time = new Intl.DateTimeFormat(normalizeLocale(locale), {
      timeZone: tz,
      hour: "2-digit",
      minute: "2-digit",
      hour12: false,
    }).format(d);
    const date = new Intl.DateTimeFormat(normalizeLocale(locale), {
      timeZone: tz,
      year: "numeric",
      month: "2-digit",
      day: "2-digit",
    }).format(d);
    return { time, date };
  } catch {
    return { time: d.toTimeString().slice(0, 5), date: d.toISOString().slice(0, 10) };
  }
}
