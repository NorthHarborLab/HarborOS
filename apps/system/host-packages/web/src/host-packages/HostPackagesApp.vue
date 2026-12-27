<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import {
  createDesktopClient,
  type DesktopAptSourceChange,
  type DesktopHostInstalledPackageItem,
  type DesktopHostPackageDetail,
  type DesktopHostPackageJob,
  type DesktopHostPackageJobLogLine,
  type DesktopHostPackageJobStartInput,
  type DesktopHostPackageOverview,
  type DesktopHostRepositoryPackageItem,
  type DesktopHostUpgradablePackageItem,
  type DesktopSudoStatus,
} from "@harbor/desktop-sdk";
import FeedbackToast from "@harbor/desktop-sdk/ui/FeedbackToast.vue";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import {
  AlertTriangle,
  ArrowUpCircle,
  Database,
  FileCog,
  HardDrive,
  PackageCheck,
  PackageSearch,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  RefreshCw,
  RotateCw,
  Search,
  ServerCog,
  Shield,
  ShieldAlert,
  ShieldCheck,
  Terminal,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import {
  installedPackageColumns,
  repositoryPackageColumns,
  upgradablePackageColumns,
} from "./columns";
import {
  classifyInstalledStatus,
  classifyPackageJobStatus,
  computeSudoRemainingSeconds,
  executePackageMutationWithSudo,
  formatBackendLabel,
  formatBytes,
  formatCountdownMmSs,
  formatPackageErrorMessage,
  getPackageJobActionMeta,
  isTerminalPackageJobStatus,
  isUserCancelledError,
  mergeStreamingJobLogs,
  resolveInstalledSortQuery,
  sortUpgradablePackages,
  type PackageViewTab,
} from "./helpers";
import HostPackageConfirmModal, { type PackageConfirmMode } from "./HostPackageConfirmModal.vue";
import HostPackageDetailDrawer from "./HostPackageDetailDrawer.vue";
import { loadCatalog, orderRepositoryItems, repositoryQuery, type PackageCatalog } from "./catalog";
import AptSources from "./AptSources.vue";
import PackageName from "./PackageName.vue";
import PackageSummary from "./PackageSummary.vue";
import HostPackageTerminalDrawer from "./HostPackageTerminalDrawer.vue";

const PAGE_SIZE = 50;
const JOB_POLL_INTERVAL_MS = 750;

const client = createDesktopClient();
const theme = bindModuleTheme(client);

const ready = ref(false);
const canRead = ref(false);
const canManagePermission = ref(false);
const sources = ref<InstanceType<typeof AptSources>>();
const canReadSources = ref(false);
const canManageSources = ref(false);
const showSources = computed(() => canReadSources.value && overview.value?.backend === "apt");
const sourceManagementAllowed = computed(() => canManageSources.value && canManagePermission.value);
const sourceWriteBlocked = computed(
  () =>
    jobBusy.value || !allowSudo.value || !hostAgentConnected.value || !overview.value?.available,
);
const sudoBusy = ref(false);
const overviewBusy = ref(false);
const jobStarting = ref(false);

const activeTab = ref<PackageViewTab>("installed");
const navCollapsed = ref(false);
const searchDraft = ref("");
const appliedInstalledSearch = ref("");
const appliedUpgradableSearch = ref("");
const appliedRepoSearch = ref("");

const catalog = shallowRef<PackageCatalog>(new Map());
let initialOverview: Promise<void> | undefined;
let catalogLoading: Promise<void> | undefined;
const limitedSearch = ref(false);

function packageText(name: string) {
  return catalog.value.get(name.replace(/:[a-z0-9-]+$/, ""));
}

const overview = ref<DesktopHostPackageOverview>();
const sudoStatus = ref<DesktopSudoStatus>();
const nowMs = ref(Date.now());

const upgradableTotal = ref(0);
const upgradableSecurityCount = ref(0);

// Detail drawer state
const detailOpen = ref(false);
const detailPackageName = ref<string | null>(null);
const detailData = ref<DesktopHostPackageDetail>();
const detailLoading = ref(false);

// Confirmation modal state
const confirmOpen = ref(false);
const confirmMode = ref<PackageConfirmMode>("remove");
const confirmRemoveTarget = ref<DesktopHostInstalledPackageItem>();

// Streaming package job terminal state
const activeJob = ref<DesktopHostPackageJob>();
const jobLogs = ref<DesktopHostPackageJobLogLine[]>([]);
const terminalExpanded = ref(true);
let jobCursorSeq = 0;
let jobPollTimer: number | undefined;
let jobPollFailures = 0;

let disposed = false;
let sudoTicker: number | undefined;
let stopPermissionWatch: (() => void) | undefined;

const toast = ref<{ id: number; type: "success" | "error"; message: string } | undefined>();
let toastSeq = 0;
let toastTimer: number | undefined;

function notify(message: string, kind: "success" | "error" = "success"): void {
  toast.value = { id: ++toastSeq, type: kind, message };
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => {
    toast.value = undefined;
  }, 4200);
}

