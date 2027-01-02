import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";

export function dateTime(value: string | null | undefined): string {
  if (value === undefined) return "不可查看";
  if (value === null || value === "") return "—";
  return formatDesktopDateTime(value);
}

export function stateText(value: boolean | undefined): string {
  if (value === undefined) return "不可查看";
  return value ? "启用" : "停用";
}
