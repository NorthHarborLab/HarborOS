<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from "vue";
import { Activity, Globe, HardDrive, Info, Palette, ShieldCheck, X } from "lucide-vue-next";
import type { DesktopNavigationDirection } from "@desktop/contracts";
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import { useNavigationHistory } from "@desktop/ui/useNavigationHistory";
import type { DesktopPreferences } from "@desktop/core";
import type { CurrentUser } from "../auth/types";
import { request } from "../auth/api";
import type { DesktopStorageCoordinator } from "../localData/desktopStorageSync";
import AboutDesktopPane from "./AboutDesktopPane.vue";
import AppStoragePane from "./AppStoragePane.vue";
import MistyBerrySecurityPane from "./MistyBerrySecurityPane.vue";
import MistyBerryStatusPane from "./MistyBerryStatusPane.vue";
import LocaleRegionPane from "./LocaleRegionPane.vue";
import PersonalizationPane from "./PersonalizationPane.vue";
import { getShellLabels } from "./i18n";
import {
  aggregateKernelStatus,
  normalizeLocale,
  type AggregatedKernelStatus,
  type KernelSystemStatusResponse,
  type SettingsTab,
  type StorageRow,
  type SupportedLocale,
} from "./types";

const props = defineProps<{
  open: boolean;
  tab: SettingsTab;
  preferences: DesktopPreferences;
  savingPreferences: boolean;
  preferencesError: string;
  coordinator: DesktopStorageCoordinator;
  storageRows: StorageRow[];
  storageBusy: boolean;
  user?: CurrentUser;
  isAdmin: boolean;
  savePreferences: (next: DesktopPreferences) => Promise<boolean>;
  refreshLocale: (nextLocale: SupportedLocale) => Promise<void>;
}>();

const emit = defineEmits<{
  close: [];
  "update:tab": [tab: SettingsTab];
  reloadPreferences: [];
  clearApp: [id: string];
  clearAll: [];
  rebuildStorage: [];
  reloadStorage: [];
  inspectStorage: [];
}>();

const locale = computed<SupportedLocale>(() => normalizeLocale(props.user?.preferredLocale));
const labels = computed(() => getShellLabels(locale.value));

const rawStatus = ref<KernelSystemStatusResponse>();
const statusLoading = ref(false);
const statusError = ref("");
const checkedAt = ref("");
const status = computed<AggregatedKernelStatus | undefined>(() =>
  rawStatus.value ? aggregateKernelStatus(rawStatus.value, locale.value) : undefined,
);

const tabRefs = new Map<SettingsTab, HTMLButtonElement>();
function setTabRef(id: SettingsTab, el: unknown): void {
  if (el instanceof HTMLButtonElement) tabRefs.set(id, el);
}

const navItems = computed<Array<{ id: SettingsTab; label: string; icon: typeof Palette }>>(() => [
  { id: "personalization", label: labels.value.tabs.personalization, icon: Palette },
  { id: "locale", label: labels.value.tabs.locale, icon: Globe },
  { id: "storage", label: labels.value.tabs.storage, icon: HardDrive },
  { id: "status", label: labels.value.tabs.status, icon: Activity },
  { id: "security", label: labels.value.tabs.security, icon: ShieldCheck },
  { id: "about", label: labels.value.tabs.about, icon: Info },
]);

async function loadStatus(): Promise<void> {
  if (statusLoading.value) return;
  statusLoading.value = true;
  statusError.value = "";
  try {
    rawStatus.value = await request<KernelSystemStatusResponse>("/api/system/status");
    checkedAt.value = formatDesktopDateTime(new Date());
  } catch (caught) {
    statusError.value =
      caught instanceof Error
        ? caught.message
        : locale.value === "en-US"
          ? "Failed to load system status."
          : "读取微内核运行状态失败。";
  } finally {
    statusLoading.value = false;
  }
}

