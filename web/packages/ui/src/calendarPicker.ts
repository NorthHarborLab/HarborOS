export type DatePickerMode = "date" | "datetime";
export type DateRange = [string, string];

export interface DateRangePreset {
  id: string;
  label: string;
  range: DateRange | (() => DateRange);
}

export interface CalendarOptions {
  mode?: DatePickerMode;
  enableTime?: boolean;
  placeholder?: string;
  disabled?: boolean;
  clearable?: boolean;
  min?: string;
  max?: string;
  ariaLabel?: string;
}

export interface DatePickerProps extends CalendarOptions {
  modelValue?: string;
}

export interface DateRangePickerProps extends CalendarOptions {
  modelValue?: DateRange;
  start?: string;
  end?: string;
  placeholderStart?: string;
  placeholderEnd?: string;
  startTestId?: string;
  endTestId?: string;
  presets?: readonly DateRangePreset[];
  activePresetId?: string;
}

const pad = (n: number) => String(n).padStart(2, "0");

export function localToday(date = new Date()): string {
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

// UTC arithmetic keeps calendar days independent of daylight saving transitions.
// Values passed to consumers stay local, without an offset or UTC conversion.
export function calendarMonth(month: string, offset: number) {
  const first = new Date(month + "-01T00:00:00Z");
  first.setUTCMonth(first.getUTCMonth() + offset);
  const key = first.toISOString().slice(0, 7);
  const title = `${first.getUTCFullYear()} 年 ${first.getUTCMonth() + 1} 月`;
  const last = new Date(first);
  last.setUTCMonth(last.getUTCMonth() + 1, 0);
  const monthLength = last.getUTCDate();
  const sunday = first.getTime() - first.getUTCDay() * 86400000;
  const days = Array.from({ length: 42 }, (_, index) => {
    const date = new Date(sunday + index * 86400000);
    const value = date.toISOString().slice(0, 10);
    return {
      value,
      day: date.getUTCDate(),
      outside: !value.startsWith(key),
      last: date.getUTCDate() === monthLength,
    };
  });
  return { key, title, days };
}

export function orderedRange(first: string, second: string): DateRange {
  return second < first ? [second, first] : [first, second];
}

export function resolveDateRangePreset(preset: DateRangePreset): DateRange {
  const raw = typeof preset.range === "function" ? preset.range() : preset.range;
  return orderedRange(raw[0], raw[1]);
}

export function matchDateRangePreset(
  presets: readonly DateRangePreset[] | undefined,
  start: string | undefined,
  end: string | undefined,
  activePresetId?: string,
): DateRangePreset | undefined {
  if (!presets?.length) return undefined;
  if (activePresetId) {
    const matchedById = presets.find((preset) => preset.id === activePresetId);
    if (matchedById) return matchedById;
  }
  if (!start || !end) return undefined;
  return presets.find((preset) => {
    const [from, to] = resolveDateRangePreset(preset);
    return from === start && to === end;
  });
}

export function inCalendarBounds(value: string, min?: string, max?: string) {
  // A day matches a datetime limit up to day precision. Compare minutes on commit.
  const lower = min?.slice(0, value.length);
  const upper = max?.slice(0, value.length);
  return (!lower || value >= lower) && (!upper || value.slice(0, upper.length) <= upper);
}

export function validCalendarValue(value: string, timed: boolean, min?: string, max?: string) {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value.slice(0, 10)) || value.startsWith("0000")) return false;
  if (timed ? !/^T([01]\d|2[0-3]):[0-5]\d$/.test(value.slice(10)) : value.length !== 10)
    return false;
  const date = new Date(value.slice(0, 10) + "T00:00:00Z");
  return (
    Number.isFinite(date.getTime()) &&
    date.toISOString().startsWith(value.slice(0, 10)) &&
    inCalendarBounds(value, min, max)
  );
}

export function calendarPosition(
  trigger: Pick<DOMRect, "left" | "top" | "bottom">,
  panel: Pick<DOMRect, "width" | "height">,
  width: number,
  height: number,
) {
  const below = trigger.bottom + 6;
  const above = trigger.top - panel.height - 6;
  const y =
    below + panel.height > height - 8 && trigger.top > height - trigger.bottom ? above : below;
  return {
    left: Math.max(8, Math.min(trigger.left, width - panel.width - 8)) + "px",
    top: Math.max(8, Math.min(y, height - panel.height - 8)) + "px",
  };
}