const hostAgentConnected = computed(() =>
  Boolean(overview.value?.hostAgentConnected ?? sudoStatus.value?.hostAgentConnected),
);
const sudoRemainingSeconds = computed(() =>
  computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
);
const isSudoElevated = computed(() =>
  Boolean(sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0),
);
const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));
const allowSudo = computed(() =>
  sudoStatus.value ? sudoStatus.value.allowSudo : Boolean(overview.value?.canManage),
);

const isJobRunning = computed(() =>
  activeJob.value ? !isTerminalPackageJobStatus(activeJob.value.status) : false,
);
const jobBusy = computed(() => jobStarting.value || isJobRunning.value);

const effectiveUpgradableCount = computed(
  () => overview.value?.upgradableCount ?? upgradableTotal.value,
);
const effectiveSecurityCount = computed(
  () => overview.value?.securityUpgradableCount ?? upgradableSecurityCount.value,
);

const searchPlaceholder = computed(() => {
  if (activeTab.value === "installed") return "搜索已安装软件包名或简介…";
  if (activeTab.value === "upgradable") return "筛选可更新软件包…";
  return catalog.value.size ? "搜索包名或中文功能，按回车…" : "搜索软件源，按回车…";
});

const hasActiveSearch = computed(() => {
  if (searchDraft.value) return true;
  if (activeTab.value === "installed") return Boolean(appliedInstalledSearch.value);
  if (activeTab.value === "upgradable") return Boolean(appliedUpgradableSearch.value);
  return Boolean(appliedRepoSearch.value);
});

