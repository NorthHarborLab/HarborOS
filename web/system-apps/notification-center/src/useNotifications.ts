import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { connectNotifications, type NotificationClient } from "./api";
import { parseView, type NotificationMessage } from "./definitions/types";

export function useNotifications() {
  const items = ref<NotificationMessage[]>([]);
  const selectedId = ref("");
  const selected = computed(() => items.value.find((item) => item.id === selectedId.value));
  const ready = ref(false),
    loading = ref(false),
    marking = ref(false),
    canMarkRead = ref(false);
  const unreadOnly = ref(false),
    unread = ref(0),
    changed = ref(false),
    error = ref("");
  const page = ref(0),
    nextCursor = ref<string | null>(null);
  const cursors: Array<string | undefined> = [undefined];
  let client: NotificationClient | undefined;
  let revision = 0,
    disposed = false,
    changeRevision = 0,
    lastCursor = "";
  let badgeCursor = "";
  const stops: Array<() => void> = [];
  const gridId = "notification-center";
  function invalidate(): void {
    changeRevision++;
    markPending();
  }
  function markPending(): void {
    changed.value = true;
    if (ready.value) void client?.dataLinks.pendingGrid(gridId, true).catch(() => undefined);
  }
  const message = (reason: unknown) =>
    reason instanceof Error ? reason.message : "操作失败，请重试";
  async function load(reset = false) {
    if (!client || disposed) return;
    if (reset) {
      page.value = 0;
      cursors.splice(1);
    }
    const expected = ++revision;
    const observedChanges = changeRevision;
    loading.value = true;
    error.value = "";
    try {
      const [result, allowed] = await Promise.all([
        client.notifications.list(cursors[page.value], 30, unreadOnly.value),
        client.permissions.can("notification.inbox/mark-read"),
      ]);
      if (disposed || expected !== revision) return;
      items.value = result.items;
      nextCursor.value = result.nextCursor;
      unread.value = result.summary.inboxUnreadCount;
      canMarkRead.value = allowed;
      if (!items.value.some((item) => item.id === selectedId.value)) selectedId.value = "";
      lastCursor = result.summary.cursor;
      changed.value =
        observedChanges !== changeRevision ||
        Boolean(badgeCursor && badgeCursor !== result.summary.cursor);
      void client.dataLinks.pendingGrid(gridId, changed.value).catch(() => undefined);
    } catch (reason) {
      if (disposed || expected !== revision) return;
      if (reason instanceof Error && Reflect.get(reason, "status") === 403) {
        items.value = [];
        selectedId.value = "";
        nextCursor.value = null;
        canMarkRead.value = false;
      }
      error.value = message(reason);
    } finally {
      if (!disposed && expected === revision) loading.value = false;
    }
  }
  async function initialize() {
    if (loading.value || disposed) return;
    loading.value = true;
    error.value = "";
    try {
      stops.splice(0).forEach((stop) => stop());
      client?.destroy();
      client = connectNotifications();
      badgeCursor = "";
      lastCursor = "";
      const theme = bindModuleTheme(client);
      stops.push(theme.stop);
      const context = await client.ready();
      if (disposed) return;
      theme.initialize(context);
      await client.dataLinks.registerGrid({
        gridId,
        title: "通知中心",
        resources: ["notification.inbox"],
      });
      stops.push(
        client.permissions.subscribe((snapshot) => {
          if (!ready.value) return;
          const canRead = snapshot.entries.some(
            (entry) => entry.resource === "notification.inbox" && entry.action === "read",
          );
          canMarkRead.value = snapshot.entries.some(
            (entry) => entry.resource === "notification.inbox" && entry.action === "mark-read",
          );
          if (canRead) return;
          revision++;
          ready.value = false;
          loading.value = false;
          marking.value = false;
          changed.value = false;
          void client?.dataLinks.pendingGrid(gridId, false).catch(() => undefined);
          items.value = [];
          selectedId.value = "";
          nextCursor.value = null;
          error.value = "当前通知查看权限已撤销";
        }),
        client.dataLinks.onRefreshRequested(({ gridId: requestedGrid }) => {
          if (requestedGrid !== gridId) return;
          if (loading.value || marking.value || client?.dataLinks.isBlocked()) {
            error.value = "请先完成或取消当前操作";
            return;
          }
          void load();
        }),
      );
      const view = await client.storage.get("view");
      unreadOnly.value = parseView(view?.value).unreadOnly;
      stops.push(
        client.badge.subscribe((badge) => {
          if (
            /^\d+$/.test(badgeCursor) &&
            /^\d+$/.test(badge.cursor) &&
            BigInt(badge.cursor) < BigInt(badgeCursor)
          )
            return;
          badgeCursor = badge.cursor;
          unread.value = badge.unreadCount;
          if (lastCursor && badge.cursor !== lastCursor) {
            markPending();
          }
        }),
      );
      stops.push(
        client.notifications.subscribe(() => {
          invalidate();
        }),
      );
      ready.value = true;
      await load(true);
    } catch (reason) {
      if (!disposed) error.value = message(reason);
    } finally {
      if (!disposed) loading.value = false;
    }
  }
  async function filter(value: boolean) {
    if (loading.value || marking.value) return;
    unreadOnly.value = value;
    await load(true);
    try {
      await client?.storage.set("view", { unreadOnly: value }, { ttlMs: null });
    } catch (reason) {
      if (!disposed) error.value = `筛选偏好未保存：${message(reason)}`;
    }
  }
  async function turn(direction: -1 | 1) {
    if (loading.value || marking.value) return;
    if (direction === 1) {
      if (!nextCursor.value) return;
      cursors[page.value + 1] = nextCursor.value;
    } else if (page.value === 0) return;
    page.value += direction;
    await load();
  }
  async function markRead() {
    const item = selected.value;
    if (!item || item.readAt !== null || !canMarkRead.value || marking.value || !client) return;
    marking.value = true;
    error.value = "";
    try {
      await client.notifications.markRead([item.id]);
      await load();
      if (!error.value && !items.value.length && page.value > 0) {
        page.value--;
        await load();
      }
    } catch (reason) {
      if (!disposed) error.value = message(reason);
    } finally {
      if (!disposed) marking.value = false;
    }
  }
  onMounted(() => {
    void initialize();
  });
  onBeforeUnmount(() => {
    disposed = true;
    revision++;
    stops.forEach((stop) => stop());
    void client?.dataLinks.unregisterGrid(gridId).catch(() => undefined);
    client?.destroy();
  });
  return {
    items,
    selectedId,
    selected,
    ready,
    loading,
    marking,
    canMarkRead,
    unreadOnly,
    unread,
    changed,
    error,
    page,
    nextCursor,
    filter,
    turn,
    markRead,
    reload: () => (ready.value ? load() : initialize()),
  };
}
