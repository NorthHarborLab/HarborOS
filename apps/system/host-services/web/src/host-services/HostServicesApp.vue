<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import {
  AppLoadingOverlay,
  AppSidebarLayout,
  EmptyState,
  useAppLoading,
  useMistyBerryDesktop,
  type AppNavItem,
  type DesktopHostServiceControlAction,
  type DesktopHostServiceDetail,
  type DesktopHostServiceItem,
  type DesktopHostServiceList,
  type DesktopHostServiceLogs,
  type DesktopHostServiceStateFilter,
  type DesktopHostServiceSummary,
  type DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import {
  Cpu,
  FileCog,
  RefreshCw,
  Search,
  ServerCog,
  Shield,
  ShieldAlert,
  ShieldCheck,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from "vue";
import {
  AUTO_REFRESH_OPTIONS,
  computeInactiveCount,
  computeSudoRemainingSeconds,
  executeWithSudoAutoElevation,
  formatBytes,
  formatCountdownMmSs,
  getControlActionMeta,
  isUserCancelledError,
  moreControlActions,
  requiresServiceActionConfirm,
  resolveTotalActiveMemoryBytes,
  type AutoRefreshIntervalSec,
} from "./helpers";
import HostServiceConfirmModal from "./HostServiceConfirmModal.vue";
import HostServiceDetailModal, { type ServiceDetailTab } from "./HostServiceDetailModal.vue";
import ServiceTablePane from "./ServiceTablePane.vue";

const { client, feedback, readyPromise } = useMistyBerryDesktop();
const bootLoading = useAppLoading({ delayMs: 100 });

const ready = ref(false);
const canRead = ref(false);
const canControlPermission = ref(false);
const actionBusy = ref(false);
const sudoBusy = ref(false);
const moreMenu = ref<HTMLElement>();
const menuRow = ref<DesktopHostServiceItem>();
let menuTrigger: HTMLElement | undefined;
const menuControls = computed(() => {
  const row = menuRow.value;
  return row && canControlRow(row) ? moreControlActions(row).map(getControlActionMeta) : [];
});
const favoriteBusyUnit = ref<string | null>(null);

const stateFilter = ref<DesktopHostServiceStateFilter>("all");
const navCollapsed = ref(false);
const searchDraft = ref("");
const appliedSearch = ref("");
const autoRefreshSec = ref<AutoRefreshIntervalSec>(0);

const tableRef = ref<InstanceType<typeof ServiceTablePane>>();

const hostAgentConnected = ref(false);
const summary = ref<DesktopHostServiceSummary>({
  total: 0,
  running: 0,
  failed: 0,
  enabled: 0,
  favorites: 0,
  totalMemoryBytes: 0,
});
const currentItems = ref<DesktopHostServiceItem[]>([]);

const sudoStatus = ref<DesktopSudoStatus>();
const nowMs = ref(Date.now());
let sudoTicker: number | undefined;
let autoRefreshTimer: number | undefined;
let stopPermissionWatch: (() => void) | undefined;

// Confirmation modal state
const confirmOpen = ref(false);
const confirmTarget = ref<DesktopHostServiceItem>();
const confirmAction = ref<DesktopHostServiceControlAction>();

// Detail modal state
const detailOpen = ref(false);
const detailTab = ref<ServiceDetailTab>("overview");
const detailTarget = ref<DesktopHostServiceItem>();
const detailData = ref<DesktopHostServiceDetail>();
const logsData = ref<DesktopHostServiceLogs>();
const detailLoading = ref(false);
const logsLoading = ref(false);
const logLines = ref(100);
const logSearch = ref("");
let lastLogNotice = "";

const sudoRemainingSeconds = computed(() =>
  computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
);
const isSudoElevated = computed(() =>
  Boolean(sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0),
);
const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));
const allowSudo = computed(() => Boolean(sudoStatus.value?.allowSudo));

const totalActiveMemoryBytes = computed(() =>
  resolveTotalActiveMemoryBytes(summary.value, currentItems.value),
);

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "all",
    label: operationMessage("filterAll"),
    icon: "lucide:layers",
    badge: summary.value.total,
  },
  {
    id: "running",
    label: operationMessage("filterRunning"),
    icon: "lucide:activity",
    badge: summary.value.running,
  },
  {
    id: "failed",
    label: operationMessage("filterFailed"),
    icon: "lucide:circle-alert",
    badge: summary.value.failed,
  },
  {
    id: "inactive",
    label: operationMessage("filterInactive"),
    icon: "lucide:circle-pause",
    badge: computeInactiveCount(summary.value),
  },
  {
    id: "enabled",
    label: operationMessage("filterEnabled"),
    icon: "lucide:rocket",
    badge: summary.value.enabled,
  },
  {
    id: "favorites",
    label: operationMessage("filterFavorites"),
    icon: "lucide:star",
    badge: summary.value.favorites,
  },
]);

