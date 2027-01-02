<script setup lang="ts">
import {
  AppLoadingOverlay,
  AppPageTransition,
  EmptyState,
  useAppFeedback,
  useAppLoading,
  type DesktopOpenParams,
  type DesktopRemoteHostItem,
  type DesktopRemoteHostSecretOption,
  type DesktopSudoStatus,
  type DesktopTerminalTicket,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import {
  CircleCheck,
  CircleHelp,
  ClipboardCopy,
  ClipboardPaste,
  Eraser,
  FolderOpen,
  LayoutGrid,
  Minus,
  Plus,
  RefreshCw,
  RotateCw,
  Search,
  Server,
  Shield,
  ShieldCheck,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { client } from "./api";
import HostSidebar from "./components/HostSidebar.vue";
import ProbeResultModal from "./components/ProbeResultModal.vue";
import RemoteHostFormModal from "./components/RemoteHostFormModal.vue";
import TerminalTabPane from "./components/TerminalTabPane.vue";
import TofuFingerprintModal from "./components/TofuFingerprintModal.vue";
import { remoteHostOverviewColumns } from "./definitions/columns";
import {
  ALL_HOST_GROUPS,
  DEFAULT_TERMINAL_FONT_SIZE,
  MAX_TERMINAL_FONT_SIZE,
  MIN_TERMINAL_FONT_SIZE,
  REMOTE_HOST_RESOURCE,
  TERMINAL_RESOURCE,
} from "./definitions/constants";
import {
  buildTerminalTicketInput,
  classifyTerminalStatusTone,
  computeSudoRemainingSeconds,
  createEmptyRemoteHostDraft,
  draftFromRemoteHost,
  executeWithSudoAutoElevation,
  extractHostGroups,
  filterRemoteHosts,
  findRemoteHostById,
  formatCountdownMmSs,
  formatDateTime,
  formatHostEndpoint,
  formatProbeStatusLabel,
  formatTerminalStatusLabel,
  isConcurrencyConflictError,
  isUserCancelledError,
  parseHostTerminalIntent,
  resolveHostGroup,
  toCreateRemoteHostInput,
  toUpdateRemoteHostInput,
  type HostTerminalInboundIntent,
} from "./definitions/hostHelpers";
import {
  clampTerminalFontSize,
  classifyProbeTofuPrompt,
  type TerminalSessionMachineState,
} from "./definitions/terminalProtocol";
import { resolveDocumentThemeMode } from "./definitions/terminalTheme";
import type {
  ProbeSnapshotDialogState,
  RemoteHostFormDraft,
  ResolvedThemeMode,
  TerminalTabDescriptor,
  TofuVerificationPrompt,
} from "./definitions/types";
import { operationMessage } from "./operationMessages";
import { SFTP_DOCK_OPEN_STORAGE_KEY } from "./sftp/definitions/constants";
import TerminalSftpDock from "./sftp/TerminalSftpDock.vue";
import { useTerminalTabs } from "./useTerminalTabs";

interface TerminalPaneExposed {
  clearTerminal(): void;
  getSelectedText(): string;
  pasteText(text: string): boolean;
}

const SIDEBAR_COLLAPSED_STORAGE_KEY = "host-terminal.sidebar.collapsed.v1";

const theme = bindModuleTheme(client);
const feedback = useAppFeedback(client);
const appLoading = useAppLoading({ delayMs: 100 });
const resolvedThemeMode = ref<ResolvedThemeMode>(resolveDocumentThemeMode());

const ready = ref(false);
const canRead = ref(false);
const canConnect = ref(false);
const canManageRemote = ref(false);

const sidebarCollapsed = ref(false);

const hostAgentConnected = ref(false);
const localUsername = ref("local");
const localHomePath = ref("");
const allowSudo = ref(false);
const sudoStatus = ref<DesktopSudoStatus>();
const sudoBusy = ref(false);
const nowMs = ref(Date.now());

const remoteHosts = ref<DesktopRemoteHostItem[]>([]);
const secretOptions = ref<DesktopRemoteHostSecretOption[]>([]);
const loadingCatalog = ref(false);
const selectedGroup = ref<string>(ALL_HOST_GROUPS);
const overviewSearch = ref("");
const filteredHosts = computed(() =>
  filterRemoteHosts(remoteHosts.value, {
    group: selectedGroup.value,
    search: overviewSearch.value,
  }),
);

const {
  tabs,
  activeTabId,
  activeTab,
  openLocalUserTab,
  openRemoteHostTab,
  openElevatedTab,
  closeTab,
} = useTerminalTabs();

const overviewPageKey = computed(() =>
  activeTab.value ? "terminal-stage" : `overview:${selectedGroup.value}`,
);

const tabStrip = ref<HTMLElement>();
watch(
  activeTabId,
  (id) => {
    if (id) {
      tabStrip.value
        ?.querySelector(".ht-tab.active")
        ?.scrollIntoView({ block: "nearest", inline: "nearest" });
    }
  },
  { flush: "post" },
);

const terminalFontSize = ref(DEFAULT_TERMINAL_FONT_SIZE);
const paneRefs = new Map<string, TerminalPaneExposed>();

// Integrated bottom SFTP dock state
const sftpDockOpen = ref(true);
const sftpPreferredLocalPath = ref<string | null>(null);
const sftpPreferredRemotePath = ref<string | null>(null);
const sftpPreferredRemoteNonce = ref(0);
const sftpHostRefreshNonce = ref(0);
const sftpPermissionNonce = ref(0);
const workspaceHeight = ref(640);
const workspaceShellRef = ref<HTMLElement>();
let workspaceResizeObserver: ResizeObserver | undefined;

const maxSftpDockHeight = computed(() => Math.max(220, Math.round(workspaceHeight.value * 0.62)));

async function hydratePreferences(): Promise<void> {
  try {
    const [dockSaved, sidebarSaved] = await Promise.all([
      client.storage.get<string | boolean>(SFTP_DOCK_OPEN_STORAGE_KEY),
      client.storage.get<string | boolean>(SIDEBAR_COLLAPSED_STORAGE_KEY),
    ]);
    if (dockSaved?.value === false || dockSaved?.value === "false") {
      sftpDockOpen.value = false;
    } else if (dockSaved?.value === true || dockSaved?.value === "true") {
      sftpDockOpen.value = true;
    }
    if (sidebarSaved?.value === true || sidebarSaved?.value === "true") {
      sidebarCollapsed.value = true;
    } else if (sidebarSaved?.value === false || sidebarSaved?.value === "false") {
      sidebarCollapsed.value = false;
    }
  } catch {
    // Keep default open state when host storage is unavailable.
  }
}

function setSidebarCollapsed(next: boolean): void {
  sidebarCollapsed.value = next;
  void client.storage
    .set(SIDEBAR_COLLAPSED_STORAGE_KEY, String(next), { ttlMs: null })
    .catch(() => undefined);
}

function setSftpDockOpen(next: boolean): void {
  sftpDockOpen.value = next;
  void client.storage
    .set(SFTP_DOCK_OPEN_STORAGE_KEY, String(next), { ttlMs: null })
    .catch(() => undefined);
}

// Modals state
const hostEditorOpen = ref(false);
const hostEditorEditing = ref(false);
const hostEditorInitial = ref<RemoteHostFormDraft>(createEmptyRemoteHostDraft());
const hostEditorBusy = ref(false);

const deleteBusy = ref(false);

const probingHostId = ref<string | null>(null);
const probeSnapshot = ref<ProbeSnapshotDialogState | null>(null);

const tofuPrompt = ref<TofuVerificationPrompt | null>(null);
const tofuBusy = ref(false);

let sudoTicker: number | undefined;
let stopPermissions: (() => void) | undefined;
let stopThemeWatch: (() => void) | undefined;
let stopWindowOpened: (() => void) | undefined;
let rootThemeObserver: MutationObserver | undefined;
const pendingIntents: HostTerminalInboundIntent[] = [];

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

const sudoRemainingSeconds = computed(() =>
  computeSudoRemainingSeconds(sudoStatus.value, nowMs.value),
);
const isSudoElevated = computed(() =>
  Boolean(sudoStatus.value?.elevated && sudoRemainingSeconds.value > 0),
);
const sudoCountdownLabel = computed(() => formatCountdownMmSs(sudoRemainingSeconds.value));

const existingGroups = computed(() =>
  extractHostGroups(remoteHosts.value).filter((grp) => grp !== "未分组"),
);

function hostTooltip(host: DesktopRemoteHostItem) {
  return [host.name, resolveHostGroup(host), host.description, systemTooltip(host)]
    .filter(Boolean)
    .join(" · ");
}

function systemTooltip(host: DesktopRemoteHostItem) {
  return [
    host.lastOsSummary,
    formatProbeStatusLabel(host.lastProbeStatus),
    formatDateTime(host.lastProbedAt),
  ]
    .filter(Boolean)
    .join(" · ");
}

function setPaneRef(tabId: string, instance: unknown): void {
  if (instance && typeof instance === "object") {
    paneRefs.set(tabId, instance as TerminalPaneExposed);
  } else {
    paneRefs.delete(tabId);
  }
}

const stage = ref<HTMLElement>();
const compactGrid = ref(false);
watch(
  stage,
  (element, _, onCleanup) => {
    if (!element) return;
    const observer = new ResizeObserver(() => {
      const compact = element.clientWidth < 900;
      if (compactGrid.value === compact) return;
      compactGrid.value = compact;
      gridApi.setGridOptions({ columns: remoteHostOverviewColumns(compact) });
    });
    observer.observe(element);
    onCleanup(() => observer.disconnect());
  },
  { flush: "post" },
);

let catalogLoaded = false;
const [OverviewGrid, gridApi] = useVbenVxeGrid<DesktopRemoteHostItem>({
  persistenceKey: "host-terminal-remote-hosts-grid",
  dataRefreshBlocked: () => hostEditorBusy.value || deleteBusy.value || tofuBusy.value,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: remoteHostOverviewColumns(),
    border: false,
    stripe: false,
    size: "small",
    cellConfig: { height: 44, padding: false },
    headerCellConfig: { height: 38, padding: false },
    height: "100%",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      autoLoad: false,
      response: { list: "result" },
      ajax: {
        query: async () => {
          if (!canRead.value) {
            return { page: { total: 0 }, result: [] };
          }
          try {
            if (!catalogLoaded) await fetchRemoteHostCatalog();
            const filtered = filteredHosts.value;
            return { page: { total: filtered.length }, result: filtered };
          } catch (error) {
            await feedback.notifyError(error, operationMessage("loadOverviewFailed"));
            return { page: { total: 0 }, result: [] };
          }
        },
      },
    },
  },
});

