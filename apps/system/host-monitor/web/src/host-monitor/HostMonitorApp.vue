<script setup lang="ts">
import {
  AppSidebarLayout,
  AppSinglePageLayout,
  EmptyState,
  useAppFeedback,
  useAppLoading,
  type AppNavItem,
  type DesktopOpenParams,
  type MonitorFrame,
} from "@mistyberry/desktop-sdk";
import { ServerCog } from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, shallowRef, watch } from "vue";
import { operationMessage } from "../operationMessages";
import { createHostMonitorModuleApi } from "./api";
import MonitorTopToolbar from "./components/MonitorTopToolbar.vue";
import PerformanceWorkspace from "./components/PerformanceWorkspace.vue";
import ProcessDetailDrawer from "./components/ProcessDetailDrawer.vue";
import ProcessesWorkspace from "./components/ProcessesWorkspace.vue";
import ProcessPriorityModal from "./components/ProcessPriorityModal.vue";
import ProcessTerminateModal from "./components/ProcessTerminateModal.vue";
import StartupWorkspace from "./components/StartupWorkspace.vue";
import UsersWorkspace from "./components/UsersWorkspace.vue";
import { TELEMETRY_LIVE_BUFFER_CAPACITY } from "./chartWindow";
import { getMonitorNavItems } from "./definitions/constants";
import type {
  HostDesktopClient,
  HostMonitorSnapshot,
  HostMonitorSnapshotQuery,
  HostProcessDetail,
  HostProcessItem,
  HostStartupItem,
  HostSudoStatus,
  MonitorViewKey,
  PerformanceTargetKind,
  RefreshRateTier,
} from "./definitions/types";
import {
  computeSudoRemainingSeconds,
  computeTotalNetworkRates,
  errorMessage,
  executeProcessActionWithAutoSudo,
  executeStartupToggleWithAutoSudo,
  formatCountdownMmSs,
  isUserCancelledError,
  resolveCpuTemperatureSensor,
  resolveProcessTargetDirectory,
} from "./helpers";
import { t } from "./i18n";
import { filterNetworks, useVirtualNetworks } from "./networks";
import {
  createTelemetryHistory,
  mergeHistoryIntoTelemetry,
  recordSnapshotTelemetry,
} from "./telemetry";

const props = defineProps<{ client: HostDesktopClient; params?: DesktopOpenParams }>();
const client = props.client;
const api = createHostMonitorModuleApi(client);
const feedback = useAppFeedback(client);
const appLoading = useAppLoading({ delayMs: 100, initialLoading: true });

const ready = ref(false);
const canRead = ref(false);
const canManagePermission = ref(false);
const navCollapsed = ref(false);
const activeView = ref<MonitorViewKey>("processes");
const requestedPerformanceTarget = ref<PerformanceTargetKind>();

const searchDraft = ref("");
const appliedSearch = ref("");
const userFilter = ref("");

const refreshRate = ref<RefreshRateTier>(2000);
const keyHoldPaused = ref(false);
const paused = ref(false);
const refreshBusy = ref(false);
const actionBusy = ref(false);
const sudoBusy = ref(false);

const latestSnapshot = shallowRef<HostMonitorSnapshot>();
const telemetry = ref(createTelemetryHistory());
const startupTotalCount = ref(0);

const sudoStatus = ref<HostSudoStatus>();
const nowMs = ref(Date.now());

const detailOpen = ref(false);
const detailSummary = ref<HostProcessItem>();
const detailData = ref<HostProcessDetail>();
const detailLoading = ref(false);
const openingDirectoryPid = ref<number | null>(null);

const terminateOpen = ref(false);
const terminateTarget = ref<HostProcessItem>();
const terminateForce = ref(false);

const priorityOpen = ref(false);
const priorityTarget = ref<HostProcessItem>();

const startupRef = ref<{ refresh: (silent?: boolean) => Promise<void> }>();

let sudoTicker: number | undefined;
let stopPermissionWatch: (() => void) | undefined;
let stopWindowOpened: (() => void) | undefined;
let stopDataLinks: (() => void) | undefined;