const activeFilterModel = computed({
  get: () => stateFilter.value,
  set: (next: string) => {
    stateFilter.value = next as DesktopHostServiceStateFilter;
  },
});

function handleTableLoaded(res: DesktopHostServiceList): void {
  hostAgentConnected.value = res.hostAgentConnected;
  summary.value = res.summary;
  currentItems.value = res.items;
}

function handleTableLoadError(error: unknown): void {
  void feedback.notifyError(error, operationMessage("listFailed"));
}

function clearAutoRefreshTimer(): void {
  if (autoRefreshTimer !== undefined) {
    window.clearInterval(autoRefreshTimer);
    autoRefreshTimer = undefined;
  }
}

async function triggerSilentSample(): Promise<void> {
  if (!ready.value || !canRead.value) return;
  if (actionBusy.value || confirmOpen.value || menuRow.value) return;
  try {
    await tableRef.value?.query(true);
  } catch {
    // Silent background sample failure preserves existing table rows.
  }
}

function selectAutoRefreshInterval(next: AutoRefreshIntervalSec): void {
  if (autoRefreshSec.value === next) return;
  autoRefreshSec.value = next;
  clearAutoRefreshTimer();
  if (next > 0) {
    void triggerSilentSample();
    autoRefreshTimer = window.setInterval(() => {
      void triggerSilentSample();
    }, next * 1_000);
  }
}

function syncSudoTicker(): void {
  const active = Boolean(sudoStatus.value?.elevated);
  if (active && sudoTicker === undefined) {
    nowMs.value = Date.now();
    sudoTicker = window.setInterval(() => {
      nowMs.value = Date.now();
    }, 1_000);
  } else if (!active && sudoTicker !== undefined) {
    window.clearInterval(sudoTicker);
    sudoTicker = undefined;
  }
}

function applySudoStatus(next: DesktopSudoStatus): void {
  nowMs.value = Date.now();
  sudoStatus.value = next;
  if (next.hostAgentConnected !== undefined) {
    hostAgentConnected.value = next.hostAgentConnected;
  }
  syncSudoTicker();
}

async function refreshSudoStatus(): Promise<void> {
  try {
    const status = await client.sudo.status();
    applySudoStatus(status);
  } catch {
    // Non-fatal during initial load; read-only badge fallback applies.
  }
}

async function refreshPermissions(): Promise<void> {
  const [readAllowed, controlAllowed] = await Promise.all([
    client.permissions.can("host.service", "read"),
    client.permissions.can("host.service", "control"),
  ]);
  canRead.value = readAllowed;
  canControlPermission.value = controlAllowed;
}

function canControlRow(row: DesktopHostServiceItem): boolean {
  if (!canControlPermission.value) return false;
  if (sudoStatus.value) return sudoStatus.value.allowSudo && row.canControl;
  return row.canControl;
}

async function submitSearch(): Promise<void> {
  appliedSearch.value = searchDraft.value.trim();
  await tableRef.value?.reload();
}

async function clearSearch(): Promise<void> {
  searchDraft.value = "";
  if (!appliedSearch.value) return;
  appliedSearch.value = "";
  await tableRef.value?.reload();
}

async function refreshTable(): Promise<void> {
  await Promise.all([refreshSudoStatus(), tableRef.value?.query() ?? Promise.resolve()]);
}

async function handleManualElevate(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await client.sudo.requestElevation(operationMessage("elevateManualReason"));
    applySudoStatus(next);
    void feedback.tip.success(operationMessage("elevated"));
  } catch (error) {
    if (!isUserCancelledError(error)) {
      void feedback.notifyError(error, operationMessage("elevateFailed"));
    }
  } finally {
    sudoBusy.value = false;
  }
}

async function handleRevokeSudo(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await client.sudo.revoke();
    applySudoStatus(next);
    void feedback.tip.success(operationMessage("dropped"));
  } catch (error) {
    void feedback.notifyError(error, operationMessage("revokeFailed"));
  } finally {
    sudoBusy.value = false;
  }
}

