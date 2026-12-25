export type {
  DesktopNotification,
  DesktopNotificationPage,
  DesktopNotificationSummary,
} from "@desktop/contracts";

export interface DesktopNotificationEvent {
  protocolVersion: 1;
  eventId: string;
  type: "notification.created" | "notifications.read" | "reset" | "heartbeat";
  appId: string | null;
  cursor: string;
  summary: DesktopNotificationSummary;
  notification: DesktopNotification | null;
}
import type { DesktopNotification, DesktopNotificationSummary } from "@desktop/contracts";
