<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import {
  AppLoadingOverlay,
  AppSidebarLayout,
  EmptyState,
  useAppLoading,
  useMistyBerryDesktop,
  type AppNavItem,
  type DesktopMatchedIntentHandler,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import { ServerCog } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { createHostPortsModuleApi } from "./api";
import PortPreviewWorkspace from "./components/PortPreviewWorkspace.vue";
import PortsGridWorkspace from "./components/PortsGridWorkspace.vue";
import PortsMetricsStrip from "./components/PortsMetricsStrip.vue";
import PortsTopToolbar from "./components/PortsTopToolbar.vue";
import PortTerminateModal from "./components/PortTerminateModal.vue";
import type {
  AutoRefreshIntervalSec,
  DesktopHostPortExposureFilter,
  DesktopHostPortItem,
  DesktopHostPortProtocol,
  DesktopHostPortProtocolFilter,
  DesktopHostPortsList,
  DesktopHostPortsSummary,
  DesktopSudoStatus,
  PortFilterState,
  PreviewSessionState,
  PreviewViewportPreset,
} from "./definitions/types";
import {
  computeSudoRemainingSeconds,
  errorMessage,
  executeTerminateWithAutoSudo,
  formatCountdownMmSs,
  hasActivePortFilters,
  isUserCancelledError,
  parseQuickPortInput,
  resolveIncomingHostPortsIntent,
  validateAndNormalizePreviewPath,
} from "./helpers";

const { client, feedback, readyPromise } = useMistyBerryDesktop({
  onWindowOpened: (params) => {
    void applyIncomingParams(params);
  },
});
const bootLoading = useAppLoading({ delayMs: 100 });
const api = createHostPortsModuleApi(client);

const ready = ref(false);
const canRead = ref(false);
const canPreviewPermission = ref(false);
const canManagePermission = ref(false);
const navCollapsed = ref(false);

const previewDrawerOpen = ref(false);
const viewportPreset = ref<PreviewViewportPreset>("responsive");
const autoRefreshSec = ref<AutoRefreshIntervalSec>(0);

const searchDraft = ref("");
const quickPortDraft = ref("");
const focusedPort = ref<number | null>(null);

const filter = reactive<PortFilterState>({
  search: "",
  protocol: "all",
  exposure: "all",
  pid: null,
});

const hostAgentConnected = ref(false);
const serverCanPreview = ref(true);
const serverCanManage = ref(true);
const serverAllowSudo = ref(false);
const previewOrigin = ref("");
const debugHttpHandlers = ref<DesktopMatchedIntentHandler[]>([]);
const canRevealDir = ref(false);
const canProxyPort = ref(false);
const canPrefillFirewall = ref(false);

async function refreshRegisteredIntents(): Promise<void> {
  try {
    const [debugList, revealList, proxyList, firewallList] = await Promise.all([
      client.intents.list("debug-http-endpoint"),
      client.intents.list("reveal-path"),
      client.intents.list("open-proxy-port"),
      client.intents.list("prefill-firewall-port"),
    ]);
    debugHttpHandlers.value = debugList;
    canRevealDir.value = revealList.length > 0;
    canProxyPort.value = proxyList.length > 0;
    canPrefillFirewall.value = firewallList.length > 0;
  } catch {
    debugHttpHandlers.value = [];
    canRevealDir.value = false;
    canProxyPort.value = false;
    canPrefillFirewall.value = false;
  }
}

const summary = ref<DesktopHostPortsSummary>({
  total: 0,
  tcpCount: 0,
  udpCount: 0,
  publicCount: 0,
  loopbackCount: 0,
});
const currentItems = ref<DesktopHostPortItem[]>([]);

const previewSession = ref<PreviewSessionState | null>(null);

const refreshBusy = ref(false);
const previewBusy = ref(false);
const terminateBusy = ref(false);
const sudoBusy = ref(false);

const terminateModalOpen = ref(false);
const terminateTarget = ref<DesktopHostPortItem | null>(null);

const sudoStatus = ref<DesktopSudoStatus>();
const nowMs = ref(Date.now());

const gridRef = ref<{
  refresh: (silent?: boolean) => Promise<void>;
  reload: () => Promise<void>;
}>();

let autoRefreshTimer: number | undefined;
let sudoTicker: number | undefined;
let stopPermissionWatch: (() => void) | undefined;

function notify(message: string, kind: "success" | "error" = "success"): void {
  if (kind === "error") {
    void feedback.tip.error(message);
  } else {
    void feedback.tip.success(message);
  }
}

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "all",
    label: operationMessage("navAllPorts"),
    icon: "lucide:network",
    badge: summary.value.total,
  },
  {
    id: "public",
    label: operationMessage("navPublicPorts"),
    icon: "lucide:globe",
    badge: summary.value.publicCount,
  },
  {
    id: "loopback",
    label: operationMessage("navLoopbackPorts"),
    icon: "lucide:lock",
    badge: summary.value.loopbackCount,
  },
  {
    id: "tcp",
    label: operationMessage("navTcpPorts"),
    icon: "lucide:cable",
    badge: summary.value.tcpCount,
  },
  {
    id: "udp",
    label: operationMessage("navUdpPorts"),
    icon: "lucide:radio",
    badge: summary.value.udpCount,
  },
]);

