import { createTranslator } from "@desktop/ui/locale";
import { computed, ref } from "vue";
import type { AppManifest, DesktopPreferences } from "@desktop/core";
import type { StorageService } from "@desktop/contracts";
import { getPreferences, putPreferences } from "./api";
import { wallpapers } from "./constants";
import { DEFAULT_DESKTOP_TIME_ZONE, setDesktopTimeZone } from "@desktop/ui/dateTime";
interface Options {
  storage(): StorageService | undefined;
  epoch(): number;
  current(epoch: number): boolean;
  onError(error: unknown): void;
  confirm(content: string): Promise<boolean>;
}
const preferenceMessage = createTranslator({
  reload: {
    "zh-CN": "放弃本地未同步修改，重新加载服务端设置？",
    "en-US": "Discard unsynced changes and reload settings from the server?",
  },
  syncFailed: { "zh-CN": "桌面偏好同步失败", "en-US": "Could not sync desktop preferences" },
});

export function usePreferences(options: Options) {
  const preferences = ref<DesktopPreferences>({
    themeMode: "light",
    accentColor: "#0067c0",
    wallpaperId: "aurora",
    backgroundColor: "#12243b",
    timeZone: DEFAULT_DESKTOP_TIME_ZONE,
    shortcutAppIds: ["desktop-example"],
    version: 0,
  });
  const syncError = ref("");
  const saving = ref(false);
  const pending = ref(false);
  const preferencesOpen = ref(false);
  let saveTimer: ReturnType<typeof setTimeout> | undefined;
  const background = computed(() =>
    preferences.value.wallpaperId === "solid"
      ? preferences.value.backgroundColor
      : (wallpapers.find((w) => w.id === preferences.value.wallpaperId)?.background ??
        wallpapers[0]!.background),
  );
  const errorText = (error: unknown) =>
    error instanceof Error ? error.message : preferenceMessage("syncFailed");
  async function persistPreferences(value?: DesktopPreferences) {
    if (value) {
      preferences.value = { ...value, shortcutAppIds: [...value.shortcutAppIds] };
      setDesktopTimeZone(value.timeZone);
      pending.value = true;
    }
    if (saving.value || !pending.value) return false;
    const expected = options.epoch();
    saving.value = true;
    syncError.value = "";
    const snapshot = {
      ...preferences.value,
      shortcutAppIds: [...preferences.value.shortcutAppIds],
    };
    try {
      await options.storage()?.set("preferences", snapshot, { ttlMs: null });
      const result = await putPreferences(snapshot);
      if (!options.current(expected)) return false;
      const unchanged =
        JSON.stringify({ ...preferences.value, version: 0 }) ===
        JSON.stringify({ ...snapshot, version: 0 });
      preferences.value.version = result.version;
      pending.value = !unchanged;
      if (unchanged) {
        preferences.value = result;
        setDesktopTimeZone(result.timeZone);
        await options.storage()?.set("preferences", result, { ttlMs: null });
      }
      return true;
    } catch (reason) {
      if (options.current(expected)) {
        pending.value = true;
        syncError.value = errorText(reason);
      }
      return false;
    } finally {
      if (options.current(expected)) {
        saving.value = false;
        if (pending.value && !syncError.value) schedulePreferences();
      }
    }
  }
  function schedulePreferences() {
    pending.value = true;
    clearTimeout(saveTimer);
    saveTimer = setTimeout(() => {
      void persistPreferences();
    }, 500);
  }
  function pin(app: AppManifest) {
    if (!preferences.value.shortcutAppIds.includes(app.id)) {
      preferences.value.shortcutAppIds.push(app.id);
      schedulePreferences();
    }
  }
  function replaceShortcuts(ids: string[]) {
    if (JSON.stringify(ids) === JSON.stringify(preferences.value.shortcutAppIds)) return;
    preferences.value.shortcutAppIds = [...ids];
    schedulePreferences();
  }
  function unpin(id: string) {
    preferences.value.shortcutAppIds = preferences.value.shortcutAppIds.filter((v) => v !== id);
    schedulePreferences();
  }
  function reorder(from: string, to: string) {
    const ids = [...preferences.value.shortcutAppIds];
    const a = ids.indexOf(from),
      b = ids.indexOf(to);
    if (a < 0 || b < 0 || a === b) return;
    ids.splice(a, 1);
    ids.splice(b, 0, from);
    preferences.value.shortcutAppIds = ids;
    schedulePreferences();
  }
  async function reloadPreferences() {
    if (saving.value) return;
    if (pending.value && !(await options.confirm(preferenceMessage("reload")))) return;
    const expected = options.epoch();
    const snapshot = JSON.stringify(preferences.value);
    clearTimeout(saveTimer);
    saving.value = true;
    try {
      const result = await getPreferences();
      if (options.current(expected) && JSON.stringify(preferences.value) === snapshot) {
        preferences.value = result;
        setDesktopTimeZone(result.timeZone);
        pending.value = false;
        syncError.value = "";
        preferencesOpen.value = false;
        await options.storage()?.set("preferences", result, { ttlMs: null });
      }
    } catch (reason) {
      if (options.current(expected)) options.onError(reason);
    } finally {
      if (options.current(expected)) {
        saving.value = false;
        if (pending.value && !syncError.value) schedulePreferences();
      }
    }
  }

  function resetSync() {
    clearTimeout(saveTimer);
    pending.value = false;
    saving.value = false;
    syncError.value = "";
    setDesktopTimeZone(DEFAULT_DESKTOP_TIME_ZONE);
  }
  return {
    preferences,
    background,
    syncError,
    saving,
    pending,
    preferencesOpen,
    persistPreferences,
    pin,
    unpin,
    reorder,
    reloadPreferences,
    resetSync,
    replaceShortcuts,
  };
}
