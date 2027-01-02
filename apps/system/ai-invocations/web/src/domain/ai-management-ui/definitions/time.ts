import { formatDesktopDateTime, resolveDesktopTimeZone } from "@mistyberry/desktop-sdk/ui/dateTime";
import { desktopLocale } from "../i18n";

export function formatChinaTime(value: unknown): string {
  if (typeof value !== "string" || !value.trim()) return "—";
  const time = new Date(value);
  if (Number.isNaN(time.getTime())) return "—";
  if (desktopLocale.value === "en-US") {
    return `${formatDesktopDateTime(value, { includeZoneLabel: false })} ${resolveDesktopTimeZone()}`;
  }
  return formatDesktopDateTime(value);
}

export function formatChinaTimeCompact(value: unknown): string {
  if (typeof value !== "string" || !value.trim()) return "—";
  const time = new Date(value);
  if (Number.isNaN(time.getTime())) return "—";
  return formatDesktopDateTime(value, { includeZoneLabel: false });
}