function syncSudoTicker(): void {
  const active = isSudoElevated.value;
  if (active && sudoTicker === undefined) {
    nowMs.value = Date.now();
    sudoTicker = window.setInterval(() => {
      nowMs.value = Date.now();
      if (!isSudoElevated.value) syncSudoTicker();
    }, 1_000);
  } else if (!active && sudoTicker !== undefined) {
    window.clearInterval(sudoTicker);
    sudoTicker = undefined;
  }
}

function applySudoStatus(next: DesktopSudoStatus): void {
  nowMs.value = Date.now();
  sudoStatus.value =
    next.elevated && !next.elevatedUntil
      ? {
          ...next,
          elevatedUntil: new Date(nowMs.value + next.remainingSeconds * 1000).toISOString(),
        }
      : next;
  allowSudo.value = next.allowSudo;
  if (next.hostAgentConnected !== undefined) {
    hostAgentConnected.value = next.hostAgentConnected;
  }
  syncSudoTicker();
}

async function refreshSudoStatus(): Promise<void> {
  try {
    const next = await client.sudo.status();
    applySudoStatus(next);
  } catch {
    // Non-fatal fallback when sudo capability is restricted.
  }
}

async function refreshPermissions(): Promise<void> {
  const [readAllowed, connectAllowed, manageAllowed] = await Promise.all([
    client.permissions.can(TERMINAL_RESOURCE, "read"),
    client.permissions.can(TERMINAL_RESOURCE, "connect"),
    client.permissions.can(REMOTE_HOST_RESOURCE, "manage"),
  ]);
  canRead.value = readAllowed;
  canConnect.value = connectAllowed;
  canManageRemote.value = manageAllowed;
}

