<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import {
  AppLoadingOverlay,
  AppSidebarLayout,
  EmptyState,
  useAppLoading,
  useMistyBerryDesktop,
  type AppNavItem,
  type DesktopAptSourceChange,
  type DesktopHostInstalledPackageItem,
  type DesktopHostPackageDetail,
  type DesktopHostPackageJob,
  type DesktopHostPackageJobLogLine,
  type DesktopHostPackageJobStartInput,
  type DesktopHostPackageOverview,
  type DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import {
  AlertTriangle,
  ArrowUpCircle,
  HardDrive,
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
import AptSources from "./AptSources.vue";
import { loadCatalog, type PackageCatalog } from "./catalog";
import {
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
  type PackageViewTab,
} from "./helpers";
import HostPackageConfirmModal, { type PackageConfirmMode } from "./HostPackageConfirmModal.vue";
import HostPackageDetailDrawer from "./HostPackageDetailDrawer.vue";
import HostPackageTerminalDrawer from "./HostPackageTerminalDrawer.vue";
import InstalledPackagesPane from "./InstalledPackagesPane.vue";
import RepositoryPackagesPane from "./RepositoryPackagesPane.vue";
import UpgradablePackagesPane from "./UpgradablePackagesPane.vue";

const JOB_POLL_INTERVAL_MS = 750;

const { client, feedback, readyPromise } = useMistyBerryDesktop();
const bootLoading = useAppLoading({ delayMs: 100 });

const ready = ref(false);
const canRead = ref(false);
const canManagePermission = ref(false);

const installedRef = ref<InstanceType<typeof InstalledPackagesPane>>();
const upgradableRef = ref<InstanceType<typeof UpgradablePackagesPane>>();
const repositoryRef = ref<InstanceType<typeof RepositoryPackagesPane>>();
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
let lastUnavailableBackend = "";

function packageText(name: string) {
  return catalog.value.get(name.replace(/:[a-z0-9-]+$/, ""));
}

async function awaitCatalog(): Promise<void> {
  await initialOverview;
  await catalogLoading;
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

function notify(message: string, kind: "success" | "error" = "success"): void {
  if (kind === "error") {
    void feedback.tip.error(message);
  } else {
    void feedback.tip.success(message);
  }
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

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "installed",
    label: operationMessage("tabInstalled"),
    icon: "lucide:package-check",
    badge: overview.value?.installedCount ?? 0,
  },
  {
    id: "upgradable",
    label: operationMessage("tabUpgradable"),
    icon: "lucide:arrow-up-circle",
    badge: effectiveUpgradableCount.value,
    title:
      effectiveSecurityCount.value > 0
        ? operationMessage("tabUpgradableSecTitle", effectiveSecurityCount.value)
        : operationMessage("tabUpgradable"),
  },
  {
    id: "repository",
    label: operationMessage("tabRepository"),
    icon: "lucide:package-search",
  },
  {
    id: "sources",
    label: operationMessage("tabSources"),
    icon: "lucide:file-cog",
    hidden: !showSources.value,
  },
]);

const activeTabModel = computed({
  get: () => activeTab.value,
  set: (next: string) => {
    void selectTab(next as PackageViewTab);
  },
});

const searchPlaceholder = computed(() => {
  if (activeTab.value === "installed") return operationMessage("searchInstalledPlaceholder");
  if (activeTab.value === "upgradable") return operationMessage("searchUpgradablePlaceholder");
  return catalog.value.size
    ? operationMessage("searchRepoCatalogPlaceholder")
    : operationMessage("searchRepoPlaceholder");
});

const hasActiveSearch = computed(() => {
  if (searchDraft.value) return true;
  if (activeTab.value === "installed") return Boolean(appliedInstalledSearch.value);
  if (activeTab.value === "upgradable") return Boolean(appliedUpgradableSearch.value);
  return Boolean(appliedRepoSearch.value);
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
    reason: operationMessage("elevateSourceReason"),
    operation: () => client.hostPackages.changeSource(input),
  });
}

async function refreshOverview(): Promise<void> {
  overviewBusy.value = true;
  try {
    const data = await client.hostPackages.overview();
    if (disposed) return;
    overview.value = data;
    if (!data.available) {
      const backendKey = data.backend || "unknown";
      if (lastUnavailableBackend !== backendKey) {
        lastUnavailableBackend = backendKey;
        void feedback.tip.warning(operationMessage("backendUnavailable", backendKey));
      }
    } else {
      lastUnavailableBackend = "";
    }
    if (data.backend === "apt" && !catalogLoading) {
      catalogLoading = loadCatalog()
        .then((entries) => {
          if (!disposed) catalog.value = entries;
        })
        .catch(() => {
          catalogLoading = undefined;
          if (!disposed) notify(operationMessage("dictionaryFailed"), "error");
        });
    }
    upgradableTotal.value = data.upgradableCount;
    upgradableSecurityCount.value = data.securityUpgradableCount;
  } catch (error) {
    if (!disposed) {
      notify(formatPackageErrorMessage(error, operationMessage("overviewFailed")), "error");
    }
  } finally {
    overviewBusy.value = false;
  }
}

