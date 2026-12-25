import { defineStore } from "pinia";
import { computed, reactive, ref } from "vue";
import type { DesktopNotification } from "@desktop/contracts";
import { useNotificationStore } from "../notifications/store";

export const useInboxStore = defineStore("desktop-inbox", () => {
  const notifications = useNotificationStore();
  const items = ref<DesktopNotification[]>([]),
    loading = ref(false),
    error = ref("");
  const nextCursor = ref<string | null>(null),
    cursors = ref<Array<string | undefined>>([undefined]);
  const page = ref(0),
    marking = reactive(new Set<string>());
  let generation = 0;
  let panelVersion = 0;
  const loaded = ref(false);
  const loadedRevision = ref(0);
  const pending = computed(() => loaded.value && notifications.listRevision > loadedRevision.value);
  const clearing = ref(false);
  const resultMessage = ref("");
  const listCursor = ref("");
  const busy = computed(() => loading.value || marking.size > 0 || clearing.value);
  const total = computed(() => notifications.unread),
    unread = computed(() => notifications.unread);
  async function load(): Promise<void> {
    const expected = ++generation;
    const revision = notifications.listRevision;
    loading.value = true;
    resultMessage.value = "";
    error.value = "";
    try {
      const result = await notifications.list("", cursors.value[page.value], 30);
      if (expected !== generation) return;
      items.value = result.items.filter((item) => item.showInInbox);
      nextCursor.value = result.nextCursor;
      listCursor.value = result.summary.cursor;
      loaded.value = true;
      loadedRevision.value = revision;
    } catch (caught: unknown) {
      if (expected === generation)
        error.value = caught instanceof Error ? caught.message : "站内信加载失败";
    } finally {
      if (expected === generation) loading.value = false;
    }
  }
  async function markRead(message: DesktopNotification): Promise<void> {
    if (message.readAt !== null || marking.has(message.id)) return;
    const version = panelVersion;
    marking.add(message.id);
    try {
      await notifications.markRead(message.appId, [message.id]);
      if (version === panelVersion) await load();
    } catch (caught: unknown) {
      if (version === panelVersion)
        error.value = caught instanceof Error ? caught.message : "标记已读失败";
    } finally {
      if (version === panelVersion) marking.delete(message.id);
    }
  }
  async function clear(scope: "read" | "all", cursor: string): Promise<void> {
    if (busy.value || !loaded.value || !items.value.length) return;
    if (pending.value || !cursor || cursor !== listCursor.value) {
      error.value = "站内信已更新，请重新加载后再清理";
      return;
    }
    const version = panelVersion;
    clearing.value = true;
    error.value = "";
    resultMessage.value = "";
    try {
      const count = await notifications.clearInbox(scope, cursor);
      if (version !== panelVersion) return;
      page.value = 0;
      cursors.value = [undefined];
      nextCursor.value = null;
      items.value = [];
      await load();
      if (version === panelVersion)
        resultMessage.value = count ? "已清理 " + count + " 条站内信" : "没有可清理的消息";
    } catch (caught: unknown) {
      if (version === panelVersion)
        error.value = caught instanceof Error ? caught.message : "清理站内信失败";
    } finally {
      if (version === panelVersion) clearing.value = false;
    }
  }
  async function previous(): Promise<void> {
    if (page.value > 0) {
      page.value -= 1;
      await load();
    }
  }
  async function next(): Promise<void> {
    if (!nextCursor.value) return;
    cursors.value[page.value + 1] = nextCursor.value;
    page.value += 1;
    await load();
  }
  function cancel(): void {
    generation += 1;
    loading.value = false;
  }
  function reset(): void {
    panelVersion += 1;
    cancel();
    items.value = [];
    error.value = "";
    nextCursor.value = null;
    cursors.value = [undefined];
    page.value = 0;
    marking.clear();
    clearing.value = false;
    resultMessage.value = "";
    listCursor.value = "";
    loaded.value = false;
    loadedRevision.value = 0;
  }
  return {
    clear,
    clearing,
    listCursor,
    resultMessage,
    items,
    total,
    unread,
    loading,
    error,
    loaded,
    pending,
    busy,
    nextCursor,
    page,
    load,
    markRead,
    previous,
    next,
    cancel,
    reset,
  };
});
