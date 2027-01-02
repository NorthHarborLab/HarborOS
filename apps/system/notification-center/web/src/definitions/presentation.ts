import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { t } from "../i18n";

export function plainText(body: string | null): string {
  if (body === null) return t("unauthorizedBody");
  if (typeof document === "undefined") {
    return body.replace(/<(script|style)\b[^>]*>[\s\S]*?<\/\1>/gi, "").replace(/<[^>]+>/g, "");
  }
  const template = document.createElement("template");
  template.innerHTML = body;
  template.content.querySelectorAll("script, style").forEach((node) => node.remove());
  return template.content.textContent ?? "";
}

export function formatDate(value: string): string {
  return formatDesktopDateTime(value);
}