async function reloadActiveGrid(preservePage = false): Promise<void> {
  await nextTick();
  if (activeTab.value === "installed") {
    await installedRef.value?.reload(preservePage);
  } else if (activeTab.value === "upgradable") {
    await upgradableRef.value?.reload(preservePage);
  } else if (activeTab.value === "repository") {
    await repositoryRef.value?.reload(preservePage);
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
}

async function submitSearch(): Promise<void> {
  const trimmed = searchDraft.value.trim();
  if (activeTab.value === "installed") {
    appliedInstalledSearch.value = trimmed;
  } else if (activeTab.value === "upgradable") {
    appliedUpgradableSearch.value = trimmed;
  } else {
    // A non-empty search mounts the repository grid, which requests its own first page.
    const alreadyMounted = Boolean(appliedRepoSearch.value);
    appliedRepoSearch.value = trimmed;
    if (!alreadyMounted || !trimmed) return;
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
    const next = await client.sudo.requestElevation(operationMessage("elevateManualReason"));
    applySudoStatus(next);
    notify(operationMessage("elevated"));
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(formatPackageErrorMessage(error, operationMessage("elevateFailed")), "error");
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
    notify(formatPackageErrorMessage(error, operationMessage("revokeFailed")), "error");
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
      notify(formatPackageErrorMessage(error, operationMessage("detailFailed", name)), "error");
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
  const codeSuffix =
    finalJob.exitCode !== null ? operationMessage("exitCodeSuffix", finalJob.exitCode) : "";
  if (finalJob.status === "succeeded") {
    notify(operationMessage("jobSucceeded", meta.label, codeSuffix));
  } else {
    notify(finalJob.errorMessage || operationMessage("jobFailed", meta.label, codeSuffix), "error");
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
      notify(formatPackageErrorMessage(error, operationMessage("jobPollFailed")), "error");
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
      reason: operationMessage("startJobReason", meta.label, pkgSuffix),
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
      notify(
        formatPackageErrorMessage(error, operationMessage("startJobFailed", meta.label)),
        "error",
      );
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
  const release = bootLoading.start(operationMessage("connecting"));
  stopPermissionWatch = client.on("permissions-changed", () => {
    void refreshPermissions();
  });
  try {
    await readyPromise;
    if (disposed) return;
    await Promise.all([refreshPermissions(), refreshSudoStatus()]);
    if (disposed) return;
    ready.value = true;
    if (canRead.value) {
      initialOverview = refreshOverview();
      await initialOverview;
    }
  } catch (error) {
    if (!disposed) {
      ready.value = true;
      notify(formatPackageErrorMessage(error, operationMessage("connectFailed")), "error");
    }
  } finally {
    release();
  }
});

onBeforeUnmount(() => {
  disposed = true;
  stopPermissionWatch?.();
  clearJobPollTimer();
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
});
</script>

<template>
  <main class="host-packages-app" data-testid="host-packages-app">
    <template v-if="ready && canRead">
      <div class="hp-layout-shell">
        <AppSidebarLayout
          v-model="activeTabModel"
          v-model:collapsed="navCollapsed"
          :items="navItems"
          :content-padding="false"
          :loading="bootLoading.visible.value"
          :loading-text="operationMessage('connecting')"
          persistence-key="host-packages.sidebar"
        >
          <template #sidebar-footer="{ collapsed }">
            <div v-if="!collapsed && effectiveSecurityCount > 0" class="hp-sec-note hp-num">
              {{ operationMessage("secUpdatesNote", effectiveSecurityCount) }}
            </div>
            <div
              class="hp-agent-status-row"
              :class="{ 'is-collapsed': collapsed }"
              :data-connected="hostAgentConnected"
              :title="
                hostAgentConnected
                  ? operationMessage('agentConnected')
                  : operationMessage('agentReadonly')
              "
            >
              <ServerCog :size="14" aria-hidden="true" />
              <span v-if="!collapsed" class="hp-truncate">
                {{
                  hostAgentConnected
                    ? operationMessage("agentConnected")
                    : operationMessage("agentReadonly")
                }}
              </span>
            </div>
          </template>

          <template #toolbar>
            <button
              v-if="activeTab === 'sources' && sourceManagementAllowed"
              type="button"
              class="button primary"
              :disabled="sourceWriteBlocked"
              @click="sources?.add()"
            >
              <Plus :size="14" />
              {{ operationMessage("addSourceBtn") }}
            </button>
            <form
              v-if="activeTab !== 'sources'"
              class="hp-search-form"
              role="search"
              @submit.prevent="submitSearch"
            >
              <button
                type="submit"
                class="hp-clear-btn"
                :aria-label="operationMessage('submitSearchAria')"
              >
                <Search :size="14" aria-hidden="true" />
              </button>
              <input
                v-model="searchDraft"
                type="search"
                :placeholder="searchPlaceholder"
                :aria-label="operationMessage('searchAria')"
                data-testid="host-packages-search"
              />
              <button
                v-if="hasActiveSearch"
                type="button"
                class="hp-clear-btn"
                :aria-label="operationMessage('clearSearchAria')"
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
                <span>{{ operationMessage("rebootRequiredBadge") }}</span>
              </span>

              <div v-if="isSudoElevated" class="hp-sudo-group elevated">
                <span class="hp-sudo-badge elevated hp-num">
                  <ShieldCheck :size="14" />
                  {{ operationMessage("sudoElevatedBadge", sudoCountdownLabel) }}
                </span>
                <button
                  type="button"
                  class="hp-sudo-revoke"
                  :disabled="sudoBusy"
                  @click="handleRevokeSudo"
                >
                  {{ operationMessage("revokeSudoBtn") }}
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
                {{ operationMessage("elevateSudoBtn") }}
              </button>
              <span v-else class="hp-sudo-badge readonly">
                <ShieldAlert :size="14" />
                {{ operationMessage("readonlyBadge") }}
              </span>

              <button
                v-if="canManagePermission"
                type="button"
                class="button"
                :disabled="jobBusy || !allowSudo || overview?.available === false"
                data-testid="host-packages-apt-update"
                @click="handleAptUpdate"
              >
                <RotateCw
                  :size="14"
                  :class="{ 'hp-spin': jobBusy && activeJob?.action === 'update' }"
                />
                {{ operationMessage("aptUpdateBtn") }}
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
                {{ operationMessage("upgradeAllBtn", effectiveUpgradableCount) }}
              </button>

              <button
                v-if="activeJob"
                type="button"
                class="button"
                :class="{ 'hp-active-tool': terminalExpanded }"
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
                {{ operationMessage("refreshBtn") }}
              </button>
            </div>
          </template>

          <InstalledPackagesPane
            v-if="activeTab === 'installed'"
            ref="installedRef"
            :host-packages="client.hostPackages"
            :search="appliedInstalledSearch"
            :job-busy="jobBusy"
            :confirm-open="confirmOpen"
            :can-manage="canManagePermission"
            :allow-sudo="allowSudo"
            :package-text="packageText"
            @open-detail="openDetailDrawer"
            @remove-package="promptRemovePackage"
            @load-error="
              notify(
                formatPackageErrorMessage($event, operationMessage('installedLoadFailed')),
                'error',
              )
            "
          />

          <UpgradablePackagesPane
            v-else-if="activeTab === 'upgradable'"
            ref="upgradableRef"
            :host-packages="client.hostPackages"
            :search="appliedUpgradableSearch"
            :job-busy="jobBusy"
            :confirm-open="confirmOpen"
            :can-manage="canManagePermission"
            :allow-sudo="allowSudo"
            :package-text="packageText"
            @counts="
              upgradableTotal = $event.total;
              upgradableSecurityCount = $event.securityCount;
            "
            @open-detail="openDetailDrawer"
            @upgrade-package="handleUpgradeSinglePackage"
            @load-error="
              notify(
                formatPackageErrorMessage($event, operationMessage('upgradableLoadFailed')),
                'error',
              )
            "
          />

          <AptSources
            v-else-if="activeTab === 'sources' && showSources"
            ref="sources"
            :load="() => client.hostPackages.sources()"
            :save="changeSource"
            :manage="sourceManagementAllowed"
            :blocked="sourceWriteBlocked"
            @notify="notify"
          />

          <RepositoryPackagesPane
            v-else
            ref="repositoryRef"
            :host-packages="client.hostPackages"
            :search="appliedRepoSearch"
            :catalog="catalog"
            :await-catalog="awaitCatalog"
            :job-busy="jobBusy"
            :confirm-open="confirmOpen"
            :can-manage="canManagePermission"
            :allow-sudo="allowSudo"
            :backend-available="overview?.available !== false"
            :package-text="packageText"
            @open-detail="openDetailDrawer"
            @install-package="handleInstallPackage"
            @apt-update="handleAptUpdate"
            @limited-search="void feedback.tip.info(operationMessage('limitedRepoSearch'))"
            @load-error="
              notify(
                formatPackageErrorMessage($event, operationMessage('repoSearchFailed')),
                'error',
              )
            "
          />
        </AppSidebarLayout>
      </div>

      <HostPackageTerminalDrawer
        :job="activeJob"
        :logs="jobLogs"
        :expanded="terminalExpanded"
        :feedback="feedback"
        @update:expanded="terminalExpanded = $event"
        @close="closeTerminalDrawer"
      />
    </template>

    <section v-else-if="ready" class="hp-empty-state" role="status">
      <EmptyState icon="lucide:package-check" :title="operationMessage('readDenied')" />
    </section>

    <AppLoadingOverlay
      v-if="!ready || !canRead"
      :visible="bootLoading.visible.value"
      :text="operationMessage('connecting')"
    />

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
