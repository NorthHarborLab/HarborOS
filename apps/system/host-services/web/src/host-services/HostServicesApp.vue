<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import {
  createDesktopClient,
  type DesktopHostServiceControlAction,
  type DesktopHostServiceDetail,
  type DesktopHostServiceItem,
  type DesktopHostServiceLogs,
  type DesktopHostServiceStateFilter,
  type DesktopHostServiceSummary,
  type DesktopSudoStatus,
} from "@harbor/desktop-sdk";
import FeedbackToast from "@harbor/desktop-sdk/ui/FeedbackToast.vue";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import {
  Activity,
  ChevronDown,
  CircleAlert,
  CirclePause,
  Cpu,
  FileCog,
  Layers,
  PanelLeftClose,
  PanelLeftOpen,
  RefreshCw,
  Rocket,
  Search,
  ServerCog,
  Shield,
  ShieldAlert,
  ShieldCheck,
  Star,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from "vue";
import { hostServiceColumns } from "./columns";
import {
  AUTO_REFRESH_OPTIONS,
  moreControlActions,
  clampCpuBarRatio,
  classifyCpuLoadTone,
  classifyServiceRuntimeTone,
  classifyUnitFileTone,
  computeInactiveCount,
  computeSudoRemainingSeconds,
  errorMessage,
  executeWithSudoAutoElevation,
  formatBytes,
  formatCountdownMmSs,
  formatCpuPercent,
  formatServiceRuntimeLabel,
  formatUnitFileLabel,
  getControlActionMeta,
  hasValidCpuPercent,
  isUserCancelledError,
  requiresServiceActionConfirm,
  resolveServiceMemoryBytes,
  resolveServiceSortQuery,
  resolveTotalActiveMemoryBytes,
  type AutoRefreshIntervalSec,
} from "./helpers";
import HostServiceConfirmModal from "./HostServiceConfirmModal.vue";
import HostServiceDetailModal, { type ServiceDetailTab } from "./HostServiceDetailModal.vue";

const PAGE_SIZE = 50;

const client = createDesktopClient();
const theme = bindModuleTheme(client);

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

const toast = ref<{ id: number; type: "success" | "error"; message: string } | undefined>();
let toastSeq = 0;
let toastTimer: number | undefined;

function notify(message: string, kind: "success" | "error" = "success"): void {
  toast.value = { id: ++toastSeq, type: kind, message };
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => {
    toast.value = undefined;
  }, 4000);
}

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

const filterPills = computed<
  Array<{
    key: DesktopHostServiceStateFilter;
    label: string;
    count: number;
    tone?: string;
    icon: typeof Layers;
  }>
>(() => [
  { key: "all", label: "全部", count: summary.value.total, icon: Layers },
  {
    key: "running",
    label: "运行中",
    count: summary.value.running,
    tone: "success",
    icon: Activity,
  },
  {
    key: "failed",
    label: "失败",
    count: summary.value.failed,
    tone: "danger",
    icon: CircleAlert,
  },
  {
    key: "inactive",
    label: "未运行",
    count: computeInactiveCount(summary.value),
    icon: CirclePause,
  },
  { key: "enabled", label: "开机自启", count: summary.value.enabled, icon: Rocket },
  { key: "favorites", label: "常用置顶", count: summary.value.favorites, icon: Star },
]);

