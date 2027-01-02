import type {
  DesktopNotification,
  DesktopNotificationEvent,
  DesktopNotificationPage,
  DesktopNotificationSummary,
} from "./types";
import { request } from "../auth/api";

interface MistyBerryInboxMessage {
  id: string;
  severity: string;
  source: string;
  title: string;
  body: string;
  isRead: boolean;
  createdAtMs: number;
}

interface MistyBerryInboxPage {
  items: MistyBerryInboxMessage[];
  unreadCount: number;
}

function toNotification(msg: MistyBerryInboxMessage): DesktopNotification {
  return {
    id: msg.id,
    appId: msg.source || "system",
    type: msg.source && msg.source !== "system" ? "module" : "system",
    title: msg.title,
    body: msg.body,
    reference: null,
    showToast: true,
    showInInbox: true,
    countsTowardBadge: !msg.isRead,
    createdAt: new Date(msg.createdAtMs || Date.now()).toISOString(),
    expiresAt: null,
    readAt: msg.isRead ? new Date(msg.createdAtMs || Date.now()).toISOString() : null,
  };
}

function toSummary(page: MistyBerryInboxPage): DesktopNotificationSummary {
  const counts = new Map<string, number>();
  for (const item of page.items) {
    if (item.isRead) continue;
    const key = item.source || "system";
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  return {
    cursor: String(Date.now()),
    inboxUnreadCount: page.unreadCount ?? 0,
    modules: [...counts.entries()].map(([appId, unreadCount]) => ({ appId, unreadCount })),
  };
}

export function parseSummary(value: unknown): DesktopNotificationSummary {
  const data = (value ?? {}) as Partial<DesktopNotificationSummary>;
  if (typeof data.cursor === "string" && typeof data.inboxUnreadCount === "number") {
    return {
      cursor: data.cursor,
      inboxUnreadCount: data.inboxUnreadCount,
      modules: Array.isArray(data.modules) ? data.modules : [],
    };
  }
  return toSummary((value ?? { items: [], unreadCount: 0 }) as MistyBerryInboxPage);
}

export function parseNotification(value: unknown): DesktopNotification {
  return value as DesktopNotification;
}

export function parsePage(value: unknown): DesktopNotificationPage {
  const raw = (value ?? { items: [], unreadCount: 0 }) as MistyBerryInboxPage;
  const items = Array.isArray(raw.items) ? raw.items.map(toNotification) : [];
  return {
    items,
    nextCursor: null,
    summary: toSummary(raw),
  };
}

export function parseNotificationStreamEvent(value: unknown): DesktopNotificationEvent {
  return value as DesktopNotificationEvent;
}

export function parseSseChunk(buffer: string): {
  events: Array<{ id?: string; data: string }>;
  rest: string;
} {
  const normalized = buffer.replaceAll("\r\n", "\n");
  const blocks = normalized.split("\n\n");
  const rest = blocks.pop() ?? "";
  const events = blocks.flatMap((block) => {
    let id: string | undefined;
    const data: string[] = [];
    for (const line of block.split("\n")) {
      if (line.startsWith("id:")) id = line.slice(3).trim();
      if (line.startsWith("data:")) data.push(line.slice(5).trimStart());
    }
    return data.length ? [{ id, data: data.join("\n") }] : [];
  });
  return { events, rest };
}

export const notificationApi = {
  summary: async () => toSummary(await request<MistyBerryInboxPage>("/api/desktop/inbox")),
  list: async (
    appId: string,
    _cursor?: string,
    _limit = 50,
    unreadOnly = false,
    signal?: AbortSignal,
  ): Promise<DesktopNotificationPage> => {
    void _cursor;
    void _limit;
    const raw = await request<MistyBerryInboxPage>("/api/desktop/inbox", { signal });
    const all = (raw.items ?? []).map(toNotification);
    const filtered = all.filter((item) => {
      if (appId && item.appId !== appId) return false;
      if (unreadOnly && item.readAt) return false;
      return true;
    });
    return {
      items: filtered,
      nextCursor: null,
      summary: toSummary(raw),
    };
  },
  markRead: async (appId: string, messageIds: string[], signal?: AbortSignal) => {
    // Native inbox endpoints are account scoped. Check the full batch before any
    // write on behalf of an app. Only the manifest's empty inbox scope spans apps.
    if (appId) {
      const raw = await request<MistyBerryInboxPage>("/api/desktop/inbox", { signal });
      const owned = new Set(
        raw.items.filter((item) => (item.source || "system") === appId).map((item) => item.id),
      );
      if (!messageIds.length || messageIds.some((id) => !owned.has(id)))
        throw Object.assign(new Error("notification_access_denied"), {
          code: "FORBIDDEN",
          status: 403,
        });
      signal?.throwIfAborted();
    }
    if (!messageIds.length) {
      await request("/api/desktop/inbox/read-all", { method: "POST", signal });
    } else {
      for (const id of messageIds) {
        await request(`/api/desktop/inbox/${encodeURIComponent(id)}/read`, {
          method: "POST",
          signal,
        });
      }
    }
    return toSummary(await request<MistyBerryInboxPage>("/api/desktop/inbox", { signal }));
  },
  async clearInbox(scope: "read" | "all", _cursor: string) {
    void _cursor;
    const raw = await request<MistyBerryInboxPage>("/api/desktop/inbox/clear", {
      method: "POST",
      body: JSON.stringify({ scope }),
    });
    return { updated: 0, summary: toSummary(raw) };
  },
  async events(
    _cursor: string,
    signal: AbortSignal,
    _receive: (event: DesktopNotificationEvent) => void,
  ): Promise<void> {
    void _cursor;
    void _receive;
    await new Promise<void>((resolve) => {
      if (signal.aborted) {
        resolve();
        return;
      }
      signal.addEventListener("abort", () => resolve(), { once: true });
    });
  },
};
