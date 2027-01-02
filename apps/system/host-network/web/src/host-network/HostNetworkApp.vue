<script setup lang="ts">
import {
  AppIcon,
  AppLoadingOverlay,
  AppSidebarLayout,
  EmptyState,
  formatCountdownMmSs,
  useAppLoading,
  useMistyBerryDesktop,
  type AppNavItem,
  type DesktopOpenParams,
  type DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import {
  clearCachedRollbackToken,
  computeSudoRemainingSeconds,
  createHostNetworkApi,
  executeWithSudoAutoElevation,
  isUserCancelledError,
  readCachedRollbackToken,
  saveCachedRollbackToken,
} from "./api";
import InterfacesWorkspace from "./components/InterfacesWorkspace.vue";
import NetworkToolbar from "./components/NetworkToolbar.vue";
import NicConfigModal from "./components/NicConfigModal.vue";
import RollbackCountdownModal from "./components/RollbackCountdownModal.vue";
import RoutingDiagnosticsWorkspace from "./components/RoutingDiagnosticsWorkspace.vue";
import WireGuardImportModal from "./components/WireGuardImportModal.vue";
import WireGuardInterfaceModal from "./components/WireGuardInterfaceModal.vue";
import WireGuardPeerModal from "./components/WireGuardPeerModal.vue";
import WireGuardQrConfigModal from "./components/WireGuardQrConfigModal.vue";
import WireGuardWorkspace from "./components/WireGuardWorkspace.vue";
import {
  computeCountdownProgress,
  createIdleCountdown,
  syncCountdownFromPendingRollback,
  tickCountdown,
} from "./countdown";
import { createNetworkEnumDictionaries, t } from "./i18n";
import type {
  DiagnoseInput,
  DiagnoseResponse,
  HostInterfaceSnapshot,
  NetworkNavTab,
  NetworkOverview,
  NicApplyInput,
  RollbackCountdownState,
  WireGuardImportInput,
  WireGuardInterfaceInput,
  WireGuardPeer,
  WireGuardPeerInput,
  WireGuardProfile,
} from "./types";
import type { ValidationErrorKey } from "./validators";

const { client, locale, feedback, readyPromise } = useMistyBerryDesktop({
  onWindowOpened: (params) => applyIncomingParams(params),
});
const appLoading = useAppLoading({ delayMs: 100 });
const api = createHostNetworkApi(client);

const overview = shallowRef<NetworkOverview | null>(null);
const bootError = ref("");
const activeTab = ref<NetworkNavTab>("interfaces");
const navCollapsed = ref(false);
const focusedWgName = ref<string | undefined>(undefined);

const actionBusy = ref(false);
const sudoBusy = ref(false);
const rollbackBusy = ref(false);
const diagnoseBusy = ref(false);
const diagnoseResult = shallowRef<DiagnoseResponse | null>(null);
const canPrefillFirewall = ref(false);

const sudoStatus = ref<DesktopSudoStatus>();
const nowMs = ref(Date.now());

// Modal states
const editingNic = shallowRef<HostInterfaceSnapshot | null>(null);
const wgModalOpen = ref(false);
const editingWgProfile = shallowRef<WireGuardProfile | null>(null);
const wgImportOpen = ref(false);
const importTargetProfile = shallowRef<WireGuardProfile | null>(null);
const wgPeerModalOpen = ref(false);
const peerParentProfile = shallowRef<WireGuardProfile | null>(null);
const editingWgPeer = shallowRef<WireGuardPeer | null>(null);

const qrModalState = shallowRef<{
  open: boolean;
  peerName: string;
  fileName: string;
  configText: string;
  canRenderQr: boolean;
}>({
  open: false,
  peerName: "",
  fileName: "",
  configText: "",
  canRenderQr: true,
});

const countdown = ref<RollbackCountdownState>(createIdleCountdown());
const countdownProgress = computed(() => computeCountdownProgress(countdown.value));

let sudoTicker: number | undefined;
let countdownTicker: number | undefined;
let expiryRefreshTimer: number | undefined;
let stopPermissionsWatch: (() => void) | undefined;

const enumDictionaries = computed(() => createNetworkEnumDictionaries(locale.value));

const isAdmin = computed(() => Boolean(overview.value?.caller.isAdmin));
const canEdit = computed(() =>
  Boolean(isAdmin.value && overview.value?.hostAgentConnected && !countdown.value.open),
);

const sudoRemainingSeconds = computed(() =>
  computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
);
const isSudoElevated = computed(() =>
  Boolean(
    (sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0) ||
    (sudoStatus.value === undefined && overview.value?.caller.sudoActive),
  ),
);
const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));