async function toggleFavorite(row: DesktopHostServiceItem): Promise<void> {
  if (favoriteBusyUnit.value) return;
  favoriteBusyUnit.value = row.unitName;
  try {
    const nextFav = !row.favorite;
    await client.hostServices.setFavorite(row.unitName, nextFav);
    void feedback.tip.success(
      nextFav
        ? operationMessage("favorited", row.unitName)
        : operationMessage("unfavorited", row.unitName),
    );
    await tableRef.value?.query();
  } catch (error) {
    void feedback.notifyError(error, operationMessage("favoriteFailed"));
  } finally {
    favoriteBusyUnit.value = null;
  }
}

function requestControlAction(
  row: DesktopHostServiceItem,
  action: DesktopHostServiceControlAction,
): void {
  if (actionBusy.value) return;
  if (requiresServiceActionConfirm(action)) {
    confirmTarget.value = row;
    confirmAction.value = action;
    confirmOpen.value = true;
    return;
  }
  void executeControlAction(row, action);
}

async function confirmPendingControl(): Promise<void> {
  const row = confirmTarget.value;
  const action = confirmAction.value;
  if (!row || !action) return;
  await executeControlAction(row, action, () => {
    confirmOpen.value = false;
    confirmTarget.value = undefined;
    confirmAction.value = undefined;
  });
}

async function executeControlAction(
  row: DesktopHostServiceItem,
  action: DesktopHostServiceControlAction,
  onSuccessClose?: () => void,
): Promise<void> {
  if (actionBusy.value) return;
  const meta = getControlActionMeta(action);
  actionBusy.value = true;
  try {
    const updated = await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => isSudoElevated.value,
      requestElevation: (reason) => client.sudo.requestElevation(reason),
      onElevated: applySudoStatus,
      reason: operationMessage("actionReason", meta.label, action, row.unitName),
      operation: () => client.hostServices.control(row.unitName, action),
    });
    onSuccessClose?.();
    void feedback.tip.success(operationMessage("service", updated.unitName, meta.label));
    await tableRef.value?.query();
    if (detailOpen.value && detailTarget.value?.unitName === row.unitName) {
      detailTarget.value = updated;
      void fetchServiceDetail(row.unitName);
    }
  } catch (error) {
    if (!isUserCancelledError(error)) {
      void feedback.notifyError(error, operationMessage("actionFailed", meta.label));
    }
  } finally {
    actionBusy.value = false;
  }
}

async function handleDaemonReload(): Promise<void> {
  if (actionBusy.value || !canControlPermission.value) return;
  actionBusy.value = true;
  try {
    await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => isSudoElevated.value,
      requestElevation: (reason) => client.sudo.requestElevation(reason),
      onElevated: applySudoStatus,
      reason: operationMessage("daemonReloadReason"),
      operation: () => client.hostServices.daemonReload(),
    });
    void feedback.tip.success(operationMessage("reloaded"));
    await tableRef.value?.query();
  } catch (error) {
    if (!isUserCancelledError(error)) {
      void feedback.notifyError(error, operationMessage("daemonReloadFailed"));
    }
  } finally {
    actionBusy.value = false;
  }
}

async function fetchServiceDetail(unitName: string): Promise<void> {
  detailLoading.value = true;
  try {
    detailData.value = await client.hostServices.detail(unitName);
  } catch (error) {
    void feedback.notifyError(error, operationMessage("detailFailed"));
  } finally {
    detailLoading.value = false;
  }
}

async function fetchServiceLogs(unitName: string, lines: number, search: string): Promise<void> {
  logsLoading.value = true;
  try {
    const data = await client.hostServices.logs(unitName, {
      lines,
      search: search || undefined,
    });
    logsData.value = data;
    if (data.notice && data.notice !== lastLogNotice) {
      lastLogNotice = data.notice;
      void feedback.tip.info(data.notice);
    }
  } catch (error) {
    void feedback.notifyError(error, operationMessage("logsFailed"));
  } finally {
    logsLoading.value = false;
  }
}

async function toggleMore(event: MouseEvent, row: DesktopHostServiceItem): Promise<void> {
  const button = event.currentTarget;
  const menu = moreMenu.value;
  if (!(button instanceof HTMLElement) || !menu) return;
  if (menu.matches(":popover-open")) {
    menu.hidePopover();
    if (menuRow.value?.unitName === row.unitName) return;
  }

  menuTrigger = button;
  menuRow.value = row;
  await nextTick();
  const rect = button.getBoundingClientRect();
  menu.showPopover();
  menu.style.left = Math.max(4, rect.right - menu.offsetWidth) + "px";
  menu.style.top =
    (rect.bottom + menu.offsetHeight + 8 <= innerHeight
      ? rect.bottom + 4
      : Math.max(4, rect.top - menu.offsetHeight - 4)) + "px";
  menu.querySelector<HTMLButtonElement>("button:enabled")?.focus({ preventScroll: true });
}

