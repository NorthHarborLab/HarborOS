<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import type { DesktopOpenParams, MonitorFrame } from "@harbor/desktop-sdk";
import FeedbackToast from "@harbor/desktop-sdk/ui/FeedbackToast.vue";

import { computed, onBeforeUnmount, onMounted, ref, watch, shallowRef, nextTick } from "vue";
import { createHostMonitorModuleApi } from "./api";
import MonitorNavigationRail from "./components/MonitorNavigationRail.vue";
import MonitorTopToolbar from "./components/MonitorTopToolbar.vue";
import PerformanceWorkspace from "./components/PerformanceWorkspace.vue";
import ProcessDetailDrawer from "./components/ProcessDetailDrawer.vue";
import ProcessesWorkspace from "./components/ProcessesWorkspace.vue";
import ProcessPriorityModal from "./components/ProcessPriorityModal.vue";
import ProcessTerminateModal from "./components/ProcessTerminateModal.vue";
import StartupWorkspace from "./components/StartupWorkspace.vue";
import UsersWorkspace from "./components/UsersWorkspace.vue";
import type {
  HostDesktopClient,
  HostMonitorSnapshotQuery,
  HostMonitorSnapshot,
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
  resolveProcessTargetDirectory,
} from "./helpers";
import { filterNetworks, useVirtualNetworks } from "./networks";
import { createTelemetryHistory, recordSnapshotTelemetry } from "./telemetry";

const props = defineProps<{ client: HostDesktopClient; params?: DesktopOpenParams }>();
const client = props.client;
const api = createHostMonitorModuleApi(client);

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

// Right-side process detail drawer state
const detailOpen = ref(false);
const detailSummary = ref<HostProcessItem>();
const detailData = ref<HostProcessDetail>();
const detailLoading = ref(false);
const openingDirectoryPid = ref<number | null>(null);

// Terminate confirmation FormModal state
const terminateOpen = ref(false);
const terminateTarget = ref<HostProcessItem>();
const terminateForce = ref(false);

// Priority adjustment FormModal state
const priorityOpen = ref(false);
const priorityTarget = ref<HostProcessItem>();

const startupRef = ref<{ refresh: (silent?: boolean) => Promise<void> }>();

let sudoTicker: number | undefined;
let toastTimer: number | undefined;
let stopPermissionWatch: (() => void) | undefined;

const toast = ref<{ id: number; type: "success" | "error"; message: string } | undefined>();
let toastSeq = 0;

function notify(message: string, kind: "success" | "error" = "success"): void {
  toast.value = { id: ++toastSeq, type: kind, message };
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => {
    toast.value = undefined;
  }, 4000);
}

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

function onSnapshotLoaded(snapshot: HostMonitorSnapshot): void {
  if (latestSnapshot.value?.sampledAtUtc !== snapshot.sampledAtUtc)
    telemetry.value = recordSnapshotTelemetry(telemetry.value, snapshot);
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
const selectedQuery = computed(() =>
  activeView.value === "processes" ? processQuery.value : { limit: 80 },
);
const streamState = ref("正在连接监控…");
let revision = 0;
function changeQuery(value: HostMonitorSnapshotQuery) {
  if (JSON.stringify(processQuery.value) === JSON.stringify(value)) return;
  processQuery.value = value;
  if (latestSnapshot.value)
    latestSnapshot.value = { ...latestSnapshot.value, processes: [], totalProcesses: 0 };
}
function clearMonitorData() {
  latestSnapshot.value = undefined;
  telemetry.value = createTelemetryHistory();
  detailOpen.value = terminateOpen.value = priorityOpen.value = false;
  detailSummary.value = terminateTarget.value = priorityTarget.value = undefined;
  detailData.value = undefined;
}
function acceptFrame(frame: MonitorFrame) {
  if (frame.kind === "status") {
    streamState.value = {
      paused: "采样已暂停",
      disconnected: "监控连接中断，正在重连",
      unavailable: "资源监控暂不可用",
      forbidden: "没有监控访问权限",
    }[frame.state];
    if (frame.state === "forbidden") clearMonitorData();
    return;
  }
  if (frame.kind !== "snapshot" || actionBusy.value || modalBlocking.value) return;
  streamState.value = "";
  onSnapshotLoaded(frame.sample);
}
watch(
  [ready, canRead, holdPaused, refreshRate, selectedQuery],
  ([initialized, read, held, rate, query], _, cleanup) => {
    const expected = ++revision;
    if (!initialized || !read) {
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
        if (active) streamState.value = "监控订阅失败，请重新打开应用";
      });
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
  try {
    const [sample] = await Promise.all([
      api.snapshot(selectedQuery.value),
      refreshSudoStatus(),
      activeView.value === "startup" ? startupRef.value?.refresh(false) : undefined,
    ]);
    if (expected === revision && canRead.value) onSnapshotLoaded(sample);
  } catch (error) {
    notify(errorMessage(error, "手动刷新采样失败"), "error");
  } finally {
    refreshBusy.value = false;
  }
}
function selectView(view: MonitorViewKey) {
  activeView.value = view;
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
      notify(operationMessage("alreadyAdded"));
      return;
    }
    if (await client.widgets.add("resource-monitor")) notify(operationMessage("added"), "success");
  } catch (error) {
    notify(errorMessage(error, "添加小组件失败"));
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
    const next = await api.requestElevation("Harbor Resources：管理宿主机进程与开机自启服务");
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
    const next = await api.revokeElevation();
    applySudoStatus(next);
    notify(operationMessage("dropped"));
  } catch (error) {
    notify(errorMessage(error, "退出 Sudo 提权失败"), "error");
  } finally {
    sudoBusy.value = false;
  }
}