const physicalNicCount = computed(
  () => (overview.value?.interfaces ?? []).filter((i) => i.kind === "physical").length,
);
const activeWgCount = computed(
  () => (overview.value?.wireGuardProfiles ?? []).filter((p) => p.enabled && p.isUp).length,
);
const totalWgCount = computed(() => overview.value?.wireGuardProfiles.length ?? 0);

const outboundNicCandidates = computed(() =>
  (overview.value?.interfaces ?? []).filter(
    (i) => i.kind === "physical" || i.kind === "bridge" || i.kind === "vlan",
  ),
);

const existingWgNames = computed(() => {
  const set = new Set<string>();
  for (const p of overview.value?.wireGuardProfiles ?? []) set.add(p.interfaceName);
  for (const i of overview.value?.interfaces ?? []) {
    if (i.kind === "wireguard") set.add(i.name);
  }
  return [...set];
});

const isEditingSoleManagementNic = computed(() => {
  const nic = editingNic.value;
  const ov = overview.value;
  if (!nic || !ov || !nic.isManagementInterface) return false;
  const activeMgmtCount = ov.interfaces.filter((i) => i.isManagementInterface && i.isUp).length;
  return activeMgmtCount <= 1;
});

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "interfaces",
    label: t("navInterfaces"),
    icon: "lucide:network",
    badge: physicalNicCount.value || overview.value?.interfaces.length,
  },
  {
    id: "wireguard",
    label: t("navWireGuard"),
    icon: "lucide:shield-check",
    badge: totalWgCount.value,
  },
  {
    id: "routing",
    label: t("navRouting"),
    icon: "lucide:route",
    badge: overview.value?.routes.length,
  },
]);