const [ServiceGrid, gridApi] = useVbenVxeGrid<DesktopHostServiceItem>({
  persistenceKey: "host-services-grid-v2",
  permissionResource: "host.service",
  dataRefreshBlocked: () => actionBusy.value || confirmOpen.value || !!menuRow.value,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: hostServiceColumns(),
    height: "100%",
    cellConfig: { height: 48, padding: false },
    headerCellConfig: { height: 36, padding: false },
    rowConfig: { keyField: "unitName", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "favorite", order: "desc" },
      orders: ["desc", "asc", null],
    },
    proxyConfig: {
      sort: true,
      ajax: {
        query: async ({ page, sort, sorts }) => {
          try {
            const { sortBy, sortOrder } = resolveServiceSortQuery({ sort, sorts });
            const res = await client.hostServices.list({
              state: stateFilter.value,
              search: appliedSearch.value || undefined,
              sortBy,
              sortOrder,
              page: page?.currentPage ?? 1,
              pageSize: page?.pageSize ?? PAGE_SIZE,
            });
            hostAgentConnected.value = res.hostAgentConnected;
            summary.value = res.summary;
            currentItems.value = res.items;
            return { result: res.items, page: { total: res.total } };
          } catch (error) {
            notify(errorMessage(error, "加载宿主机 systemd 服务列表失败"), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

function clearAutoRefreshTimer(): void {
  if (autoRefreshTimer !== undefined) {
    window.clearInterval(autoRefreshTimer);
    autoRefreshTimer = undefined;
  }
}

async function triggerSilentSample(): Promise<void> {
  if (!ready.value || !canRead.value || !gridApi.isMounted) return;
  if (actionBusy.value || confirmOpen.value || menuRow.value) return;
  try {
    await gridApi.query({}, { silent: true });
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

async function selectFilter(next: DesktopHostServiceStateFilter): Promise<void> {
  if (stateFilter.value === next) return;
  stateFilter.value = next;
  if (gridApi.isMounted) await gridApi.reload();
}

async function submitSearch(): Promise<void> {
  appliedSearch.value = searchDraft.value.trim();
  if (gridApi.isMounted) await gridApi.reload();
}

async function clearSearch(): Promise<void> {
  searchDraft.value = "";
  if (!appliedSearch.value) return;
  appliedSearch.value = "";
  if (gridApi.isMounted) await gridApi.reload();
}

async function refreshTable(): Promise<void> {
  await Promise.all([refreshSudoStatus(), gridApi.isMounted ? gridApi.query() : Promise.resolve()]);
}

async function handleManualElevate(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await client.sudo.requestElevation("管理宿主机 systemd 服务");
    applySudoStatus(next);
    notify(operationMessage("elevated"));
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "Sudo 提权失败"), "error");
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
    notify(operationMessage("dropped"));
  } catch (error) {
    notify(errorMessage(error, "退出 Sudo 提权失败"), "error");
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
    notify(nextFav ? `已将 ${row.unitName} 加入常用置顶` : `已取消 ${row.unitName} 常用置顶`);
    if (gridApi.isMounted) await gridApi.query();
  } catch (error) {
    notify(errorMessage(error, "更新常用服务状态失败"), "error");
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
      reason: `执行服务操作：${meta.label} (${action}) ${row.unitName}`,
      operation: () => client.hostServices.control(row.unitName, action),
    });
    onSuccessClose?.();
    notify(operationMessage("service", updated.unitName, meta.label));
    if (gridApi.isMounted) await gridApi.query();
    if (detailOpen.value && detailTarget.value?.unitName === row.unitName) {
      detailTarget.value = updated;
      void fetchServiceDetail(row.unitName);
    }
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, `服务「${meta.label}」操作失败`), "error");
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
      reason: "执行服务操作：daemon-reload 重载 systemd 守护进程",
      operation: () => client.hostServices.daemonReload(),
    });
    notify(operationMessage("reloaded"));
    if (gridApi.isMounted) await gridApi.query();
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, "重载 systemd 守护进程失败"), "error");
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
    notify(errorMessage(error, "读取服务详情与 Unit 配置失败"), "error");
  } finally {
    detailLoading.value = false;
  }
}

async function fetchServiceLogs(unitName: string, lines: number, search: string): Promise<void> {
  logsLoading.value = true;
  try {
    logsData.value = await client.hostServices.logs(unitName, {
      lines,
      search: search || undefined,
    });
  } catch (error) {
    notify(errorMessage(error, "读取 journalctl 日志失败"), "error");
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
  stopPermissionWatch = client.on("permissions-changed", () => {
    void refreshPermissions();
  });
  try {
    const context = await client.ready();
    theme.initialize(context);
    await Promise.all([refreshPermissions(), refreshSudoStatus()]);
    ready.value = true;
    if (canRead.value) {
      await nextTick();
      if (gridApi.isMounted) await gridApi.reload();
    }
  } catch (error) {
    notify(errorMessage(error, "连接桌面宿主失败"), "error");
  }
});

