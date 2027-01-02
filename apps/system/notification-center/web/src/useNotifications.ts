import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { useAppFeedback, useAppLoading } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { connectNotifications, type NotificationClient } from "./api";
import { parseView, type NotificationMessage } from "./definitions/types";
import { t } from "./i18n";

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
    changed = ref(false);
  const page = ref(0),
    nextCursor = ref<string | null>(null);
  const cursors: Array<string | undefined> = [undefined];
  const appLoading = useAppLoading({ delayMs: 100 });

  let client: NotificationClient | undefined;
  const feedback = useAppFeedback({
    get client() {
      return client ?? {};
    },
  });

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

  async function reportError(reason: unknown, fallbackMessage: string): Promise<void> {
    if (disposed || !client) return;
    await feedback.notifyError(reason, fallbackMessage).catch(() => undefined);
  }

  async function load(reset = false): Promise<boolean> {
    if (!client || disposed) return false;
    const activeClient = client;
    if (reset) {
      page.value = 0;
      cursors.splice(1);
    }
    const expected = ++revision;
    const observedChanges = changeRevision;
    loading.value = true;
    return appLoading.withLoading(async () => {
      try {
        const [result, allowed] = await Promise.all([
          activeClient.notifications.list(cursors[page.value], 30, unreadOnly.value),
          activeClient.permissions.can("notification.inbox/mark-read"),
        ]);
        if (disposed || expected !== revision) return false;
        items.value = result.items;
        nextCursor.value = result.nextCursor;
        unread.value = result.summary.inboxUnreadCount;
        canMarkRead.value = allowed;
        if (!items.value.some((item) => item.id === selectedId.value)) selectedId.value = "";
        lastCursor = result.summary.cursor;
        changed.value =
          observedChanges !== changeRevision ||
          Boolean(badgeCursor && badgeCursor !== result.summary.cursor);
        void activeClient.dataLinks.pendingGrid(gridId, changed.value).catch(() => undefined);
        return true;
      } catch (reason) {
        if (disposed || expected !== revision) return false;
        if (reason instanceof Error && Reflect.get(reason, "status") === 403) {
          items.value = [];
          selectedId.value = "";
          nextCursor.value = null;
          canMarkRead.value = false;
        }
        await reportError(reason, t("loadFailed"));
        return false;
      } finally {
        if (!disposed && expected === revision) loading.value = false;
      }
    }, t("loadingNotifications"));
  }

  async function initialize(): Promise<void> {
    if (loading.value || disposed) return;
    loading.value = true;
    await appLoading.withLoading(async () => {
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
          title: t("appName"),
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
            appLoading.reset();
            void client?.dataLinks.pendingGrid(gridId, false).catch(() => undefined);
            items.value = [];
            selectedId.value = "";
            nextCursor.value = null;
            void reportError(t("permissionRevoked"), t("permissionRevoked"));
          }),
          client.dataLinks.onRefreshRequested(({ gridId: requestedGrid }) => {
            if (requestedGrid !== gridId) return;
            if (loading.value || marking.value || client?.dataLinks.isBlocked()) {
              void feedback.tip.warning(t("completeCurrentAction")).catch(() => undefined);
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
        await reportError(reason, t("operationFailed"));
      } finally {
        if (!disposed) loading.value = false;
      }
    }, t("loadingNotifications"));
  }

  async function filter(value: boolean) {
    if (loading.value || marking.value) return;
    unreadOnly.value = value;
    await load(true);
    try {
      await client?.storage.set("view", { unreadOnly: value }, { ttlMs: null });
    } catch (reason) {
      const detail =
        reason instanceof Error && reason.message.trim()
          ? reason.message.trim()
          : t("operationFailed");
      await reportError(t("filterSaveFailed", { reason: detail }), t("operationFailed"));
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
    try {
      let marked = false;
      try {
        await client.notifications.markRead([item.id]);
        marked = true;
      } catch (reason) {
        await reportError(reason, t("markReadFailed"));
      }
      if (marked && !disposed) {
        const loadedOk = await load();
        if (loadedOk && !items.value.length && page.value > 0) {
          page.value--;
          await load();
        }
      }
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
    appLoading.reset();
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
    appLoading,
    marking,
    canMarkRead,
    unreadOnly,
    unread,
    changed,
    page,
    nextCursor,
    filter,
    turn,
    markRead,
    reload: () => (ready.value ? load() : initialize()),
  };
}