function applyIncomingParams(params?: DesktopOpenParams | null): void {
  if (!params || typeof params !== "object") return;
  const raw = params as Record<string, unknown>;
  const tabParam = typeof raw.tab === "string" ? raw.tab : "";
  const cmdParam = typeof raw.command === "string" ? raw.command : "";
  const view = (tabParam || cmdParam).toLowerCase();
  if (view.includes("wireguard") || view.includes("wg")) {
    activeTab.value = "wireguard";
  } else if (view.includes("rout") || view.includes("diagnos")) {
    activeTab.value = "routing";
  } else if (view.includes("interface") || view.includes("nic")) {
    activeTab.value = "interfaces";
  }
  if (typeof raw.interfaceName === "string" && raw.interfaceName.trim()) {
    focusedWgName.value = raw.interfaceName.trim();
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
  syncSudoTicker();
}

async function refreshSudoStatus(): Promise<void> {
  try {
    const next = await client.sudo.status();
    applySudoStatus(next);
  } catch {
    // Non-fatal in preview or restricted context
  }
}

async function refreshRegisteredIntents(): Promise<void> {
  try {
    const handlers = await client.intents.list("prefill-firewall-port");
    canPrefillFirewall.value = handlers.length > 0;
  } catch {
    canPrefillFirewall.value = false;
  }
}

function stopCountdownTicker(): void {
  if (countdownTicker !== undefined) {
    window.clearInterval(countdownTicker);
    countdownTicker = undefined;
  }
}

function startCountdownTicker(): void {
  stopCountdownTicker();
  countdownTicker = window.setInterval(() => {
    const next = tickCountdown(countdown.value, Date.now());
    const justExpired = !countdown.value.expired && next.expired;
    countdown.value = next;
    if (justExpired) {
      stopCountdownTicker();
      clearCachedRollbackToken();
      void feedback.tip.warning(t("rollbackTimeoutToast"));
      if (expiryRefreshTimer !== undefined) window.clearTimeout(expiryRefreshTimer);
      expiryRefreshTimer = window.setTimeout(() => {
        void loadOverview(true);
      }, 1_500);
    }
  }, 250);
}

function applyOverviewSnapshot(next: NetworkOverview): void {
  overview.value = next;
  bootError.value = "";

  if (next.pendingRollback) {
    if (next.pendingRollback.rollbackToken) {
      saveCachedRollbackToken(
        next.pendingRollback.rollbackToken,
        next.pendingRollback.expiresAtUnixMs,
      );
    }
    countdown.value = syncCountdownFromPendingRollback(
      next.pendingRollback,
      readCachedRollbackToken(),
      Date.now(),
    );
    startCountdownTicker();
  } else if (countdown.value.open) {
    stopCountdownTicker();
    clearCachedRollbackToken();
    countdown.value = createIdleCountdown();
  }
}

async function loadOverview(silent = false): Promise<void> {
  const release = silent ? () => undefined : appLoading.start(t("loadingNetwork"));
  try {
    const data = await api.getOverview();
    applyOverviewSnapshot(data);
  } catch (error) {
    const fallback = t("loadFailedTitle");
    if (!overview.value) {
      bootError.value = error instanceof Error && error.message ? error.message : fallback;
    }
    await feedback.notifyError(error, fallback);
  } finally {
    release();
  }
}

async function handleRefresh(): Promise<void> {
  if (actionBusy.value) return;
  actionBusy.value = true;
  try {
    await Promise.all([refreshSudoStatus(), loadOverview(false)]);
  } finally {
    actionBusy.value = false;
  }
}

async function handleManualElevate(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await client.sudo.requestElevation(t("sudoReasonManual"));
    applySudoStatus(next);
    await feedback.tip.success(t("sudoElevatedToast"));
    await loadOverview(true);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      await feedback.notifyError(error);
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
    await feedback.tip.info(t("sudoRevokedToast"));
    await loadOverview(true);
  } catch (error) {
    await feedback.notifyError(error);
  } finally {
    sudoBusy.value = false;
  }
}

async function runElevatedMutation<T>(reason: string, task: () => Promise<T>): Promise<T | null> {
  if (actionBusy.value) return null;
  actionBusy.value = true;
  try {
    return await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => isSudoElevated.value,
      requestElevation: (r) => client.sudo.requestElevation(r),
      onElevated: applySudoStatus,
      reason,
      operation: task,
    });
  } catch (error) {
    if (!isUserCancelledError(error)) {
      await feedback.notifyError(error);
    }
    return null;
  } finally {
    actionBusy.value = false;
  }
}

function handleValidationError(key: ValidationErrorKey): void {
  void feedback.tip.error(t(key));
}

function handleErrorMsg(message: string): void {
  void feedback.tip.error(message);
}

function handleCopied(): void {
  void feedback.tip.success(t("copied"));
}

function handleCopyFailed(): void {
  void feedback.tip.warning(t("copyFailedManualHint"));
}

// Physical NIC configuration
function openNicModal(iface: HostInterfaceSnapshot): void {
  if (!canEdit.value || actionBusy.value) return;
  editingNic.value = iface;
}

async function submitNicConfig(name: string, payload: NicApplyInput): Promise<void> {
  const next = await runElevatedMutation(t("sudoReasonApplyNic", { name }), () =>
    api.applyNic(name, payload),
  );
  if (!next) return;
  editingNic.value = null;
  applyOverviewSnapshot(next);
  if (next.pendingRollback) {
    await feedback.tip.warning(t("nicAppliedToast", { name }));
  } else {
    await feedback.tip.success(t("nicAppliedConfirmedToast", { name }));
  }
}