watch(
  () => [props.open, props.tab] as const,
  ([open, tab]) => {
    if (!open) return;
    if ((tab === "status" || tab === "about") && !rawStatus.value && !statusLoading.value) {
      void loadStatus();
    }
  },
  { immediate: true },
);

onMounted(() => {
  if (props.open && !rawStatus.value) void loadStatus();
});

function selectTab(next: SettingsTab): void {
  emit("update:tab", next);
}

const tabHistory = useNavigationHistory<SettingsTab>({
  source: () => props.tab,
  enabled: () => props.open,
  apply: async (next) => {
    emit("update:tab", next);
    await nextTick();
  },
});

watch(
  () => props.open,
  (open) => {
    if (open) tabHistory.reset(props.tab);
  },
);

async function handleNavigation(direction: DesktopNavigationDirection): Promise<boolean> {
  if (!props.open) return false;
  return tabHistory.navigate(direction);
}

defineExpose({ handleNavigation });

function handleTabKeydown(event: KeyboardEvent): void {
  const order = navItems.value.map((item) => item.id);
  const currentIdx = order.indexOf(props.tab);
  let targetIdx = currentIdx;
  switch (event.key) {
    case "ArrowDown":
      targetIdx = (currentIdx + 1) % order.length;
      break;
    case "ArrowUp":
      targetIdx = (currentIdx - 1 + order.length) % order.length;
      break;
    case "Home":
      targetIdx = 0;
      break;
    case "End":
      targetIdx = order.length - 1;
      break;
    default:
      return;
  }
  event.preventDefault();
  const next = order[targetIdx];
  if (!next) return;
  selectTab(next);
  tabRefs.get(next)?.focus();
}
</script>

<template>
  <Teleport to="body">
    <div
      v-if="open"
      class="settings-backdrop"
      @pointerdown.self="emit('close')"
      @keydown.esc.stop="emit('close')"
    >
      <div
        class="settings-modal"
        role="dialog"
        aria-modal="true"
        :aria-label="labels.settingsTitle"
        data-testid="system-settings-modal"
        tabindex="-1"
      >
        <header class="settings-header">
          <strong>{{ labels.settingsTitle }}</strong>
          <button
            type="button"
            class="close-button"
            :aria-label="labels.closeSettings"
            data-testid="settings-close-button"
            @click="emit('close')"
          >
            <X :size="18" />
          </button>
        </header>

        <div class="settings-shell">
          <nav
            class="settings-sidebar"
            role="tablist"
            aria-orientation="vertical"
            :aria-label="labels.settingsTitle"
            @keydown="handleTabKeydown"
          >
            <button
              v-for="item in navItems"
              :key="item.id"
              :ref="(el) => setTabRef(item.id, el)"
              :id="`settings-tab-${item.id}`"
              :data-testid="`settings-tab-${item.id}`"
              type="button"
              role="tab"
              class="settings-nav-item"
              :class="{ active: tab === item.id }"
              :aria-selected="tab === item.id"
              :aria-controls="`settings-panel-${item.id}`"
              :tabindex="tab === item.id ? 0 : -1"
              @click="selectTab(item.id)"
            >
              <component :is="item.icon" :size="16" :stroke-width="1.8" aria-hidden="true" />
              <span class="nav-label">{{ item.label }}</span>
              <span
                v-if="item.id === 'status' && status"
                class="status-pill"
                :class="{ degraded: !status.ready }"
              >
                {{ status.readyCount }}/{{ status.total }}
              </span>
            </button>
          </nav>

          <main class="settings-content" :class="{ 'is-storage': tab === 'storage' }">
            <PersonalizationPane
              v-if="tab === 'personalization'"
              :value="preferences"
              :locale="locale"
              :busy="savingPreferences"
              :error="preferencesError"
              @save="(next) => void savePreferences(next)"
              @reload="emit('reloadPreferences')"
            />
            <LocaleRegionPane
              v-else-if="tab === 'locale'"
              :display-name="user?.displayName || user?.username || ''"
              :preferred-locale="locale"
              :preferences="preferences"
              :save-preferences="savePreferences"
              :refresh-locale="refreshLocale"
            />
            <AppStoragePane
              v-else-if="tab === 'storage'"
              :coordinator="coordinator"
              :rows="storageRows"
              :maintenance-busy="storageBusy"
              :locale="locale"
              @clear-app="(id) => emit('clearApp', id)"
              @clear-all="emit('clearAll')"
              @rebuild="emit('rebuildStorage')"
              @reload="emit('reloadStorage')"
              @inspect="emit('inspectStorage')"
            />
            <MistyBerryStatusPane
              v-else-if="tab === 'status'"
              :status="status"
              :loading="statusLoading"
              :checked-at="checkedAt"
              :error="statusError"
              :locale="locale"
              @refresh="loadStatus"
            />
            <MistyBerrySecurityPane
              v-else-if="tab === 'security'"
              :is-admin="isAdmin"
              :locale="locale"
            />
            <AboutDesktopPane
              v-else
              :locale="locale"
              :status="status"
              :user="user"
            />
          </main>
        </div>
      </div>
    </div>
  </Teleport>
