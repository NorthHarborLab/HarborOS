import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { t } from "../i18n";

export function dateTime(value: string | null | undefined): string {
  if (value === undefined) return t("unavailable");
  if (value === null || value === "") return "—";
  return formatDesktopDateTime(value);
}

export function stateText(value: boolean | undefined): string {
  if (value === undefined) return t("unavailable");
  return value ? t("stateEnabled") : t("stateDisabled");
}