// 30-second anti-lockout rollback actions
async function handleConfirmRollback(): Promise<void> {
  const token = countdown.value.rollbackToken;
  if (!token || rollbackBusy.value) return;
  rollbackBusy.value = true;
  try {
    const next = await api.confirmRollback(token);
    stopCountdownTicker();
    clearCachedRollbackToken();
    countdown.value = createIdleCountdown();
    applyOverviewSnapshot(next);
    await feedback.tip.success(t("rollbackConfirmedToast"));
  } catch (error) {
    await feedback.notifyError(error);
  } finally {
    rollbackBusy.value = false;
  }
}

async function handleRevertRollback(): Promise<void> {
  if (rollbackBusy.value) return;
  rollbackBusy.value = true;
  try {
    const next = await api.revertRollback(countdown.value.rollbackToken);
    stopCountdownTicker();
    clearCachedRollbackToken();
    countdown.value = createIdleCountdown();
    applyOverviewSnapshot(next);
    await feedback.tip.warning(t("rollbackRevertedToast"));
  } catch (error) {
    await feedback.notifyError(error);
  } finally {
    rollbackBusy.value = false;
  }
}

// Jump from interfaces tab to wireguard tab
function jumpToWireGuard(interfaceName: string): void {
  focusedWgName.value = interfaceName;
  activeTab.value = "wireguard";
}

// WireGuard Interface CRUD & Import
function openCreateWgModal(): void {
  if (!canEdit.value || actionBusy.value) return;
  editingWgProfile.value = null;
  wgModalOpen.value = true;
}

function openEditWgModal(profile: WireGuardProfile): void {
  if (!canEdit.value || actionBusy.value) return;
  editingWgProfile.value = profile;
  wgModalOpen.value = true;
}

async function submitWgInterface(
  payload: WireGuardInterfaceInput,
  editingId: string | null,
): Promise<void> {
  const next = await runElevatedMutation(t("sudoReasonWgMutate"), () =>
    editingId
      ? api.updateWireGuardInterface(editingId, payload)
      : api.createWireGuardInterface(payload),
  );
  if (!next) return;
  wgModalOpen.value = false;
  editingWgProfile.value = null;
  focusedWgName.value = payload.interfaceName;
  applyOverviewSnapshot(next);
  await feedback.tip.success(t("wgSavedToast", { name: payload.interfaceName }));
}

async function handleToggleWgProfile(profile: WireGuardProfile, enabled: boolean): Promise<void> {
  const next = await runElevatedMutation(t("sudoReasonWgMutate"), () =>
    api.toggleWireGuardInterface(profile.id, enabled, profile.version),
  );
  if (!next) return;
  applyOverviewSnapshot(next);
  await feedback.tip.success(
    enabled
      ? t("wgToggledOnToast", { name: profile.interfaceName })
      : t("wgToggledOffToast", { name: profile.interfaceName }),
  );
}

async function handleDeleteWgProfile(profile: WireGuardProfile): Promise<void> {
  if (!canEdit.value || actionBusy.value) return;
  const confirmRes = await feedback.message.confirm({
    type: "warning",
    title: t("wgConfirmDeleteTitle"),
    content: t("wgConfirmDeleteBody", {
      name: `${profile.displayName} (${profile.interfaceName})`,
    }),
    buttons: [
      { id: "cancel", label: t("cancel"), variant: "secondary", autofocus: true },
      { id: "confirm", label: t("delete"), variant: "danger" },
    ],
  });
  if (confirmRes.buttonId !== "confirm") return;

  const next = await runElevatedMutation(t("sudoReasonWgMutate"), () =>
    api.deleteWireGuardInterface(profile.id, profile.version),
  );
  if (!next) return;
  applyOverviewSnapshot(next);
  await feedback.tip.success(t("wgDeletedToast", { name: profile.interfaceName }));
}

function openImportWgModal(target: WireGuardProfile | null = null): void {
  if (!canEdit.value || actionBusy.value) return;
  importTargetProfile.value = target;
  wgImportOpen.value = true;
}