function onMenuToggle(): void {
  if (!moreMenu.value?.matches(":popover-open")) {
    menuRow.value = undefined;
    menuTrigger = undefined;
  }
}

function openDetail(row: DesktopHostServiceItem, tab: ServiceDetailTab): void {
  detailTarget.value = row;
  detailTab.value = tab;
  detailData.value = undefined;
  logsData.value = undefined;
  lastLogNotice = "";
  logLines.value = 100;
  logSearch.value = "";
  detailOpen.value = true;

  void fetchServiceDetail(row.unitName);
  if (tab === "logs") {
    void fetchServiceLogs(row.unitName, 100, "");
  }
}

function onDetailTabChange(tab: ServiceDetailTab): void {
  detailTab.value = tab;
  const target = detailTarget.value;
  if (!target) return;
  if (tab === "logs" && !logsData.value && !logsLoading.value) {
    void fetchServiceLogs(target.unitName, logLines.value, logSearch.value);
  }
  if (tab !== "logs" && !detailData.value && !detailLoading.value) {
    void fetchServiceDetail(target.unitName);
  }
}

function onQueryLogs(payload: { lines: number; search: string }): void {
  const target = detailTarget.value;
  if (!target) return;
  logLines.value = payload.lines;
  logSearch.value = payload.search;
  void fetchServiceLogs(target.unitName, payload.lines, payload.search);
}

function onRefreshDetail(): void {
  const target = detailTarget.value;
  if (!target) return;
  void fetchServiceDetail(target.unitName);
}

onMounted(async () => {
  const release = bootLoading.start(operationMessage("connecting"));
  stopPermissionWatch = client.on("permissions-changed", () => {
    void refreshPermissions();
  });
  try {
    await readyPromise;
    await Promise.all([refreshPermissions(), refreshSudoStatus()]);
    ready.value = true;
  } catch (error) {
    ready.value = true;
    void feedback.notifyError(error, operationMessage("connectFailed"));
  } finally {
    release();
  }
});

onBeforeUnmount(() => {
  stopPermissionWatch?.();
  clearAutoRefreshTimer();
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
});
</script>

