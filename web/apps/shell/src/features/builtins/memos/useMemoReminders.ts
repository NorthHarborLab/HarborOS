import { computed, onBeforeUnmount, ref, watch } from "vue";
import type { StorageService } from "@desktop/contracts";
import { createStorageService } from "@desktop/storage";
import { loadAllMemos, MEMO_PREFIX, type StoredMemo } from "./memoStore";
import { reconcileMemoReminders, upsertMemoReminder } from "./memoReminderApi";
import { dismissMemoReminder, reminderDue } from "./reminders";

const MEMO_REMINDERS_CHANGED_EVENT = "mistyberry:memo-reminders-changed";

export function useMemoReminders(options: {
  identity: () => { accountId: string; environmentId: string } | undefined;
  storage?: (appId: string, base: StorageService) => StorageService;
  enabled: () => boolean;
  now: () => Date;
}) {
  const items = ref<StoredMemo[]>([]);
  const error = ref("");
  const pending = computed(() =>
    options.enabled()
      ? items.value
          .filter((memo) => reminderDue(memo, options.now().getTime()))
          .sort((a, b) => Date.parse(a.reminderAt!) - Date.parse(b.reminderAt!))
      : [],
  );
  let storage: StorageService | undefined;
  let unsubscribe: (() => void) | undefined;
  let nextDueTimer: ReturnType<typeof setTimeout> | undefined;
  let generation = 0;
  let read = 0;
  let reconciledIdentity = "";

  function clearNextDueTimer() {
    if (nextDueTimer !== undefined) {
      clearTimeout(nextDueTimer);
      nextDueTimer = undefined;
    }
  }

  function scheduleNextDue() {
    clearNextDueTimer();
    if (!options.enabled()) return;
    const nowMs = options.now().getTime();
    const upcoming = items.value
      .filter((memo) => !memo.completed && memo.reminderAt)
      .map((memo) => Date.parse(memo.reminderAt!))
      .filter((dueMs) => Number.isFinite(dueMs) && dueMs > nowMs)
      .sort((a, b) => a - b)[0];
    if (upcoming === undefined) return;
    const delay = Math.min(Math.max(upcoming - nowMs, 250), 2_147_483_647);
    nextDueTimer = setTimeout(() => {
      nextDueTimer = undefined;
      void reload();
    }, delay);
  }

  async function syncInitialReconcile(identityKey: string, loaded: StoredMemo[], epoch: number) {
    if (!options.enabled() || reconciledIdentity === identityKey) return;
    reconciledIdentity = identityKey;
    const payload = loaded
      .filter((memo) => memo.reminderAt)
      .map((memo) => ({
        memoId: memo.id,
        title: memo.title,
        reminderAtUtc: memo.reminderAt!,
        completed: memo.completed,
        dismissedAtUtc: memo.reminderDismissedAt ?? null,
      }));
    try {
      await reconcileMemoReminders(payload);
    } catch {
      if (epoch === generation) {
        // Keep local reminders usable when the backend is temporarily unreachable.
      }
    }
  }

  async function reload() {
    const source = storage,
      epoch = generation,
      request = ++read;
    if (!source) return;
    const identity = options.identity();
    const identityKey = identity ? JSON.stringify(identity) : "";
    try {
      const result = await loadAllMemos(source);
      if (epoch !== generation || request !== read) return;
      items.value = result.items;
      error.value = result.invalidCount
        ? `有 ${result.invalidCount} 条备忘数据无法识别，请在备忘列表中检查`
        : "";
      scheduleNextDue();
      if (identityKey) void syncInitialReconcile(identityKey, result.items, epoch);
    } catch (reason) {
      if (epoch === generation && request === read)
        error.value = reason instanceof Error ? reason.message : "读取备忘提醒失败";
    }
  }

  watch(
    () => {
      const identity = options.identity();
      return identity ? JSON.stringify(identity) : undefined;
    },
    (nextKey) => {
      generation++;
      reconciledIdentity = "";
      clearNextDueTimer();
      unsubscribe?.();
      storage?.dispose?.();
      storage = undefined;
      items.value = [];
      error.value = "";
      const identity = options.identity();
      if (!identity || !nextKey) return;
      const raw = createStorageService({ ...identity, appId: "builtin-memos" });
      storage = options.storage ? options.storage("builtin-memos", raw) : raw;
      unsubscribe = storage.onChange?.((event) => {
        if (event.key === "*" || event.key.startsWith(MEMO_PREFIX)) void reload();
      });
      void reload();
    },
    { immediate: true },
  );

  watch(options.enabled, (enabled) => {
    if (enabled) void reload();
    else clearNextDueTimer();
  });
  const wake = () => {
    if (options.enabled()) void reload();
  };
  window.addEventListener(MEMO_REMINDERS_CHANGED_EVENT, wake);
  window.addEventListener("focus", wake);
  document.addEventListener("visibilitychange", wake);
  onBeforeUnmount(() => {
    generation++;
    clearNextDueTimer();
    window.removeEventListener(MEMO_REMINDERS_CHANGED_EVENT, wake);
    window.removeEventListener("focus", wake);
    document.removeEventListener("visibilitychange", wake);
    unsubscribe?.();
    storage?.dispose?.();
  });

  async function dismiss(memo: StoredMemo) {
    const source = storage,
      epoch = generation;
    if (!source || !options.enabled()) return;
    const now = options.now();
    try {
      await dismissMemoReminder(source, memo, now);
      if (memo.reminderAt) {
        void upsertMemoReminder({
          memoId: memo.id,
          title: memo.title,
          reminderAtUtc: memo.reminderAt,
          completed: memo.completed,
          dismissedAtUtc: now.toISOString(),
        }).catch(() => undefined);
      }
      if (epoch === generation) await reload();
    } catch (reason) {
      if (epoch === generation)
        error.value = reason instanceof Error ? reason.message : "关闭备忘提醒失败，请重试";
    }
  }
  return { items, pending, error, dismiss };
}