</template>

<style scoped>
.settings-backdrop {
  position: fixed;
  inset: 0;
  z-index: 10040;
  display: grid;
  place-items: center;
  background: rgb(0 0 0 / 32%);
  backdrop-filter: blur(4px);
}
.settings-modal {
  display: flex;
  flex-direction: column;
  width: min(1040px, calc(100vw - 32px));
  height: min(680px, calc(100dvh - 72px));
  overflow: hidden;
  border-radius: 10px;
  border: 1px solid var(--border);
  background: var(--surface-elevated);
  color: var(--text);
  box-shadow: var(--shadow-elevated);
}
.settings-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 12px 16px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-muted);
}
.settings-header strong {
  color: var(--text-strong);
  font-size: 15px;
  font-weight: 600;
}
.close-button {
  display: grid;
  place-items: center;
  width: 30px;
  height: 30px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.close-button:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}
.settings-shell {
  display: grid;
  grid-template-columns: 216px minmax(0, 1fr);
  flex: 1;
  min-height: 0;
}
.settings-sidebar {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding: 12px 10px;
  border-right: 1px solid var(--border);
  background: var(--surface-muted);
  overflow-y: auto;
}
.settings-nav-item {
  display: flex;
  align-items: center;
  gap: 10px;
  width: 100%;
  min-height: 38px;
  padding: 0 12px;
  border: 0;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  font-size: 13px;
  text-align: left;
  cursor: pointer;
}
.settings-nav-item:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}
.settings-nav-item.active {
  color: var(--accent-text);
  background: var(--accent-soft);
  font-weight: 600;
}
.settings-nav-item:focus-visible {
  outline: none;
  box-shadow: 0 0 0 2px var(--focus-ring);
}
.nav-label {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.status-pill {
  padding: 1px 6px;
  border-radius: 999px;
  font-size: 11px;
  font-variant-numeric: tabular-nums;
  background: color-mix(in srgb, #107c10 15%, transparent);
  color: #107c10;
}
.status-pill.degraded {
  background: var(--danger-subtle);
  color: var(--danger);
}
.settings-content {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
  overflow-y: auto;
  padding: 20px 24px;
}
.settings-content.is-storage {
  overflow: hidden;
}
@media (max-width: 720px) {
  .settings-shell {
    grid-template-columns: 1fr;
    grid-template-rows: auto minmax(0, 1fr);
  }
  .settings-sidebar {
    flex-direction: row;
    border-right: 0;
    border-bottom: 1px solid var(--border);
    overflow-x: auto;
  }
  .settings-nav-item {
    width: auto;
    flex: none;
  }
}
</style>