async function fetchRemoteHostCatalog(): Promise<DesktopRemoteHostItem[]> {
  loadingCatalog.value = true;
  try {
    const response = await client.hostTerminal.remoteHosts();
    hostAgentConnected.value = response.hostAgentConnected;
    canConnect.value = canConnect.value && response.canConnect;
    canManageRemote.value = canManageRemote.value && response.canManageRemote;
    if (typeof response.allowSudo === "boolean" && !sudoStatus.value) {
      allowSudo.value = response.allowSudo;
    }
    if (response.localUsername) {
      localUsername.value = response.localUsername;
    }
    if (response.localHomePath !== undefined) {
      localHomePath.value = response.localHomePath;
    }
    remoteHosts.value = response.items;
    if (!extractHostGroups(response.items).includes(selectedGroup.value)) {
      selectedGroup.value = ALL_HOST_GROUPS;
    }
    catalogLoaded = true;
    return response.items;
  } catch (error) {
    remoteHosts.value = [];
    catalogLoaded = false;
    throw error;
  } finally {
    loadingCatalog.value = false;
  }
}

async function loadSecretOptionsQuietly(): Promise<void> {
  if (!canRead.value || !canManageRemote.value) return;
  try {
    secretOptions.value = await client.hostTerminal.secretOptions();
  } catch {
    secretOptions.value = [];
  }
}

async function refreshAllCatalogs(): Promise<void> {
  try {
    await appLoading.withLoading(async () => {
      await refreshSudoStatus();
      await refreshHostViews();
    }, operationMessage("loadingHosts"));
  } catch (error) {
    await feedback.notifyError(error, operationMessage("refreshHostsFailed"));
  }
}

watch(
  overviewSearch,
  () => {
    if (gridApi.isMounted && !loadingCatalog.value) void gridApi.reload();
  },
  { flush: "post" },
);

async function handleRevokeSudo(): Promise<void> {
  if (sudoBusy.value) return;
  sudoBusy.value = true;
  try {
    const next = await client.sudo.revoke();
    applySudoStatus(next);
    for (const tab of tabs.value.filter((item) => item.kind === "local-sudo")) closeTab(tab.id);
    notify(operationMessage("dropped"));
  } catch (error) {
    await feedback.notifyError(error, operationMessage("revokeSudoFailed"));
  } finally {
    sudoBusy.value = false;
  }
}

async function elevateLocalSession(): Promise<void> {
  const source = activeTab.value;
  if (
    source?.kind !== "local-user" ||
    source.status !== "connected" ||
    sudoBusy.value ||
    !canConnect.value ||
    !allowSudo.value ||
    !hostAgentConnected.value
  ) {
    return;
  }
  sudoBusy.value = true;
  try {
    if (!isSudoElevated.value) {
      applySudoStatus(await client.sudo.requestElevation("在新标签中打开本机 root 终端"));
    }
    if (
      !isSudoElevated.value ||
      !canConnect.value ||
      !allowSudo.value ||
      !hostAgentConnected.value
    ) {
      notify(operationMessage("sudoMissing"), "error");
      return;
    }
    openElevatedTab(source.id);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      await feedback.notifyError(error, operationMessage("elevateFailed"));
    }
  } finally {
    sudoBusy.value = false;
  }
}

async function applyInboundIntent(
  intent: HostTerminalInboundIntent,
  allowCatalogRefresh = true,
): Promise<void> {
  if (!canRead.value) return;
  if (intent.intent === "open-remote-files") {
    if (intent.localPath) {
      sftpPreferredLocalPath.value = intent.localPath;
    }
    if (intent.hostId) {
      let matched = findRemoteHostById(remoteHosts.value, intent.hostId);
      if (!matched && allowCatalogRefresh) {
        try {
          await fetchRemoteHostCatalog();
          matched = findRemoteHostById(remoteHosts.value, intent.hostId);
        } catch {
          // Proceed to not-found notification below
        }
      }
      if (!matched) {
        notify(operationMessage("managedMissing", intent.hostId), "error");
        return;
      }
      if (canConnect.value) {
        const existingTab = tabs.value.find(
          (item) => item.kind === "remote-ssh" && item.remoteHostId === matched.id,
        );
        if (existingTab) {
          activeTabId.value = existingTab.id;
        } else {
          openRemoteHostTab(matched);
        }
      } else {
        notify(operationMessage("connectDenied"), "error");
        return;
      }
      if (intent.remotePath) {
        sftpPreferredRemotePath.value = intent.remotePath;
        sftpPreferredRemoteNonce.value += 1;
      }
      setSftpDockOpen(true);
      return;
    }
    const openRemoteTab =
      (activeTab.value?.kind === "remote-ssh" ? activeTab.value : null) ??
      tabs.value.find((item) => item.kind === "remote-ssh") ??
      null;
    if (openRemoteTab) {
      activeTabId.value = openRemoteTab.id;
      setSftpDockOpen(true);
    } else if (intent.localPath) {
      setSftpDockOpen(true);
      notify(operationMessage("located", intent.localPath), "info");
    }
    return;
  }
  if (!canConnect.value) {
    notify(operationMessage("connectDenied"), "error");
    return;
  }
  if (intent.intent === "open-local-cwd") {
    openLocalUserTab(localUsername.value, localHomePath.value, intent.cwd);
    return;
  }
  if (intent.intent === "open-remote-host") {
    let matched = findRemoteHostById(remoteHosts.value, intent.hostId);
    if (!matched && allowCatalogRefresh) {
      try {
        await fetchRemoteHostCatalog();
        matched = findRemoteHostById(remoteHosts.value, intent.hostId);
      } catch {
        // Proceed to not-found notification below
      }
    }
    if (!matched) {
      notify(operationMessage("managedMissing", intent.hostId), "error");
      return;
    }
    openRemoteHostTab(matched);
  }
}

