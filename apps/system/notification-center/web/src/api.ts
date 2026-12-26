import { createDesktopClient } from "@harbor/desktop-sdk";
export function connectNotifications() {
  return createDesktopClient();
}
export type NotificationClient = ReturnType<typeof connectNotifications>;
