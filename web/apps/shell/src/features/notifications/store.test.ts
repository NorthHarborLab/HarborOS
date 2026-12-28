import { createPinia, setActivePinia } from "pinia";
import { reactive } from "vue";
import { beforeEach, describe, expect, it, vi } from "vitest";

const auth = reactive({
  authenticated: true,
  permissions: ["notification.inbox/read", "notification.inbox/mark-read"],
  user: { id: "account-1" },
  can(permission: string) {
    return this.permissions.includes(permission);
  },
});
const api = vi.hoisted(() => ({
  summary: vi.fn(),
  list: vi.fn(),
  markRead: vi.fn(),
  events: vi.fn(),
}));
vi.mock("../auth/store", () => ({ useAuthStore: () => auth }));
vi.mock("./api", () => ({ notificationApi: api }));

import { useNotificationStore } from "./store";
import { ApiError } from "../auth/api";

describe("desktop notification store", () => {
  beforeEach(() => {
    const documentTarget = new EventTarget();
    Object.defineProperty(documentTarget, "hidden", { value: false, configurable: true });
    vi.stubGlobal("document", documentTarget);
    vi.stubGlobal("window", globalThis);
    setActivePinia(createPinia());
    auth.authenticated = true;
    auth.permissions = ["notification.inbox/read", "notification.inbox/mark-read"];
    auth.user = { id: "account-1" };
    api.events.mockImplementation(
      (_cursor, signal: AbortSignal) =>
        new Promise((_, reject) =>
          signal.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError"))),
        ),
    );
    api.list.mockResolvedValue({
      items: [],
      nextCursor: null,
      summary: { cursor: "1", inboxUnreadCount: 0, modules: [] },
    });
    api.markRead.mockResolvedValue({ cursor: "2", inboxUnreadCount: 0, modules: [] });
  });

  it("does not let a response from a previous account replace the cleared summary", async () => {
    let resolve!: (value: unknown) => void;
    api.summary.mockReturnValueOnce(new Promise((done) => (resolve = done)));
    auth.authenticated = false;
    const store = useNotificationStore();
    store.$dispose();
    auth.authenticated = true;
    const pending = store.refresh();
    auth.authenticated = false;
    auth.user = { id: "account-2" };
    store.reset();
    resolve({ cursor: "stale", inboxUnreadCount: 9, modules: [] });
    await expect(pending).rejects.toMatchObject({ name: "AbortError" });
    expect(store.unread).toBe(0);
  });
  it("receives notification frames through the verified unified stream and stops the legacy connection", async () => {
    auth.authenticated = false;
    const store = useNotificationStore();
    store.$dispose();
    auth.authenticated = true;
    api.summary.mockResolvedValue({ cursor: "1", inboxUnreadCount: 0, modules: [] });
    const calls = api.events.mock.calls.length;
    const connection = store.connect();
    await Promise.resolve();
    await Promise.resolve();
    store.useUnifiedStream(true);
    await connection;
    const change = {
      protocolVersion: 1 as const,
      eventId: "unified-2",
      cursor: "2",
      type: "reset" as const,
      appId: null,
      summary: { cursor: "2", inboxUnreadCount: 3, modules: [] },
      notification: null,
    };
    store.applyEvent(change);
    store.applyEvent(change);
    expect(store.unread).toBe(3);
    expect(store.listRevision).toBe(1);
    expect(store.streamCursor()).toBe("2");
    await store.connect();
    expect(api.events.mock.calls.length).toBe(calls + 1);
    expect(store.unifiedStream).toBe(true);
    store.reset();
  });
  it("does not invalidate an in-flight HTTP page when the same session switches stream transports", async () => {
    auth.authenticated = false;
    const store = useNotificationStore();
    store.$dispose();
    auth.authenticated = true;
    api.summary.mockResolvedValue({ cursor: "1", inboxUnreadCount: 0, modules: [] });
    let finish: (value: {
      items: [];
      nextCursor: null;
      summary: { cursor: string; inboxUnreadCount: number; modules: [] };
    }) => void = () => undefined;
    api.list.mockReturnValueOnce(
      new Promise((resolve) => {
        finish = resolve;
      }),
    );
    const page = store.list("app");
    store.useUnifiedStream(true);
    store.useUnifiedStream(false);
    const result = {
      items: [] as [],
      nextCursor: null,
      summary: { cursor: "2", inboxUnreadCount: 2, modules: [] as [] },
    };
    finish(result);
    await expect(page).resolves.toEqual({
      ...result,
      summary: { ...result.summary, inboxUnreadCount: 0 },
    });
    expect(store.summary.inboxUnreadCount).toBe(2);
    expect(store.summary.cursor).toBe("2");
    store.reset();
  });

  it("sends read ids directly to the backend-bound app without a truncated preflight list", async () => {
    api.summary.mockResolvedValue({
      cursor: "1",
      inboxUnreadCount: 1,
      modules: [{ appId: "app", unreadCount: 1 }],
    });
    auth.authenticated = false;
    const store = useNotificationStore();
    store.$dispose();
    auth.authenticated = true;
    await store.markRead("app", ["message-on-later-page"]);
    expect(api.markRead).toHaveBeenCalledWith("app", ["message-on-later-page"], undefined);
  });

  it("rejects a lower numeric cursor but accepts an absolute replacement at the same cursor", async () => {
    auth.authenticated = false;
    const store = useNotificationStore();
    store.$dispose();
    auth.authenticated = true;
    api.summary.mockResolvedValueOnce({ cursor: "10", inboxUnreadCount: 4, modules: [] });
    await store.refresh();
    api.summary.mockResolvedValueOnce({ cursor: "9", inboxUnreadCount: 1, modules: [] });
    await store.refresh();
    expect(store.unread).toBe(4);
    api.summary.mockResolvedValueOnce({ cursor: "10", inboxUnreadCount: 2, modules: [] });
    await store.refresh();
    expect(store.unread).toBe(2);
  });

  it("keeps badges and subscriptions live while silencing toasts, then resumes after focus", () => {
    auth.authenticated = false;
    const store = useNotificationStore();
    store.$dispose();
    auth.authenticated = true;
    const listener = vi.fn();
    store.subscribeModule("app", listener);
    const send = (id: string) =>
      store.applyEvent({
        protocolVersion: 1,
        eventId: id,
        cursor: id,
        type: "notification.created",
        appId: "app",
        summary: { cursor: id, inboxUnreadCount: Number(id), modules: [] },
        notification: {
          id,
          appId: "app",
          type: "module",
          title: "n",
          body: null,
          reference: null,
          showToast: true,
          showInInbox: true,
          countsTowardBadge: true,
          createdAt: "now",
          expiresAt: null,
          readAt: null,
        },
      });
    store.focusUntil = Date.now() + 60000;
    send("1");
    expect(store.toast).toBeUndefined();
    store.doNotDisturb = true;
    store.focusUntil = Date.now() - 1;
    send("2");
    expect(store.toast).toBeUndefined();
    expect(listener).toHaveBeenCalledTimes(2);
    expect(store.unread).toBe(2);
    store.doNotDisturb = false;
    send("3");
    expect(store.toast?.id).toBe("3");
    store.doNotDisturb = true;
    store.focusUntil = Date.now() + 60000;
    store.reset();
    expect(store.doNotDisturb).toBe(false);
    expect(store.focusUntil).toBe(0);
  });

  it("clears badges and toast when notification read permission is revoked", async () => {
    auth.authenticated = false;
    const store = useNotificationStore();
    store.$dispose();
    auth.authenticated = true;
    api.summary.mockResolvedValueOnce({
      cursor: "10",
      inboxUnreadCount: 3,
      modules: [{ appId: "app", unreadCount: 3 }],
    });
    await store.refresh();
    store.toast = {
      id: "n",
      appId: "app",
      type: "module",
      title: "n",
      body: null,
      reference: null,
      showToast: true,
      showInInbox: true,
      countsTowardBadge: true,
      createdAt: "now",
      expiresAt: null,
      readAt: null,
    };
    api.summary.mockRejectedValueOnce(new ApiError(403, "permission_denied", "forbidden"));
    await expect(store.refresh()).rejects.toMatchObject({ status: 403 });
    expect(store.unread).toBe(0);
    expect(store.moduleBadges).toEqual({});
    expect(store.toast).toBeUndefined();
  });
  it.each(["list", "markRead"] as const)(
    "discards a late %s response after its module connection aborts",
    async (operation) => {
      auth.authenticated = false;
      const store = useNotificationStore();
      store.$dispose();
      auth.authenticated = true;
      const controller = new AbortController();
      let finish: (value: unknown) => void = () => {};
      api[operation].mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            finish = resolve;
          }),
      );
      const pending =
        operation === "list"
          ? store.list("app", undefined, 50, false, controller.signal)
          : store.markRead("app", ["message"], controller.signal);
      expect(api[operation].mock.lastCall?.at(-1)).toBe(controller.signal);
      controller.abort();
      const summary = { cursor: "99", inboxUnreadCount: 9, modules: [] };
      finish(operation === "list" ? { items: [], nextCursor: null, summary } : summary);
      await expect(pending).rejects.toMatchObject({ name: "AbortError" });
      expect(store.unread).toBe(0);
      expect(store.summary.cursor).toBe("");
    },
  );
});