function handleIncomingWindowParams(params?: DesktopOpenParams | null): void {
  const intent = parseHostTerminalIntent(params);
  if (!intent) return;
  if (!ready.value) {
    pendingIntents.push(intent);
    return;
  }
  void applyInboundIntent(intent, true);
}

async function issueTicketForTab(
  tab: TerminalTabDescriptor,
  size: { cols: number; rows: number },
): Promise<DesktopTerminalTicket> {
  const ticketInput = buildTerminalTicketInput(tab, size);
  if (tab.kind === "local-sudo") {
    return executeWithSudoAutoElevation({
      isCurrentlyElevated: () => isSudoElevated.value,
      requestElevation: (reason) => client.sudo.requestElevation(reason),
      onElevated: applySudoStatus,
      reason: "签发本机 Sudo root 特权伪终端一次性票据",
      operation: () => client.hostTerminal.createTicket(ticketInput),
    });
  }

  return client.hostTerminal.createTicket(ticketInput);
}

function handleTabStateChange(tabId: string, state: TerminalSessionMachineState): void {
  const target = tabs.value.find((item) => item.id === tabId);
  if (!target) return;
  target.status = state.status;
  target.cols = state.cols;
  target.rows = state.rows;
  if (state.activeShell) target.activeShell = state.activeShell;
  target.exitCode = state.exitCode;
  target.exitSignal = state.exitSignal;
  target.errorCode = state.errorCode;
  target.errorMessage = state.errorMessage;
  target.untrustedFingerprint = state.untrustedFingerprint;
  target.untrustedKeyAlgorithm = state.untrustedKeyAlgorithm;
  target.keyMismatch = state.keyMismatch;
  target.latencyMs = state.latencyMs;
}

function reconnectTab(tabId: string, trustFingerprint?: string): void {
  const target = tabs.value.find((item) => item.id === tabId);
  if (!target) return;
  if (trustFingerprint !== undefined) {
    target.trustFingerprint = trustFingerprint;
  }
  target.reconnectNonce += 1;
}

// Terminal Toolbar Operations
function changeFontSize(delta: number): void {
  terminalFontSize.value = clampTerminalFontSize(terminalFontSize.value + delta);
}

function clearActiveTerminal(): void {
  if (!activeTabId.value) return;
  paneRefs.get(activeTabId.value)?.clearTerminal();
}

async function copyActiveSelection(): Promise<void> {
  if (!activeTabId.value) return;
  const selected = paneRefs.get(activeTabId.value)?.getSelectedText() ?? "";
  if (!selected) {
    notify(operationMessage("selectFirst"), "warning");
    return;
  }
  try {
    await client.clipboard.writeText(selected);
    notify(operationMessage("copied"));
  } catch (error) {
    await feedback.notifyError(error, operationMessage("clipboardWriteFailed"));
  }
}

async function pasteToActiveTerminal(): Promise<void> {
  if (!activeTabId.value) return;
  const pane = paneRefs.get(activeTabId.value);
  if (!pane) return;
  try {
    const text = await client.clipboard.readText();
    if (!text) {
      notify(operationMessage("emptyClipboard"), "warning");
      return;
    }
    const ok = pane.pasteText(text);
    if (!ok) {
      notify(operationMessage("notReady"), "warning");
    }
  } catch (error) {
    await feedback.notifyError(error, operationMessage("clipboardReadFailed"));
  }
}

// Remote Host CRUD & Probe & TOFU Flow
async function openCreateRemoteHostModal(): Promise<void> {
  if (!canManageRemote.value) return;
  await loadSecretOptionsQuietly();
  hostEditorEditing.value = false;
  const firstRef = secretOptions.value[0]?.reference ?? "";
  hostEditorInitial.value = createEmptyRemoteHostDraft(firstRef);
  hostEditorOpen.value = true;
}

async function openEditRemoteHostModal(host: DesktopRemoteHostItem): Promise<void> {
  if (!canManageRemote.value) return;
  await loadSecretOptionsQuietly();
  hostEditorEditing.value = true;
  hostEditorInitial.value = draftFromRemoteHost(host);
  hostEditorOpen.value = true;
}

async function handleSubmitRemoteHost(draft: RemoteHostFormDraft): Promise<void> {
  if (hostEditorBusy.value) return;
  hostEditorBusy.value = true;
  try {
    if (hostEditorEditing.value && draft.id) {
      const updated = await client.hostTerminal.updateRemoteHost(
        draft.id,
        toUpdateRemoteHostInput(draft),
      );
      notify(operationMessage("updated", updated.name));
    } else {
      const created = await client.hostTerminal.createRemoteHost(toCreateRemoteHostInput(draft));
      notify(operationMessage("created", created.name));
    }
    hostEditorOpen.value = false;
    await refreshHostViews();
  } catch (error) {
    await feedback.notifyError(error, operationMessage("saveHostFailed"));
    if (isConcurrencyConflictError(error)) {
      await refreshHostViews();
    }
  } finally {
    hostEditorBusy.value = false;
  }
}