const activeNavView = computed(() => {
  if (filter.exposure === "public" && filter.protocol === "all") return "public";
  if (filter.exposure === "loopback" && filter.protocol === "all") return "loopback";
  if (filter.exposure === "all" && filter.protocol === "tcp") return "tcp";
  if (filter.exposure === "all" && filter.protocol === "udp") return "udp";
  return "all";
});

function selectNavView(viewId: string): void {
  if (viewId === "public") {
    filter.exposure = "public";
    filter.protocol = "all";
  } else if (viewId === "loopback") {
    filter.exposure = "loopback";
    filter.protocol = "all";
  } else if (viewId === "tcp") {
    filter.exposure = "all";
    filter.protocol = "tcp";
  } else if (viewId === "udp") {
    filter.exposure = "all";
    filter.protocol = "udp";
  } else {
    filter.exposure = "all";
    filter.protocol = "all";
  }
}

const effectiveCanPreview = computed(() => canPreviewPermission.value && serverCanPreview.value);
const effectiveCanManage = computed(() => canManagePermission.value && serverCanManage.value);
const allowSudo = computed(() => Boolean(sudoStatus.value?.allowSudo || serverAllowSudo.value));

const sudoRemainingSeconds = computed(() =>
  computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
);
const isSudoElevated = computed(() =>
  Boolean(sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0),
);
const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));
const hasFilters = computed(() => hasActivePortFilters(filter));

const previewablePorts = computed(() =>
  currentItems.value.filter((item) => item.canPreviewPort && item.protocol === "tcp"),
);

function closePreviewDrawer(): void {
  previewDrawerOpen.value = false;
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
    const next = await api.sudoStatus();
    applySudoStatus(next);
  } catch {
    // Fallback to list response sudo metadata
  }
}

async function refreshPermissions(): Promise<void> {
  const [readOk, previewOk, manageOk] = await Promise.all([
    api.canRead(),
    api.canPreview(),
    api.canManage(),
  ]);
  canRead.value = readOk;
  canPreviewPermission.value = previewOk;
  canManagePermission.value = manageOk;
}

function handleListLoaded(payload: DesktopHostPortsList): void {
  hostAgentConnected.value = payload.hostAgentConnected;
  serverCanPreview.value = payload.canPreview;
  serverCanManage.value = payload.canManage;
  serverAllowSudo.value = payload.allowSudo;
  if (payload.previewOrigin) {
    previewOrigin.value = payload.previewOrigin;
  }
  summary.value = payload.summary;
  currentItems.value = payload.items;
}

function clearAutoRefreshTimer(): void {
  if (autoRefreshTimer !== undefined) {
    window.clearInterval(autoRefreshTimer);
    autoRefreshTimer = undefined;
  }
}

async function runSilentTick(): Promise<void> {
  if (!ready.value || !canRead.value) return;
  if (
    refreshBusy.value ||
    terminateBusy.value ||
    terminateModalOpen.value ||
    previewDrawerOpen.value
  ) {
    return;
  }
  await gridRef.value?.refresh(true);
}

function setAutoRefreshInterval(next: AutoRefreshIntervalSec): void {
  if (autoRefreshSec.value === next) return;
  autoRefreshSec.value = next;
  clearAutoRefreshTimer();
  if (next > 0) {
    autoRefreshTimer = window.setInterval(() => {
      void runSilentTick();
    }, next * 1_000);
  }
}

async function refreshNow(): Promise<void> {
  if (!ready.value || !canRead.value || refreshBusy.value) return;
  refreshBusy.value = true;
  try {
    await refreshSudoStatus();
    await gridRef.value?.refresh(false);
  } catch (error) {
    notify(errorMessage(error, operationMessage("refreshFailed")), "error");
  } finally {
    refreshBusy.value = false;
  }
}

