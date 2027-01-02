import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";

export function formatChinaTime(value: unknown): string {
  if (typeof value !== "string" || !value.trim()) return "—";
  const time = new Date(value);
  return Number.isNaN(time.getTime()) ? "—" : formatDesktopDateTime(value);
}

export function formatChinaTimeCompact(value: unknown): string {
  return formatChinaTime(value).replace(/ 北京时间$/, "");
}
