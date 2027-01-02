import {
  setDesktopLocale,
  type DesktopBadge,
  type DesktopNotificationPage,
} from "@mistyberry/desktop-sdk";
import type * as VueModule from "vue";
import { beforeEach, expect, it, vi } from "vitest";
import { plainText } from "./definitions/presentation";
import { useNotifications } from "./useNotifications";

const harness = vi.hoisted(() => {
  const mounted: Array<() => void> = [];
  const disposed: Array<() => void> = [];
  const callbacks: {
    badge?: (value: DesktopBadge) => void;
    notification?: () => void;
    permissions?: (value: { entries: Array<{ resource: string; action: string }> }) => void;
    refresh?: (value: { gridId: string }) => void;
  } = {};
  const tip = {
    show: vi.fn().mockResolvedValue(undefined),
    info: vi.fn().mockResolvedValue(undefined),
    success: vi.fn().mockResolvedValue(undefined),
    warning: vi.fn().mockResolvedValue(undefined),
    error: vi.fn().mockResolvedValue(undefined),
    failed: vi.fn().mockResolvedValue(undefined),
  };
  const message = {
    show: vi.fn(),
    info: vi.fn(),
    success: vi.fn(),
    warning: vi.fn(),
    error: vi.fn(),
    failed: vi.fn(),
    question: vi.fn(),
    confirm: vi.fn(),
  };
  const client = {
    ready: vi.fn().mockResolvedValue({}),
    destroy: vi.fn(),
    tip,
    message,
    resources: { interval: vi.fn() },
    storage: {
      get: vi.fn().mockResolvedValue(undefined),
      set: vi.fn().mockResolvedValue(undefined),
    },
    permissions: {
      can: vi.fn().mockResolvedValue(true),
      subscribe: (callback: NonNullable<typeof callbacks.permissions>) => {
        callbacks.permissions = callback;
        return () => {
          callbacks.permissions = undefined;
        };
      },
    },
    dataLinks: {
      registerGrid: vi.fn().mockResolvedValue(undefined),
      pendingGrid: vi.fn().mockResolvedValue(undefined),
      unregisterGrid: vi.fn().mockResolvedValue(undefined),
      isBlocked: vi.fn().mockReturnValue(false),
      onRefreshRequested: (callback: NonNullable<typeof callbacks.refresh>) => {
        callbacks.refresh = callback;
        return () => {
          callbacks.refresh = undefined;
        };
      },
    },
    badge: {
      subscribe: (callback: NonNullable<typeof callbacks.badge>) => {
        callbacks.badge = callback;
        return () => {
          callbacks.badge = undefined;
        };
      },
    },
    notifications: {
      list: vi.fn<() => Promise<DesktopNotificationPage>>(),
      markRead: vi.fn().mockResolvedValue(undefined),
      subscribe: (callback: NonNullable<typeof callbacks.notification>) => {
        callbacks.notification = callback;
        return () => {
          callbacks.notification = undefined;
        };
      },
    },
  };
  return { client, callbacks, mounted, disposed };
});

vi.mock("./api", () => ({ connectNotifications: () => harness.client }));
vi.mock("@mistyberry/desktop-sdk/ui/theme", () => ({
  bindModuleTheme: () => ({ initialize: vi.fn(), stop: vi.fn() }),
}));
vi.mock("vue", async (original) => ({
  ...(await original<typeof VueModule>()),
  onMounted: (callback: () => void) => harness.mounted.push(callback),
  onBeforeUnmount: (callback: () => void) => harness.disposed.push(callback),
}));

function page(cursor: string, id = "message-1"): DesktopNotificationPage {
  return {
    items: [
      {
        id,
        appId: "notification-center",
        type: "module",
        title: "消息",
        body: "业务内容",
        reference: null,
        showToast: false,
        showInInbox: true,
        countsTowardBadge: true,
        createdAt: "2026-10-14T00:00:00Z",
        expiresAt: null,
        readAt: null,
      },
    ],
    nextCursor: null,
    summary: { cursor, inboxUnreadCount: 1, modules: [] },
  };
}

async function mount() {
  const manager = useNotifications();
  harness.mounted.forEach((callback) => callback());
  await vi.waitFor(() => expect(manager.ready.value && !manager.loading.value).toBe(true));
  return manager;
}

beforeEach(() => {
  vi.clearAllMocks();
  setDesktopLocale("zh-CN");
  harness.mounted.length = 0;
  harness.disposed.length = 0;
  harness.callbacks.badge = undefined;
  harness.callbacks.notification = undefined;
  harness.callbacks.permissions = undefined;
  harness.callbacks.refresh = undefined;
  harness.client.dataLinks.isBlocked.mockReturnValue(false);
  harness.client.notifications.list.mockResolvedValue(page("1"));
});