function submitSearch(): void {
  focusedPort.value = null;
  filter.search = searchDraft.value.trim();
}

function clearSearch(): void {
  searchDraft.value = "";
  focusedPort.value = null;
  filter.search = "";
}

function setProtocolFilter(next: DesktopHostPortProtocolFilter): void {
  filter.protocol = next;
}

function setExposureFilter(next: DesktopHostPortExposureFilter): void {
  filter.exposure = next;
}

function filterByPid(pid: number): void {
  filter.pid = pid;
}

function clearPidFilter(): void {
  filter.pid = null;
}

function resetAllFilters(): void {
  searchDraft.value = "";
  focusedPort.value = null;
  filter.search = "";
  filter.protocol = "all";
  filter.exposure = "all";
  filter.pid = null;
}

async function issueAndLoadPreview(port: number, rawPath = "/"): Promise<void> {
  if (!canPreviewPermission.value) {
    notify(operationMessage("previewDenied"), "error");
    return;
  }
  const pathCheck = validateAndNormalizePreviewPath(rawPath);
  if (!pathCheck.ok) {
    notify(pathCheck.reason, "error");
    return;
  }
  if (previewBusy.value) return;

  previewBusy.value = true;
  try {
    const ticket = await api.createPreviewTicket(port, { path: pathCheck.path });
    if (ticket.previewOrigin) {
      previewOrigin.value = ticket.previewOrigin;
    }
    previewSession.value = {
      port: ticket.port,
      targetPath: ticket.targetPath,
      bootstrapUrl: ticket.bootstrapUrl,
      previewOrigin: ticket.previewOrigin,
      expiresAt: ticket.expiresAt,
      issuedAtMs: Date.now(),
    };
    focusedPort.value = ticket.port;
    previewDrawerOpen.value = true;
  } catch (error) {
    notify(errorMessage(error, operationMessage("issueTicketFailed", port)), "error");
  } finally {
    previewBusy.value = false;
  }
}

async function issueAndOpenExternalTab(port: number, rawPath = "/"): Promise<void> {
  if (!canPreviewPermission.value) {
    notify(operationMessage("previewDenied"), "error");
    return;
  }
  const pathCheck = validateAndNormalizePreviewPath(rawPath);
  if (!pathCheck.ok) {
    notify(pathCheck.reason, "error");
    return;
  }
  if (previewBusy.value) return;

  previewBusy.value = true;
  try {
    const ticket = await api.createPreviewTicket(port, { path: pathCheck.path });
    if (ticket.previewOrigin) {
      previewOrigin.value = ticket.previewOrigin;
    }
    window.open(ticket.bootstrapUrl, "_blank", "noopener,noreferrer");
  } catch (error) {
    notify(errorMessage(error, operationMessage("openTabFailed", port)), "error");
  } finally {
    previewBusy.value = false;
  }
}

async function handleQuickPreviewSubmit(): Promise<void> {
  const parsed = parseQuickPortInput(quickPortDraft.value);
  if (!parsed.ok) {
    notify(parsed.reason, "error");
    return;
  }
  await issueAndLoadPreview(parsed.port, parsed.path);
}

async function handleReloadPreview(): Promise<void> {
  if (!previewSession.value) return;
  await issueAndLoadPreview(previewSession.value.port, previewSession.value.targetPath);
}

async function handleRevealWorkingDirectory(workingDirectory: string): Promise<void> {
  try {
    await api.revealWorkingDirectory(workingDirectory);
  } catch (error) {
    notify(errorMessage(error, operationMessage("revealDirFailed")), "error");
  }
}

async function handlePrefillFirewall(
  port: number,
  protocol: DesktopHostPortProtocol,
): Promise<void> {
  try {
    await api.openFirewallRulePrefill(port, protocol);
  } catch (error) {
    notify(errorMessage(error, operationMessage("prefillFwFailed")), "error");
  }
}

async function handleProxyPort(port: number): Promise<void> {
  try {
    await api.openProxyPort(port);
  } catch (error) {
    notify(errorMessage(error, operationMessage("openGatewayFailed")), "error");
  }
}

async function handleDebugHttpEndpoint(
  handler: DesktopMatchedIntentHandler,
  port: number,
): Promise<void> {
  try {
    await client.intents.send({
      appId: handler.appId,
      intent: handler.intentId,
      payload: { baseUrl: `http://127.0.0.1:${port}` },
    });
  } catch (error) {
    notify(
      errorMessage(error, operationMessage("debugIntentFailed", handler.intentName, port)),
      "error",
    );
  }
}