function notify(message: string, kind: "success" | "error" | "warning" | "info" = "success"): void {
  if (kind === "error") {
    void feedback.tip.error(message);
  } else if (kind === "warning") {
    void feedback.tip.warning(message);
  } else if (kind === "info") {
    void feedback.tip.info(message);
  } else {
    void feedback.tip.success(message);
  }
}

const sidebarItems = computed<readonly AppNavItem[]>(() => {
  const processCount = latestSnapshot.value?.totalProcesses ?? 0;
  const userCount = latestSnapshot.value?.users.length ?? 0;
  const startupCount = startupTotalCount.value;

  return getMonitorNavItems().map((item) => {
    let badge: number | undefined;
    if (item.key === "processes" && processCount > 0) badge = processCount;
    else if (item.key === "users" && userCount > 0) badge = userCount;
    else if (item.key === "startup" && startupCount > 0) badge = startupCount;

    return {
      id: item.key,
      label: item.label,
      icon: item.icon,
      badge,
      title: `${item.label} — ${item.description}`,
    };
  });
});

const agentConnected = computed(() => Boolean(latestSnapshot.value?.hostAgentConnected));
const agentStatusLabel = computed(() =>
  agentConnected.value ? t("hostAgentOnline") : t("localFallback"),
);

const holdPaused = computed(() => keyHoldPaused.value || paused.value);
const showVirtual = useVirtualNetworks(props.client);
const visibleNetworks = computed(() =>
  filterNetworks(latestSnapshot.value?.networks ?? [], showVirtual.value),
);

const modalBlocking = computed(() => terminateOpen.value || priorityOpen.value);

const sudoRemainingSeconds = computed(() =>
  computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
);

const isSudoElevated = computed(() =>
  Boolean(sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0),
);

const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));

const allowSudo = computed(() =>
  Boolean(sudoStatus.value?.allowSudo || latestSnapshot.value?.allowSudo),
);

const effectiveCanManage = computed(() =>
  Boolean(
    canManagePermission.value && (latestSnapshot.value ? latestSnapshot.value.canManage : true),
  ),
);

const totalNetRates = computed(() => computeTotalNetworkRates(visibleNetworks.value));
const cpuTemperatureCelsius = computed(
  () => resolveCpuTemperatureSensor(latestSnapshot.value?.sensors?.temperatures)?.celsius ?? null,
);

let historyGeneration = 0;
let historyInFlight = false;
let historyBackfillNeeded = false;

async function loadHistory(seconds = 70): Promise<void> {
  if (!ready.value || !canRead.value || historyInFlight) return;
  historyInFlight = true;
  historyBackfillNeeded = false;
  const gen = historyGeneration;
  try {
    const data = await api.history(seconds);
    if (gen !== historyGeneration || !canRead.value || !data.points.length) return;
    telemetry.value = mergeHistoryIntoTelemetry(
      telemetry.value,
      data,
      TELEMETRY_LIVE_BUFFER_CAPACITY,
    );
  } catch {
    // Gracefully keep live SSE curve when running against an older Shell/Kernel.
  } finally {
    historyInFlight = false;
  }
}

