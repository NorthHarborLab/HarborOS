import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";

export function plainText(body: string | null): string {
  if (body === null) return "此内容未授权展示";
  const template = document.createElement("template");
  template.innerHTML = body;
  template.content.querySelectorAll("script, style").forEach((node) => node.remove());
  return template.content.textContent ?? "";
}
export function formatDate(value: string): string {
  return formatDesktopDateTime(value);
}