function openTerminateModal(item: DesktopHostPortItem): void {
  if (!item.canTerminate || item.pid === null) return;
  terminateTarget.value = item;
  terminateModalOpen.value = true;
}

async function confirmTerminateProcess(payload: {
  item: DesktopHostPortItem;
  force: boolean;
}): Promise<void> {
  const { item, force } = payload;
  if (item.pid === null || terminateBusy.value) return;

  terminateBusy.value = true;
  try {
    const label = item.processName ? `${item.processName} (PID ${item.pid})` : `PID ${item.pid}`;
    const result = await executeTerminateWithAutoSudo({
      requestElevation: (reason) => api.requestElevation(reason),
      onElevated: applySudoStatus,
      reason: force
        ? operationMessage("terminateForceReason", item.port, label)
        : operationMessage("terminateGraceReason", item.port, label),
      operation: () => api.terminateProcess(item.pid!, { force }),
    });
    terminateModalOpen.value = false;
    terminateTarget.value = null;
    notify(operationMessage("terminated", label, result.signal));
    await gridRef.value?.refresh(true);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, operationMessage("terminateFailed", item.port)), "error");
    }
  } finally {
    terminateBusy.value = false;
  }
}

async function handleManualRequestSudo(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await api.requestElevation(operationMessage("elevateManualReason"));
    applySudoStatus(next);
    notify(operationMessage("elevated"));
  } catch (error) {
    if (!isUserCancelledError(error)) {
      notify(errorMessage(error, operationMessage("elevateFailed")), "error");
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
    notify(errorMessage(error, operationMessage("revokeFailed")), "error");
  } finally {
    sudoBusy.value = false;
  }
}

async function applyIncomingParams(params?: DesktopOpenParams | null): Promise<void> {
  const intent = resolveIncomingHostPortsIntent(params);
  if (!intent) return;

  if (intent.kind === "focus-port") {
    filter.protocol = "all";
    filter.exposure = "all";
    filter.pid = intent.pid ?? null;
    if (intent.port !== undefined) {
      focusedPort.value = intent.port;
      searchDraft.value = String(intent.port);
      filter.search = String(intent.port);
    } else {
      focusedPort.value = null;
      searchDraft.value = "";
      filter.search = "";
    }
    previewDrawerOpen.value = false;
    if (ready.value && canRead.value) {
      await gridRef.value?.reload();
    }
    return;
  }

  if (intent.kind === "preview-port") {
    quickPortDraft.value =
      intent.path && intent.path !== "/" ? `${intent.port}${intent.path}` : String(intent.port);
    focusedPort.value = intent.port;
    if (ready.value && canRead.value) {
      await issueAndLoadPreview(intent.port, intent.path);
    }
  }
}