function onSnapshotLoaded(snapshot: HostMonitorSnapshot): void {
  if (streamStateKey.value === "connectingMonitor") streamStateKey.value = "";
  const nextAt = Date.parse(snapshot.sampledAtUtc);
  const prevAt = latestSnapshot.value ? Date.parse(latestSnapshot.value.sampledAtUtc) : 0;
  if (prevAt > 0 && nextAt < prevAt) return;
  if (latestSnapshot.value?.sampledAtUtc !== snapshot.sampledAtUtc) {
    telemetry.value = recordSnapshotTelemetry(
      telemetry.value,
      snapshot,
      TELEMETRY_LIVE_BUFFER_CAPACITY,
    );
    const gapLimit = Math.max(refreshRate.value * 2.5, 4_500);
    if (historyBackfillNeeded || (prevAt > 0 && nextAt - prevAt > gapLimit)) {
      void loadHistory(70);
    }
  }
  latestSnapshot.value = snapshot;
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

function applySudoStatus(next: HostSudoStatus): void {
  nowMs.value = Date.now();
  sudoStatus.value = next;
  syncSudoTicker();
}

async function refreshSudoStatus(): Promise<void> {
  try {
    const status = await api.sudoStatus();
    applySudoStatus(status);
  } catch {
    // Non-fatal fallback
  }
}

async function refreshPermissions(): Promise<void> {
  const [readAllowed, manageAllowed] = await Promise.all([api.canRead(), api.canManage()]);
  canRead.value = readAllowed;
  canManagePermission.value = manageAllowed;
}

const processQuery = shallowRef<HostMonitorSnapshotQuery>({
  sortBy: "cpu",
  sortOrder: "desc",
  limit: 300,
});
const selectedQuery = computed(() => processQuery.value);
const streamStateKey = ref<
  | "connectingMonitor"
  | "streamPaused"
  | "streamDisconnected"
  | "streamUnavailable"
  | "streamForbidden"
  | "streamSubscribeFailed"
  | ""
>("connectingMonitor");
const streamState = computed(() => (streamStateKey.value ? t(streamStateKey.value) : ""));

let revision = 0;
function changeQuery(value: HostMonitorSnapshotQuery) {
  if (JSON.stringify(processQuery.value) === JSON.stringify(value)) return;
  processQuery.value = value;
  if (latestSnapshot.value) {
    latestSnapshot.value = { ...latestSnapshot.value, processes: [], totalProcesses: 0 };
  }
}
function clearMonitorData() {
  historyGeneration += 1;
  historyBackfillNeeded = false;
  latestSnapshot.value = undefined;
  telemetry.value = createTelemetryHistory();
  detailOpen.value = terminateOpen.value = priorityOpen.value = false;
  detailSummary.value = terminateTarget.value = priorityTarget.value = undefined;
  detailData.value = undefined;
}
function acceptFrame(frame: MonitorFrame) {
  if (frame.kind === "status") {
    streamStateKey.value = {
      paused: "streamPaused",
      disconnected: "streamDisconnected",
      unavailable: "streamUnavailable",
      forbidden: "streamForbidden",
    }[frame.state] as typeof streamStateKey.value;
    if (frame.state === "disconnected") historyBackfillNeeded = true;
    if (frame.state === "forbidden") clearMonitorData();
    return;
  }
  if (frame.kind !== "snapshot" || actionBusy.value || modalBlocking.value) return;
  streamStateKey.value = "";
  onSnapshotLoaded(frame.sample);
}

watch(
  [ready, canRead],
  ([initialized, read]) => {
    if (initialized && read) {
      void loadHistory(70);
    }
  },
  { flush: "post" },
);
watch(
  [ready, canRead, holdPaused, refreshRate, selectedQuery],
  ([initialized, read, held, rate, query], _, cleanup) => {
    const expected = ++revision;
    if (!initialized || !read) {
      streamStateKey.value = "connectingMonitor";
      clearMonitorData();
      return;
    }
    let stop: (() => void) | undefined;
    let active = true;
    cleanup(() => {
      active = false;
      stop?.();
    });
    void client.hostMonitor
      .subscribe({ interval: held ? 0 : rate, query }, (frame) => {
        if (active && expected === revision) acceptFrame(frame);
      })
      .then((dispose) => {
        if (!active) dispose();
        else stop = dispose;
      })
      .catch(() => {
        if (active) streamStateKey.value = "streamSubscribeFailed";
      });
  },
  { flush: "post" },
);

// Subscribing starts future updates but does not guarantee an initial frame.
const initialQuery = computed(() =>
  ready.value &&
  canRead.value &&
  !latestSnapshot.value &&
  streamStateKey.value !== "streamForbidden"
    ? selectedQuery.value
    : undefined,
);
watch(
  initialQuery,
  async (query, _, cleanup) => {
    if (!query) return;
    let active = true;
    const finish = () => {
      if (active) refreshBusy.value = false;
      active = false;
    };
    cleanup(finish);
    refreshBusy.value = true;
    try {
      const sample = await api.snapshot(query);
      if (active && initialQuery.value === query) onSnapshotLoaded(sample);
    } catch (error) {
      if (active && initialQuery.value === query) {
        if (streamStateKey.value === "connectingMonitor")
          streamStateKey.value = "streamUnavailable";
        void feedback.notifyError(error, t("refreshFailed"));
      }
    } finally {
      finish();
    }
  },
  { flush: "post" },
);

function selectRefreshRate(next: RefreshRateTier) {
  refreshRate.value = next;
  paused.value = false;
}

async function refreshNow() {
  if (!ready.value || !canRead.value || refreshBusy.value) return;
  const expected = revision;
  refreshBusy.value = true;
  const releaseLoading = !latestSnapshot.value ? appLoading.start() : undefined;
  try {
    const [sample] = await Promise.all([
      api.snapshot(selectedQuery.value),
      refreshSudoStatus(),
      activeView.value === "startup" ? startupRef.value?.refresh(false) : undefined,
    ]);
    if (expected === revision && canRead.value) onSnapshotLoaded(sample);
  } catch (error) {
    void feedback.notifyError(error, t("refreshFailed"));
  } finally {
    releaseLoading?.();
    refreshBusy.value = false;
  }
}

function handleSidebarSelect(id: string) {
  activeView.value = id as MonitorViewKey;
}

function quickJumpPerformance(kind: PerformanceTargetKind) {
  requestedPerformanceTarget.value = kind;
  activeView.value = "performance";
}

async function openMetric(params?: DesktopOpenParams) {
  const kind = params?.metric;
  if (kind === "cpu" || kind === "memory" || kind === "disk" || kind === "network") {
    requestedPerformanceTarget.value = undefined;
    await nextTick();
    quickJumpPerformance(kind);
  }
}

async function addWidget() {
  try {
    if (
      (await client.widgets.list()).some((item) => item.id === "resource-monitor" && item.added)
    ) {
      notify(operationMessage("alreadyAdded"), "info");
      return;
    }
    if (await client.widgets.add("resource-monitor")) {
      notify(operationMessage("added"), "success");
    }
  } catch (error) {
    void feedback.notifyError(error, t("addWidgetFailed"));
  }
}

function submitSearch(): void {
  appliedSearch.value = searchDraft.value.trim();
  if (activeView.value === "performance" && appliedSearch.value) {
    activeView.value = "processes";
  }
}

function clearSearch(): void {
  searchDraft.value = "";
  appliedSearch.value = "";
}

function handleViewUserProcesses(username: string): void {
  userFilter.value = username;
  activeView.value = "processes";
}

async function handleManualSudo(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await api.requestElevation(t("sudoReasonManage"));
    applySudoStatus(next);
    notify(operationMessage("elevated"), "success");
  } catch (error) {
    if (!isUserCancelledError(error)) {
      void feedback.notifyError(error, t("sudoFailed"));
    }
  } finally {
    sudoBusy.value = false;
  }
}

