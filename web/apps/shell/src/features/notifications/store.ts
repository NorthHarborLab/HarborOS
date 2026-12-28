import { defineStore } from "pinia";
import { computed, onScopeDispose, ref, watch } from "vue";
import type { DesktopBadge } from "@desktop/contracts";
import type {
  DesktopNotification,
  DesktopNotificationPage,
  DesktopNotificationSummary,
  DesktopNotificationEvent,
} from "./types";
import { notificationApi } from "./api";
import { ApiError } from "../auth/api";
import { useAuthStore } from "../auth/store";

type Listener<T> = (value: T) => void;

export const useNotificationStore = defineStore("desktop-notifications", () => {
  const auth = useAuthStore();
  const summary = ref<DesktopNotificationSummary>({ cursor: "", inboxUnreadCount: 0, modules: [] });
  const connected = ref(false);
  const offline = ref(false);
  const error = ref("");
  const toast = ref<DesktopNotification>();
  const doNotDisturb = ref(false);
  const focusUntil = ref(0);
  const focusMinutes = ref(30);
  const listRevision = ref(0);
  const moduleBadges = ref<Record<string, number>>({});
  const moduleListeners = new Map<string, Set<Listener<DesktopNotification>>>();
  const badgeListeners = new Map<string, Set<Listener<DesktopBadge>>>();
  let controller: AbortController | undefined;
  let retryTimer: number | undefined;
  let cursor = "";
  let generation = 0;
  let httpGeneration = 0;
  let retryAttempt = 0;
  const unifiedStream = ref(false);
  const eventIds = new Set<string>();

  const unread = computed(() => summary.value.inboxUnreadCount);

  function badgeCount(moduleId: string): number {
    return moduleId === "" ? summary.value.inboxUnreadCount : (moduleBadges.value[moduleId] ?? 0);
  }
  function snapshot(): {
    accountId: string | undefined;
    sessionId: string | undefined;
    generation: number;
  } {
    return {
      accountId: auth.user?.id,
      sessionId: auth.user?.sessionId,
      generation: httpGeneration,
    };
  }
  function isCurrent(value: ReturnType<typeof snapshot>): boolean {
    return (
      value.generation === httpGeneration &&
      value.accountId === auth.user?.id &&
      value.sessionId === auth.user?.sessionId &&
      auth.authenticated
    );
  }

  function publishSummary(value: DesktopNotificationSummary): void {
    if (
      /^\d+$/u.test(value.cursor) &&
      /^\d+$/u.test(summary.value.cursor) &&
      BigInt(value.cursor) < BigInt(summary.value.cursor)
    )
      return;
    summary.value = value;
    moduleBadges.value = Object.fromEntries(
      value.modules.map((item) => [item.appId, item.unreadCount]),
    );
    for (const [appId, listeners] of badgeListeners)
      for (const listener of listeners)
        listener({ cursor: value.cursor, unreadCount: badgeCount(appId) });
  }

  async function refresh(): Promise<DesktopNotificationSummary> {
    if (!auth.authenticated || !auth.can("notification.inbox/read")) return summary.value;
    const expected = snapshot();
    let value: DesktopNotificationSummary;
    try {
      value = await notificationApi.summary();
    } catch (caught: unknown) {
      if (caught instanceof ApiError && caught.status === 403) reset();
      throw caught;
    }
    if (!isCurrent(expected)) throw new DOMException("会话已更新", "AbortError");
    publishSummary(value);
    offline.value = false;
    error.value = "";
    return value;
  }

  function moduleSummary(
    moduleId: string,
    value: DesktopNotificationSummary,
  ): DesktopNotificationSummary {
    if (!moduleId) return value;
    const modules = value.modules.filter((item) => item.appId === moduleId);
    return { cursor: value.cursor, modules, inboxUnreadCount: modules[0]?.unreadCount ?? 0 };
  }

  async function list(
    moduleId: string,
    cursorValue?: string,
    limit = 50,
    unreadOnly = false,
    signal?: AbortSignal,
  ): Promise<DesktopNotificationPage> {
    if (!auth.can("notification.inbox/read")) throw new Error("没有读取通知的权限");
    const expected = snapshot();
    let page: DesktopNotificationPage;
    try {
      page = await notificationApi.list(moduleId, cursorValue, limit, unreadOnly, signal);
    } catch (caught: unknown) {
      if (caught instanceof ApiError && caught.status === 403) reset();
      throw caught;
    }
    if (!isCurrent(expected)) throw new DOMException("会话已更新", "AbortError");
    signal?.throwIfAborted();
    publishSummary(page.summary);
    return { ...page, summary: moduleSummary(moduleId, page.summary) };
  }

  async function markRead(
    moduleId: string,
    ids: string[],
    signal?: AbortSignal,
  ): Promise<DesktopNotificationSummary> {
    if (!auth.can("notification.inbox/mark-read")) throw new Error("没有标记已读的权限");
    if (!ids.length || ids.length > 100) throw new Error("请选择 1 到 100 条通知");
    const expected = snapshot();
    let value: DesktopNotificationSummary;
    try {
      value = await notificationApi.markRead(moduleId, ids, signal);
    } catch (caught: unknown) {
      if (caught instanceof ApiError && caught.status === 403) reset();
      throw caught;
    }
    if (!isCurrent(expected)) throw new DOMException("会话已更新", "AbortError");
    signal?.throwIfAborted();
    publishSummary(value);
    await refreshModule(moduleId, signal);
    return moduleSummary(moduleId, value);
  }

  async function clearInbox(scope: "read" | "all", cursor: string) {
    if (
      !auth.can("notification.inbox/read") ||
      !auth.can("notification.inbox/clear") ||
      (scope === "all" && !auth.can("notification.inbox/mark-read"))
    )
      throw new Error("没有清理站内信的权限");
    const expected = snapshot();
    const result = await notificationApi.clearInbox(scope, cursor);
    if (!isCurrent(expected)) throw new DOMException("会话已更新", "AbortError");
    publishSummary(result.summary);
    return result.updated;
  }

  async function refreshModule(moduleId: string, signal?: AbortSignal): Promise<DesktopBadge> {
    const page = await list(moduleId, undefined, 100, false, signal);
    return { unreadCount: badgeCount(moduleId), cursor: page.summary.cursor };
  }

  function subscribeModule(moduleId: string, listener: Listener<DesktopNotification>): () => void {
    const listeners = moduleListeners.get(moduleId) ?? new Set();
    listeners.add(listener);
    moduleListeners.set(moduleId, listeners);
    return () => {
      listeners.delete(listener);
      if (!listeners.size) moduleListeners.delete(moduleId);
    };
  }

  function subscribeBadge(moduleId: string, listener: Listener<DesktopBadge>): () => void {
    const listeners = badgeListeners.get(moduleId) ?? new Set();
    listeners.add(listener);
    badgeListeners.set(moduleId, listeners);
    return () => {
      listeners.delete(listener);
      if (!listeners.size) badgeListeners.delete(moduleId);
    };
  }

  function scheduleReconnect(expected: number): void {
    if (expected !== generation || !auth.authenticated || unifiedStream.value) return;
    window.clearTimeout(retryTimer);
    const maximum = Math.min(30_000, 1_000 * 2 ** Math.min(retryAttempt++, 5));
    retryTimer = window.setTimeout(() => void connect(), maximum * (0.5 + Math.random() * 0.5));
  }

  async function connect(): Promise<void> {
    if (unifiedStream.value) return;
    disconnect();
    if (!auth.authenticated || !auth.can("notification.inbox/read") || document.hidden) return;
    const expected = generation;
    const connection = new AbortController();
    controller = connection;
    try {
      await refresh();
      if (expected !== generation) return;
      connected.value = true;
      await notificationApi.events(cursor, connection.signal, (event) => {
        if (expected === generation) applyEvent(event);
      });
      if (expected === generation) {
        connected.value = false;
        offline.value = true;
        scheduleReconnect(expected);
      }
    } catch (caught: unknown) {
      if (
        expected === generation &&
        !(caught instanceof DOMException && caught.name === "AbortError")
      ) {
        if (caught instanceof ApiError && caught.status === 403) {
          reset();
          return;
        }
        connected.value = false;
        offline.value = true;
        error.value = caught instanceof Error ? caught.message : "通知连接已断开";
        scheduleReconnect(expected);
      }
    }
  }

  function applyEvent(event: DesktopNotificationEvent): void {
    if (!auth.authenticated || !auth.can("notification.inbox/read") || eventIds.has(event.eventId))
      return;
    if (
      /^\d+$/u.test(event.cursor) &&
      /^\d+$/u.test(cursor) &&
      BigInt(event.cursor) < BigInt(cursor)
    )
      return;
    retryAttempt = 0;
    connected.value = true;
    offline.value = false;
    error.value = "";
    if (event.type !== "heartbeat") listRevision.value += 1;
    eventIds.add(event.eventId);
    if (eventIds.size > 500) eventIds.delete(eventIds.values().next().value ?? "");
    cursor = event.cursor;
    publishSummary(event.summary);
    const notification = event.notification;
    if (notification) {
      moduleListeners.get(notification.appId)?.forEach((listener) => listener(notification));
      if (notification.appId && notification.showInInbox)
        moduleListeners.get("")?.forEach((listener) => listener(notification));
      if (
        event.type === "notification.created" &&
        notification.showToast &&
        !doNotDisturb.value &&
        Date.now() >= focusUntil.value &&
        notification.readAt === null
      )
        toast.value = notification;
    }
    if (event.type === "notifications.read" || event.type === "reset")
      for (const moduleId of new Set([...moduleListeners.keys(), ...badgeListeners.keys()]))
        badgeListeners
          .get(moduleId)
          ?.forEach((listener) =>
            listener({ unreadCount: badgeCount(moduleId), cursor: event.summary.cursor }),
          );
  }
  function useUnifiedStream(enabled: boolean): void {
    if (unifiedStream.value === enabled) return;
    unifiedStream.value = enabled;
    if (enabled) {
      disconnect();
      connected.value = true;
      offline.value = false;
    } else if (auth.authenticated && auth.can("notification.inbox/read")) void connect();
  }

  function disconnect(increment = true): void {
    if (increment) generation += 1;
    controller?.abort();
    controller = undefined;
    window.clearTimeout(retryTimer);
    retryTimer = undefined;
    connected.value = false;
  }

  function reset(): void {
    httpGeneration += 1;
    disconnect();
    summary.value = { cursor: "", inboxUnreadCount: 0, modules: [] };
    moduleBadges.value = {};
    toast.value = undefined;
    doNotDisturb.value = false;
    focusUntil.value = 0;
    focusMinutes.value = 30;
    offline.value = false;
    error.value = "";
    cursor = "";
    eventIds.clear();
    listRevision.value = 0;
    retryAttempt = 0;
    unifiedStream.value = false;
  }

  watch(
    () => auth.authenticated,
    (value) => (value ? void connect() : reset()),
    { immediate: true },
  );
  watch(
    () => auth.permissions.join("\n"),
    () => (auth.can("notification.inbox/read") ? void connect() : reset()),
  );
  const visibilityChanged = () => (document.hidden ? disconnect() : void connect());
  document.addEventListener("visibilitychange", visibilityChanged);
  onScopeDispose(() => {
    disconnect();
    document.removeEventListener("visibilitychange", visibilityChanged);
    moduleListeners.clear();
    badgeListeners.clear();
  });

  return {
    summary,
    badgeCount,
    unread,
    connected,
    offline,
    error,
    toast,
    doNotDisturb,
    focusUntil,
    focusMinutes,
    unifiedStream,
    applyEvent,
    useUnifiedStream,
    streamCursor: () => cursor,
    listRevision,
    moduleBadges,
    refresh,
    list,
    markRead,
    clearInbox,
    refreshModule,
    subscribeModule,
    subscribeBadge,
    connect,
    reset,
  };
});
