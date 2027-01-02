import { computed, onBeforeUnmount, ref, shallowRef, watch, type Ref } from "vue";
import type { StorageService } from "@mistyberry/desktop-sdk";
import type { AppStoreOverviewDto, PackageSourceDto } from "./api";
import { buildCatalog, indexStatus, parsePreferences, type CatalogPreferences } from "./catalog";
import { t } from "./i18n";

const preferencesKey = "catalog.preferences";

export function useCatalog(
  overview: Ref<AppStoreOverviewDto>,
  storage: () => StorageService,
  onError: (message: string) => void,
) {
  const preferences = shallowRef(parsePreferences(null));
  const preferencesReady = ref(false);
  const saving = ref(false);
  const now = ref(Date.now());
  let timer: ReturnType<typeof setTimeout> | undefined;
  const status = (src: PackageSourceDto) => indexStatus(src, overview.value.publishers, now.value);

  function scheduleExpiry() {
    clearTimeout(timer);
    now.value = Date.now();
    const expiry = Math.min(
      ...overview.value.sources.flatMap((src) =>
        src.indexExpiresAtMs && src.indexExpiresAtMs > now.value ? [src.indexExpiresAtMs] : [],
      ),
    );
    if (Number.isFinite(expiry))
      timer = setTimeout(scheduleExpiry, Math.min(expiry - now.value, 2_147_483_647));
  }
  watch(overview, scheduleExpiry);
  onBeforeUnmount(() => clearTimeout(timer));

  watch(
    storage,
    async (store, _, onCleanup) => {
      let disposed = false;
      onCleanup(() => {
        disposed = true;
      });
      preferencesReady.value = false;
      preferences.value = parsePreferences(null);
      try {
        const saved = await store.get(preferencesKey);
        if (disposed) return;
        preferences.value = parsePreferences(saved?.value);
        preferencesReady.value = true;
      } catch {
        if (!disposed) {
          preferencesReady.value = true;
          onError(t("preferencesFailed"));
        }
      }
    },
    { immediate: true },
  );

  async function savePreferences(changes: Partial<CatalogPreferences>) {
    if (saving.value || !preferencesReady.value) return;
    const store = storage();
    const next = { ...preferences.value, ...changes };
    saving.value = true;
    try {
      await store.set(preferencesKey, next);
      if (store === storage()) preferences.value = next;
    } catch {
      if (store === storage()) onError(t("preferencesFailed"));
    } finally {
      saving.value = false;
    }
  }

  const catalog = computed(() => {
    const blocked = overview.value.sources.filter(
      (src) => !src.enabled || status(src) === "indexBlocked" || status(src) === "expiredIndex",
    );
    return buildCatalog(
      overview.value.catalog,
      overview.value.installed,
      preferences.value,
      new Set(blocked.map((src) => src.id)),
    );
  });

  const orderedSources = computed(() => {
    const rank = new Map(preferences.value.sourceOrder.map((id, index) => [id, index]));
    return [...overview.value.sources].sort(
      (a, b) => (rank.get(a.id) ?? Infinity) - (rank.get(b.id) ?? Infinity),
    );
  });

  const sourcePosition = (id: string) => orderedSources.value.findIndex((src) => src.id === id);

  function moveSource(id: string, offset: -1 | 1) {
    const order = orderedSources.value.map((src) => src.id);
    const from = sourcePosition(id);
    const to = from + offset;
    if (from < 0 || to < 0 || to >= order.length) return;
    order.splice(from, 1);
    order.splice(to, 0, id);
    return savePreferences({ sourceOrder: order });
  }

  const locked = (id: string) => preferences.value.locked.includes(id);

  function toggleLock(id: string) {
    const locks = preferences.value.locked;
    return savePreferences({
      locked: locked(id) ? locks.filter((key) => key !== id) : [...locks, id],
    });
  }

  return {
    catalog,
    preferences,
    preferencesReady,
    saving,
    savePreferences,
    orderedSources,
    sourcePosition,
    moveSource,
    locked,
    toggleLock,
    status,
  };
}