async function handleRevokeSudo(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await api.revokeElevation();
    applySudoStatus(next);
    notify(operationMessage("dropped"), "info");
  } catch (error) {
    void feedback.notifyError(error, t("sudoRevokeFailed"));
  } finally {
    sudoBusy.value = false;
  }
}

async function loadProcessDetail(pid: number): Promise<void> {
  detailLoading.value = true;
  try {
    detailData.value = await api.processDetail(pid);
  } catch (error) {
    void feedback.notifyError(error, t("processDetailFailed", { pid }));
  } finally {
    detailLoading.value = false;
  }
}

function openProcessDetail(proc: HostProcessItem): void {
  detailSummary.value = proc;
  detailData.value = undefined;
  detailOpen.value = true;
  void loadProcessDetail(proc.pid);
}

function refreshProcessDetail(): void {
  if (!detailSummary.value) return;
  void loadProcessDetail(detailSummary.value.pid);
}

async function handleFocusProcessPorts(pid: number): Promise<void> {
  if (pid < 1) return;
  try {
    await api.openProcessPorts(pid);
  } catch (error) {
    void feedback.notifyError(error, t("openPortsFailed", { pid }));
  }
}

async function handleOpenTargetDirectory(targetDir: string): Promise<void> {
  try {
    await api.openProcessDirectory(targetDir);
  } catch (error) {
    void feedback.notifyError(error, t("openDirFailed", { dir: targetDir }));
  }
}