onMounted(async () => {
  const release = bootLoading.start(operationMessage("connecting"));
  stopPermissionWatch = client.on("permissions-changed", () => {
    void refreshPermissions();
  });

  try {
    const context = await readyPromise;
    await Promise.all([refreshPermissions(), refreshSudoStatus(), refreshRegisteredIntents()]);

    const startupIntent = resolveIncomingHostPortsIntent(context.params);
    if (startupIntent?.kind === "focus-port") {
      filter.pid = startupIntent.pid ?? null;
      if (startupIntent.port !== undefined) {
        focusedPort.value = startupIntent.port;
        searchDraft.value = String(startupIntent.port);
        filter.search = String(startupIntent.port);
      }
    } else if (startupIntent?.kind === "preview-port") {
      focusedPort.value = startupIntent.port;
      quickPortDraft.value =
        startupIntent.path && startupIntent.path !== "/"
          ? `${startupIntent.port}${startupIntent.path}`
          : String(startupIntent.port);
    }

    ready.value = true;

    if (canRead.value && startupIntent?.kind === "preview-port") {
      void issueAndLoadPreview(startupIntent.port, startupIntent.path);
    }
  } catch (error) {
    ready.value = true;
    notify(errorMessage(error, operationMessage("connectFailed")), "error");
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
  <main class="host-ports-app" data-testid="host-ports-app">
    <template v-if="ready && canRead">
      <AppSidebarLayout
        :model-value="activeNavView"
        v-model:collapsed="navCollapsed"
        :items="navItems"
        :content-padding="false"
        :loading="bootLoading.visible.value"
        :loading-text="operationMessage('connecting')"
        persistence-key="host-ports.sidebar"
        @select="selectNavView($event.id)"
      >
        <template #sidebar-footer="{ collapsed }">
          <div
            class="hp-sidebar-agent"
            :class="{ 'is-collapsed': collapsed }"
            :data-connected="hostAgentConnected"
            :title="
              hostAgentConnected
                ? operationMessage('agentConnected')
                : operationMessage('agentOffline')
            "
          >
            <ServerCog :size="14" aria-hidden="true" />
            <span v-if="!collapsed" class="hp-sidebar-agent-text">
              {{
                hostAgentConnected
                  ? operationMessage("agentConnected")
                  : operationMessage("agentOffline")
              }}
            </span>
          </div>
        </template>

        <div class="hp-stage-column">
          <PortsTopToolbar
            :search-query="searchDraft"
            :protocol-filter="filter.protocol"
            :exposure-filter="filter.exposure"
            :pid-filter="filter.pid"
            :quick-port-draft="quickPortDraft"
            :auto-refresh-sec="autoRefreshSec"
            :can-preview="effectiveCanPreview"
            :can-manage="effectiveCanManage"
            :allow-sudo="allowSudo"
            :is-sudo-elevated="isSudoElevated"
            :sudo-countdown-label="sudoCountdownLabel"
            :refresh-busy="refreshBusy"
            :preview-busy="previewBusy"
            :sudo-busy="sudoBusy"
            @update:search-query="searchDraft = $event"
            @submit-search="submitSearch"
            @clear-search="clearSearch"
            @update:protocol-filter="setProtocolFilter"
            @update:exposure-filter="setExposureFilter"
            @clear-pid="clearPidFilter"
            @update:quick-port-draft="quickPortDraft = $event"
            @submit-quick-preview="handleQuickPreviewSubmit"
            @update:auto-refresh-sec="setAutoRefreshInterval"
            @refresh-now="refreshNow"
            @request-sudo="handleManualRequestSudo"
            @revoke-sudo="handleRevokeSudo"
          />

          <PortsMetricsStrip
            :summary="summary"
            :displayed-count="currentItems.length"
            :has-active-filters="hasFilters"
            :host-agent-connected="hostAgentConnected"
            :can-preview="effectiveCanPreview"
            :preview-origin="previewOrigin"
            @reset-filters="resetAllFilters"
          />

          <div class="hp-main-stage">
            <PortsGridWorkspace
              ref="gridRef"
              :api="api"
              :filter="filter"
              :can-preview="effectiveCanPreview"
              :can-manage="effectiveCanManage"
              :active-preview-port="previewDrawerOpen ? (previewSession?.port ?? null) : null"
              :focused-port="focusedPort"
              :preview-busy="previewBusy"
              :terminate-busy="terminateBusy"
              :modal-blocking="terminateModalOpen || previewDrawerOpen"
              :debug-http-handlers="debugHttpHandlers"
              :can-reveal-dir="canRevealDir"
              :can-proxy-port="canProxyPort"
              :can-prefill-firewall="canPrefillFirewall"
              @notify="notify"
              @list-loaded="handleListLoaded"
              @filter-pid="filterByPid"
              @preview-port="issueAndLoadPreview($event, '/')"
              @open-new-tab="issueAndOpenExternalTab($event, '/')"
              @reveal-dir="handleRevealWorkingDirectory"
              @prefill-firewall="handlePrefillFirewall"
              @proxy-port="handleProxyPort"
              @debug-http="handleDebugHttpEndpoint"
              @request-terminate="openTerminateModal"
            />
          </div>
        </div>
      </AppSidebarLayout>

      <PortPreviewWorkspace
        :open="previewDrawerOpen"
        :can-preview="effectiveCanPreview"
        :preview-origin="previewOrigin"
        :session="previewSession"
        :previewable-ports="previewablePorts"
        :viewport-preset="viewportPreset"
        :busy="previewBusy"
        @close="closePreviewDrawer"
        @select-port="issueAndLoadPreview($event, '/')"
        @navigate-path="issueAndLoadPreview"
        @reload-preview="handleReloadPreview"
        @open-new-tab="issueAndOpenExternalTab"
        @update:viewport-preset="viewportPreset = $event"
      />
    </template>

    <section v-else-if="ready" class="hp-empty-state" role="status">
      <EmptyState icon="lucide:network" :title="operationMessage('readDenied')" />
    </section>

    <AppLoadingOverlay
      v-if="!ready || !canRead"
      :visible="bootLoading.visible.value"
      :text="operationMessage('connecting')"
    />

    <PortTerminateModal
      :open="terminateModalOpen"
      :target="terminateTarget"
      :busy="terminateBusy"
      @cancel="terminateModalOpen = false"
      @confirm="confirmTerminateProcess"
    />
  </main>
</template>