async function requestDeleteRemoteHost(host: DesktopRemoteHostItem): Promise<void> {
  if (!canManageRemote.value || deleteBusy.value) return;
  const decision = await feedback.message.confirm({
    type: "warning",
    title: operationMessage("deleteHostTitle"),
    content: operationMessage("deleteHostPrompt", host.name, formatHostEndpoint(host)),
    buttons: [
      {
        id: "cancel",
        label: operationMessage("cancelAction"),
        variant: "secondary",
        autofocus: true,
      },
      {
        id: "confirm",
        label: operationMessage("deleteHostAction"),
        variant: "danger",
      },
    ],
  });
  if (decision.buttonId !== "confirm") return;

  deleteBusy.value = true;
  try {
    await client.hostTerminal.deleteRemoteHost(host.id, host.version);
    notify(operationMessage("deleted", host.name));
    await refreshHostViews();
  } catch (error) {
    await feedback.notifyError(error, operationMessage("deleteHostFailed"));
    if (isConcurrencyConflictError(error)) {
      await refreshHostViews();
    }
  } finally {
    deleteBusy.value = false;
  }
}

async function showCachedHosts(): Promise<void> {
  // 首屏预取和分组切换共用主机目录，挂载时不重复请求或重试失败的预取。
  if (catalogLoaded) await gridApi.query();
}

async function refreshHostViews(): Promise<void> {
  catalogLoaded = false;
  if (gridApi.isMounted) {
    await gridApi.query();
  } else {
    await fetchRemoteHostCatalog();
    // 恢复读取权限时，表格可能在目录请求期间才挂载。
    if (gridApi.isMounted) await showCachedHosts();
  }
}

async function handleProbeRemoteHost(host: DesktopRemoteHostItem): Promise<void> {
  if (!canConnect.value || probingHostId.value) return;
  probingHostId.value = host.id;
  try {
    const probe = await client.hostTerminal.probeRemoteHost(host.id);
    await refreshHostViews();
    const latestHost = remoteHosts.value.find((item) => item.id === host.id) ?? host;

    const tofu = classifyProbeTofuPrompt(latestHost, probe);
    if (tofu) {
      tofuPrompt.value = tofu;
      return;
    }

    probeSnapshot.value = { host: latestHost, result: probe };
    if (probe.authenticated || probe.trustedHostKey) {
      notify(operationMessage("verified", latestHost.name));
    }
  } catch (error) {
    await feedback.notifyError(error, operationMessage("probeHostFailed", host.name));
  } finally {
    probingHostId.value = null;
  }
}

async function handleTerminalUntrustedHostKey(payload: {
  tabId: string;
  remoteHostId?: string;
  fingerprint: string | null;
  algorithm: string | null;
  mismatch: boolean;
  message: string;
}): Promise<void> {
  if (!payload.remoteHostId) return;
  const host = remoteHosts.value.find((item) => item.id === payload.remoteHostId);
  if (!host) return;

  let fingerprint = payload.fingerprint;
  let algorithm = payload.algorithm;
  let mismatch = payload.mismatch;

  if (!fingerprint) {
    try {
      const probe = await client.hostTerminal.probeRemoteHost(host.id);
      fingerprint = probe.serverFingerprint;
      algorithm = probe.hostKeyAlgorithm;
      mismatch =
        mismatch ||
        Boolean(probe.pinnedFingerprint && probe.pinnedFingerprint !== probe.serverFingerprint);
    } catch {
      // Keep session action card shown in terminal tab if probe also cannot scan key.
    }
  }

  if (!fingerprint) return;

  tofuPrompt.value = {
    source: "terminal",
    host,
    tabId: payload.tabId,
    serverFingerprint: fingerprint,
    pinnedFingerprint: host.pinnedFingerprint,
    hostKeyAlgorithm: algorithm,
    mismatch,
    message: payload.message,
  };
}

async function handleConfirmTofuTrust(prompt: TofuVerificationPrompt): Promise<void> {
  if (tofuBusy.value) return;
  tofuBusy.value = true;
  try {
    if (prompt.mismatch && canManageRemote.value) {
      await client.hostTerminal.updateRemoteHost(prompt.host.id, {
        name: prompt.host.name,
        host: prompt.host.host,
        port: prompt.host.port,
        username: prompt.host.username,
        authType: prompt.host.authType,
        secretReference: prompt.host.secretReference,
        passphraseSecretReference: prompt.host.passphraseSecretReference,
        pinnedFingerprint: prompt.serverFingerprint,
        defaultCwd: prompt.host.defaultCwd,
        defaultShell: prompt.host.defaultShell,
        tags: prompt.host.tags,
        description: prompt.host.description,
        version: prompt.host.version,
      });
    }

    if (prompt.source === "terminal" && prompt.tabId) {
      tofuPrompt.value = null;
      reconnectTab(prompt.tabId, prompt.serverFingerprint);
      notify(operationMessage("reconnecting", prompt.host.name));
      return;
    }

    const verifiedProbe = await client.hostTerminal.probeRemoteHost(prompt.host.id, {
      trustFingerprint: prompt.serverFingerprint,
    });
    tofuPrompt.value = null;
    await refreshHostViews();
    sftpHostRefreshNonce.value += 1;
    const updatedHost = remoteHosts.value.find((item) => item.id === prompt.host.id) ?? prompt.host;
    probeSnapshot.value = { host: updatedHost, result: verifiedProbe };
    if (verifiedProbe.trustedHostKey) {
      notify(operationMessage("trusted", updatedHost.name));
    }
  } catch (error) {
    await feedback.notifyError(error, operationMessage("bindFingerprintFailed"));
  } finally {
    tofuBusy.value = false;
  }
}