async function handleOpenRowProcessDirectory(proc: HostProcessItem): Promise<void> {
  if (openingDirectoryPid.value !== null) return;
  if (detailData.value && detailData.value.pid === proc.pid) {
    const cachedDir = resolveProcessTargetDirectory(detailData.value);
    if (cachedDir) {
      await handleOpenTargetDirectory(cachedDir);
      return;
    }
  }
  openingDirectoryPid.value = proc.pid;
  try {
    const fetchedDetail = await api.processDetail(proc.pid);
    const targetDir = resolveProcessTargetDirectory(fetchedDetail);
    if (!targetDir) {
      notify(operationMessage("missingDirectory", proc.name, proc.pid), "error");
      return;
    }
    await handleOpenTargetDirectory(targetDir);
  } catch (error) {
    void feedback.notifyError(error, t("readProcessPathFailed", { pid: proc.pid }));
  } finally {
    openingDirectoryPid.value = null;
  }
}

async function executeTerminate(
  proc: HostProcessItem,
  force: boolean,
  closeModal?: () => void,
): Promise<void> {
  if (actionBusy.value) return;
  if (proc.isProtected) {
    notify(operationMessage("protectedProcess", proc.name, proc.pid), "error");
    return;
  }
  actionBusy.value = true;
  try {
    const res = await executeProcessActionWithAutoSudo({
      isCurrentlyElevated: () => isSudoElevated.value,
      requestElevation: (reason) => api.requestElevation(reason),
      onElevated: applySudoStatus,
      reason: force
        ? t("sudoReasonForceKill", { name: proc.name, pid: proc.pid })
        : t("sudoReasonTerminate", { name: proc.name, pid: proc.pid }),
      operation: (useSudo) =>
        api.terminateProcess(proc.pid, {
          force,
          sudo: useSudo || undefined,
        }),
    });
    closeModal?.();
    notify(operationMessage("signal", proc.name, res.pid, res.signal), "success");
    if (detailOpen.value && detailSummary.value?.pid === proc.pid) {
      detailOpen.value = false;
    }
    await refreshNow();
  } catch (error) {
    if (!isUserCancelledError(error)) {
      void feedback.notifyError(error, t("terminateFailed", { name: proc.name }));
    }
  } finally {
    actionBusy.value = false;
  }
}

function handleGracefulTerminate(proc: HostProcessItem): void {
  terminateTarget.value = proc;
  terminateForce.value = false;
  terminateOpen.value = true;
}

function openForceTerminateModal(proc: HostProcessItem): void {
  if (proc.isProtected) {
    notify(operationMessage("protectedKill", proc.name, proc.pid), "error");
    return;
  }
  terminateTarget.value = proc;
  terminateForce.value = true;
  terminateOpen.value = true;
}

function confirmTerminateModal(): void {
  const target = terminateTarget.value;
  if (!target) return;
  void executeTerminate(target, terminateForce.value, () => {
    terminateOpen.value = false;
    terminateTarget.value = undefined;
  });
}

function openPriorityModal(proc: HostProcessItem): void {
  if (proc.isProtected) {
    notify(operationMessage("protectedPriority", proc.name, proc.pid), "error");
    return;
  }
  priorityTarget.value = proc;
  priorityOpen.value = true;
}

async function confirmPriorityModal(nice: number): Promise<void> {
  const proc = priorityTarget.value;
  if (!proc || actionBusy.value) return;
  actionBusy.value = true;
  try {
    const res = await executeProcessActionWithAutoSudo({
      isCurrentlyElevated: () => isSudoElevated.value,
      requestElevation: (reason) => api.requestElevation(reason),
      onElevated: applySudoStatus,
      reason: t("sudoReasonPriority", { name: proc.name, pid: proc.pid, nice }),
      operation: (useSudo) =>
        api.setProcessPriority(proc.pid, {
          nice,
          sudo: useSudo || undefined,
        }),
    });
    priorityOpen.value = false;
    priorityTarget.value = undefined;
    notify(operationMessage("priority", proc.name, res.pid, res.nice), "success");
    await refreshNow();
    if (detailOpen.value && detailSummary.value?.pid === proc.pid) {
      void loadProcessDetail(proc.pid);
    }
  } catch (error) {
    if (!isUserCancelledError(error)) {
      void feedback.notifyError(error, t("priorityFailed", { name: proc.name }));
    }
  } finally {
    actionBusy.value = false;
  }
}