onBeforeUnmount(() => {
  stopPermissionWatch?.();
  clearAutoRefreshTimer();
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main class="host-services-app" data-testid="host-services-app">
    <FeedbackToast v-if="!detailOpen" :notice="toast" @dismiss="toast = undefined" />

    <template v-if="ready && canRead">
      <aside
        class="hs-nav-rail"
        :class="{ collapsed: navCollapsed }"
        aria-label="Harbor Services 状态导航"
        data-testid="host-services-nav-rail"
      >
        <nav
          class="hs-nav-list"
          role="tablist"
          aria-orientation="vertical"
          aria-label="服务状态筛选"
        >
          <button
            v-for="pill in filterPills"
            :key="pill.key"
            type="button"
            role="tab"
            class="hs-nav-item"
            :class="{ active: stateFilter === pill.key }"
            :data-tone="pill.tone"
            :aria-selected="stateFilter === pill.key"
            :aria-description="pill.label"
            @click="selectFilter(pill.key)"
          >
            <span class="hs-nav-indicator" aria-hidden="true" />
            <component :is="pill.icon" :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed" class="hs-nav-label">{{ pill.label }}</span>
            <strong v-if="!navCollapsed" class="hs-pill-count hs-num">{{ pill.count }}</strong>
          </button>
        </nav>
        <div class="hs-nav-footer">
          <div class="hs-agent-status-row" :data-connected="hostAgentConnected">
            <ServerCog :size="14" aria-hidden="true" />
            <span v-if="!navCollapsed" class="hs-truncate">
              {{ hostAgentConnected ? "HostAgent 已连接" : "开发降级只读" }}
            </span>
          </div>
          <button
            type="button"
            class="hs-rail-toggle"
            :aria-label="navCollapsed ? '展开左侧导航栏' : '收起左侧导航栏'"
            :aria-expanded="!navCollapsed"
            @click="navCollapsed = !navCollapsed"
          >
            <PanelLeftOpen v-if="navCollapsed" :size="16" aria-hidden="true" />
            <PanelLeftClose v-else :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed">收起导航</span>
          </button>
        </div>
      </aside>

      <div class="hs-main-stage">
        <header class="hs-command-bar">
          <form class="hs-search-form" role="search" @submit.prevent="submitSearch">
            <Search :size="14" aria-hidden="true" />
            <input
              v-model="searchDraft"
              type="search"
              placeholder="搜索服务…"
              aria-label="搜索 systemd 服务"
              data-testid="host-services-search"
            />
            <button
              v-if="searchDraft || appliedSearch"
              type="button"
              class="hs-clear-btn"
              aria-label="清空搜索"
              @click="clearSearch"
            >
              <X :size="14" />
            </button>
          </form>

          <div class="hs-command-right">
            <span class="hs-memory-badge hs-num" data-testid="host-services-memory-badge">
              <Cpu :size="14" />
              <span class="hs-memory-label">活跃内存</span>
              <span>{{ formatBytes(totalActiveMemoryBytes) }}</span>
            </span>

            <div v-if="isSudoElevated" class="hs-sudo-group elevated">
              <span class="hs-sudo-badge elevated hs-num">
                <ShieldCheck :size="14" />
                <span>Sudo 已提权</span> {{ sudoCountdownLabel }}
              </span>
              <button
                type="button"
                class="hs-sudo-revoke"
                :disabled="sudoBusy"
                @click="handleRevokeSudo"
              >
                退出提权
              </button>
            </div>
            <button
              v-else-if="allowSudo"
              type="button"
              class="button hs-sudo-trigger"
              :disabled="sudoBusy"
              aria-description="Sudo 提权"
              data-testid="host-services-sudo-elevate"
              @click="handleManualElevate"
            >
              <Shield :size="14" />
              <span>Sudo 提权</span>
            </button>
            <span v-else class="hs-sudo-badge readonly">
              <ShieldAlert :size="14" />
              <span>只读模式</span>
            </span>

            <div
              class="hs-seg-group hs-refresh-tier"
              role="group"
              aria-label="自动采样刷新档位"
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
              aria-description="刷新"
              data-testid="host-services-refresh"
              @click="refreshTable"
            >
              <RefreshCw :size="14" />
              <span>刷新</span>
            </button>

            <button
              v-if="canControlPermission"
              type="button"
              class="button"
              :disabled="actionBusy || !allowSudo"
              aria-label="重载守护进程"
              data-testid="host-services-daemon-reload"
              @click="handleDaemonReload"
            >
              <FileCog :size="14" />
              <span>重载守护进程</span>
            </button>
          </div>
        </header>

        <section
          class="hs-grid-wrap"
          @scroll.capture="moreMenu?.hidePopover()"
          aria-label="宿主机 systemd 服务列表"
        >
          <ServiceGrid>
            <template #favorite="{ row }">
              <button
                type="button"
                class="hs-star-btn"
                :class="{ active: row.favorite }"
                :disabled="favoriteBusyUnit === row.unitName"
                :aria-label="row.favorite ? `取消置顶 ${row.unitName}` : `置顶 ${row.unitName}`"
                @click="toggleFavorite(row)"
              >
                <Star :size="16" />
              </button>
            </template>

            <template #unit="{ row }">
              <div class="hs-unit-cell">
                <button
                  type="button"
                  class="hs-unit-link hs-mono"
                  :aria-description="row.unitName"
                  @click="openDetail(row, 'overview')"
                >
                  {{ row.unitName }}
                </button>
                <span class="hs-unit-desc">
                  {{ row.description || row.displayName || "—" }}
                </span>
              </div>
            </template>

            <template #runtime="{ row }">
              <span
                class="hs-status-pill"
                :data-tone="classifyServiceRuntimeTone(row.activeState, row.subState)"
              >
                {{ formatServiceRuntimeLabel(row.activeState, row.subState) }}
              </span>
            </template>

            <template #autostart="{ row }">
              <span class="hs-status-pill" :data-tone="classifyUnitFileTone(row.unitFileState)">
                {{ formatUnitFileLabel(row.unitFileState) }}
              </span>
            </template>

            <template #pid="{ row }">
              <span class="hs-mono hs-num" :class="{ 'hs-muted': row.mainPid <= 0 }">
                {{ row.mainPid > 0 ? row.mainPid : "—" }}
              </span>
            </template>

            <template #cpu="{ row }">
              <div v-if="hasValidCpuPercent(row.cpuUsagePercent)" class="hs-cpu-cell hs-num">
                <span class="hs-cpu-value">{{ formatCpuPercent(row.cpuUsagePercent) }}</span>
                <span class="hs-cpu-track" aria-hidden="true">
                  <span
                    class="hs-cpu-fill"
                    :data-tone="classifyCpuLoadTone(row.cpuUsagePercent)"
                    :style="{ transform: `scaleX(${clampCpuBarRatio(row.cpuUsagePercent)})` }"
                  />
                </span>
              </div>
              <span v-else class="hs-muted hs-num">—</span>
            </template>

            <template #memory="{ row }">
              <span class="hs-num" :class="{ 'hs-muted': resolveServiceMemoryBytes(row) === null }">
                {{ formatBytes(resolveServiceMemoryBytes(row)) }}
              </span>
            </template>

            <template #actions="{ row }">
              <div class="table-row-actions">
                <button
                  v-if="canControlRow(row)"
                  type="button"
                  class="table-row-action"
                  :disabled="actionBusy"
                  @click="requestControlAction(row, 'restart')"
                >
                  重启
                </button>
                <button type="button" class="table-row-action" @click="openDetail(row, 'logs')">
                  日志
                </button>
                <button
                  type="button"
                  class="table-row-action"
                  popovertarget="service-options"
                  aria-controls="service-options"
                  :aria-expanded="menuRow?.unitName === row.unitName"
                  @click.prevent.stop="toggleMore($event, row)"
                >
                  更多<ChevronDown :size="14" />
                </button>
              </div>
            </template>
          </ServiceGrid>
        </section>
      </div>
      <div
        id="service-options"
        ref="moreMenu"
        popover="auto"
        role="group"
        aria-label="更多服务操作"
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
          <button type="button" @click="openDetail(menuRow, 'config')">配置</button>
        </template>
      </div>
    </template>

    <section v-else class="hs-empty-state" role="status">
      {{ ready ? "当前账号没有宿主机服务查看权限 (host.service/read)" : "正在连接工作台…" }}
    </section>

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
      @close="detailOpen = false"
      @update:active-tab="onDetailTabChange"
      @query-logs="onQueryLogs"
      @refresh-detail="onRefreshDetail"
    >
      <FeedbackToast v-if="detailOpen" :notice="toast" @dismiss="toast = undefined" />
    </HostServiceDetailModal>
  </main>
</template>
