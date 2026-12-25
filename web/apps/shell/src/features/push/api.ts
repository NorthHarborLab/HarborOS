import type { MonitorSubscription, MonitorFrame } from "@desktop/contracts";
import { monitorSnapshot } from "../hostMonitor/bridge";
import type { DesktopNotificationEvent } from "../notifications/types";

export interface DesktopPushEvent {
  version: 1;
  eventId: string;
  cursor: string;
  type:
    | "data.changed"
    | "control.changed"
    | "task.changed"
    | "reset"
    | "heartbeat"
    | "session.revoked";
  resource?: string;
  occurredAt: string;
  taskId?: string;
  resourceVersion?: string;
  operationId?: string;
  resources?: string[];
  permissionResource?: string;
  permissionAction?: string;
}
export interface DesktopPushVersion {
  resource: string;
  version: string;
  permissionResource?: string;
  permissionAction?: string;
  taskId?: string;
}
export interface DesktopPushVersions {
  version: 1;
  cursor: string;
  versions: DesktopPushVersion[];
  resources: string[];
}
export interface DesktopPushCallbacks {
  monitorHeader?: string;
  monitor?(event: MonitorFrame): void;
  notificationCursor: string;
  notification(event: DesktopNotificationEvent): void;
}

export function parsePushEvent(value: unknown): DesktopPushEvent {
  const data = (value && typeof value === "object" ? value : {}) as Record<string, unknown>;
  if (
    data.version !== 1 ||
    typeof data.eventId !== "string" ||
    typeof data.cursor !== "string" ||
    !/^\d+$/.test(data.cursor)
  ) {
    throw new Error("桌面推送事件格式无效");
  }
  if (data.type === "data.changed" && (typeof data.resource !== "string" || !data.resource)) {
    throw new Error("桌面推送事件缺少资源标识");
  }
  return data as unknown as DesktopPushEvent;
}

export function parsePushVersions(value: unknown): DesktopPushVersions {
  const data = (value && typeof value === "object" ? value : {}) as Record<string, unknown>;
  if (
    data.version !== 1 ||
    typeof data.cursor !== "string" ||
    !/^\d+$/.test(data.cursor) ||
    !Array.isArray(data.versions)
  ) {
    throw new Error("桌面推送版本快照无效");
  }
  const resources = Array.isArray(data.resources)
    ? [...new Set(data.resources.filter((item): item is string => typeof item === "string"))]
    : [];
  return {
    ...(data as unknown as DesktopPushVersions),
    resources,
  };
}

export const desktopPushApi = {
  versions: async (_signal: AbortSignal): Promise<DesktopPushVersions> => {
    void _signal;
    return {
      version: 1,
      cursor: String(Date.now()),
      versions: [],
      resources: [],
    };
  },
  async events(
    _cursor: string,
    signal: AbortSignal,
    receive: (event: DesktopPushEvent) => void,
    callbacks?: DesktopPushCallbacks,
  ): Promise<void> {
    receive({
      version: 1,
      eventId: `hb-${Date.now()}`,
      cursor: String(Date.now()),
      type: "heartbeat",
      occurredAt: new Date().toISOString(),
      resources: [],
    });

    const pollMonitor = async () => {
      if (signal.aborted || !callbacks?.monitorHeader || !callbacks.monitor) return;
      try {
        // The hub omits the query for widget-only subscriptions.
        const header = Uint8Array.from(atob(callbacks.monitorHeader), (c) => c.charCodeAt(0));
        const { query }: MonitorSubscription = JSON.parse(new TextDecoder().decode(header));
        const sample = await monitorSnapshot(signal, query ?? { summaryOnly: true });
        if (!signal.aborted) callbacks.monitor({ kind: query ? "snapshot" : "summary", sample });
      } catch {
        if (!signal.aborted) {
          callbacks.monitor({ kind: "status", state: "unavailable" });
        }
      }
    };

    let timer: ReturnType<typeof setInterval> | undefined;
    if (callbacks?.monitorHeader) {
      void pollMonitor();
      timer = setInterval(() => void pollMonitor(), 2500);
    }

    await new Promise<void>((resolve) => {
      const done = () => {
        if (timer) clearInterval(timer);
        resolve();
      };
      if (signal.aborted) done();
      else signal.addEventListener("abort", done, { once: true });
    });
  },
};