function handleOpenTerminalFromProbe(state: ProbeSnapshotDialogState): void {
  probeSnapshot.value = null;
  if (canConnect.value) openRemoteHostTab(state.host);
}

function handleOpenRemoteFilesForHost(host: DesktopRemoteHostItem): void {
  if (!canConnect.value) {
    notify(operationMessage("connectDenied"), "error");
    return;
  }
  const existing = tabs.value.find(
    (item) => item.kind === "remote-ssh" && item.remoteHostId === host.id,
  );
  if (existing) {
    activeTabId.value = existing.id;
  } else {
    openRemoteHostTab(host);
  }
  if (host.defaultCwd) {
    sftpPreferredRemotePath.value = host.defaultCwd;
    sftpPreferredRemoteNonce.value += 1;
  }
  setSftpDockOpen(true);
}

function handleToggleActiveTabSftpDock(): void {
  if (activeTab.value?.kind !== "remote-ssh") return;
  setSftpDockOpen(!sftpDockOpen.value);
}

async function handleProbeFingerprintById(hostId: string): Promise<void> {
  const host = remoteHosts.value.find((item) => item.id === hostId);
  if (!host) {
    notify(operationMessage("missing", hostId), "error");
    return;
  }
  await handleProbeRemoteHost(host);
}

async function handleTerminalFingerprintVerified(): Promise<void> {
  await refreshHostViews();
  sftpHostRefreshNonce.value += 1;
}

onMounted(async () => {
  stopThemeWatch = client.theme.subscribe((nextTheme) => {
    resolvedThemeMode.value = nextTheme.mode === "dark" ? "dark" : "light";
  });
  rootThemeObserver = new MutationObserver(() => {
    resolvedThemeMode.value = resolveDocumentThemeMode();
  });
  rootThemeObserver.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ["data-theme"],
  });

  stopPermissions = client.on("permissions-changed", async () => {
    await refreshPermissions();
    sftpPermissionNonce.value += 1;
    if (!canRead.value || !canConnect.value) {
      activeTabId.value = null;
      tabs.value = [];
    }
    if (canRead.value) {
      await nextTick();
      await Promise.all([refreshHostViews(), refreshSudoStatus()]);
    } else {
      remoteHosts.value = [];
      catalogLoaded = false;
    }
  });

  stopWindowOpened = client.onWindowOpened((params) => {
    handleIncomingWindowParams(params);
  });

  try {
    await appLoading.withLoading(async () => {
      const context = await client.ready();
      theme.initialize(context);
      resolvedThemeMode.value = context.theme === "dark" ? "dark" : "light";
      await Promise.all([refreshPermissions(), refreshSudoStatus(), hydratePreferences()]);

      if (canRead.value) {
        await fetchRemoteHostCatalog().catch(async (err) => {
          await feedback.notifyError(err, operationMessage("loadOverviewFailed"));
        });
        ready.value = true;
        await nextTick();
        if (workspaceShellRef.value) {
          workspaceHeight.value = workspaceShellRef.value.clientHeight || 640;
          workspaceResizeObserver = new ResizeObserver((entries) => {
            const height = entries[0]?.contentRect.height ?? 0;
            if (height > 0) workspaceHeight.value = height;
          });
          workspaceResizeObserver.observe(workspaceShellRef.value);
        }

        const initialIntent = parseHostTerminalIntent(context.params);
        const queuedIntents: HostTerminalInboundIntent[] = [];
        if (initialIntent) queuedIntents.push(initialIntent);
        queuedIntents.push(...pendingIntents.splice(0, pendingIntents.length));

        for (const intent of queuedIntents) {
          await applyInboundIntent(intent, false);
        }
      } else {
        pendingIntents.length = 0;
        ready.value = true;
      }
    }, operationMessage("loadingWorkspace"));
  } catch (error) {
    ready.value = true;
    await feedback.notifyError(error, operationMessage("desktopConnectFailed"));
  }
});