const [InstalledGrid, installedGridApi] = useVbenVxeGrid<DesktopHostInstalledPackageItem>({
  persistenceKey: "host-packages-installed-grid",
  permissionResource: "host.package",
  dataRefreshBlocked: () => jobBusy.value || confirmOpen.value,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: installedPackageColumns(),
    height: "100%",
    rowConfig: { keyField: "name", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "name", order: "asc" },
      orders: ["desc", "asc", null],
    },
    proxyConfig: {
      sort: true,
      ajax: {
        query: async ({ page, sort, sorts }) => {
          try {
            const { sortBy, sortOrder } = resolveInstalledSortQuery({ sort, sorts });
            const res = await client.hostPackages.installed({
              search: appliedInstalledSearch.value || undefined,
              sortBy,
              sortOrder,
              page: page?.currentPage ?? 1,
              pageSize: page?.pageSize ?? PAGE_SIZE,
            });
            return { result: res.items, page: { total: res.total } };
          } catch (error) {
            notify(formatPackageErrorMessage(error, "加载已安装软件包列表失败"), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

const [UpgradableGrid, upgradableGridApi] = useVbenVxeGrid<DesktopHostUpgradablePackageItem>({
  persistenceKey: "host-packages-upgradable-grid",
  dataRefreshBlocked: () => jobBusy.value || confirmOpen.value,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: upgradablePackageColumns(),
    height: "100%",
    rowConfig: { keyField: "name", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          try {
            const res = await client.hostPackages.upgradable(
              appliedUpgradableSearch.value || undefined,
            );
            upgradableTotal.value = res.total;
            upgradableSecurityCount.value = res.securityCount;
            const ordered = sortUpgradablePackages(res.items);
            return { result: ordered, page: { total: res.total } };
          } catch (error) {
            notify(formatPackageErrorMessage(error, "读取可更新软件包列表失败"), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

const [RepositoryGrid, repositoryGridApi] = useVbenVxeGrid<DesktopHostRepositoryPackageItem>({
  persistenceKey: "host-packages-repository-grid",
  dataRefreshBlocked: () => jobBusy.value || confirmOpen.value,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: repositoryPackageColumns(),
    height: "100%",
    rowConfig: { keyField: "name", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          const query = appliedRepoSearch.value.trim();
          if (!query) {
            return { result: [], page: { total: 0 } };
          }
          try {
            if (/\p{Script=Han}/u.test(query)) {
              await initialOverview;
              await catalogLoading;
            }
            const request = repositoryQuery(query, catalog.value);
            limitedSearch.value = request.limited;
            const res = await client.hostPackages.search(request.query, 100);
            return { result: orderRepositoryItems(res.items, query), page: { total: res.total } };
          } catch (error) {
            notify(formatPackageErrorMessage(error, "搜索软件源仓库失败"), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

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
  syncSudoTicker();
}

async function refreshSudoStatus(): Promise<void> {
  try {
    const status = await client.sudo.status();
    if (!disposed) applySudoStatus(status);
  } catch {
    // Fallback to overview.canManage / read-only display.
  }
}

async function refreshPermissions(): Promise<void> {
  const [readAllowed, manageAllowed, sourceRead, sourceManage] = await Promise.all([
    client.permissions.can("host.package", "read"),
    client.permissions.can("host.package", "manage"),
    client.permissions.can("host.package.source", "read"),
    client.permissions.can("host.package.source", "manage"),
  ]);
  if (disposed) return;
  canRead.value = readAllowed;
  canManagePermission.value = manageAllowed;
  canReadSources.value = sourceRead;
  canManageSources.value = sourceManage;
  if (activeTab.value === "sources" && !sourceRead) await selectTab("installed");
}

async function changeSource(input: DesktopAptSourceChange) {
  await executePackageMutationWithSudo({
    requestElevation: (reason) => client.sudo.requestElevation(reason),
    onElevated: applySudoStatus,
    reason: "修改 APT 软件源配置",
    operation: () => client.hostPackages.changeSource(input),
  });
}

async function refreshOverview(): Promise<void> {
  overviewBusy.value = true;
  try {
    const data = await client.hostPackages.overview();
    if (disposed) return;
    overview.value = data;
    if (data.backend === "apt" && !catalogLoading) {
      catalogLoading = loadCatalog()
        .then((entries) => {
          if (!disposed) catalog.value = entries;
        })
        .catch(() => {
          catalogLoading = undefined;
          if (!disposed)
            notify(operationMessage("dictionaryFailed"), "error");
        });
    }
    upgradableTotal.value = data.upgradableCount;
    upgradableSecurityCount.value = data.securityUpgradableCount;
  } catch (error) {
    if (!disposed) {
      notify(formatPackageErrorMessage(error, "读取软件包管理器概览失败"), "error");
    }
  } finally {
    overviewBusy.value = false;
  }
}

async function reloadActiveGrid(preservePage = false): Promise<void> {
  await nextTick();
  if (activeTab.value === "installed" && installedGridApi.isMounted) {
    if (preservePage) await installedGridApi.query();
    else await installedGridApi.reload();
  } else if (activeTab.value === "upgradable" && upgradableGridApi.isMounted) {
    if (preservePage) await upgradableGridApi.query();
    else await upgradableGridApi.reload();
  } else if (activeTab.value === "repository" && repositoryGridApi.isMounted) {
    if (preservePage) await repositoryGridApi.query();
    else await repositoryGridApi.reload();
  } else if (activeTab.value === "sources") {
    await sources.value?.refresh();
  }
}

async function selectTab(next: PackageViewTab): Promise<void> {
  if (activeTab.value === next) return;
  activeTab.value = next;
  if (next === "sources") return;
  if (next === "installed") searchDraft.value = appliedInstalledSearch.value;
  else if (next === "upgradable") searchDraft.value = appliedUpgradableSearch.value;
  else searchDraft.value = appliedRepoSearch.value;

  await reloadActiveGrid(false);
}

async function submitSearch(): Promise<void> {
  const trimmed = searchDraft.value.trim();
  if (activeTab.value === "installed") {
    appliedInstalledSearch.value = trimmed;
  } else if (activeTab.value === "upgradable") {
    appliedUpgradableSearch.value = trimmed;
  } else {
    appliedRepoSearch.value = trimmed;
  }
  await reloadActiveGrid(false);
}

async function clearSearch(): Promise<void> {
  searchDraft.value = "";
  if (activeTab.value === "installed") {
    if (!appliedInstalledSearch.value) return;
    appliedInstalledSearch.value = "";
  } else if (activeTab.value === "upgradable") {
    if (!appliedUpgradableSearch.value) return;
    appliedUpgradableSearch.value = "";
  } else {
    if (!appliedRepoSearch.value) return;
    appliedRepoSearch.value = "";
  }
  await reloadActiveGrid(false);
}

async function refreshAll(): Promise<void> {
  await Promise.all([refreshOverview(), refreshSudoStatus(), reloadActiveGrid(true)]);
}

async function handleManualElevate(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await client.sudo.requestElevation("管理宿主机 Linux 软件包");
    applySudoStatus(next);
    notify(operationMessage("elevated"));
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(formatPackageErrorMessage(error, "Sudo 提权失败"), "error");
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
    notify(formatPackageErrorMessage(error, "退出 Sudo 提权失败"), "error");
  } finally {
    sudoBusy.value = false;
  }
}

// Package detail drawer
async function fetchPackageDetail(name: string): Promise<void> {
  detailLoading.value = true;
  try {
    const res = await client.hostPackages.detail(name);
    if (!disposed && detailPackageName.value === name) {
      detailData.value = res;
    }
  } catch (error) {
    if (!disposed) {
      notify(formatPackageErrorMessage(error, `读取软件包 ${name} 详情失败`), "error");
    }
  } finally {
    detailLoading.value = false;
  }
}

function openDetailDrawer(name: string): void {
  detailPackageName.value = name;
  detailData.value = undefined;
  detailOpen.value = true;
  void fetchPackageDetail(name);
}

function refreshDetailDrawer(): void {
  if (detailPackageName.value) {
    void fetchPackageDetail(detailPackageName.value);
  }
}

// Secondary confirmations
function promptRemovePackage(row: DesktopHostInstalledPackageItem): void {
  if (row.protected || jobBusy.value || !canManagePermission.value) return;
  confirmMode.value = "remove";
  confirmRemoveTarget.value = row;
  confirmOpen.value = true;
}

function promptUpgradeAll(): void {
  if (jobBusy.value || !canManagePermission.value || effectiveUpgradableCount.value <= 0) return;
  confirmMode.value = "upgrade-all";
  confirmRemoveTarget.value = undefined;
  confirmOpen.value = true;
}

async function confirmPendingMutation(): Promise<void> {
  if (confirmMode.value === "remove") {
    const target = confirmRemoveTarget.value;
    if (!target) return;
    await startPackageJob({ action: "remove", packages: [target.name] }, () => {
      confirmOpen.value = false;
      confirmRemoveTarget.value = undefined;
    });
  } else {
    await startPackageJob({ action: "upgrade-all" }, () => {
      confirmOpen.value = false;
    });
  }
}

function clearJobPollTimer(): void {
  if (jobPollTimer !== undefined) {
    window.clearTimeout(jobPollTimer);
    jobPollTimer = undefined;
  }
}

async function onJobFinished(finalJob: DesktopHostPackageJob): Promise<void> {
  clearJobPollTimer();
  const meta = getPackageJobActionMeta(finalJob.action);
  if (finalJob.status === "succeeded") {
    notify(
      `${meta.label}已完成${finalJob.exitCode !== null ? ` (退出码 ${finalJob.exitCode})` : ""}`,
    );
  } else {
    notify(
      finalJob.errorMessage ||
        `${meta.label}执行失败${finalJob.exitCode !== null ? ` (退出码 ${finalJob.exitCode})` : ""}`,
      "error",
    );
  }
  await Promise.all([refreshOverview(), reloadActiveGrid(true)]);
  if (detailOpen.value && detailPackageName.value) {
    void fetchPackageDetail(detailPackageName.value);
  }
}

function scheduleNextJobPoll(jobId: string): void {
  clearJobPollTimer();
  if (disposed) return;
  jobPollTimer = window.setTimeout(() => {
    void pollPackageJob(jobId);
  }, JOB_POLL_INTERVAL_MS);
}

async function pollPackageJob(jobId: string): Promise<void> {
  if (disposed || activeJob.value?.jobId !== jobId) return;
  try {
    const snapshot = await client.hostPackages.getJob(jobId, jobCursorSeq);
    if (disposed || activeJob.value?.jobId !== jobId) return;
    jobPollFailures = 0;

    const merged = mergeStreamingJobLogs(jobLogs.value, snapshot, jobCursorSeq);
    jobLogs.value = merged.lines;
    jobCursorSeq = merged.nextCursorSeq;
    activeJob.value = snapshot;

    if (isTerminalPackageJobStatus(snapshot.status)) {
      await onJobFinished(snapshot);
    } else {
      scheduleNextJobPoll(jobId);
    }
  } catch (error) {
    if (disposed || activeJob.value?.jobId !== jobId) return;
    jobPollFailures += 1;
    if (jobPollFailures <= 3) {
      scheduleNextJobPoll(jobId);
    } else {
      clearJobPollTimer();
      notify(formatPackageErrorMessage(error, "轮询软件包作业流式输出中断"), "error");
    }
  }
}

async function startPackageJob(
  input: DesktopHostPackageJobStartInput,
  onStartedCloseModal?: () => void,
): Promise<void> {
  if (jobBusy.value || !canManagePermission.value) return;
  const meta = getPackageJobActionMeta(input.action);
  const pkgSuffix = input.packages?.length ? ` (${input.packages.join(", ")})` : "";
  jobStarting.value = true;
  try {
    const started = await executePackageMutationWithSudo({
      requestElevation: (reason) => client.sudo.requestElevation(reason),
      onElevated: applySudoStatus,
      reason: `执行软件包事务：${meta.label}${pkgSuffix}`,
      operation: () => client.hostPackages.startJob(input),
    });
    if (disposed) return;

    onStartedCloseModal?.();
    clearJobPollTimer();
    jobPollFailures = 0;
    jobCursorSeq = 0;

    const initialMerged = mergeStreamingJobLogs([], started, 0);
    jobLogs.value = initialMerged.lines;
    jobCursorSeq = initialMerged.nextCursorSeq;
    activeJob.value = started;
    terminalExpanded.value = true;

    if (isTerminalPackageJobStatus(started.status)) {
      await onJobFinished(started);
    } else {
      scheduleNextJobPoll(started.jobId);
    }
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(formatPackageErrorMessage(error, `启动「${meta.label}」失败`), "error");
    }
  } finally {
    jobStarting.value = false;
  }
}

function handleAptUpdate(): void {
  void startPackageJob({ action: "update" });
}

function handleInstallPackage(name: string): void {
  void startPackageJob({ action: "install", packages: [name] });
}

function handleUpgradeSinglePackage(name: string): void {
  void startPackageJob({ action: "upgrade", packages: [name] });
}

function closeTerminalDrawer(): void {
  if (isJobRunning.value) return;
  clearJobPollTimer();
  activeJob.value = undefined;
  jobLogs.value = [];
  jobCursorSeq = 0;
}

onMounted(async () => {
  stopPermissionWatch = client.on("permissions-changed", () => {
    void refreshPermissions();
  });
  try {
    const context = await client.ready();
    if (disposed) return;
    theme.initialize(context);
    await Promise.all([refreshPermissions(), refreshSudoStatus()]);
    if (disposed) return;
    ready.value = true;
    if (canRead.value) {
      initialOverview = refreshOverview();
      await Promise.all([initialOverview, reloadActiveGrid(false)]);
    }
  } catch (error) {
    if (!disposed) {
      notify(formatPackageErrorMessage(error, "连接桌面宿主失败"), "error");
    }
  }
});

onBeforeUnmount(() => {
  disposed = true;
  stopPermissionWatch?.();
  clearJobPollTimer();
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main class="host-packages-app" data-testid="host-packages-app">
    <FeedbackToast :notice="toast" @dismiss="toast = undefined" />

    <template v-if="ready && canRead">
      <aside
        class="hp-nav-rail"
        :class="{ collapsed: navCollapsed }"
        aria-label="Harbor Apt 功能导航"
        data-testid="host-packages-nav-rail"
      >
        <nav
          class="hp-nav-list"
          role="tablist"
          aria-orientation="vertical"
          aria-label="Harbor Apt 视图切换"
        >
          <button
            type="button"
            role="tab"
            class="hp-nav-item"
            :class="{ active: activeTab === 'installed' }"
            :aria-selected="activeTab === 'installed'"
            aria-description="已安装"
            data-testid="host-packages-tab-installed"
            @click="selectTab('installed')"
          >
            <span class="hp-nav-indicator" aria-hidden="true" />
            <PackageCheck :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed" class="hp-nav-label">已安装</span>
            <strong v-if="!navCollapsed" class="hp-pill-count hp-num">
              {{ overview?.installedCount ?? 0 }}
            </strong>
          </button>

          <button
            type="button"
            role="tab"
            class="hp-nav-item"
            :class="{ active: activeTab === 'upgradable' }"
            :data-tone="
              effectiveSecurityCount > 0
                ? 'danger'
                : effectiveUpgradableCount > 0
                  ? 'warning'
                  : undefined
            "
            :aria-selected="activeTab === 'upgradable'"
            :aria-description="
              effectiveSecurityCount > 0 ? `可更新（含安全 ${effectiveSecurityCount}）` : '可更新'
            "
            data-testid="host-packages-tab-upgradable"
            @click="selectTab('upgradable')"
          >
            <span class="hp-nav-indicator" aria-hidden="true" />
            <ArrowUpCircle :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed" class="hp-nav-label">可更新</span>
            <strong v-if="!navCollapsed" class="hp-pill-count hp-num">
              {{ effectiveUpgradableCount }}
            </strong>
          </button>
          <div v-if="!navCollapsed && effectiveSecurityCount > 0" class="hp-sec-note hp-num">
            含安全更新 {{ effectiveSecurityCount }} 项
          </div>

          <button
            type="button"
            role="tab"
            class="hp-nav-item"
            :class="{ active: activeTab === 'repository' }"
            :aria-selected="activeTab === 'repository'"
            aria-description="软件源搜索"
            data-testid="host-packages-tab-repository"
            @click="selectTab('repository')"
          >
            <span class="hp-nav-indicator" aria-hidden="true" />
            <PackageSearch :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed" class="hp-nav-label">软件源搜索</span>
          </button>

          <button
            v-if="showSources"
            type="button"
            role="tab"
            class="hp-nav-item"
            :class="{ active: activeTab === 'sources' }"
            :aria-selected="activeTab === 'sources'"
            aria-description="源管理"
            data-testid="host-packages-tab-sources"
            @click="selectTab('sources')"
          >
            <span class="hp-nav-indicator" aria-hidden="true" />
            <FileCog :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed" class="hp-nav-label">源管理</span>
          </button>
        </nav>

        <div class="hp-nav-footer">
          <div class="hp-agent-status-row" :data-connected="hostAgentConnected">
            <ServerCog :size="14" aria-hidden="true" />
            <span v-if="!navCollapsed" class="hp-truncate">
              {{ hostAgentConnected ? "HostAgent 已连接" : "开发降级只读" }}
            </span>
          </div>
          <button
            type="button"
            class="hp-rail-toggle"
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

      <div class="hp-main-stage">
        <header class="hp-command-bar">
          <button
            v-if="activeTab === 'sources' && sourceManagementAllowed"
            type="button"
            class="button primary"
            :disabled="sourceWriteBlocked"
            @click="sources?.add()"
          >
            <Plus :size="14" />
            添加软件源
          </button>
          <form
            v-if="activeTab !== 'sources'"
            class="hp-search-form"
            role="search"
            @submit.prevent="submitSearch"
          >
            <button type="submit" class="hp-clear-btn" aria-label="提交搜索">
              <Search :size="14" aria-hidden="true" />
            </button>
            <input
              v-model="searchDraft"
              type="search"
              :placeholder="searchPlaceholder"
              aria-label="搜索 Linux 软件包"
              data-testid="host-packages-search"
            />
            <button
              v-if="hasActiveSearch"
              type="button"
              class="hp-clear-btn"
              aria-label="清空搜索"
              @click="clearSearch"
            >
              <X :size="14" />
            </button>
          </form>

          <div class="hp-command-right">
            <span v-if="overview" class="hp-overview-chip hp-num">
              <HardDrive :size="14" />
              <span>
                {{ formatBackendLabel(overview.backend) }} ·
                {{ formatBytes(overview.installedSizeBytes) }}
              </span>
            </span>

            <span v-if="overview?.rebootRequired" class="hp-reboot-badge">
              <AlertTriangle :size="14" />
              <span>待重启生效</span>
            </span>

            <div v-if="isSudoElevated" class="hp-sudo-group elevated">
              <span class="hp-sudo-badge elevated hp-num">
                <ShieldCheck :size="14" />
                Sudo 已提权 ({{ sudoCountdownLabel }})
              </span>
              <button
                type="button"
                class="hp-sudo-revoke"
                :disabled="sudoBusy"
                @click="handleRevokeSudo"
              >
                退出提权
              </button>
            </div>
            <button
              v-else-if="allowSudo"
              type="button"
              class="button"
              :disabled="sudoBusy"
              data-testid="host-packages-sudo-elevate"
              @click="handleManualElevate"
            >
              <Shield :size="14" />
              Sudo 提权
            </button>
            <span v-else class="hp-sudo-badge readonly">
              <ShieldAlert :size="14" />
              只读模式
            </span>

            <button
              v-if="canManagePermission"
              type="button"
              class="button"
              :disabled="jobBusy || !allowSudo || overview?.available === false"
              aria-description="执行 apt-get update 刷新宿主机本地软件源索引缓存"
              data-testid="host-packages-apt-update"
              @click="handleAptUpdate"
            >
              <RotateCw
                :size="14"
                :class="{ 'hp-spin': jobBusy && activeJob?.action === 'update' }"
              />
              刷新软件源
            </button>

            <button
              v-if="activeTab === 'upgradable' && canManagePermission"
              type="button"
              class="button primary"
              :disabled="
                jobBusy ||
                !allowSudo ||
                effectiveUpgradableCount <= 0 ||
                overview?.available === false
              "
              data-testid="host-packages-upgrade-all"
              @click="promptUpgradeAll"
            >
              <ArrowUpCircle :size="14" />
              一键升级全部 ({{ effectiveUpgradableCount }})
            </button>

            <button
              v-if="activeJob"
              type="button"
              class="button"
              :class="{ 'hp-active-tool': terminalExpanded }"
              aria-description="切换底部流式任务终端面板"
              @click="terminalExpanded = !terminalExpanded"
            >
              <Terminal :size="14" />
              <span>{{ classifyPackageJobStatus(activeJob.status).label }}</span>
            </button>

            <button
              type="button"
              class="button"
              :disabled="overviewBusy"
              data-testid="host-packages-refresh"
              @click="refreshAll"
            >
              <RefreshCw :size="14" :class="{ 'hp-spin': overviewBusy }" />
              刷新
            </button>
          </div>
        </header>

        <div v-if="overview && !overview.available" class="hp-notice-strip warning" role="status">
          <AlertTriangle :size="14" />
          <span>
            当前宿主机未检测到受支持的包管理器后端（{{
              overview.backend || "unknown"
            }}），仅展示只读状态。
          </span>
        </div>

        <section class="hp-workspace">
          <div v-if="activeTab === 'installed'" class="hp-grid-wrap" aria-label="已安装软件包列表">
            <InstalledGrid>
              <template #name="{ row }">
                <PackageName
                  :name="row.name"
                  :text="packageText(row.name)"
                  @open="openDetailDrawer"
                >
                  <span v-if="row.protected" class="hp-mini-tag warning"> 核心保护 </span>
                </PackageName>
              </template>

              <template #version="{ row }">
                <span class="hp-mono hp-num">{{ row.version || "—" }}</span>
              </template>

              <template #size="{ row }">
                <span class="hp-num">{{ formatBytes(row.installedSizeBytes) }}</span>
              </template>

              <template #arch="{ row }">
                <span class="hp-mono hp-muted">{{ row.architecture || "—" }}</span>
              </template>

              <template #status="{ row }">
                <span class="hp-status-pill" :data-tone="classifyInstalledStatus(row.status).tone">
                  {{ classifyInstalledStatus(row.status).label }}
                </span>
              </template>

              <template #summary="{ row }">
                <PackageSummary :text="packageText(row.name)" :summary="row.summary" />
              </template>

              <template #actions="{ row }">
                <div class="table-row-actions">
                  <button
                    type="button"
                    class="table-row-action"
                    @click="openDetailDrawer(row.name)"
                  >
                    详情
                  </button>
                  <button
                    v-if="canManagePermission"
                    type="button"
                    class="table-row-action"
                    data-danger="true"
                    :disabled="row.protected || !allowSudo || jobBusy"
                    :aria-description="
                      row.protected
                        ? '核心系统生存保护包禁止卸载'
                        : !allowSudo
                          ? '当前账号无 Sudo 权限'
                          : '卸载此软件包'
                    "
                    @click="promptRemovePackage(row)"
                  >
                    {{ row.protected ? "受保护" : "卸载" }}
                  </button>
                </div>
              </template>
            </InstalledGrid>
          </div>

          <div
            v-else-if="activeTab === 'upgradable'"
            class="hp-grid-wrap"
            aria-label="可更新软件包列表"
          >
            <UpgradableGrid>
              <template #name="{ row }">
                <PackageName
                  :name="row.name"
                  :text="packageText(row.name)"
                  @open="openDetailDrawer"
                />
              </template>

              <template #security="{ row }">
                <span class="hp-status-pill" :data-tone="row.isSecurity ? 'danger' : 'info'">
                  {{ row.isSecurity ? "安全更新" : "常规更新" }}
                </span>
              </template>

              <template #currentVersion="{ row }">
                <span class="hp-mono hp-num hp-muted">{{ row.currentVersion || "—" }}</span>
              </template>

              <template #candidateVersion="{ row }">
                <span class="hp-mono hp-num hp-candidate-ver">{{
                  row.candidateVersion || "—"
                }}</span>
              </template>

              <template #arch="{ row }">
                <span class="hp-mono hp-muted">{{ row.architecture || "—" }}</span>
              </template>

              <template #repository="{ row }">
                <span class="hp-mono hp-muted">{{ row.repository || "—" }}</span>
              </template>

              <template #actions="{ row }">
                <div class="table-row-actions">
                  <button
                    v-if="canManagePermission"
                    type="button"
                    class="table-row-action"
                    :disabled="!allowSudo || jobBusy"
                    @click="handleUpgradeSinglePackage(row.name)"
                  >
                    升级
                  </button>
                  <button
                    type="button"
                    class="table-row-action"
                    @click="openDetailDrawer(row.name)"
                  >
                    详情
                  </button>
                </div>
              </template>
            </UpgradableGrid>
          </div>

          <AptSources
            v-else-if="activeTab === 'sources' && showSources"
            ref="sources"
            :load="() => client.hostPackages.sources()"
            :save="changeSource"
            :manage="sourceManagementAllowed"
            :blocked="sourceWriteBlocked"
            @notify="notify"
          />

          <div v-else class="hp-grid-wrap" aria-label="软件源仓库检索结果">
            <div v-if="!appliedRepoSearch" class="hp-repo-guide">
              <div class="hp-guide-icon">
                <Database :size="24" />
              </div>
              <h2>检索宿主机软件源索引缓存</h2>
              <p>
                输入包名（例如 <code class="hp-inline-code">nginx</code>）或功能关键词，按回车搜索。
                <span v-if="catalog.size">也可以试试“反向代理”或“文本编辑器”。</span>
                搜索结果来自宿主机的软件源。
              </p>
              <div class="hp-guide-actions">
                <button
                  v-if="canManagePermission"
                  type="button"
                  class="button primary"
                  :disabled="jobBusy || !allowSudo || overview?.available === false"
                  @click="handleAptUpdate"
                >
                  <RotateCw :size="14" />
                  刷新软件源索引 (apt update)
                </button>
              </div>
            </div>

            <div v-if="appliedRepoSearch && limitedSearch" class="hp-notice-strip" role="status">
              中文匹配较多，仅查询最相关的候选包。可输入更具体的关键词或完整包名。
            </div>
            <RepositoryGrid v-if="appliedRepoSearch">
              <template #name="{ row }">
                <PackageName
                  :name="row.name"
                  :text="packageText(row.name)"
                  @open="openDetailDrawer"
                />
              </template>

              <template #installed="{ row }">
                <span class="hp-status-pill" :data-tone="row.installed ? 'success' : 'neutral'">
                  {{ row.installed ? "已安装" : "未安装" }}
                </span>
              </template>

              <template #version="{ row }">
                <span class="hp-mono hp-num">
                  {{ row.installedVersion || row.version || "—" }}
                </span>
              </template>

              <template #summary="{ row }">
                <PackageSummary :text="packageText(row.name)" :summary="row.summary" />
              </template>

              <template #actions="{ row }">
                <div class="table-row-actions">
                  <template v-if="canManagePermission">
                    <button
                      v-if="!row.installed"
                      type="button"
                      class="table-row-action"
                      :disabled="!allowSudo || jobBusy"
                      @click="handleInstallPackage(row.name)"
                    >
                      安装
                    </button>
                    <button v-else type="button" class="table-row-action" disabled>已安装</button>
                  </template>
                  <button
                    type="button"
                    class="table-row-action"
                    @click="openDetailDrawer(row.name)"
                  >
                    详情
                  </button>
                </div>
              </template>
            </RepositoryGrid>
          </div>

          <HostPackageTerminalDrawer
            :job="activeJob"
            :logs="jobLogs"
            :expanded="terminalExpanded"
            @update:expanded="terminalExpanded = $event"
            @close="closeTerminalDrawer"
          />
        </section>
      </div>
    </template>

    <section v-else class="hp-empty-state" role="status">
      <PackageCheck :size="24" />
      <span>
        {{ ready ? "当前账号没有宿主机软件包查看权限 (host.package/read)" : "正在连接工作台…" }}
      </span>
    </section>

    <HostPackageConfirmModal
      :open="confirmOpen"
      :mode="confirmMode"
      :target="confirmRemoveTarget"
      :upgradable-count="effectiveUpgradableCount"
      :security-count="effectiveSecurityCount"
      :busy="jobStarting"
      @cancel="confirmOpen = false"
      @confirm="confirmPendingMutation"
    />

    <HostPackageDetailDrawer
      :open="detailOpen"
      :package-name="detailPackageName"
      :detail="detailData"
      :text="detailData ? packageText(detailData.name) : undefined"
      :loading="detailLoading"
      @close="detailOpen = false"
      @refresh="refreshDetailDrawer"
    />
  </main>
</template>
