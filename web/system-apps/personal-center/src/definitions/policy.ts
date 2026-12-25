import type { DesktopPersonalNotificationPolicyItem as Item } from "@harbor/desktop-sdk";
export const levels = { info: "普通通知", warning: "重要警告", critical: "紧急告警" } as const;
export const channels = [
  { key: "inboxEnabled", label: "桌面站内信" },
  { key: "telegramEnabled", label: "Telegram" },
  { key: "emailEnabled", label: "邮件" },
] as const;
export function policySnapshot(items: Item[]): Item[] {
  if (!Array.isArray(items) || items.length !== 3) throw new Error("通知策略不完整，请刷新重试");
  return (["info", "warning", "critical"] as const).map((level) => {
    const item = items.find((row) => row.level === level);
    if (!item || channels.some(({ key }) => typeof item[key] !== "boolean"))
      throw new Error("通知策略格式错误，请刷新重试");
    return {
      level,
      inboxEnabled: item.inboxEnabled,
      telegramEnabled: item.telegramEnabled,
      emailEnabled: item.emailEnabled,
    };
  });
}