onBeforeUnmount(() => {
  stopWindowOpened?.();
  stopPermissions?.();
  stopThemeWatch?.();
  workspaceResizeObserver?.disconnect();
  rootThemeObserver?.disconnect();
  if (sudoTicker !== undefined) window.clearInterval(sudoTicker);
  appLoading.reset();
  paneRefs.clear();
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main class="ht-app" data-testid="host-terminal-app">
    <template v-if="ready && canRead">
      <div class="ht-body">
        <HostSidebar
          :collapsed="sidebarCollapsed"
          :overview="!activeTab"
          :hosts="remoteHosts"
          :active-host-id="activeTab?.remoteHostId"
          :can-connect="canConnect"
          :can-manage-remote="canManageRemote"
          v-model:selected-group="selectedGroup"
          @update:collapsed="setSidebarCollapsed"
          @select-overview="activeTabId = null"
          @open-local-user="openLocalUserTab(localUsername, localHomePath)"
          @connect-remote="openRemoteHostTab"
          @open-remote-files="handleOpenRemoteFilesForHost"
          @create-remote="openCreateRemoteHostModal"
        />

        <section ref="stage" class="ht-main-stage">
          <header class="ht-strip" aria-label="MistyBerry Terminal">
            <button
              type="button"
              class="ht-overview-tab"
              :aria-pressed="!activeTab"
              data-testid="toolbar-view-overview"
              @click="activeTabId = null"
            >
              <LayoutGrid :size="16" />主机总览
            </button>
            <div ref="tabStrip" class="ht-tabs" role="tablist" aria-label="终端会话">
              <div
                v-for="tab in tabs"
                :key="tab.id"
                class="ht-tab"
                :class="{ active: activeTabId === tab.id }"
              >
                <button
                  type="button"
                  role="tab"
                  :aria-selected="activeTabId === tab.id"
                  :data-testid="'terminal-tab-' + tab.id"
                  :aria-description="tab.tooltip || tab.subtitle"
                  @click="activeTabId = tab.id"
                >
                  <span class="ht-status-dot" :data-tone="classifyTerminalStatusTone(tab.status)" />
                  <ShieldCheck v-if="tab.kind === 'local-sudo'" :size="14" class="ht-privileged" />
                  <span class="ht-ellipsis">{{ tab.title }}</span>
                </button>
                <button
                  type="button"
                  class="ht-icon"
                  :aria-label="'关闭 ' + tab.title"
                  @click="closeTab(tab.id)"
                >
                  <X :size="14" />
                </button>
              </div>
            </div>
          </header>

          <div
            ref="workspaceShellRef"
            :inert="!activeTab"
            class="ht-workspace-shell"
            data-testid="terminal-workspace-view"
          >
            <div v-if="activeTab" class="ht-toolbar">
              <span
                class="ht-status-dot"
                :data-tone="classifyTerminalStatusTone(activeTab.status)"
              />
              <span>{{ formatTerminalStatusLabel(activeTab.status, activeTab.exitCode) }}</span>
              <span
                class="ht-endpoint ht-ellipsis ht-mono"
                :class="{ 'ht-privileged': activeTab.kind === 'local-sudo' }"
                >{{ activeTab.subtitle }}</span
              >
              <button
                v-if="activeTab.kind === 'remote-ssh'"
                type="button"
                class="ht-transfer"
                :aria-pressed="sftpDockOpen"
                data-testid="terminal-open-remote-files"
                @click="handleToggleActiveTabSftpDock"
              >
                <FolderOpen :size="16" />文件传输
              </button>
              <template v-else>
                <button
                  v-if="activeTab.kind === 'local-user' && allowSudo"
                  type="button"
                  class="button"
                  :disabled="
                    sudoBusy ||
                    !canConnect ||
                    !hostAgentConnected ||
                    activeTab.status !== 'connected'
                  "
                  :aria-description="
                    hostAgentConnected
                      ? '验证后在新标签中打开本机 root 终端'
                      : 'HostAgent 未连接，无法提权'
                  "
                  data-testid="terminal-elevate"
                  @click="elevateLocalSession"
                >
                  <Shield :size="14" />提权
                </button>
                <button
                  v-if="isSudoElevated"
                  type="button"
                  class="ht-revoke ht-num"
                  :disabled="sudoBusy"
                  aria-description="撤销短时授权并关闭本窗口的所有 root 会话"
                  @click="handleRevokeSudo"
                >
                  退出提权 {{ sudoCountdownLabel }}
                </button>
              </template>
              <div class="ht-tools">
                <button
                  type="button"
                  class="ht-icon"
                  aria-label="复制选中文本"
                  @click="copyActiveSelection"
                >
                  <ClipboardCopy :size="16" />
                </button>
                <button
                  type="button"
                  class="ht-icon"
                  aria-label="粘贴"
                  @click="pasteToActiveTerminal"
                >
                  <ClipboardPaste :size="16" />
                </button>
                <button
                  type="button"
                  class="ht-icon"
                  aria-label="清屏"
                  @click="clearActiveTerminal"
                >
                  <Eraser :size="16" />
                </button>
                <button
                  type="button"
                  class="ht-icon"
                  aria-label="重连"
                  @click="reconnectTab(activeTab.id)"
                >
                  <RotateCw :size="16" />
                </button>
              </div>
            </div>
            <div class="ht-panes-container">
              <TerminalTabPane
                v-for="tab in tabs"
                :key="tab.id"
                :ref="(el) => setPaneRef(tab.id, el)"
                :tab="tab"
                :active="activeTabId === tab.id"
                :theme-mode="resolvedThemeMode"
                :font-size="terminalFontSize"
                :issue-ticket="(size) => issueTicketForTab(tab, size)"
                @state-change="handleTabStateChange"
                @request-reconnect="(id) => reconnectTab(id)"
                @request-close="closeTab"
                @untrusted-host-key="handleTerminalUntrustedHostKey"
                @fingerprint-verified="handleTerminalFingerprintVerified"
              />
            </div>
            <TerminalSftpDock
              v-if="activeTab?.kind === 'remote-ssh' && activeTab.remoteHostId"
              v-model:open="sftpDockOpen"
              :client="client"
              :host-id="activeTab.remoteHostId"
              :host-label="activeTab.title"
              :default-remote-path="activeTab.cwd"
              :preferred-local-path="sftpPreferredLocalPath"
              :preferred-remote-path="sftpPreferredRemotePath"
              :preferred-remote-nonce="sftpPreferredRemoteNonce"
              :host-refresh-nonce="sftpHostRefreshNonce"
              :permission-nonce="sftpPermissionNonce"
              :max-dock-height="maxSftpDockHeight"
              @update:open="setSftpDockOpen"
              @probe-fingerprint="handleProbeFingerprintById"
            />
            <footer v-if="activeTab" class="ht-footer ht-num">
              <span v-if="activeTab.latencyMs !== null">{{ activeTab.latencyMs }} ms</span>
              <span class="ht-spacer" />
              <span>{{ activeTab.kind === "remote-ssh" ? "SSH" : "本机" }}</span>
              <span>UTF-8</span><span class="ht-ellipsis">{{ activeTab.activeShell }}</span>
              <span>{{ activeTab.cols }} × {{ activeTab.rows }}</span>
              <div class="ht-tools">
                <button
                  type="button"
                  class="ht-icon"
                  :disabled="terminalFontSize <= MIN_TERMINAL_FONT_SIZE"
                  aria-label="缩小字号"
                  @click="changeFontSize(-1)"
                >
                  <Minus :size="14" />
                </button>
                {{ terminalFontSize }}px
                <button
                  type="button"
                  class="ht-icon"
                  :disabled="terminalFontSize >= MAX_TERMINAL_FONT_SIZE"
                  aria-label="放大字号"
                  @click="changeFontSize(1)"
                >
                  <Plus :size="14" />
                </button>
              </div>
            </footer>
          </div>

          <AppPageTransition
            v-show="!activeTab"
            class="ht-overview-transition"
            :page-key="overviewPageKey"
            direction="vertical"
          >
            <div class="ht-overview-shell" data-testid="remote-hosts-overview-view">
              <div class="ht-toolbar">
                <label class="ht-search-form">
                  <Search :size="16" />
                  <input
                    v-model="overviewSearch"
                    type="search"
                    placeholder="搜索主机名、地址或用户名"
                    aria-label="搜索远程主机"
                    data-testid="overview-host-search"
                  />
                </label>
                <span class="ht-spacer" />
                <button
                  type="button"
                  class="ht-icon"
                  aria-label="刷新主机"
                  :disabled="loadingCatalog"
                  @click="refreshAllCatalogs"
                >
                  <RefreshCw :size="16" />
                </button>
                <button
                  v-if="canManageRemote"
                  type="button"
                  class="button primary"
                  data-testid="overview-add-remote-host"
                  @click="openCreateRemoteHostModal"
                >
                  <Plus :size="16" />新增主机
                </button>
              </div>

              <div class="ht-grid-wrap">
                <OverviewGrid @vue:mounted="showCachedHosts">
                  <template #host="{ row }">
                    <button
                      type="button"
                      class="ht-host"
                      :aria-description="hostTooltip(row)"
                      :disabled="!canConnect"
                      @click="openRemoteHostTab(row)"
                    >
                      <Server :size="16" /><span class="ht-ellipsis">{{ row.name }}</span>
                    </button>
                  </template>
                  <template #endpoint="{ row }">
                    <span class="ht-mono">
                      {{ compactGrid ? formatHostEndpoint(row) : row.host + ":" + row.port }}
                    </span>
                  </template>
                  <template #username="{ row }"
                    ><span>{{ row.username }}</span></template
                  >
                  <template #osSummary="{ row }">
                    <span>{{ row.lastOsSummary?.split(" · ")[0] || "—" }}</span>
                  </template>
                  <template #fingerprint="{ row }">
                    <span class="ht-fingerprint">
                      <CircleCheck
                        v-if="row.pinnedFingerprint"
                        class="ht-trusted"
                        :size="16"
                      /><CircleHelp class="ht-unverified" v-else :size="16" />
                      {{ row.pinnedFingerprint ? "已信任" : "待核验" }}
                    </span>
                  </template>
                  <template #actions="{ row }">
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        :disabled="!canConnect"
                        @click="openRemoteHostTab(row)"
                      >
                        连接
                      </button>
                      <button
                        type="button"
                        class="table-row-action"
                        @click="handleOpenRemoteFilesForHost(row)"
                      >
                        文件传输
                      </button>
                      <button
                        type="button"
                        class="table-row-action"
                        :disabled="!canConnect || probingHostId === row.id"
                        @click="handleProbeRemoteHost(row)"
                      >
                        {{ probingHostId === row.id ? "探测中…" : "探测" }}
                      </button>
                      <button
                        v-if="canManageRemote"
                        type="button"
                        class="table-row-action"
                        @click="openEditRemoteHostModal(row)"
                      >
                        编辑
                      </button>
                      <button
                        v-if="canManageRemote"
                        type="button"
                        class="table-row-action"
                        data-danger="true"
                        @click="requestDeleteRemoteHost(row)"
                      >
                        删除
                      </button>
                    </div>
                  </template>
                </OverviewGrid>
              </div>
              <footer class="ht-footer ht-num">
                <span>共 {{ filteredHosts.length }} 台主机</span>
                <span class="ht-spacer" />
                <span>{{ tabs.length }} 个会话</span>
              </footer>
            </div>
          </AppPageTransition>
        </section>
      </div>
    </template>

    <section v-else-if="ready && !canRead" class="ht-empty-screen">
      <EmptyState
        icon="lucide:shield-off"
        :title="operationMessage('readDeniedTitle')"
        :description="operationMessage('readDeniedDesc')"
      />
    </section>

    <AppLoadingOverlay :visible="appLoading.visible.value" :text="appLoading.text.value" />

    <RemoteHostFormModal
      :open="hostEditorOpen"
      :busy="hostEditorBusy"
      :editing="hostEditorEditing"
      :initial="hostEditorInitial"
      :secret-options="secretOptions"
      :existing-groups="existingGroups"
      @cancel="hostEditorOpen = false"
      @refresh-secrets="loadSecretOptionsQuietly"
      @submit="handleSubmitRemoteHost"
    />

    <TofuFingerprintModal
      :prompt="tofuPrompt"
      :busy="tofuBusy"
      :can-manage-remote="canManageRemote"
      @cancel="tofuPrompt = null"
      @trust="handleConfirmTofuTrust"
    />

    <ProbeResultModal
      :snapshot="probeSnapshot"
      :can-connect="canConnect"
      @close="probeSnapshot = null"
      @open-terminal="handleOpenTerminalFromProbe"
    />
  </main>
</template>
