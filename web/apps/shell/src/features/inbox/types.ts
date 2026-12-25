import type { DesktopNotification } from "@desktop/contracts";
export type InboxMessage = DesktopNotification;

export interface InboxPage {
  items: InboxMessage[];
  total: number;
}
