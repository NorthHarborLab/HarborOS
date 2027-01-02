import type { DesktopNotification } from "@mistyberry/desktop-sdk";
export type NotificationMessage = DesktopNotification;
export interface NotificationView {
  unreadOnly: boolean;
}
export function parseView(value: unknown): NotificationView {
  return {
    unreadOnly: Boolean(
      value && typeof value === "object" && "unreadOnly" in value && value.unreadOnly === true,
    ),
  };
}