async function submitImportWg(targetId: string, payload: WireGuardImportInput): Promise<void> {
  const result = await runElevatedMutation(t("sudoReasonWgMutate"), () =>
    api.importWireGuardConfig(targetId, payload),
  );
  if (!result) return;
  wgImportOpen.value = false;
  importTargetProfile.value = null;
  focusedWgName.value = payload.interfaceName;
  applyOverviewSnapshot(result.overview);
  if (result.warnings.length > 0) {
    await feedback.tip.warning(result.warnings.join(" · "));
  } else {
    await feedback.tip.success(t("wgImportedToast", { name: payload.interfaceName }));
  }
}

// WireGuard Peers CRUD & QR Export
function openAddPeerModal(profile: WireGuardProfile): void {
  if (!canEdit.value || actionBusy.value) return;
  peerParentProfile.value = profile;
  editingWgPeer.value = null;
  wgPeerModalOpen.value = true;
}

function openEditPeerModal(profile: WireGuardProfile, peer: WireGuardPeer): void {
  if (!canEdit.value || actionBusy.value) return;
  peerParentProfile.value = profile;
  editingWgPeer.value = peer;
  wgPeerModalOpen.value = true;
}

async function submitWgPeer(
  profileId: string,
  payload: WireGuardPeerInput,
  editingPeerId: string | null,
): Promise<void> {
  if (editingPeerId) {
    const next = await runElevatedMutation(t("sudoReasonWgMutate"), () =>
      api.updateWireGuardPeer(profileId, editingPeerId, payload),
    );
    if (!next) return;
    wgPeerModalOpen.value = false;
    editingWgPeer.value = null;
    applyOverviewSnapshot(next);
    await feedback.tip.success(t("peerSavedToast", { name: payload.name }));
    return;
  }

  const created = await runElevatedMutation(t("sudoReasonWgMutate"), () =>
    api.createWireGuardPeer(profileId, payload),
  );
  if (!created) return;
  wgPeerModalOpen.value = false;
  editingWgPeer.value = null;
  applyOverviewSnapshot(created.overview);
  await feedback.tip.success(t("peerSavedToast", { name: payload.name }));

  if (created.clientConfigText && created.clientConfigText.trim()) {
    qrModalState.value = {
      open: true,
      peerName: payload.name,
      fileName: created.fileName || `${payload.name}.conf`,
      configText: created.clientConfigText,
      canRenderQr: true,
    };
  }
}

async function handleDeleteWgPeer(profile: WireGuardProfile, peer: WireGuardPeer): Promise<void> {
  if (!canEdit.value || actionBusy.value) return;
  const confirmRes = await feedback.message.confirm({
    type: "warning",
    title: t("peerConfirmDeleteTitle"),
    content: t("peerConfirmDeleteBody", {
      iface: profile.interfaceName,
      name: peer.name,
    }),
    buttons: [
      { id: "cancel", label: t("cancel"), variant: "secondary", autofocus: true },
      { id: "confirm", label: t("delete"), variant: "danger" },
    ],
  });
  if (confirmRes.buttonId !== "confirm") return;

  const next = await runElevatedMutation(t("sudoReasonWgMutate"), () =>
    api.deleteWireGuardPeer(profile.id, peer.id),
  );
  if (!next) return;
  applyOverviewSnapshot(next);
  await feedback.tip.success(t("peerDeletedToast", { name: peer.name }));
}

async function handleExportPeerQr(profile: WireGuardProfile, peer: WireGuardPeer): Promise<void> {
  const exported = await runElevatedMutation(t("sudoReasonWgClientConfig"), () =>
    api.getWireGuardClientConfig(profile.id, peer.id),
  );
  if (!exported) return;
  qrModalState.value = {
    open: true,
    peerName: peer.name,
    fileName: exported.fileName || `${peer.name}.conf`,
    configText: exported.configText,
    canRenderQr: exported.canRenderQr !== false,
  };
}

