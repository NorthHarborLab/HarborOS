import { computed, ref } from "vue";
import { defineStore } from "pinia";
import type { DesktopDataGridRegistration } from "@desktop/contracts";

interface DataUpdateEntry extends DesktopDataGridRegistration {
  key: string;
  windowId: string;
  pending: boolean;
  dismissed: boolean;
  visible: boolean;
}

/** Keeps refresh choices scoped to the exact live window and table. */
export const useDataUpdateStore = defineStore("desktop-data-updates", () => {
  const entries = ref<DataUpdateEntry[]>([]);
  const handlers = new Map<string, () => Promise<void>>();
  const keyOf = (windowId: string, gridId: string) => JSON.stringify([windowId, gridId]);
  function register(
    windowId: string,
    input: DesktopDataGridRegistration,
    refresh: () => Promise<void>,
  ) {
    const key = keyOf(windowId, input.gridId);
    const existing = entries.value.find((entry) => entry.key === key);
    if (existing) Object.assign(existing, input);
    else
      entries.value.push({
        ...input,
        key,
        windowId,
        pending: false,
        dismissed: false,
        visible: true,
      });
    handlers.set(key, refresh);
  }
  function pending(windowId: string, gridId: string, value: boolean, visible = true) {
    const entry = entries.value.find((item) => item.key === keyOf(windowId, gridId));
    if (!entry) return;
    if (!entry.pending && value) entry.dismissed = false;
    entry.pending = value;
    entry.visible = visible;
    if (!value) entry.dismissed = false;
  }
  function dismiss(key: string) {
    const entry = entries.value.find((item) => item.key === key);
    if (entry) entry.dismissed = true;
  }
  async function request(key: string) {
    const entry = entries.value.find((item) => item.key === key);
    if (!entry?.pending) return;
    // The module owns the busy/dirty guard and acknowledges a successful query.
    dismiss(key);
    await handlers.get(key)?.();
  }
  function unregister(windowId: string, gridId: string) {
    const key = keyOf(windowId, gridId);
    handlers.delete(key);
    entries.value = entries.value.filter((entry) => entry.key !== key);
  }
  function removeWindow(windowId: string) {
    for (const entry of [...entries.value])
      if (entry.windowId === windowId) unregister(windowId, entry.gridId);
  }
  function reset() {
    handlers.clear();
    entries.value = [];
  }
  return {
    entries,
    notices: computed(() =>
      entries.value
        .filter((entry) => entry.pending && !entry.dismissed && entry.visible)
        .slice(0, 3),
    ),
    register,
    pending,
    dismiss,
    request,
    unregister,
    removeWindow,
    reset,
  };
});