async function handleToggleStartup(item: HostStartupItem, enabled: boolean): Promise<void> {
  if (actionBusy.value) return;
  actionBusy.value = true;
  const verb = enabled ? operationMessage("autostart") : operationMessage("disableAutostart");
  try {
    await executeStartupToggleWithAutoSudo({
      isCurrentlyElevated: () => isSudoElevated.value,
      requestElevation: (reason) => api.requestElevation(reason),
      onElevated: applySudoStatus,
      reason: t("sudoReasonStartup", { verb, unit: item.unitName }),
      operation: () => api.toggleStartup(item.unitName, { enabled }),
    });
    notify(operationMessage("service", item.unitName, verb), "success");
    await startupRef.value?.refresh(true);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      void feedback.notifyError(error, t("startupToggleFailed", { verb, unit: item.unitName }));
    }
  } finally {
    actionBusy.value = false;
  }
}

function isInteractiveInput(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false;
  const tag = target.tagName;
  return tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT" || target.isContentEditable;
}

function handleWindowKeyDown(event: KeyboardEvent): void {
  if (event.key === "Pause" || (event.key === "Control" && !isInteractiveInput(event.target))) {
    keyHoldPaused.value = true;
  }
}

function handleWindowKeyUp(event: KeyboardEvent): void {
  if (event.key === "Pause" || event.key === "Control") {
    keyHoldPaused.value = false;
  }
}

function handleWindowBlur(): void {
  keyHoldPaused.value = false;
}

function handleVisibilityChange(): void {
  if (typeof document !== "undefined" && !document.hidden && ready.value && canRead.value) {
    void loadHistory(70);
  }
}

watch(
  () => props.params,
  (nextParams) => {
    if (nextParams) void openMetric(nextParams);
  },
);

onMounted(async () => {
  window.addEventListener("keydown", handleWindowKeyDown);
  window.addEventListener("keyup", handleWindowKeyUp);
  window.addEventListener("blur", handleWindowBlur);
  if (typeof document !== "undefined") {
    document.addEventListener("visibilitychange", handleVisibilityChange);
  }

  stopPermissionWatch = client.on("permissions-changed", () => {
    void refreshPermissions();
  });

  try {
    stopWindowOpened = client.window.onOpened((nextParams) => {
      void openMetric(nextParams);
    });
    stopDataLinks = client.dataLinks.subscribe((event) => {
      if (
        event.resource === "host.monitor" &&
        activeView.value === "startup" &&
        canRead.value &&
        !actionBusy.value
      ) {
        void startupRef.value?.refresh(true);
      }
    });
    await openMetric(props.params);
    void refreshSudoStatus();
    await refreshPermissions();
    ready.value = true;
  } catch (error) {
    notify(errorMessage(error, t("connectFailed")), "error");
  } finally {
    appLoading.reset();
  }
});

onBeforeUnmount(() => {
  historyGeneration += 1;
  window.removeEventListener("keydown", handleWindowKeyDown);
  window.removeEventListener("keyup", handleWindowKeyUp);
  window.removeEventListener("blur", handleWindowBlur);
  if (typeof document !== "undefined") {
    document.removeEventListener("visibilitychange", handleVisibilityChange);
  }
  stopPermissionWatch?.();
  stopWindowOpened?.();
  stopDataLinks?.();

  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
});
</script>