async function loadProcessDetail(pid: number): Promise<void> {
  detailLoading.value = true;
  try {
    detailData.value = await api.processDetail(pid);
  } catch (error) {
    notify(errorMessage(error, `读取进程 PID ${pid} 详情失败`), "error");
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
    notify(errorMessage(error, `唤起端口占用应用失败 (PID ${pid})`), "error");
  }
}

async function handleOpenTargetDirectory(targetDir: string): Promise<void> {
  try {
    await api.openProcessDirectory(targetDir);
  } catch (error) {
    notify(errorMessage(error, `在「本机文件」打开目录 ${targetDir} 失败`), "error");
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
    notify(errorMessage(error, `读取进程 PID ${proc.pid} 路径失败`), "error");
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
      reason: `${force ? "强制结束 (SIGKILL)" : "结束任务 (SIGTERM)"} 进程 ${proc.name} (PID ${proc.pid})`,
      operation: (useSudo) =>
        api.terminateProcess(proc.pid, {
          force,
          sudo: useSudo || undefined,
        }),
    });
    closeModal?.();
    notify(operationMessage("signal", proc.name, res.pid, res.signal));
    if (detailOpen.value && detailSummary.value?.pid === proc.pid) {
      detailOpen.value = false;
    }
    await refreshNow();
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, `终止进程 ${proc.name} 失败`), "error");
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
      reason: `调整进程 ${proc.name} (PID ${proc.pid}) Nice 优先级至 ${nice}`,
      operation: (useSudo) =>
        api.setProcessPriority(proc.pid, {
          nice,
          sudo: useSudo || undefined,
        }),
    });
    priorityOpen.value = false;
    priorityTarget.value = undefined;
    notify(operationMessage("priority", proc.name, res.pid, res.nice));
    await refreshNow();
    if (detailOpen.value && detailSummary.value?.pid === proc.pid) {
      void loadProcessDetail(proc.pid);
    }
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, `调整进程 ${proc.name} 优先级失败`), "error");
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
      reason: `Harbor Resources：${verb} systemd 服务 ${item.unitName}`,
      operation: () => api.toggleStartup(item.unitName, { enabled }),
    });
    notify(operationMessage("service", item.unitName, verb));
    await startupRef.value?.refresh(true);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, `${verb} ${item.unitName} 失败`), "error");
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

onMounted(async () => {
  window.addEventListener("keydown", handleWindowKeyDown);
  window.addEventListener("keyup", handleWindowKeyUp);
  window.addEventListener("blur", handleWindowBlur);

  stopPermissionWatch = client.on("permissions-changed", () => {
    void refreshPermissions();
  });

  try {
    client.window.onOpened(openMetric);
    client.dataLinks.subscribe((event) => {
      if (
        event.resource === "host.monitor" &&
        activeView.value === "startup" &&
        canRead.value &&
        !actionBusy.value
      )
        void startupRef.value?.refresh(true);
    });
    await openMetric(props.params);
    await Promise.all([refreshPermissions(), refreshSudoStatus()]);
    ready.value = true;
  } catch (error) {
    notify(errorMessage(error, "连接桌面宿主失败"), "error");
  }
});

onBeforeUnmount(() => {
  window.removeEventListener("keydown", handleWindowKeyDown);
  window.removeEventListener("keyup", handleWindowKeyUp);
  window.removeEventListener("blur", handleWindowBlur);
  stopPermissionWatch?.();

  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
  if (toastTimer !== undefined) window.clearTimeout(toastTimer);
});
</script>

<template>
  <main class="host-monitor-app" data-testid="host-monitor-app">
    <FeedbackToast :notice="toast" @dismiss="toast = undefined" />

    <template v-if="ready && canRead">
      <MonitorTopToolbar
        :active-view="activeView"
        :cpu-percent="latestSnapshot?.cpu.utilizationPercent ?? null"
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

      <div
        v-if="streamState"
        role="status"
        style="padding: 4px 12px; font-size: 12px; color: var(--text-muted)"
      >
        {{ streamState }}
      </div>
      <div class="hm-shell-body">
        <MonitorNavigationRail
          :active-view="activeView"
          :collapsed="navCollapsed"
          :host-agent-connected="Boolean(latestSnapshot?.hostAgentConnected)"
          :process-count="latestSnapshot?.totalProcesses ?? 0"
          :user-count="latestSnapshot?.users.length ?? 0"
          :startup-count="startupTotalCount"
          @select-view="selectView"
          @toggle-collapse="navCollapsed = !navCollapsed"
        />

        <div class="hm-main-stage">
          <ProcessesWorkspace
            v-if="activeView === 'processes'"
            :snapshot="latestSnapshot"
            @query="changeQuery"
            :search-query="appliedSearch"
            :user-filter="userFilter"
            :can-manage="effectiveCanManage"
            :action-busy="actionBusy"
            :modal-blocking="modalBlocking"
            :opening-directory-pid="openingDirectoryPid"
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
            :snapshot="latestSnapshot"
            :telemetry="telemetry"
            :networks="visibleNetworks"
            v-model:show-virtual="showVirtual"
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
      </div>
    </template>

    <section v-else class="hm-empty-state" role="status">
      {{ ready ? "当前账号没有 Harbor Resources 查看权限 (host.monitor/read)" : "正在连接工作台…" }}
    </section>

    <ProcessDetailDrawer
      :open="detailOpen"
      :summary="detailSummary"
      :detail="detailData"
      :loading="detailLoading"
      @close="detailOpen = false"
      @refresh="refreshProcessDetail"
      @focus-ports="handleFocusProcessPorts"
      @open-directory="handleOpenTargetDirectory"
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