async function handleOpenFirewallPort(port: number): Promise<void> {
  try {
    await api.openFirewallPortPrefill(port);
  } catch (error) {
    await feedback.notifyError(error);
  }
}

// Diagnostics
async function handleRunDiagnose(payload: DiagnoseInput): Promise<void> {
  if (diagnoseBusy.value) return;
  diagnoseBusy.value = true;
  try {
    diagnoseResult.value = await api.diagnose(payload);
  } catch (error) {
    await feedback.notifyError(error);
  } finally {
    diagnoseBusy.value = false;
  }
}

async function initialize(): Promise<void> {
  const release = appLoading.start(t("loadingNetwork"));
  stopPermissionsWatch = client.on("permissions-changed", () => {
    void Promise.all([refreshSudoStatus(), loadOverview(true)]);
  });
  try {
    const ctx = await readyPromise;
    applyIncomingParams(ctx.params);
    await Promise.all([refreshSudoStatus(), refreshRegisteredIntents(), loadOverview(true)]);
  } catch (error) {
    bootError.value = error instanceof Error ? error.message : t("loadFailedTitle");
    await feedback.notifyError(error, t("loadFailedTitle"));
  } finally {
    release();
  }
}

onMounted(() => {
  void initialize();
});

onBeforeUnmount(() => {
  stopPermissionsWatch?.();
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
  stopCountdownTicker();
  if (expiryRefreshTimer !== undefined) window.clearTimeout(expiryRefreshTimer);
});
</script>