it("push marks the loaded view pending without querying or disturbing selection", async () => {
  const manager = await mount();
  manager.selectedId.value = "message-1";
  harness.callbacks.badge?.({ cursor: "2", unreadCount: 2 });
  harness.callbacks.notification?.();
  expect(manager.changed.value).toBe(true);
  expect(manager.selectedId.value).toBe("message-1");
  expect(harness.client.notifications.list).toHaveBeenCalledTimes(1);
  expect(harness.client.resources.interval).not.toHaveBeenCalled();
  expect(harness.client.dataLinks.pendingGrid).toHaveBeenLastCalledWith(
    "notification-center",
    true,
  );
});

it("a query's own badge acknowledgement clears pending, while newer push during the query remains", async () => {
  const manager = await mount();
  harness.callbacks.badge?.({ cursor: "2", unreadCount: 2 });
  harness.client.notifications.list.mockImplementationOnce(() => {
    harness.callbacks.badge?.({ cursor: "2", unreadCount: 2 });
    return Promise.resolve(page("2"));
  });
  await manager.reload();
  expect(manager.changed.value).toBe(false);
  harness.client.notifications.list.mockImplementationOnce(() => {
    harness.callbacks.badge?.({ cursor: "3", unreadCount: 3 });
    harness.callbacks.notification?.();
    return Promise.resolve(page("2"));
  });
  await manager.reload();
  expect(manager.changed.value).toBe(true);
});

it("failed explicit reload preserves the current message and notifies host toast via useAppFeedback", async () => {
  const manager = await mount();
  manager.selectedId.value = "message-1";
  harness.callbacks.notification?.();
  harness.client.notifications.list.mockRejectedValueOnce(new Error("网络不可用"));
  await manager.reload();
  expect(manager.items.value[0]?.id).toBe("message-1");
  expect(manager.selectedId.value).toBe("message-1");
  expect(manager.changed.value).toBe(true);
  expect(harness.client.tip.error).toHaveBeenCalledWith("网络不可用");
});

it("markRead and filter failures emit localized host feedback in both zh-CN and en-US", async () => {
  const manager = await mount();
  manager.selectedId.value = "message-1";
  setDesktopLocale("en-US");
  harness.client.notifications.markRead.mockRejectedValueOnce({});
  await manager.markRead();
  expect(harness.client.tip.error).toHaveBeenCalledWith("Failed to mark notification as read");

  harness.client.storage.set.mockRejectedValueOnce(new Error("Quota exceeded"));
  await manager.filter(true);
  expect(harness.client.tip.error).toHaveBeenCalledWith(
    "Filter preference not saved: Quota exceeded",
  );
  expect(plainText(null)).toBe("Content unavailable");
});

it("desktop refresh requests target one view and respect an active business operation", async () => {
  const manager = await mount();
  harness.callbacks.notification?.();
  harness.callbacks.refresh?.({ gridId: "another-grid" });
  expect(harness.client.notifications.list).toHaveBeenCalledTimes(1);
  harness.client.dataLinks.isBlocked.mockReturnValue(true);
  harness.callbacks.refresh?.({ gridId: "notification-center" });
  expect(harness.client.notifications.list).toHaveBeenCalledTimes(1);
  expect(harness.client.tip.warning).toHaveBeenCalledWith("请先完成或取消当前操作");
  expect(manager.changed.value).toBe(true);
});

it("permission revocation drops protected messages immediately, notifies host toast, and disposal removes subscriptions", async () => {
  const manager = await mount();
  manager.selectedId.value = "message-1";
  harness.callbacks.permissions?.({ entries: [] });
  expect(manager.items.value).toEqual([]);
  expect(manager.selectedId.value).toBe("");
  expect(manager.canMarkRead.value).toBe(false);
  expect(harness.client.tip.error).toHaveBeenCalledWith("当前通知查看权限已撤销");
  harness.disposed.forEach((callback) => callback());
  expect(harness.callbacks.notification).toBeUndefined();
  expect(harness.client.destroy).toHaveBeenCalledTimes(1);
});

it("a response started before permission revocation cannot restore protected messages or lock recovery", async () => {
  const manager = await mount();
  let finish: (result: DesktopNotificationPage) => void = () => undefined;
  harness.client.notifications.list.mockImplementationOnce(
    () =>
      new Promise((resolve) => {
        finish = resolve;
      }),
  );
  const query = manager.reload();
  expect(manager.loading.value).toBe(true);
  expect(manager.appLoading.isLoading.value).toBe(true);
  harness.callbacks.permissions?.({ entries: [] });
  finish(page("2"));
  await query;
  expect(manager.items.value).toEqual([]);
  expect(manager.loading.value).toBe(false);
  expect(manager.appLoading.isLoading.value).toBe(false);
  expect(manager.ready.value).toBe(false);
});