<template>
  <main class="host-monitor-app" data-testid="host-monitor-app">
    <AppSidebarLayout
      v-if="!ready || canRead"
      :model-value="activeView"
      v-model:collapsed="navCollapsed"
      :items="sidebarItems"
      :aria-label="t('navAriaLabel')"
      :content-padding="false"
      :loading="appLoading.visible.value"
      :loading-text="t('connectingWorkbench')"
      persistence-key="host-monitor.sidebar"
      @update:model-value="handleSidebarSelect"
    >
      <template #toolbar>
        <MonitorTopToolbar
          :active-view="activeView"
          :cpu-percent="latestSnapshot?.cpu.utilizationPercent ?? null"
          :cpu-temperature-celsius="cpuTemperatureCelsius"
          :memory-percent="latestSnapshot?.memory.utilizationPercent ?? null"
          :net-rx-bytes-per-sec="totalNetRates.rxBytesPerSec"
          :net-tx-bytes-per-sec="totalNetRates.txBytesPerSec"
          :search-query="searchDraft"
          :refresh-rate="refreshRate"
          :paused="paused"
          :held="keyHoldPaused"
          :refresh-busy="refreshBusy"
          :sudo-busy="sudoBusy"
          :allow-sudo="allowSudo"
          :is-sudo-elevated="isSudoElevated"
          :sudo-countdown-label="sudoCountdownLabel"
          :stream-state="streamState"
          @update:search-query="searchDraft = $event"
          @submit-search="submitSearch"
          @clear-search="clearSearch"
          @select-refresh-rate="selectRefreshRate"
          @toggle-pause="paused = !paused"
          @refresh-now="refreshNow"
          @add-widget="addWidget"
          @request-sudo="handleManualSudo"
          @revoke-sudo="handleRevokeSudo"
          @quick-jump-performance="quickJumpPerformance"
        />
      </template>

      <template #sidebar-footer="{ collapsed }">
        <div
          class="hm-agent-dot-row"
          :class="{ 'is-collapsed': collapsed }"
          :data-connected="agentConnected"
          :title="agentStatusLabel"
        >
          <ServerCog :size="14" />
          <span v-if="!collapsed" class="hm-truncate">{{ agentStatusLabel }}</span>
        </div>
      </template>

      <div v-if="ready && canRead" class="hm-main-stage">
        <ProcessesWorkspace
          v-if="activeView === 'processes'"
          :snapshot="latestSnapshot"
          :search-query="appliedSearch"
          :user-filter="userFilter"
          :can-manage="effectiveCanManage"
          :action-busy="actionBusy"
          :modal-blocking="modalBlocking"
          :opening-directory-pid="openingDirectoryPid"
          @query="changeQuery"
          @notify="notify"
          @update:user-filter="userFilter = $event"
          @open-detail="openProcessDetail"
          @focus-ports="handleFocusProcessPorts($event.pid)"
          @open-directory="handleOpenRowProcessDirectory"
          @open-priority="openPriorityModal"
          @terminate-graceful="handleGracefulTerminate"
          @terminate-force="openForceTerminateModal"
        />

        <PerformanceWorkspace
          v-else-if="activeView === 'performance'"
          v-model:show-virtual="showVirtual"
          :snapshot="latestSnapshot"
          :telemetry="telemetry"
          :networks="visibleNetworks"
          :refresh-rate="refreshRate"
          :requested-target="requestedPerformanceTarget"
        />

        <UsersWorkspace
          v-else-if="activeView === 'users'"
          :snapshot="latestSnapshot"
          :search-query="appliedSearch"
          @notify="notify"
          @view-user-processes="handleViewUserProcesses"
        />

        <StartupWorkspace
          v-else
          ref="startupRef"
          :api="api"
          :search-query="appliedSearch"
          :can-manage="effectiveCanManage"
          :allow-sudo="allowSudo"
          :action-busy="actionBusy"
          @notify="notify"
          @startup-count-change="startupTotalCount = $event"
          @toggle-startup="handleToggleStartup"
        />
      </div>
    </AppSidebarLayout>

    <AppSinglePageLayout v-else>
      <EmptyState icon="lucide:shield-off" :title="t('noReadPermission')" />
    </AppSinglePageLayout>

    <ProcessDetailDrawer
      :open="detailOpen"
      :summary="detailSummary"
      :detail="detailData"
      :loading="detailLoading"
      @close="detailOpen = false"
      @refresh="refreshProcessDetail"
      @focus-ports="handleFocusProcessPorts"
      @open-directory="handleOpenTargetDirectory"
      @notify="notify"
    />

    <ProcessTerminateModal
      :open="terminateOpen"
      :process="terminateTarget"
      :force="terminateForce"
      :busy="actionBusy"
      @cancel="terminateOpen = false"
      @confirm="confirmTerminateModal"
    />

    <ProcessPriorityModal
      :open="priorityOpen"
      :process="priorityTarget"
      :busy="actionBusy"
      @cancel="priorityOpen = false"
      @confirm="confirmPriorityModal"
    />
  </main>
</template>