<template>
  <main class="host-network-app" data-testid="host-network-app">
    <template v-if="overview">
      <AppSidebarLayout
        v-model="activeTab"
        v-model:collapsed="navCollapsed"
        :items="navItems"
        :aria-label="t('navAriaLabel')"
        :content-padding="false"
        :loading="appLoading.visible.value"
        :loading-text="t('loadingNetwork')"
        persistence-key="host-network.sidebar"
      >
        <template #sidebar-footer="{ collapsed }">
          <div
            class="hn-sidebar-status"
            :class="{ 'is-collapsed': collapsed }"
            :data-connected="overview.hostAgentConnected"
            :title="overview.hostAgentConnected ? t('hostAgentConnected') : t('hostAgentOffline')"
            :aria-label="
              collapsed
                ? overview.hostAgentConnected
                  ? t('hostAgentConnected')
                  : t('hostAgentOffline')
                : undefined
            "
          >
            <AppIcon name="lucide:shield-check" :size="16" />
            <span v-if="!collapsed" class="hn-truncate">
              {{ overview.hostAgentConnected ? t("hostAgentConnected") : t("hostAgentOffline") }}
            </span>
          </div>
        </template>

        <template #toolbar>
          <NetworkToolbar
            :active-tab="activeTab"
            :host-agent-connected="overview.hostAgentConnected"
            :physical-nic-count="physicalNicCount"
            :active-wg-count="activeWgCount"
            :total-wg-count="totalWgCount"
            :primary-persistence-backend="overview.primaryPersistenceBackend"
            :is-admin="isAdmin"
            :is-sudo-elevated="isSudoElevated"
            :sudo-countdown-label="sudoCountdownLabel"
            :busy="actionBusy"
            :sudo-busy="sudoBusy"
            @refresh="handleRefresh"
            @request-sudo="handleManualElevate"
            @revoke-sudo="handleRevokeSudo"
            @create-wg="openCreateWgModal"
            @import-wg="openImportWgModal(null)"
          />
        </template>

        <div class="hn-stage">
          <InterfacesWorkspace
            v-if="activeTab === 'interfaces'"
            :interfaces="overview.interfaces"
            :enum-dictionaries="enumDictionaries"
            :can-edit="canEdit"
            :busy="actionBusy"
            @configure-nic="openNicModal"
            @jump-wireguard="jumpToWireGuard"
            @copied="handleCopied"
            @copy-failed="handleCopyFailed"
          />

          <WireGuardWorkspace
            v-else-if="activeTab === 'wireguard'"
            :profiles="overview.wireGuardProfiles"
            :focused-interface-name="focusedWgName"
            :enum-dictionaries="enumDictionaries"
            :can-edit="canEdit"
            :can-prefill-firewall="canPrefillFirewall"
            :busy="actionBusy"
            @create-profile="openCreateWgModal"
            @edit-profile="openEditWgModal"
            @toggle-profile="handleToggleWgProfile"
            @delete-profile="handleDeleteWgProfile"
            @import-profile="openImportWgModal"
            @add-peer="openAddPeerModal"
            @edit-peer="openEditPeerModal"
            @delete-peer="handleDeleteWgPeer"
            @export-peer-qr="handleExportPeerQr"
            @open-firewall-port="handleOpenFirewallPort"
            @copied="handleCopied"
            @copy-failed="handleCopyFailed"
          />

          <RoutingDiagnosticsWorkspace
            v-else
            :routes="overview.routes"
            :dns-servers="overview.dnsServers"
            :interfaces="overview.interfaces"
            :enum-dictionaries="enumDictionaries"
            :diagnose-busy="diagnoseBusy"
            :diagnose-result="diagnoseResult"
            @run-diagnose="handleRunDiagnose"
            @validation-error="handleValidationError"
            @copied="handleCopied"
            @copy-failed="handleCopyFailed"
          />
        </div>
      </AppSidebarLayout>

      <NicConfigModal
        :open="Boolean(editingNic)"
        :iface="editingNic"
        :primary-persistence-backend="overview.primaryPersistenceBackend"
        :is-sole-management-interface="isEditingSoleManagementNic"
        :busy="actionBusy"
        @cancel="editingNic = null"
        @submit="submitNicConfig"
        @validation-error="handleValidationError"
      />

      <WireGuardInterfaceModal
        :open="wgModalOpen"
        :editing-profile="editingWgProfile"
        :existing-names="existingWgNames"
        :outbound-candidates="outboundNicCandidates"
        :busy="actionBusy"
        @cancel="wgModalOpen = false"
        @submit="submitWgInterface"
        @validation-error="handleValidationError"
      />

      <WireGuardImportModal
        :open="wgImportOpen"
        :target-profile="importTargetProfile"
        :existing-names="existingWgNames"
        :busy="actionBusy"
        @cancel="wgImportOpen = false"
        @submit="submitImportWg"
        @error-msg="handleErrorMsg"
      />

      <WireGuardPeerModal
        :open="wgPeerModalOpen"
        :profile="peerParentProfile"
        :editing-peer="editingWgPeer"
        :busy="actionBusy"
        @cancel="wgPeerModalOpen = false"
        @submit="submitWgPeer"
        @validation-error="handleValidationError"
      />

      <WireGuardQrConfigModal
        :open="qrModalState.open"
        :peer-name="qrModalState.peerName"
        :file-name="qrModalState.fileName"
        :config-text="qrModalState.configText"
        :can-render-qr="qrModalState.canRenderQr"
        @close="qrModalState = { ...qrModalState, open: false }"
        @copied="handleCopied"
        @copy-failed="handleCopyFailed"
        @downloaded="feedback.tip.success(t('qrDownloadedToast', { fileName: $event }))"
      />

      <RollbackCountdownModal
        :state="countdown"
        :progress="countdownProgress"
        :busy="rollbackBusy"
        @confirm="handleConfirmRollback"
        @revert="handleRevertRollback"
      />
    </template>

    <div v-else class="hn-boot-stage">
      <EmptyState
        v-if="bootError"
        icon="lucide:network"
        :title="t('loadFailedTitle')"
        :description="bootError"
      >
        <button type="button" class="button primary" @click="loadOverview(false)">
          {{ t("retry") }}
        </button>
      </EmptyState>
      <AppLoadingOverlay :visible="appLoading.visible.value" :text="t('loadingNetwork')" />
    </div>
  </main>
</template>