<template>
  <main class="host-services-app" data-testid="host-services-app">
    <template v-if="ready && canRead">
      <AppSidebarLayout
        v-model="activeFilterModel"
        v-model:collapsed="navCollapsed"
        :items="navItems"
        :content-padding="false"
        :loading="bootLoading.visible.value"
        :loading-text="operationMessage('connecting')"
        persistence-key="host-services.sidebar"
      >
        <template #sidebar-footer="{ collapsed }">
          <div
            class="hs-agent-status-row"
            :class="{ 'is-collapsed': collapsed }"
            :data-connected="hostAgentConnected"
            :title="
              hostAgentConnected
                ? operationMessage('agentConnected')
                : operationMessage('agentReadonly')
            "
          >
            <ServerCog :size="14" aria-hidden="true" />
            <span v-if="!collapsed" class="hs-truncate">
              {{
                hostAgentConnected
                  ? operationMessage("agentConnected")
                  : operationMessage("agentReadonly")
              }}
            </span>
          </div>
        </template>

        <template #toolbar>
          <form class="hs-search-form" role="search" @submit.prevent="submitSearch">
            <Search :size="14" aria-hidden="true" />
            <input
              v-model="searchDraft"
              type="search"
              :placeholder="operationMessage('searchPlaceholder')"
              :aria-label="operationMessage('searchAria')"
              data-testid="host-services-search"
            />
            <button
              v-if="searchDraft || appliedSearch"
              type="button"
              class="hs-clear-btn"
              :aria-label="operationMessage('clearSearchAria')"
              @click="clearSearch"
            >
              <X :size="14" />
            </button>
          </form>

          <div class="hs-command-right">
            <span class="hs-memory-badge hs-num" data-testid="host-services-memory-badge">
              <Cpu :size="14" />
              <span class="hs-memory-label">{{ operationMessage("activeMemoryLabel") }}</span>
              <span>{{ formatBytes(totalActiveMemoryBytes) }}</span>
            </span>

            <div v-if="isSudoElevated" class="hs-sudo-group elevated">
              <span class="hs-sudo-badge elevated hs-num">
                <ShieldCheck :size="14" />
                <span>{{ operationMessage("sudoElevatedBadge") }}</span> {{ sudoCountdownLabel }}
              </span>
              <button
                type="button"
                class="hs-sudo-revoke"
                :disabled="sudoBusy"
                @click="handleRevokeSudo"
              >
                {{ operationMessage("revokeSudoBtn") }}
              </button>
            </div>
            <button
              v-else-if="allowSudo"
              type="button"
              class="button hs-sudo-trigger"
              :disabled="sudoBusy"
              data-testid="host-services-sudo-elevate"
              @click="handleManualElevate"
            >
              <Shield :size="14" />
              <span>{{ operationMessage("elevateSudoBtn") }}</span>
            </button>
            <span v-else class="hs-sudo-badge readonly">
              <ShieldAlert :size="14" />
              <span>{{ operationMessage("readonlyBadge") }}</span>
            </span>

            <div
              class="hs-seg-group hs-refresh-tier"
              role="group"
              :aria-label="operationMessage('refreshTierAria')"
              data-testid="host-services-refresh-tier"
            >
              <button
                v-for="opt in AUTO_REFRESH_OPTIONS"
                :key="opt.value"
                type="button"
                class="hs-seg-btn hs-num"
                :class="{ active: autoRefreshSec === opt.value }"
                :aria-pressed="autoRefreshSec === opt.value"
                @click="selectAutoRefreshInterval(opt.value)"
              >
                {{ opt.label }}
              </button>
            </div>

            <button
              type="button"
              class="button"
              :disabled="actionBusy"
              data-testid="host-services-refresh"
              @click="refreshTable"
            >
              <RefreshCw :size="14" />
              <span>{{ operationMessage("refreshBtn") }}</span>
            </button>

            <button
              v-if="canControlPermission"
              type="button"
              class="button"
              :disabled="actionBusy || !allowSudo"
              :aria-label="operationMessage('daemonReloadBtn')"
              data-testid="host-services-daemon-reload"
              @click="handleDaemonReload"
            >
              <FileCog :size="14" />
              <span>{{ operationMessage("daemonReloadBtn") }}</span>
            </button>
          </div>
        </template>

        <ServiceTablePane
          ref="tableRef"
          :host-services="client.hostServices"
          :state-filter="stateFilter"
          :applied-search="appliedSearch"
          :action-busy="actionBusy"
          :confirm-open="confirmOpen"
          :menu-unit-name="menuRow?.unitName"
          :favorite-busy-unit="favoriteBusyUnit"
          :can-control-row="canControlRow"
          @loaded="handleTableLoaded"
          @load-error="handleTableLoadError"
          @toggle-favorite="toggleFavorite"
          @open-detail="openDetail"
          @request-control="requestControlAction"
          @toggle-more="toggleMore"
          @hide-menu="moreMenu?.hidePopover()"
        />
      </AppSidebarLayout>

      <div
        id="service-options"
        ref="moreMenu"
        popover="auto"
        role="group"
        :aria-label="operationMessage('moreMenuAria')"
        class="hs-service-menu"
        @toggle="onMenuToggle"
        @keydown.esc="menuTrigger?.focus({ preventScroll: true })"
        @click="moreMenu?.hidePopover()"
      >
        <template v-if="menuRow">
          <button
            v-for="control in menuControls"
            :key="control.action"
            type="button"
            :data-danger="control.danger"
            :disabled="actionBusy"
            @click="requestControlAction(menuRow, control.action)"
          >
            {{ control.label }}
          </button>
          <button type="button" @click="openDetail(menuRow, 'config')">
            {{ operationMessage("configAction") }}
          </button>
        </template>
      </div>
    </template>

    <section v-else-if="ready" class="hs-empty-state" role="status">
      <EmptyState icon="lucide:server-cog" :title="operationMessage('readDenied')" />
    </section>

    <AppLoadingOverlay
      v-if="!ready || !canRead"
      :visible="bootLoading.visible.value"
      :text="operationMessage('connecting')"
    />

    <HostServiceConfirmModal
      :open="confirmOpen"
      :service="confirmTarget"
      :action="confirmAction"
      :busy="actionBusy"
      @cancel="confirmOpen = false"
      @confirm="confirmPendingControl"
    />

    <HostServiceDetailModal
      :open="detailOpen"
      :active-tab="detailTab"
      :service="detailTarget"
      :detail="detailData"
      :logs="logsData"
      :detail-loading="detailLoading"
      :logs-loading="logsLoading"
      :log-lines="logLines"
      :log-search="logSearch"
      :feedback="feedback"
      @close="detailOpen = false"
      @update:active-tab="onDetailTabChange"
      @query-logs="onQueryLogs"
      @refresh-detail="onRefreshDetail"
    />
  </main>
</template>
