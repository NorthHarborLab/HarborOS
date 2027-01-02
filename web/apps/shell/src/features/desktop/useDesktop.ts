import { embeddedWindowDrag } from "./embeddedWindowDrag";
import { createStreamTicket, createSessionClipboard, intentParams } from "./portals";
import { createFileDialogs } from "../dialogs/fileDialogs";
import { createSecretDialogs } from "../dialogs/secretDialogs";
import { createMonitorHub } from "../hostMonitor/stream";
import { createWidgets } from "./widgets";
import { createSnowflakeId } from "@desktop/core";
import {
  canUseScheduledTaskManagement,
  createScheduledTaskManagementBridge,
} from "../scheduledTasks/bridge";
import { createDesktopTaskService, type DesktopTaskService } from "../tasks/service";
import { createServerTaskProviders } from "../tasks/providers";
import { createServerTaskService } from "../tasks/serverService";
import { SERVER_TASK_CHANGED_EVENT } from "../tasks/events";
import type { ServerTaskResource } from "../tasks/models";
import { useDesktopTaskStore } from "../tasks/store";
import { createCommandRegistry } from "../commands/commandRegistry";
import type {
  DesktopNavigationDirection,
  DesktopAppIntentEnvelope,
  DesktopChoreographyPlan,
  DesktopCompanionState,
  DesktopOpenParams,
  DesktopPresenceSnapshot,
  DesktopFoundationAdminBridgeKind,
  DesktopStorageAdminKind,
} from "@desktop/contracts";
import { createResourceQueryBridge } from "../resourceQuery/bridge";
import { createOptionCache } from "../resourceQuery/optionCache";
import { createSelfServiceBridge } from "../selfService/bridge";
import { createSystemStatusBridge } from "../systemStatus/bridge";
import { createSudoBridge } from "../sudo/bridge";
import { useSudoStore } from "../sudo/store";
import { canUseHostServices, createHostServicesBridge } from "../hostServices/bridge";
import { canUseHostPackages, createHostPackagesBridge } from "../hostPackages/bridge";
import { canUseHostFirewall, createHostFirewallBridge } from "../hostFirewall/bridge";
import { canUseHostLadder, createHostLadderBridge } from "../hostLadder/bridge";
import { canUseHostTerminal, createHostTerminalBridge } from "../hostTerminal/bridge";
import { canUseHostDocker, createHostDockerBridge } from "../hostDocker/bridge";
import { canUseHostMonitor, createHostMonitorBridge } from "../hostMonitor/bridge";
import { canUseHostPorts, createHostPortsBridge } from "../hostPorts/bridge";
import { canUseHostGateway, createHostGatewayBridge } from "../hostGateway/bridge";
import { canUseHostLogs, createHostLogsBridge } from "../hostLogs/bridge";
import { canUseHostBackup, createHostBackupBridge } from "../hostBackup/bridge";
import { canUseHostDisks, createHostDisksBridge } from "../hostDisks/bridge";
import {
  canUseDevWorkbench,
  createDevWorkbenchBridge,
  devWorkbenchMediaPolicy,
} from "../devWorkbench/bridge";
import { canUseDevEditor, createDevEditorBridge } from "../devEditor/bridge";
import { canUseDevDatabase, createDevDatabaseBridge } from "../devDatabase/bridge";
import { canUseDevApiClient, createDevApiClientBridge } from "../devApiClient/bridge";
import { canUseHostSftp, createHostSftpBridge } from "../hostSftp/bridge";
import { getShellLabels } from "../settings/i18n";
import { createAiManagementBridge, canUseAiManagement } from "../aiAdmin/bridge";
import { canUseSecretManagement, createSecretManagementBridge } from "../secretManagement/bridge";
import {
  createFoundationManagementBridge,
  canUseFoundationManagement,
} from "../foundationAdmin/bridge";
import { canUseBuckets, createBucketsBridge } from "../buckets/bridge";
import { canUseStorageAdmin, createStorageAdminBridge } from "../storageAdmin/bridge";
import {
  canUseNotificationsAdmin,
  createNotificationsAdminBridge,
} from "../notificationsAdmin/bridge";
import {
  canUseIdentityAdministration,
  createIdentityAdministrationBridge,
} from "../identityAdministration/bridge";
import { canUseAuditManagement, createAuditManagementBridge } from "../audit/bridge";
import {
  canUsePermissionManagement,
  createPermissionManagementBridge,
} from "../permissions/bridge";
import { canUseUserManagement, createUserManagementBridge } from "../users/bridge";
import { snapBounds, snapWindow, type SnapSide } from "@desktop/core";
import { executeChoreography, getDesktopTopology } from "./choreographer";
import { createPresenceSampler } from "./presenceSampler";
import {
  decideCompanionProposal,
  getCompanionSnapshot,
  mistyberryMindMediaPolicy,
  reportDesktopPresence,
} from "../companion/api";
import type { CompanionProposalDecision, CompanionProposalDto } from "../companion/types";
import { useGovernanceStore } from "../governance/store";
import { refreshWindowPresentation } from "./runtimePresentation";
import { useWorkspace } from "./useWorkspace";
import { restoreWindow, type WorkspaceWindow } from "./workspace";
import { useDesktopEdits } from "./useDesktopEdits";
import {
  computed,
  nextTick,
  onBeforeUnmount,
  reactive,
  ref,
  shallowReactive,
  shallowRef,
  watch,
} from "vue";
import {
  canOpenApp,
  clampBounds,
  createWindow,
  maximizeWindow,
  parseConfig,
  TASKBAR_HEIGHT,
} from "@desktop/core";
import type {
  AppManifest,
  Bounds,
  DesktopConfig,
  DesktopWindow as CoreWindow,
} from "@desktop/core";
import type {
  DesktopContext,
  DesktopDataInvalidation,
  DesktopWindowToolbarItem,
  DesktopPushState,
  StorageService,
  StorageStatus,
} from "@desktop/contracts";
import {
  createDesktopHost,
  createResourceScope,
  bindDesktopFrameworkStorage,
  type ResourceScope,
} from "@desktop/sdk";
import { setDesktopTimeZone } from "@desktop/ui/dateTime";
import { createStorageService, resetAccountStorage, type StorageIdentity } from "@desktop/storage";
import {
  clearModulePermissionCache,
  createModulePermissionCache,
} from "../permissions/moduleCache";
import { desktopOperationSource, registerDesktopRequestOrigin, request } from "../auth/api";
import { createAccountPermissionCache } from "../permissions/accountCache";
import { createDesktopPushConnection } from "../push/connection";
import type { DesktopPushEvent } from "../push/api";
import { canReceiveResourceChange } from "../push/moduleRouting";
import { useDataUpdateStore } from "./dataUpdateStore";
import { useDesktopStorageCoordinator } from "../localData/desktopStorageSync";
import { useAuthStore } from "../auth/store";
import { getPreferences } from "../preferences/api";
import { usePreferences } from "../preferences/usePreferences";
import { useNotificationStore } from "../notifications/store";
import { useDesktopFeedbackStore } from "../feedback/store";
import { cloneLayout, emptyLayout, reconcileLayout, type DesktopLayout } from "./layout";
import { gridColumns, layoutKey, screenResolution } from "./gridSettings";
import { forScreen, readScreenLayouts } from "./screenLayouts";
import { createCommonServices } from "../common/service";

import { canUseModulePermission, notificationModuleId } from "./moduleAccess";
import { canUseProfile, createProfileBridge } from "../profile/bridge";
import { loadGridExportFields } from "./gridExportPolicy";
import { useDesktopTheme } from "../preferences/useDesktopTheme";
import { isBuiltin, parseDesktopApps, withBuiltins } from "../builtins/registry";
import { createEnumDictionariesBridge } from "./enumDictionaries";

// Detached controls and coordinates are local to the Shell, outside the saved application layout.
export interface DesktopWindow extends CoreWindow {
  toolbar?: DesktopWindowToolbarItem[];
  toolbarPinned?: boolean;
  toolbarPosition?: { x: number; y: number };
}

interface Runtime {
  receiveIntent?: (intent: DesktopAppIntentEnvelope) => void;
  pendingIntents?: DesktopAppIntentEnvelope[];
  pendingCommands?: string[];
  src: string;
  context: DesktopContext;
  host?: ReturnType<typeof createDesktopHost>;
  storage: StorageService;
  timer?: () => void;
  resources: ResourceScope;
  connection?: ResourceScope;
  releaseConnection?: () => void;
  restoreHeader?: () => void;
  notificationId?: string;
  customTitle?: boolean;
  refreshPermissions?: () => Promise<void>;
}
const errorText = (error: unknown) => (error instanceof Error ? error.message : "操作失败，请重试");
const limitsIntent = "ai.budgets.open";
const limitsHost = "builtin-ai-limits";

const routeHost = "builtin-ai-routing";
const routeIntent = "ai.routing.open";
export type RoutingView = "settings" | "playground" | "invocations";

export function useDesktop(openAiLimits?: () => void, openRouting?: (view: RoutingView) => void) {
  let taskService: DesktopTaskService | undefined;
  const taskStore = useDesktopTaskStore();
  const commandRegistry = createCommandRegistry();
  const commandRequest = ref({ query: "", sequence: 0 });
  const recentAppIds = ref<string[]>([]);
  const auth = useAuthStore();
  const sudo = useSudoStore();
  const fileDialogs = createFileDialogs();
  const secretDialogs = createSecretDialogs();
  const clipboard = createSessionClipboard();
  const notifications = useNotificationStore();
  const feedback = useDesktopFeedbackStore();
  const dataUpdates = useDataUpdateStore();
  const accountPermissions = createAccountPermissionCache();
  const optionCache = createOptionCache();
  const pushState = shallowRef<DesktopPushState>({ connected: false, resources: [] });
  const governance = useGovernanceStore();
  const companionState = shallowRef<DesktopCompanionState | undefined>(undefined);
  const companionProposals = shallowRef<CompanionProposalDto[]>([]);
  let companionStateServerBacked = false;
  let lastPresenceSentAt = 0;
  let lastPresenceSentState = "";
  async function refreshCompanionSnapshot() {
    if (!auth.authenticated) return;
    try {
      const snap = await getCompanionSnapshot();
      companionProposals.value = Array.isArray(snap.proposals) ? snap.proposals : [];
      governance.setBadgeCounts(snap.pendingApprovals, snap.unresolvedOperations);
      if (snap.state) {
        companionStateServerBacked = true;
        companionState.value = {
          appId: snap.state.appId,
          status: snap.state.status,
          summary: snap.state.summary ?? undefined,
          badgeText: snap.state.badgeText ?? undefined,
          updatedAt: new Date(snap.state.updatedAtMs || Date.now()).toISOString(),
        };
      } else if (companionStateServerBacked) {
        companionStateServerBacked = false;
        companionState.value = undefined;
      }
    } catch {
      // Keep existing local state when snapshot endpoint is unavailable.
    }
  }
  async function decideProposal(proposalId: string, decision: CompanionProposalDecision) {
    try {
      await decideCompanionProposal(proposalId, decision);
      companionProposals.value = companionProposals.value.filter(
        (item) => item.proposalId !== proposalId,
      );
      await refreshCompanionSnapshot();
    } catch (reason) {
      message(reason);
    }
  }
  async function arrangeProposal(proposal: CompanionProposalDto) {
    if (proposal.choreographyJson) {
      try {
        const plan = JSON.parse(proposal.choreographyJson) as DesktopChoreographyPlan;
        await choreograph(plan);
      } catch (reason) {
        message(reason);
        return;
      }
    }
    await decideProposal(proposal.proposalId, "accept");
  }
  const presenceSampler = createPresenceSampler({
    onChange(snapshot) {
      presenceSnapshot.value = snapshot;
      if (!auth.authenticated || status.value !== "ready") return;
      const nowMs = Date.now();
      if (snapshot.state !== lastPresenceSentState || nowMs - lastPresenceSentAt >= 15_000) {
        lastPresenceSentState = snapshot.state;
        lastPresenceSentAt = nowMs;
        void reportDesktopPresence({
          state: snapshot.state,
          idleSeconds: snapshot.idleSeconds,
          windowFocused: snapshot.windowFocused,
        }).catch(() => {});
      }
    },
  });
  const presenceSnapshot = shallowRef<DesktopPresenceSnapshot>(presenceSampler.getSnapshot());
  const windows = reactive<DesktopWindow[]>([]);
  const apps = ref<AppManifest[]>([]);
  const layout = ref<DesktopLayout>(emptyLayout());
  const resolution = ref(screenResolution());
  let layouts = new Map<string, DesktopLayout>();
  let layoutWrites: Promise<void> = Promise.resolve();
  const config = shallowRef<DesktopConfig>();
  const allowedAppOrigins = computed(() => config.value?.allowedAppOrigins ?? []);
  const status = ref<"loading" | "ready" | "failed">("loading");
  const error = ref("");
  const storageStatus = ref<StorageStatus>();
  const storageRows = ref<{ id: string; name: string; status: StorageStatus }[]>([]);
  const storageOpen = ref(false);
  const storageMaintenanceBusy = ref(false);
  let maintenanceEpoch = 0;
  const lockRequested = ref(false);
  const identity = computed(() =>
    auth.user && config.value
      ? { accountId: auth.user.id, environmentId: config.value.environment }
      : undefined,
  );
  let systemStorage: StorageService | undefined;
  const lockStorage = shallowRef<StorageService>();
  const calendarStorage = shallowRef<StorageService>();
  let releaseFrameworkStorage: (() => void) | undefined;
  let generation = 0;
  let z = 10;
  let refreshing = false;
  let disposed = false;
  let locked = false;
  let refreshController: AbortController | undefined;
  let catalogController: AbortController | undefined;
  const boundsTimers = new Map<string, ReturnType<typeof setTimeout>>();
  const runtimes = shallowReactive(new Map<string, Runtime>());
  const preferenceState = usePreferences({
    storage: () => systemStorage,
    epoch: () => generation,
    current: (epoch) => current(epoch),
    onError: (reason) => message(reason),
    confirm: (content) => feedback.question(content),
  });
  const {
    preferences,
    background,
    syncError,
    saving,
    pending,
    preferencesOpen,
    persistPreferences,
    pin: pinPreference,
    unpin: unpinPreference,
    reorder,
    reloadPreferences,
  } = preferenceState;
  const edits = useDesktopEdits({
    read: () => ({ layout: layout.value, pins: preferences.value.shortcutAppIds }),
    write: (snapshot) => {
      preferenceState.replaceShortcuts(snapshot.pins);
      updateLayout(snapshot.layout, false);
    },
  });
  function pin(app: AppManifest) {
    if (!canOpenApp(app, auth.permissions) || preferences.value.shortcutAppIds.includes(app.id))
      return;
    edits.record();
    pinPreference(app);
  }
  function unpin(id: string) {
    if (!preferences.value.shortcutAppIds.includes(id)) return;
    edits.record();
    unpinPreference(id);
  }
  function applyDesktopEdit(value: DesktopLayout, unpinIds: string[]) {
    edits.record();
    preferenceState.replaceShortcuts(
      preferences.value.shortcutAppIds.filter((id) => !unpinIds.includes(id)),
    );
    updateLayout(value, false);
  }
  const theme = useDesktopTheme(preferences);
  watch(theme, (value) => {
    for (const runtime of runtimes.values()) {
      runtime.context.theme = value.mode;
      runtime.context.accentColor = value.accentColor;
      runtime.host?.emitTheme(value);
    }
  });
  const availableApps = computed(() =>
    apps.value.filter((app) => canOpenApp(app, auth.permissions)),
  );
  const shortcuts = computed(() =>
    preferences.value.shortcutAppIds.flatMap((id) => {
      const app = availableApps.value.find((entry) => entry.id === id);
      return app ? [app] : [];
    }),
  );
  const viewport = () => ({ width: window.innerWidth, height: window.innerHeight });
  const current = (expected: number) => !disposed && generation === expected && auth.authenticated;
  function message(value: unknown) {
    error.value = errorText(value);
  }
  async function readCatalog(signal?: AbortSignal) {
    if (!config.value) throw new Error("桌面配置尚未加载");
    const baseUrl = config.value.catalogUrl;
    const preferredLocale = auth.user?.preferredLocale;
    const catalogUrl =
      (preferredLocale === "zh-CN" || preferredLocale === "en-US") && !/[?&]locale=/.test(baseUrl)
        ? `${baseUrl}${baseUrl.includes("?") ? "&" : "?"}locale=${encodeURIComponent(preferredLocale)}`
        : baseUrl;
    return parseDesktopApps(
      await request(catalogUrl, { signal }),
      config.value,
      location.origin,
      auth.permissions,
    );
  }
  // Ready sends initial visibility. Only subsequent minimization changes need an event.
  watch(
    () => new Map(windows.map((item) => [item.id, !item.minimized])),
    (next, previous) => {
      for (const [id, visible] of next)
        if (previous.has(id) && previous.get(id) !== visible)
          runtimes.get(id)?.host?.emitVisibility(visible);
    },
  );
  const workspace = useWorkspace({
    identity: () => identity.value,
    windows,
    apps: () => availableApps.value,
    storage: () => systemStorage,
    locked: () => locked,
    open: (app, saved) => open(app, undefined, saved),
    reorder: reorderWindows,
    error: message,
  });
  const commonServices = createCommonServices({
    storage: () => systemStorage,
    environmentId: () => config.value?.environment ?? "unknown",
    desktopVersion: () => "1.0.10",
    apps: () => availableApps.value,
    windows,
    layout: () => layout.value,
    updateLayout: (value) => updateLayout(value),
    open,
    close,
    reorder: reorderWindows,
    confirm: (content, title, confirmText) => feedback.question(content, title, confirmText),
    emitReminder(value) {
      for (const runtime of runtimes.values())
        if (runtime.context.appId === value.appId) runtime.host?.emitReminder(value);
    },
    emitInvalidation(value) {
      for (const runtime of runtimes.values()) runtime.host?.emitDataInvalidation(value);
    },
    storageStatus: () => (storageStatus.value ? { ...storageStatus.value } : null),
  });
  const controlResources = new Set(["permissions", "catalog", "preferences", "session"]);
  const queuedControls = new Set<string>();
  function invalidate(
    value: DesktopDataInvalidation,
    permission?: Pick<DesktopPushEvent, "permissionResource" | "permissionAction">,
  ) {
    optionCache.clear();
    const sourceInstanceId = value.sourceInstanceId ?? desktopOperationSource(value.operationId);
    const canReceive = (running: AppManifest) =>
      canReceiveResourceChange({
        running,
        installed: apps.value.find((app) => app.id === running.id),
        permissions: auth.permissions,
        resource: value.resource,
        replay: value.reason === "replay",
        ...permission,
      });
    for (const item of windows) {
      if (canReceive(item.app))
        runtimes.get(item.id)?.host?.emitDataInvalidation({ ...value, sourceInstanceId });
    }
    widgets.forEachFrame((app, host) => {
      if (canReceive(app)) host.emitDataInvalidation({ ...value, sourceInstanceId });
    });
  }
  function pushedEvent(event: DesktopPushEvent) {
    if (event.type === "session.revoked") {
      auth.clear();
      return;
    }
    if (event.type === "heartbeat") return;
    if (
      event.resource === "os.companion.updated" ||
      event.resource === "os.companion.decided" ||
      event.resource === "os.governance.updated" ||
      event.resource === "companion" ||
      event.resource === "governance"
    ) {
      void refreshCompanionSnapshot();
      if (governance.open && (event.resource?.includes("governance") ?? false)) {
        void governance.refresh();
      }
      return;
    }
    if (event.type === "task.changed" && event.resource) refreshServerTasks(event.resource);
    if (event.resource === "memo-reminders") {
      window.dispatchEvent(new CustomEvent("mistyberry:memo-reminders-changed"));
      return;
    }
    if (event.type === "reset") {
      for (const resource of controlResources) queuedControls.add(resource);
      const affected = new Set(event.resources ?? pushState.value.resources);
      const running = new Set(windows.map((item) => item.app));
      widgets.forEachFrame((app) => running.add(app));
      for (const app of running)
        for (const permission of [...app.permissions, ...(app.optionalPermissions ?? [])])
          if (/\/(read|list)$/u.test(permission))
            affected.add(permission.slice(0, permission.lastIndexOf("/")));
      for (const grid of dataUpdates.entries)
        for (const resource of grid.resources) affected.add(resource);
      for (const resource of affected)
        if (!controlResources.has(resource))
          invalidate({
            resource,
            eventId: `${event.eventId}:${resource}`,
            cursor: event.cursor,
            sourceAppId: "",
            occurredAt: event.occurredAt,
            reason: "replay",
          });
    } else if (event.resource && controlResources.has(event.resource))
      queuedControls.add(event.resource);
    else if (event.resource)
      invalidate(
        {
          resource: event.resource,
          eventId: event.eventId,
          cursor: event.cursor,
          sourceAppId: "",
          occurredAt: event.occurredAt,
          taskId: event.taskId,
          resourceVersion: event.resourceVersion,
          operationId: event.operationId,
          reason: "changed",
        },
        event,
      );
    if (queuedControls.size) void refresh([...queuedControls]);
  }
  const monitorHub = createMonitorHub(() => push.resubscribe());
  const widgets = createWidgets({
    layout: () => layout.value,
    update: updateLayout,
    apps: () => availableApps.value,
    identity: () => identity.value,
    active: () => !locked && current(generation) && status.value === "ready",
    permissions: () => auth.permissions,
    generation: () => generation,
    theme: () => theme.value,
    timeZone: () => preferences.value.timeZone,
    wrapStorage: (appId, base) => storageCoordinator.createSyncedStorage(appId, base),
    monitor: monitorHub,
    pushState: () => pushState.value,
    open,
    confirm: (text) => feedback.question(text),
  });
  watch(
    () => preferences.value.timeZone,
    (zone) => {
      setDesktopTimeZone(zone);
      for (const runtime of runtimes.values()) {
        runtime.context.timeZone = zone;
        runtime.host?.emitTimeZone(zone);
      }
      widgets.forEachFrame((_, host) => host.emitTimeZone(zone));
    },
    { immediate: true },
  );
  watch(
    () => auth.user?.preferredLocale,
    (locale) => {
      if (!locale) return;
      for (const runtime of runtimes.values()) {
        runtime.context.locale = locale;
        runtime.host?.emitLocale(locale);
      }
      widgets.forEachFrame((_, host) => host.emitLocale(locale));
    },
  );
  watch(
    availableApps,
    (list) => {
      for (const app of list) {
        const key = `static:${app.id}`;
        if (!app.commands?.length) {
          commandRegistry.remove(key);
          continue;
        }
        commandRegistry.register(
          key,
          app.id,
          app.commands.map((cmd) => ({
            id: cmd.id,
            title: cmd.title,
            keywords: cmd.keywords ?? [],
          })),
          (commandId) => {
            void (async () => {
              const target = availableApps.value.find((candidate) => candidate.id === app.id);
              if (!target) return;
              const existing = windows.find((win) => win.app.id === target.id);
              if (existing) {
                focus(existing);
                const rt = runtimes.get(existing.id);
                if (existing.status === "ready" && rt?.host) {
                  rt.host.emitCommand(commandId);
                } else if (rt) {
                  (rt.pendingCommands ??= []).push(commandId);
                }
                return;
              }
              await open(target);
              const opened = windows.find((win) => win.app.id === target.id);
              if (!opened) return;
              const rt = runtimes.get(opened.id);
              if (opened.status === "ready" && rt?.host) {
                rt.host.emitCommand(commandId);
              } else if (rt) {
                (rt.pendingCommands ??= []).push(commandId);
              }
            })();
          },
        );
      }
    },
    { immediate: true },
  );
  watch(availableApps, () => monitorHub.sync());
  const push = createDesktopPushConnection({
    monitorHeader: monitorHub.header,
    monitor: monitorHub.receive,
    monitorDisconnected: monitorHub.disconnect,
    active: () => !disposed && auth.authenticated && status.value === "ready",
    state(value) {
      pushState.value = value;
      widgets.forEachFrame((_, host) => host.emitPushState(value));
      if (!value.connected) notifications.useUnifiedStream(false);
      for (const runtime of runtimes.values()) {
        runtime.context.pushState = value;
        runtime.host?.emitPushState(value);
      }
    },
    event: pushedEvent,
    invalidate(event) {
      invalidate({
        resource: event.resource,
        eventId: event.eventId,
        cursor: "",
        sourceAppId: "",
        occurredAt: event.occurredAt,
        reason: "changed",
      });
    },
    notificationCursor: notifications.streamCursor,
    notification(event) {
      notifications.useUnifiedStream(true);
      notifications.applyEvent(event);
    },
    reconcile(value, changed) {
      for (const entry of changed) {
        const resource = entry.resource;
        refreshServerTasks(resource);
        if (controlResources.has(resource)) queuedControls.add(resource);
        else
          invalidate(
            {
              resource,
              eventId: `version:${value.cursor}:${JSON.stringify([resource, entry.permissionResource, entry.permissionAction, entry.taskId])}`,
              cursor: value.cursor,
              sourceAppId: "",
              occurredAt: new Date().toISOString(),
              reason: "replay",
              taskId: entry.taskId,
            },
            entry,
          );
      }
      if (queuedControls.size) void refresh([...queuedControls]);
    },
    error: message,
  });
  const storageCoordinator = useDesktopStorageCoordinator({
    identity: () => identity.value,
    onHydrated: async () => {
      if (status.value !== "ready" || !systemStorage) return;
      const expected = generation;
      const restored = await readScreenLayouts(systemStorage);
      if (!current(expected)) return;
      activateLayouts(restored);
      const recent = await systemStorage.get<string[]>("command-recents:v1");
      if (!current(expected)) return;
      recentAppIds.value = Array.isArray(recent?.value)
        ? recent.value.filter((id) => typeof id === "string").slice(0, 12)
        : [];
      await commonServices.initialize();
      if (!current(expected)) return;
      workspace.reset();
      for (const item of [...windows]) close(item, true);
      await workspace.load(true);
      await inspectStorage();
    },
  });
  async function initialize() {
    edits.clear();
    const expected = ++generation;
    status.value = "loading";
    error.value = "";
    catalogController?.abort();
    refreshController?.abort();
    refreshController = new AbortController();
    try {
      const response = await fetch("/desktop-config.json", {
        cache: "no-store",
        signal: refreshController.signal,
      });
      if (!response.ok) throw new Error("无法加载桌面配置");
      const nextConfig = parseConfig((await response.json()) as unknown, location.href);
      if (!current(expected)) return;
      config.value = nextConfig;
      const [catalog, prefs] = await Promise.all([
        readCatalog(refreshController.signal).catch((reason) => {
          if (current(expected)) message(reason);
          return withBuiltins([]);
        }),
        getPreferences(),
      ]);
      if (!current(expected) || !auth.user) return;
      apps.value = catalog;
      preferences.value = prefs;
      setDesktopTimeZone(prefs.timeZone);
      taskStore.reset();
      await taskService?.dispose();
      releaseFrameworkStorage?.();
      systemStorage?.dispose?.();
      lockStorage.value?.dispose?.();
      calendarStorage.value?.dispose?.();
      const owner = { accountId: auth.user.id, environmentId: nextConfig.environment };
      // Hydrate the entire account snapshot into local SQLite BEFORE reading layout/recents/lock/windows.
      await storageCoordinator.hydrateOnLogin(owner);
      if (!current(expected) || !auth.user) return;
      const rawSystemStorage = createStorageService({ ...owner, appId: "__desktop__" });
      systemStorage = storageCoordinator.createSyncedStorage("__desktop__", rawSystemStorage);
      lockStorage.value = storageCoordinator.createSyncedStorage(
        "builtin-lock",
        createStorageService({ ...owner, appId: "builtin-lock" }),
      );
      calendarStorage.value = storageCoordinator.createSyncedStorage(
        "builtin-calendar",
        createStorageService({ ...owner, appId: "builtin-calendar" }),
      );
      releaseFrameworkStorage = bindDesktopFrameworkStorage(systemStorage);
      taskService = createDesktopTaskService({
        storage: systemStorage,
        canOpenApp: (id) => !locked && availableApps.value.some((app) => app.id === id),
        async openApp(id, params) {
          const app = availableApps.value.find((entry) => entry.id === id);
          if (locked || !app) throw new Error("应用不存在或未授权");
          await open(app, params);
        },
      });
      const serverTasks = createServerTaskService({
        storage: systemStorage,
        permissions: () => auth.permissions,
        providers: createServerTaskProviders({ permissions: () => auth.permissions }),
      });
      taskStore.bind(taskService, serverTasks);
      await systemStorage.set("preferences", prefs, { ttlMs: null });
      await systemStorage.set("permissions", auth.permissions, { ttlMs: 60_000 });
      if (!current(expected)) return;
      const localStatus = await systemStorage.status();
      if (!current(expected)) return;
      storageStatus.value = localStatus;
      const restored = await readScreenLayouts(systemStorage);
      if (!current(expected)) return;
      activateLayouts(restored);
      const recent = await systemStorage.get<string[]>("command-recents:v1");
      if (!current(expected)) return;
      recentAppIds.value = Array.isArray(recent?.value)
        ? recent.value.filter((id) => typeof id === "string").slice(0, 12)
        : [];
      await commonServices.initialize();
      if (!current(expected)) return;
      status.value = "ready";
      push.start();
      await workspace.load();
      if (current(expected)) {
        presenceSampler.start();
        void refreshCompanionSnapshot();
      }
    } catch (reason) {
      if (current(expected)) {
        status.value = "failed";
        message(reason);
      }
    }
  }
  function activateLayouts(next: Map<string, DesktopLayout>) {
    layouts = next;
    resolution.value = screenResolution();
    edits.clear();
    layout.value = forScreen(
      layouts,
      resolution.value,
      preferences.value.shortcutAppIds,
      innerWidth,
    );
  }
  function checkScreen() {
    if (status.value === "ready" && screenResolution() !== resolution.value)
      activateLayouts(layouts);
  }
  async function updateLayout(value: DesktopLayout, remember = true) {
    if (JSON.stringify(layout.value) === JSON.stringify(value)) return true;
    const before = layout.value;
    if (remember) edits.record();
    layout.value = cloneLayout(value);
    const snapshot = cloneLayout(value);
    const screen = resolution.value;
    const previous = layouts.get(screen);
    layouts.set(screen, snapshot);
    const expected = generation;
    const storage = systemStorage;
    let saved = false;
    layoutWrites = layoutWrites.then(async () => {
      if (!current(expected) || !storage) return;
      try {
        await storage.set(`${layoutKey}:${screen}`, snapshot, { ttlMs: null });
        saved = true;
      } catch (reason) {
        if (!current(expected)) return;
        if (layouts.get(screen) === snapshot) {
          if (previous) layouts.set(screen, previous);
          else layouts.delete(screen);
          if (resolution.value === screen) layout.value = before;
        }
        message(reason);
      }
    });
    await layoutWrites;
    return saved;
  }
  watch(
    () => [...preferences.value.shortcutAppIds],
    () => {
      if (status.value === "ready")
        updateLayout(
          reconcileLayout(
            layout.value,
            preferences.value.shortcutAppIds,
            gridColumns(innerWidth, layout.value.grid),
          ),
          false,
        );
    },
  );
  function reorderWindows() {
    const ordered = [...windows].sort(
      (a, b) => Number(a.alwaysOnTop) - Number(b.alwaysOnTop) || a.zIndex - b.zIndex,
    );
    ordered.forEach((item, index) => {
      item.zIndex = index + 10;
    });
    z = windows.length + 10;
  }
  function toggleTop(item: DesktopWindow) {
    item.alwaysOnTop = !item.alwaysOnTop;
    focus(item);
    scheduleBounds(item);
  }
  const userInteractionRevision = ref(0);
  function focus(item: DesktopWindow) {
    item.minimized = false;
    item.zIndex = ++z;
    reorderWindows();
    userInteractionRevision.value += 1;
  }
  function minimize(item: DesktopWindow) {
    if (item.minimized) return;
    item.minimized = true;
    scheduleBounds(item);
  }
  function restoreHeader(item: DesktopWindow) {
    runtimes.get(item.id)?.restoreHeader?.();
    focus(item);
  }
  function maximize(item: DesktopWindow) {
    item.compactBounds = undefined;
    maximizeWindow(item, viewport());
    focus(item);
    scheduleBounds(item);
  }
  function snap(item: DesktopWindow, side: SnapSide | "restore") {
    if (!snapWindow(item, side, viewport())) {
      message(new Error("当前屏幕不足以满足该模块的最小窗口尺寸，请扩大浏览器窗口。"));
      return;
    }
    item.compactBounds = undefined;
    focus(item);
    scheduleBounds(item);
  }
  function getTopology() {
    return getDesktopTopology(windows);
  }
  function setCompanionState(state: DesktopCompanionState) {
    companionStateServerBacked = false;
    companionState.value = { ...state };
  }
  function clearCompanionState() {
    companionStateServerBacked = false;
    companionState.value = undefined;
  }
  async function sendDesktopIntent(envelope: DesktopAppIntentEnvelope) {
    const target = availableApps.value.find((app) => app.id === envelope.appId);
    if (!target) throw new Error("target_app_unavailable");
    const opened = await open(target, intentParams(envelope));
    if (!opened) throw new Error("target_app_unavailable");
    const destination = runtimes.get(opened.id);
    if (!destination || isBuiltin(target.id)) return;
    if (opened.status === "ready" && destination.receiveIntent) destination.receiveIntent(envelope);
    else (destination.pendingIntents ??= []).push(envelope);
  }
  let choreographing = false;
  async function choreograph(plan: DesktopChoreographyPlan, checkAccess?: () => void) {
    if (choreographing) throw Object.assign(new Error("desktop_busy"), { code: "BUSY" });
    // A window opened independently while storage was loading must never be force-closed by rollback.
    const knownIds = new Set(windows.map((item) => item.id));
    const checkOpen = (existing?: DesktopWindow) => {
      checkAccess?.();
      if (existing && !knownIds.has(existing.id)) throw new Error("window_changed");
    };
    choreographing = true;
    return executeChoreography(plan, {
      viewport,
      windows,
      availableApps: () => availableApps.value,
      canOpen: (app) => app.id !== "builtin-lock" && canOpenApp(app, auth.permissions),
      openApp: (app, params) => open(app, params, undefined, checkOpen),
      closeWindow: (item, force) => close(item, force),
      focusWindow: (item) => focus(item),
      persistBounds: (item) => scheduleBounds(item),
      captureRuntime(item) {
        const runtime = runtimes.get(item.id);
        if (!runtime) return;
        const { customTitle, context } = runtime;
        const params = context.params;
        const pending = runtime.pendingIntents?.length ?? 0;
        return () => {
          runtime.customTitle = customTitle;
          context.params = params;
          runtime.pendingIntents?.splice(pending);
        };
      },
      setWindowTitle: (item, title) => {
        const runtime = runtimes.get(item.id);
        if (runtime) runtime.customTitle = true;
        item.title = title.slice(0, 120);
      },
      deliverIntent: (windowId, intent) => {
        const target = windows.find((item) => item.id === windowId);
        const runtime = runtimes.get(windowId);
        if (!target || !runtime || target.status === "failed") return false;
        if (isBuiltin(target.app.id)) return true;
        const envelope: DesktopAppIntentEnvelope = {
          appId: target.app.id,
          intent: intent.intent,
          payload: intent,
        };
        if (target.status === "ready" && runtime.receiveIntent) {
          runtime.receiveIntent(envelope);
          return true;
        }
        (runtime.pendingIntents ??= []).push(envelope);
        return true;
      },
    }).finally(() => {
      choreographing = false;
    });
  }
  function setBounds(item: DesktopWindow, bounds: Bounds, persist = true) {
    item.maximized = false;
    item.snapped = undefined;
    item.bounds = bounds;
    item.restoreBounds = { ...bounds };
    if (persist) scheduleBounds(item);
  }
  function scheduleBounds(item: DesktopWindow) {
    clearTimeout(boundsTimers.get(item.id));
    boundsTimers.set(
      item.id,
      setTimeout(() => {
        boundsTimers.delete(item.id);
        void systemStorage
          ?.set(
            `window:${item.app.id}`,
            {
              bounds: item.maximized ? item.restoreBounds : item.bounds,
              maximized: item.maximized,
              minimized: item.minimized,
              alwaysOnTop: item.alwaysOnTop,
              toolbarPinned: item.toolbarPinned,
            },
            { ttlMs: null },
          )
          .catch(message);
      }, 300),
    );
  }
  function mediaPolicy(item: DesktopWindow) {
    const installed = apps.value.find((app) => app.id === item.app.id);
    return (
      devWorkbenchMediaPolicy(item.app, installed, auth.permissions) ??
      mistyberryMindMediaPolicy(item.app, installed, auth.permissions)
    );
  }
  function source(item: DesktopWindow) {
    if (isBuiltin(item.app.id)) return "about:blank";
    return runtimes.get(item.id)?.src ?? "about:blank";
  }
  function builtinStorage(item: DesktopWindow) {
    return isBuiltin(item.app.id) ? runtimes.get(item.id)?.storage : undefined;
  }
  function builtinParams(item: DesktopWindow) {
    return isBuiltin(item.app.id) ? runtimes.get(item.id)?.context.params : undefined;
  }
  function updated(item: DesktopWindow) {
    return apps.value.some((app) => app.id === item.app.id && app.version !== item.app.version);
  }
  function rememberApp(id: string) {
    recentAppIds.value = [id, ...recentAppIds.value.filter((value) => value !== id)].slice(0, 12);
    const storage = systemStorage;
    const value = [...recentAppIds.value];
    layoutWrites = layoutWrites
      .catch(() => undefined)
      .then(async () => {
        if (storage && storage === systemStorage)
          await storage.set("command-recents:v1", value, { ttlMs: null });
      })
      .catch(message);
  }
  async function open(
    app: AppManifest,
    params?: DesktopOpenParams,
    restored?: WorkspaceWindow,
    checkBatchOpen?: (existing?: DesktopWindow) => void,
  ) {
    if (
      locked ||
      status.value !== "ready" ||
      !auth.user ||
      !config.value ||
      !canOpenApp(app, auth.permissions)
    )
      return;
    if (app.id === "builtin-lock") {
      lockRequested.value = true;
      return;
    }
    if (app.id === "mistyberry-store" && app.mbpkgBackend !== true) {
      const builtinStore = availableApps.value.find(
        (candidate) => candidate.id === "builtin-package-manager",
      );
      if (builtinStore) return open(builtinStore, params, restored, checkBatchOpen);
    }
    const existing = windows.find((w) => w.app.id === app.id);
    checkBatchOpen?.(existing);
    rememberApp(app.id);
    if (existing) {
      if (!checkBatchOpen) focus(existing);
      const runtime = runtimes.get(existing.id);
      if (params && runtime) {
        runtime.context.params = { ...params };
        runtime.host?.emitWindowOpened(params);
      }
      if (typeof params?.notificationId === "string")
        runtime?.host?.emitNotificationOpened(params.notificationId);
      return existing;
    }
    const expected = generation;
    const saved = await systemStorage
      ?.get<{
        bounds: Bounds;
        maximized: boolean;
        minimized: boolean;
        alwaysOnTop?: boolean;
        toolbarPinned?: boolean;
      }>(`window:${app.id}`)
      .catch(() => null);
    if (
      !current(expected) ||
      locked ||
      !availableApps.value.some((entry) => entry.id === app.id && entry.version === app.version)
    )
      return;
    const again = windows.find((w) => w.app.id === app.id);
    checkBatchOpen?.(again);
    if (again) {
      if (!checkBatchOpen) focus(again);
      const runtime = runtimes.get(again.id);
      if (params && runtime) {
        runtime.context.params = { ...params };
        runtime.host?.emitWindowOpened(params);
      }
      return again;
    }
    const bounds = saved?.value.bounds;
    const validBounds =
      bounds &&
      ["x", "y", "width", "height"].every(
        (key) =>
          typeof bounds[key as keyof Bounds] === "number" &&
          Number.isFinite(bounds[key as keyof Bounds]),
      );
    const item: DesktopWindow = createWindow(
      JSON.parse(JSON.stringify(app)) as AppManifest,
      viewport(),
      windows.length,
      validBounds ? bounds : undefined,
    );
    item.alwaysOnTop = saved?.value.alwaysOnTop === true;
    item.toolbarPinned = saved?.value.toolbarPinned === true;
    if (saved?.value.maximized) maximizeWindow(item, viewport());
    if (restored) restoreWindow(item, restored, viewport());
    // Batch placement handles focus after the window has been opened.
    item.zIndex = checkBatchOpen ? 0 : ++z;
    const context: DesktopContext = {
      pushState: pushState.value,
      accountId: auth.user.id,
      environmentId: config.value.environment,
      ...(params ? { params: { ...params } } : {}),
      appId: app.id,
      instanceId: item.id,
      sessionId: createSnowflakeId(),
      generation,
      locale: auth.user.preferredLocale ?? "zh-CN",
      theme: theme.value.mode,
      accentColor: theme.value.accentColor,
      timeZone: preferences.value.timeZone,
    };
    const bootstrap = {
      hostOrigin: location.origin,
      instanceId: context.instanceId,
      sessionId: context.sessionId,
      generation,
    };
    const url = new URL(isBuiltin(app.id) ? "about:blank" : app.entryUrl);
    url.hash = `desktop=${btoa(JSON.stringify(bootstrap)).replaceAll("+", "-").replaceAll("/", "_").replaceAll("=", "")}`;
    const rawAppStorage = createStorageService({
      accountId: auth.user.id,
      environmentId: config.value.environment,
      appId: app.id,
    });
    const runtime: Runtime = {
      resources: createResourceScope(message),
      src: url.href,
      context,
      storage: storageCoordinator.createSyncedStorage(app.id, rawAppStorage),
      notificationId:
        typeof params?.notificationId === "string" ? params.notificationId : undefined,
    };
    runtime.resources.onDispose(() => runtime.storage.dispose?.());
    runtime.resources.onDispose(() => {
      clearTimeout(boundsTimers.get(item.id));
      boundsTimers.delete(item.id);
      runtime.timer?.();
    });
    if (isBuiltin(app.id)) item.status = "ready";
    else
      runtime.timer = runtime.resources.timeout(() => {
        const windowItem = windows.find((w) => w.id === item.id);
        if (windowItem && windowItem.status !== "ready") {
          windowItem.status = "failed";
          windowItem.error = "应用未在 15 秒内完成初始化";
        }
      }, 15_000);
    runtimes.set(item.id, runtime);
    windows.push(item);
    reorderWindows();
    return windows.find((window) => window.id === item.id);
  }
  function attach(item: DesktopWindow, frame: HTMLIFrameElement) {
    if (locked || isBuiltin(item.app.id)) return;
    const runtime = runtimes.get(item.id);
    if (!runtime || !frame.contentWindow) return;
    runtime.releaseConnection?.();
    const connection = createResourceScope(message);
    runtime.connection = connection;
    connection.onDispose(
      registerDesktopRequestOrigin(connection.signal, runtime.context.instanceId),
    );
    runtime.releaseConnection = runtime.resources.onDispose(() => connection.dispose());
    runtime.timer?.();
    runtime.timer = runtime.resources.timeout(() => {
      if (item.status !== "ready") {
        item.status = "failed";
        item.error = "应用未在 15 秒内完成初始化";
      }
    }, 15_000);
    const currentApp = () => apps.value.find((app) => app.id === item.app.id);
    const permissionCache = createModulePermissionCache({
      storage: () => systemStorage,
      app: currentApp,
      signal: connection.signal,
      load: accountPermissions.load,
      active: () =>
        !connection.disposed &&
        !locked &&
        current(runtime.context.generation) &&
        runtimes.get(item.id) === runtime &&
        auth.user?.id === runtime.context.accountId,
    });
    const refreshModulePermissions = async () => {
      const previous = runtime.context.permissionSnapshot?.version;
      try {
        const snapshot = await permissionCache.refresh();
        if (snapshot && previous !== undefined && previous !== snapshot.version) {
          runtime.context.permissionSnapshot = snapshot;
          runtime.host?.emitPermissions(snapshot);
        }
      } catch {
        if (!connection.disposed && !locked) {
          runtime.context.permissionSnapshot = { version: "", entries: [] };
          runtime.host?.emitPermissions({ version: "", entries: [] });
        }
      }
    };
    runtime.refreshPermissions = refreshModulePermissions;
    connection.onDispose(() => {
      if (runtime.refreshPermissions === refreshModulePermissions)
        runtime.refreshPermissions = undefined;
    });
    const scope = (action: "read" | "mark-read" = "read") =>
      notificationModuleId(item.app, currentApp(), auth.permissions, action);
    const subscriptionScope = item.app.notificationScope === "inbox" ? "" : item.app.id;
    const canReceive = () => {
      try {
        scope();
        return true;
      } catch {
        return false;
      }
    };
    const permissionsChanged = async () => {
      const expected = generation;
      optionCache.clear();
      try {
        await auth.refreshAccess();
        accountPermissions.clear();
        if (!current(expected)) return;
        for (const opened of [...windows])
          if (!canOpenApp(opened.app, auth.permissions)) close(opened, true);
        await systemStorage?.set("permissions", auth.permissions, { ttlMs: 60_000 });
        await refreshCatalog();
        await Promise.all([...runtimes.values()].map((opened) => opened.refreshPermissions?.()));
      } catch (reason) {
        // Administrative changes may revoke this operator's session. Never retain stale access.
        if (current(expected)) auth.clear();
        throw reason;
      }
    };
    const secretManagement = item.app.secretManagement === true;
    const scheduledTaskManagement = item.app.scheduledTaskManagement === true;
    const auditKind = item.app.auditManagement;
    const identityKind = item.app.identityAdministration;
    const notificationKind = item.app.notificationManagement;
    const foundationAdminKind: DesktopFoundationAdminBridgeKind | undefined =
      item.app.foundationManagement === "permissions"
        ? "permissions"
        : auditKind === "person"
          ? "audit-settings"
          : undefined;
    const aiAdminKind = item.app.aiManagement;
    const hostSftpEnabled = item.app.hostSftp === true;
    const devDatabaseEnabled = item.app.devDatabase === true;
    const storageKind: DesktopStorageAdminKind | undefined =
      item.app.storageManagement ??
      (hostSftpEnabled || devDatabaseEnabled ? "local-files" : undefined);
    const bucketStorageMode = item.app.bucketStorage;
    const hostServicesEnabled = item.app.hostServices === true;
    const hostPackagesEnabled = item.app.hostPackages === true;
    const hostFirewallEnabled = item.app.hostFirewall === true;
    const hostLadderEnabled = item.app.hostLadder === true;
    const hostTerminalEnabled = item.app.hostTerminal === true;
    const hostDockerEnabled = item.app.hostDocker === true;
    const hostMonitorEnabled = item.app.hostMonitor === true;
    const hostPortsEnabled = item.app.hostPorts === true;
    const hostSession = {
      signal: connection.signal,
      active: () =>
        !connection.disposed &&
        !locked &&
        current(runtime.context.generation) &&
        runtimes.get(item.id) === runtime &&
        auth.user?.id === runtime.context.accountId,
    };
    const hostGatewayEnabled = item.app.hostGateway === true;
    const hostLogsEnabled = item.app.hostLogs === true;
    const hostBackupEnabled = item.app.hostBackup === true;
    const hostDisksEnabled = item.app.hostDisks === true;
    const devWorkbenchEnabled = item.app.devWorkbench === true;
    const devEditorEnabled = item.app.devEditor === true;
    const devApiClientEnabled = item.app.devApiClient === true;
    const moduleTasks = taskService?.forSource(item.app.id, item.id, (id) => {
      if (!connection.disposed && runtimes.get(item.id) === runtime)
        runtime.host?.emitTaskCancelRequested(id);
    });
    const supportsFrame = runtime.context.params?.intent !== "mobile-share";
    let systemHeaderOnly = false;
    let lastCompact: Bounds | undefined;
    const frameState = () => ({
      header: !item.headerless,
      compact: !!item.compactBounds,
      maximized: !item.compactBounds && item.maximized,
    });
    const drag = embeddedWindowDrag(
      item,
      viewport,
      () =>
        !!item.headerless &&
        !item.compactBounds &&
        !item.minimized &&
        item.status === "ready" &&
        !connection.disposed &&
        hostSession.active() &&
        document.activeElement === frame &&
        canUseModulePermission(item.app, currentApp(), auth.permissions),
      (bounds) => setBounds(item, bounds),
    );
    connection.onDispose(drag.stop);
    function checkFrame() {
      checkPortal();
      if (!supportsFrame || item.status !== "ready" || !runtime?.context.windowFrame)
        throw Object.assign(new Error("窗口控制不可用"), { code: "NOT_SUPPORTED" });
    }
    function checkPortal() {
      if (
        !hostSession.active() ||
        !canUseModulePermission(item.app, currentApp(), auth.permissions)
      )
        throw Object.assign(new Error("app_access_denied"), { code: "FORBIDDEN", status: 403 });
    }
    // Only the two signed AI windows can discover this Shell-owned action.
    // Recheck the live session and catalog when invoking it, ignoring app-supplied state.
    function canOpenLimits() {
      const app = currentApp();
      return (
        !!openAiLimits &&
        auth.isHighestAdministrator &&
        !!app &&
        app.id === item.app.id &&
        ((app.id === "ai-invocations" && app.aiManagement === "invocations") ||
          (app.id === "ai-settings" && app.aiManagement === "settings"))
      );
    }
    function routingView(): RoutingView | undefined {
      const app = currentApp();
      if (!openRouting || !auth.isHighestAdministrator || !app || app.id !== item.app.id)
        return undefined;
      const view = app.aiManagement;
      return view && view !== "jobs" && app.id === "ai-" + view ? view : undefined;
    }
    runtime.host = createDesktopHost({
      dialogs: {
        ...fileDialogs.bind(item.app.id, item.app.name, connection.signal, checkPortal),
        pickSecret: secretDialogs.bind(item.app.id, item.app.name, connection.signal, checkPortal),
      },
      clipboard: clipboard.bind(checkPortal),
      intents: {
        async list(intentId) {
          checkPortal();
          const targetId = intentId?.trim() ?? "";
          if (targetId === routeIntent) {
            if (!routingView()) return [];
            return [
              {
                appId: routeHost,
                appName: "AI",
                appIcon: "lucide:route",
                intentId: routeIntent,
                intentName: "AI",
                isPackage: false,
              },
            ];
          }
          if (targetId === limitsIntent) {
            if (!canOpenLimits()) return [];
            const labels = getShellLabels(auth.user?.preferredLocale);
            return [
              {
                appId: limitsHost,
                appName: labels.aiLimits,
                appIcon: "lucide:sliders-horizontal",
                intentId: limitsIntent,
                intentName: labels.aiLimits,
                isPackage: false,
              },
            ];
          }
          const matches: Array<{
            appId: string;
            appName: string;
            appIcon: string;
            intentId: string;
            intentName: string;
            description?: string;
            isPackage: boolean;
          }> = [];
          for (const candidate of availableApps.value) {
            for (const entry of candidate.intents ?? []) {
              if (!targetId || entry.id === targetId) {
                matches.push({
                  appId: candidate.id,
                  appName: candidate.name,
                  appIcon: candidate.icon,
                  intentId: entry.id,
                  intentName: entry.name,
                  ...(entry.description ? { description: entry.description } : {}),
                  isPackage:
                    candidate.mbpkgBackend === true ||
                    !candidate.entryUrl.includes("/system-packages/"),
                });
              }
            }
          }
          return matches;
        },
        async send(envelope) {
          checkPortal();
          if (envelope.appId === routeHost || envelope.intent === routeIntent) {
            const view = routingView();
            if (
              !view ||
              envelope.appId !== routeHost ||
              envelope.intent !== routeIntent ||
              envelope.payload !== undefined
            ) {
              throw Object.assign(new Error("app_access_denied"), {
                code: "FORBIDDEN",
                status: 403,
              });
            }
            openRouting?.(view);
            return;
          }
          if (envelope.appId === limitsHost || envelope.intent === limitsIntent) {
            if (
              envelope.appId !== limitsHost ||
              envelope.intent !== limitsIntent ||
              envelope.payload !== undefined ||
              !canOpenLimits()
            ) {
              throw Object.assign(new Error("app_access_denied"), {
                code: "FORBIDDEN",
                status: 403,
              });
            }
            openAiLimits?.();
            return;
          }
          await sendDesktopIntent(envelope);
        },
        onReceive(listener) {
          runtime.receiveIntent = listener;
          return () => {
            if (runtime.receiveIntent === listener) runtime.receiveIntent = undefined;
          };
        },
      },
      widgets: widgets.api(item.app, connection.signal),
      appBackend:
        item.app.mbpkgBackend === true
          ? {
              async createStreamTicket(input) {
                checkPortal();
                if (!currentApp()?.mbpkgBackend) throw new Error("backend_unavailable");
                return createStreamTicket(item.app.id, input, connection.signal);
              },
              async request(input) {
                if (
                  connection.disposed ||
                  locked ||
                  !current(runtime.context.generation) ||
                  !currentApp()?.mbpkgBackend
                ) {
                  throw Object.assign(new Error("软件包已停用或无权访问"), {
                    code: "FORBIDDEN",
                    status: 403,
                  });
                }
                const relPath = input.path.startsWith("/") ? input.path : `/${input.path}`;
                if (relPath.includes("..") || relPath.includes("\\")) {
                  throw Object.assign(new Error("无效的请求路径"), {
                    code: "INVALID_ARGUMENT",
                    status: 400,
                  });
                }
                const url = new URL(
                  `/api/apps/${encodeURIComponent(item.app.id)}${relPath}`,
                  location.origin,
                );
                if (input.query) {
                  for (const [k, v] of Object.entries(input.query)) {
                    if (v !== null && v !== undefined) url.searchParams.set(k, String(v));
                  }
                }
                const method = input.method ?? "GET";
                const headers = new Headers(input.headers);
                headers.set("X-MistyBerry-Shell", "1");
                let body: BodyInit | undefined;
                if (input.body !== undefined && method !== "GET") {
                  if (typeof input.body === "string") {
                    body = input.body;
                  } else if (input.body instanceof ArrayBuffer) {
                    if (!headers.has("Content-Type"))
                      headers.set("Content-Type", "application/octet-stream");
                    body = input.body;
                  } else if (ArrayBuffer.isView(input.body)) {
                    if (!headers.has("Content-Type"))
                      headers.set("Content-Type", "application/octet-stream");
                    const copy = new Uint8Array(input.body.byteLength);
                    copy.set(
                      new Uint8Array(
                        input.body.buffer,
                        input.body.byteOffset,
                        input.body.byteLength,
                      ),
                    );
                    body = copy;
                  } else if (typeof Blob !== "undefined" && input.body instanceof Blob) {
                    body = input.body;
                  } else {
                    if (!headers.has("Content-Type"))
                      headers.set("Content-Type", "application/json");
                    body = JSON.stringify(input.body);
                  }
                }
                const timeoutController =
                  typeof input.timeoutMs === "number" &&
                  Number.isFinite(input.timeoutMs) &&
                  input.timeoutMs > 0
                    ? new AbortController()
                    : undefined;
                const timeoutId = timeoutController
                  ? setTimeout(
                      () => timeoutController.abort(new Error("后端请求超时")),
                      input.timeoutMs,
                    )
                  : undefined;
                const onConnectionAbort = timeoutController
                  ? () => timeoutController.abort(connection.signal.reason)
                  : undefined;
                if (timeoutController && onConnectionAbort) {
                  if (connection.signal.aborted) timeoutController.abort(connection.signal.reason);
                  else
                    connection.signal.addEventListener("abort", onConnectionAbort, { once: true });
                }
                try {
                  const response = await fetch(url.pathname + url.search, {
                    method,
                    headers,
                    body,
                    credentials: "same-origin",
                    cache: "no-store",
                    signal: timeoutController ? timeoutController.signal : connection.signal,
                  });
                  const respHeaders: Record<string, string> = {};
                  response.headers.forEach((v, k) => {
                    respHeaders[k] = v;
                  });
                  if (input.responseType === "bytes") {
                    const bodyBytes = new Uint8Array(await response.arrayBuffer());
                    const bodyText =
                      response.status >= 200 && response.status < 300
                        ? ""
                        : new TextDecoder().decode(bodyBytes);
                    return { status: response.status, headers: respHeaders, bodyText, bodyBytes };
                  }
                  const bodyText = await response.text();
                  return { status: response.status, headers: respHeaders, bodyText };
                } catch (error) {
                  if (timeoutController?.signal.aborted && !connection.signal.aborted) {
                    throw Object.assign(new Error("后端请求超时"), {
                      code: "TIMEOUT",
                      status: 504,
                    });
                  }
                  throw error;
                } finally {
                  if (timeoutId !== undefined) clearTimeout(timeoutId);
                  if (onConnectionAbort)
                    connection.signal.removeEventListener("abort", onConnectionAbort);
                }
              },
            }
          : undefined,
      fileHandlers: {
        async list(query) {
          const ext = (query.extension ?? "").toLowerCase();
          const isDir = query.isDirectory === true;
          const matches: Array<{
            appId: string;
            appName: string;
            appIcon: string;
            handlerId: string;
            handlerName: string;
            icon: string;
            isPackage: boolean;
          }> = [];
          for (const candidate of availableApps.value) {
            for (const handler of candidate.fileHandlers ?? []) {
              const dirMatch = isDir && handler.supportsDirectories === true;
              const extMatch =
                !isDir &&
                Array.isArray(handler.extensions) &&
                handler.extensions.some((e) => e === "*" || (ext && e.toLowerCase() === ext));
              if (dirMatch || extMatch) {
                matches.push({
                  appId: candidate.id,
                  appName: candidate.name,
                  appIcon: candidate.icon,
                  handlerId: handler.id,
                  handlerName: handler.name,
                  icon: handler.icon || candidate.icon,
                  isPackage:
                    candidate.mbpkgBackend === true ||
                    !candidate.entryUrl.includes("/system-packages/"),
                });
              }
            }
          }
          if (!isDir && ext === ".mbpkg") {
            matches.unshift({
              appId: "builtin-package-manager",
              appName: "软件中心",
              appIcon: "mistyberry:builtin-package-manager",
              handlerId: "sideload-mbpkg",
              handlerName: "使用软件中心安装",
              icon: "mistyberry:builtin-package-manager",
              isPackage: false,
            });
          }
          return matches;
        },
        async openWith(input) {
          const targetApp = availableApps.value.find((candidate) => candidate.id === input.appId);
          if (!targetApp) throw new Error("目标应用未安装或未授权");
          await open(targetApp, {
            intent: input.handlerId,
            filePath: input.path,
            isDirectory: input.isDirectory === true,
            ...(input.isDirectory
              ? { cwd: input.path, rootPath: input.path, localPath: input.path }
              : {}),
          });
        },
      },
      monitor: monitorHub.bind(
        item.id,
        false,
        () =>
          !locked &&
          !connection.disposed &&
          current(runtime.context.generation) &&
          auth.user?.id === runtime.context.accountId &&
          runtimes.get(item.id) === runtime &&
          canUseHostMonitor(item.app, currentApp(), auth.permissions, "host.monitor/read"),
        (id, event) => runtime.host?.emitMonitor(id, event),
        connection.signal,
      ),
      targetWindow: frame.contentWindow,
      targetOrigin: new URL(item.app.entryUrl).origin,
      context: runtime.context,
      storage: runtime.storage,
      feedback: feedback.api,
      tasks: moduleTasks,
      commands: {
        async register(values) {
          if (connection.disposed || locked || !current(runtime.context.generation))
            throw new Error("应用连接已结束");
          commandRegistry.register(item.id, item.app.id, values, (id) => {
            if (
              connection.disposed ||
              locked ||
              !availableApps.value.some((app) => app.id === item.app.id)
            )
              return;
            focus(item);
            runtime.host?.emitCommand(id);
          });
        },
        async unregister(ids) {
          commandRegistry.remove(item.id, ids);
        },
        async open(query = "") {
          if (connection.disposed || locked || !current(runtime.context.generation))
            throw new Error("应用连接已结束");
          commandRequest.value = { query, sequence: commandRequest.value.sequence + 1 };
        },
      },
      resourceQueries: createResourceQueryBridge({
        optionCache,
        cacheScope: () =>
          JSON.stringify([runtime.context.accountId, config.value?.environment, generation]),
        snapshot: () => permissionCache.get(),
        signal: connection.signal,
        active: () =>
          !connection.disposed &&
          !locked &&
          current(runtime.context.generation) &&
          runtimes.get(item.id) === runtime &&
          auth.user?.id === runtime.context.accountId,
        can: (permission) => {
          const installed = currentApp();
          return Boolean(
            installed &&
            canOpenApp(item.app, auth.permissions) &&
            canOpenApp(installed, auth.permissions) &&
            canUseModulePermission(item.app, installed, auth.permissions, permission),
          );
        },
      }),
      selfService:
        item.app.selfService === true
          ? createSelfServiceBridge({
              signal: connection.signal,
              active: () =>
                !connection.disposed &&
                !locked &&
                current(runtime.context.generation) &&
                runtimes.get(item.id) === runtime &&
                auth.user?.id === runtime.context.accountId &&
                currentApp()?.selfService === true &&
                canOpenApp(currentApp()!, auth.permissions),
              onChanged: permissionsChanged,
              onSignedOut: async () => auth.clear(),
            })
          : undefined,
      systemStatus:
        item.app.systemStatus === true
          ? createSystemStatusBridge({
              signal: connection.signal,
              active: () =>
                !connection.disposed &&
                !locked &&
                current(runtime.context.generation) &&
                runtimes.get(item.id) === runtime &&
                auth.user?.id === runtime.context.accountId &&
                currentApp()?.systemStatus === true &&
                canOpenApp(currentApp()!, auth.permissions),
            })
          : undefined,
      sudo: createSudoBridge({
        appName: item.app.name,
        signal: connection.signal,
        active: () =>
          !connection.disposed &&
          !locked &&
          current(runtime.context.generation) &&
          runtimes.get(item.id) === runtime &&
          auth.user?.id === runtime.context.accountId &&
          Boolean(currentApp() && canOpenApp(currentApp()!, auth.permissions)),
        coordinator: sudo,
      }),
      hostServices: hostServicesEnabled
        ? createHostServicesBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostServices(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostPackages: hostPackagesEnabled
        ? createHostPackagesBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostPackages(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostFirewall: hostFirewallEnabled
        ? createHostFirewallBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostFirewall(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostLadder: hostLadderEnabled
        ? createHostLadderBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostLadder(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostTerminal: hostTerminalEnabled
        ? createHostTerminalBridge({
            coordinator: sudo,
            appName: item.app.name,
            signal: connection.signal,
            origin: () => window.location.origin,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostTerminal(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostDocker: hostDockerEnabled
        ? createHostDockerBridge({
            signal: connection.signal,
            origin: () => window.location.origin,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostDocker(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostMonitor: hostMonitorEnabled
        ? createHostMonitorBridge({
            sudoState: () => ({
              allowSudo: sudo.status?.allowSudo ?? false,
              sudoElevated: sudo.isElevated,
            }),
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostMonitor(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostPorts: hostPortsEnabled
        ? createHostPortsBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostPorts(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostGateway: hostGatewayEnabled
        ? createHostGatewayBridge({
            ...hostSession,
            can: (permission) =>
              canUseHostGateway(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostLogs: hostLogsEnabled
        ? createHostLogsBridge({
            ...hostSession,
            can: (permission) =>
              canUseHostLogs(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostBackup: hostBackupEnabled
        ? createHostBackupBridge({
            ...hostSession,
            can: (permission) =>
              canUseHostBackup(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostDisks: hostDisksEnabled
        ? createHostDisksBridge({
            ...hostSession,
            can: (permission) =>
              canUseHostDisks(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      devWorkbench: devWorkbenchEnabled
        ? createDevWorkbenchBridge({
            signal: connection.signal,
            emitStream: (event) => runtime.host?.emitDevSessionStream(event),
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseDevWorkbench(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      devEditor: devEditorEnabled
        ? createDevEditorBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseDevEditor(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      devDatabase: devDatabaseEnabled
        ? createDevDatabaseBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseDevDatabase(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      devApiClient: devApiClientEnabled
        ? createDevApiClientBridge({
            signal: connection.signal,
            origin: () => window.location.origin,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseDevApiClient(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      hostSftp: hostSftpEnabled
        ? createHostSftpBridge({
            signal: connection.signal,
            origin: () => window.location.origin,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseHostSftp(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      foundationAdmin: foundationAdminKind
        ? createFoundationManagementBridge({
            kind: foundationAdminKind,
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseFoundationManagement(
                item.app,
                currentApp(),
                auth.permissions,
                foundationAdminKind,
                permission,
              ),
            onChanged: async () => undefined,
          })
        : undefined,
      aiAdmin: aiAdminKind
        ? createAiManagementBridge({
            kind: aiAdminKind,
            emitStream: (event) => runtime.host?.emitAiStream(event),
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseAiManagement(item.app, currentApp(), auth.permissions, aiAdminKind, permission),
            onChanged: async () => undefined,
          })
        : undefined,
      buckets: bucketStorageMode
        ? createBucketsBridge({
            appId: item.app.id,
            mode: bucketStorageMode,
            origin: () => window.location.origin,
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: () => canUseBuckets(item.app, currentApp(), auth.permissions),
            tasks: moduleTasks,
            registerTaskCancellation: taskService?.registerCancellation,
          })
        : undefined,
      storageAdmin: storageKind
        ? createStorageAdminBridge({
            accountId: runtime.context.accountId,
            kind: storageKind,
            canListLocalEntries: () =>
              canUseDevDatabase(
                item.app,
                currentApp(),
                auth.permissions,
                "storage.local-file/read",
              ),
            origin: () => window.location.origin,
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseStorageAdmin(item.app, currentApp(), auth.permissions, storageKind, permission),
            onChanged: async () => undefined,
            tasks: moduleTasks,
            registerTaskCancellation: taskService?.registerCancellation,
          })
        : undefined,
      scheduledTasks: scheduledTaskManagement
        ? createScheduledTaskManagementBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseScheduledTaskManagement(item.app, currentApp(), auth.permissions, permission),
          })
        : undefined,
      secretManagement: secretManagement
        ? createSecretManagementBridge({
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseSecretManagement(item.app, currentApp(), auth.permissions, permission),
            onChanged: async () => undefined,
          })
        : undefined,
      notificationsAdmin: notificationKind
        ? createNotificationsAdminBridge({
            kind: notificationKind,
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseNotificationsAdmin(
                item.app,
                currentApp(),
                auth.permissions,
                notificationKind,
                permission,
              ),
            onChanged: async () => undefined,
          })
        : undefined,
      identityAdministration: identityKind
        ? createIdentityAdministrationBridge({
            kind: identityKind,
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (permission) =>
              canUseIdentityAdministration(
                item.app,
                currentApp(),
                auth.permissions,
                identityKind,
                permission,
              ),
            onChanged: permissionsChanged,
          })
        : undefined,
      audit: auditKind
        ? createAuditManagementBridge({
            kind: auditKind,
            signal: connection.signal,
            active: () =>
              !connection.disposed &&
              !locked &&
              current(runtime.context.generation) &&
              runtimes.get(item.id) === runtime &&
              auth.user?.id === runtime.context.accountId,
            can: (kind, permission) =>
              canUseAuditManagement(item.app, currentApp(), auth.permissions, kind, permission),
          })
        : undefined,
      enumDictionaries: createEnumDictionariesBridge({
        signal: connection.signal,
        active: () =>
          !connection.disposed &&
          !locked &&
          current(runtime.context.generation) &&
          runtimes.get(item.id) === runtime &&
          auth.user?.id === runtime.context.accountId &&
          Boolean(currentApp() && canOpenApp(currentApp()!, auth.permissions)),
      }),
      roles: createPermissionManagementBridge({
        signal: connection.signal,
        active: () =>
          !connection.disposed &&
          !locked &&
          current(runtime.context.generation) &&
          runtimes.get(item.id) === runtime &&
          auth.user?.id === runtime.context.accountId,
        can: (permission) =>
          canUsePermissionManagement(item.app, currentApp(), auth.permissions, permission),
        onChanged: permissionsChanged,
      }),
      users: createUserManagementBridge({
        onChanged: permissionsChanged,
        signal: connection.signal,
        active: () =>
          !connection.disposed &&
          !locked &&
          current(runtime.context.generation) &&
          runtimes.get(item.id) === runtime &&
          auth.user?.id === runtime.context.accountId,
        can: (permission) =>
          canUseUserManagement(item.app, currentApp(), auth.permissions, permission),
      }),
      profile: createProfileBridge({
        accountId: runtime.context.accountId,
        signal: connection.signal,
        active: () =>
          !connection.disposed &&
          !locked &&
          current(runtime.context.generation) &&
          runtimes.get(item.id) === runtime &&
          auth.user?.id === runtime.context.accountId,
        can: (edit) => canUseProfile(item.app, currentApp(), auth.permissions, edit),
        onProfile: (profile) => {
          if (auth.user?.id === profile.id)
            auth.user = { ...auth.user, displayName: profile.displayName };
        },
      }),
      permissions: {
        snapshot: async () => {
          const snapshot = await permissionCache.refresh();
          runtime.context.permissionSnapshot = snapshot;
          return snapshot;
        },
        can: (permission) =>
          canUseModulePermission(item.app, currentApp(), auth.permissions, permission),
        exportFields: (method, params) =>
          loadGridExportFields({
            app: item.app,
            installed: currentApp(),
            method,
            params,
            permissions: auth.permissions,
            signal: connection.signal,
          }),
      },
      badge: {
        get: () => ({
          cursor: notifications.summary.cursor,
          unreadCount: notifications.badgeCount(scope()),
        }),
        refresh: () => notifications.refreshModule(scope(), connection.signal),
      },
      notifications: {
        list: (cursor, limit, unreadOnly) =>
          notifications.list(scope(), cursor, limit, unreadOnly, connection.signal),
        markRead: (ids) => notifications.markRead(scope("mark-read"), ids, connection.signal),
      },
      reminders: commonServices.reminderApi(item.app.id),
      dataLinks: {
        publish: async (resource) => commonServices.publish(resource, item.app.id, item.id),
        registerGrid: async (registration) =>
          dataUpdates.register(item.id, registration, async () =>
            runtime.host?.emitDataRefreshRequest({ gridId: registration.gridId }),
          ),
        pendingGrid: async (gridId, pending) =>
          dataUpdates.pending(item.id, gridId, pending, !item.minimized),
        unregisterGrid: async (gridId) => dataUpdates.unregister(item.id, gridId),
      },
      attachments: {
        pick: (options) => commonServices.pick(options),
        preview: async (attachment) => commonServices.previewAttachment(attachment),
      },
      workspaces: {
        ...commonServices.workspaces,
        async apply(id) {
          queueMicrotask(() => void commonServices.workspaces.apply(id).catch(message));
        },
      },
      diagnostics: {
        report: commonServices.report,
        download: commonServices.downloadReport,
        openFeedback: async (description) => {
          commonServices.feedbackDescription.value = description?.slice(0, 2_000) ?? "";
          commonServices.feedbackOpen.value = true;
        },
      },
      window: {
        setTitle: (title) => {
          runtime.customTitle = true;
          item.title = title.slice(0, 120);
        },
        setDirty: (dirty) => {
          item.dirty = dirty;
        },
        setSettings: (state) => {
          item.settingsEnabled = state.enabled;
          item.settingsActive = state.enabled ? Boolean(state.active) : false;
          item.settingsLabel = state.enabled ? state.label : undefined;
        },
        setToolbar: (items) => {
          checkFrame();
          if (items.length && (!item.headerless || item.compactBounds))
            throw Object.assign(new Error("当前窗口不支持浮动菜单"), { code: "NOT_SUPPORTED" });
          item.toolbar = items.length ? items : undefined;
        },
        setFrame: async ({ header, compactSize }) => {
          checkFrame();
          item.headerless = !header && !systemHeaderOnly;
          if (!item.headerless || compactSize) item.toolbar = undefined;
          lastCompact = item.compactBounds ?? lastCompact;
          item.compactBounds =
            item.headerless && compactSize
              ? clampBounds(
                  {
                    ...compactSize,
                    x: lastCompact?.x ?? Math.round((viewport().width - compactSize.width) / 2),
                    y: lastCompact?.y ?? 64,
                  },
                  viewport(),
                  { width: 1, height: 1 },
                )
              : undefined;
          await nextTick();
          return frameState();
        },
        drag: (point) => {
          checkFrame();
          drag.drag(point);
        },
        moveBy: (dx, dy) => {
          checkFrame();
          if (
            !item.headerless ||
            item.minimized ||
            (!item.compactBounds && (item.maximized || item.snapped))
          )
            return;
          const bounds = item.compactBounds ?? item.bounds;
          const next = clampBounds(
            { ...bounds, x: bounds.x + dx, y: bounds.y + dy },
            viewport(),
            item.compactBounds ? { width: 1, height: 1 } : item.app.minSize,
          );
          if (item.compactBounds) item.compactBounds = next;
          else setBounds(item, next);
        },
        minimize: () => {
          checkFrame();
          minimize(item);
        },
        maximize: () => {
          checkFrame();
          item.compactBounds = undefined;
          if (!item.maximized) maximize(item);
          else focus(item);
        },
        focus: () => focus(item),
        close: async () => {
          await close(item);
        },
        snap: (side) => {
          checkPortal();
          if (!snapWindow(item, side, viewport())) {
            throw Object.assign(new Error("当前屏幕不足以满足该模块的最小窗口尺寸"), {
              code: "VIEWPORT_TOO_SMALL",
            });
          }
          item.compactBounds = undefined;
          focus(item);
          scheduleBounds(item);
        },
        open: async (id, params) => {
          const app = availableApps.value.find((v) => v.id === id);
          if (!app) throw new Error("应用不存在或未授权");
          await open(app, params);
        },
      },
      desktop: {
        getTopology() {
          checkPortal();
          return getTopology();
        },
        choreograph(plan) {
          checkPortal();
          return choreograph(plan, checkPortal);
        },
      },
      companion: {
        setState: (state) => {
          checkPortal();
          setCompanionState(state);
        },
      },
      onReady: (context) => {
        if (connection.disposed || !current(runtime.context.generation)) return;
        runtime.timer?.();
        item.status = "ready";
        if (supportsFrame) {
          context.windowFrame = frameState();
          context.windowToolbar = true;
          context.windowDrag = true;
        }
        runtime.host?.emitVisibility(!item.minimized);
        if (runtime.pendingIntents?.length) {
          connection.timeout(() => {
            for (const intent of runtime.pendingIntents?.splice(0) ?? [])
              runtime.receiveIntent?.(intent);
          }, 0);
        }
        if (runtime.pendingCommands?.length) {
          connection.timeout(() => {
            for (const commandId of runtime.pendingCommands?.splice(0) ?? [])
              runtime.host?.emitCommand(commandId);
          }, 0);
        }
        if (runtime.notificationId) {
          const notificationId = runtime.notificationId;
          runtime.notificationId = undefined;
          connection.timeout(() => runtime.host?.emitNotificationOpened(notificationId), 0);
        }
      },
      onRequestSuccess: (method) => {
        const resource = mutationResource(method);
        if (resource) commonServices.publish(resource, item.app.id, item.id);
      },
    });
    const host = runtime.host;
    if (supportsFrame) {
      runtime.restoreHeader = () => {
        systemHeaderOnly = true;
        item.toolbar = undefined;
        item.headerless = false;
        item.compactBounds = undefined;
      };
      connection.onDispose(
        watch(
          [() => item.headerless, () => Boolean(item.compactBounds), () => item.maximized],
          () => host.emitWindowFrame(frameState()),
          { flush: "post" },
        ),
      );
    }
    connection.onDispose(() => {
      runtime.restoreHeader = undefined;
      delete runtime.context.windowFrame;
      delete runtime.context.windowToolbar;
      delete runtime.context.windowDrag;
      item.toolbar = undefined;
      item.headerless = false;
      item.compactBounds = undefined;
      commandRegistry.remove(item.id);
      dataUpdates.removeWindow(item.id);
      void taskService?.interruptInstance(item.id).catch(message);
      try {
        host.destroy("connection-disposed");
      } finally {
        if (runtime.host === host) runtime.host = undefined;
      }
    });
    runtime.host.bindNotifications(
      notifications.subscribeBadge(subscriptionScope, (value) => {
        if (canReceive()) runtime.host?.emitBadge(value);
      }),
      notifications.subscribeModule(subscriptionScope, (value) => {
        if (canReceive()) runtime.host?.emitNotification(value);
      }),
    );
  }
  function setLocked(value: boolean) {
    locked = value;
    presenceSampler.setLocked(value);
    if (!value) {
      void workspace.restore();
      return;
    }
    workspace.save();
    for (const item of windows) {
      const runtime = runtimes.get(item.id);
      runtime?.timer?.();
      runtime?.releaseConnection?.();
      item.dirty = false;
      item.settingsEnabled = false;
      item.settingsActive = false;
      item.settingsLabel = undefined;
      item.error = "";
      item.status = isBuiltin(item.app.id) ? "ready" : "loading";
    }
  }
  async function close(item: DesktopWindow, force = false) {
    const index = windows.indexOf(item);
    if (index < 0) return true;
    if (!force && item.dirty && !(await feedback.question("此窗口有未保存内容，仍然关闭？")))
      return false;
    const runtime = runtimes.get(item.id);
    void taskService?.interruptInstance(item.id).catch(message);
    if (companionState.value?.appId === item.app.id && !companionStateServerBacked) {
      clearCompanionState();
    }
    runtimes.delete(item.id);
    dataUpdates.removeWindow(item.id);
    runtime?.resources.dispose();
    windows.splice(index, 1);
    return true;
  }
  async function reload(item: DesktopWindow) {
    const app = availableApps.value.find((v) => v.id === item.app.id);
    if (app && (await close(item))) await open(app);
  }
  function pinToolbar(item: DesktopWindow) {
    item.toolbarPinned = !item.toolbarPinned;
    scheduleBounds(item);
  }
  function toolbarCommand(item: DesktopWindow, id: string) {
    if (locked || item.minimized || !item.headerless || item.status !== "ready") return;
    if (
      !item.toolbar?.some((button) =>
        button.menu ? button.menu.some((entry) => entry.id === id) : button.id === id,
      )
    )
      return;
    focus(item);
    runtimes.get(item.id)?.host?.emitCommand(id);
  }
  function openSettings(item: DesktopWindow) {
    if (!item.settingsEnabled) return;
    focus(item);
    runtimes.get(item.id)?.host?.emitWindowSettings();
  }
  function navigateWindow(windowId: string, direction: DesktopNavigationDirection): boolean {
    const item = windows.find((entry) => entry.id === windowId && !entry.minimized);
    if (!item) return false;
    const host = runtimes.get(item.id)?.host;
    if (!host) return false;
    host.emitNavigation(direction);
    return true;
  }
  function showDesktop() {
    const visible = windows.some((w) => !w.minimized);
    windows.forEach((w) => (visible ? minimize(w) : focus(w)));
  }
  let catalogRead = 0;
  async function refreshCatalog() {
    const expected = generation,
      read = ++catalogRead;
    catalogController?.abort();
    const controller = new AbortController();
    catalogController = controller;
    try {
      const catalog = await readCatalog(controller.signal);
      if (!current(expected) || read !== catalogRead || controller.signal.aborted) return;
      apps.value = catalog;
      for (const item of [...windows]) {
        const latest = apps.value.find(
          (app) => app.id === item.app.id && canOpenApp(app, auth.permissions),
        );
        const runtime = runtimes.get(item.id);
        if (!latest) {
          void close(item, true);
          if (canOpenApp(item.app, auth.permissions)) {
            void feedback.tip({
              type: "warning",
              content: `${item.title}已停用或卸载，窗口已关闭，未保存内容已丢弃`,
            });
          }
        } else {
          refreshWindowPresentation(item, latest, runtime?.customTitle);
        }
      }
    } catch (reason) {
      if (current(expected) && !controller.signal.aborted && read === catalogRead) message(reason);
    } finally {
      if (catalogController === controller) catalogController = undefined;
    }
  }
  async function refresh(resources: string[] = [...controlResources]) {
    if (
      resources.some(
        (resource) =>
          resource === "permissions" || resource === "session" || resource === "catalog",
      )
    )
      optionCache.clear();
    for (const resource of resources) queuedControls.add(resource);
    if (refreshing || status.value !== "ready") return;
    refreshing = true;
    const expected = generation;
    const changes = new Set(queuedControls);
    queuedControls.clear();
    try {
      if (changes.has("permissions") || changes.has("session")) {
        await auth.refreshAccess();
        if (!current(expected)) return;
        for (const item of [...windows]) {
          if (!canOpenApp(item.app, auth.permissions)) close(item, true);
        }
        await systemStorage?.set("permissions", auth.permissions, { ttlMs: 60_000 });
        accountPermissions.clear();
        await Promise.all([...runtimes.values()].map((runtime) => runtime.refreshPermissions?.()));
        await taskStore.permissionsChanged();
      }
      if (changes.has("catalog") || changes.has("permissions")) await refreshCatalog();
      if (!current(expected)) return;
      if (changes.has("preferences") && (preferencesOpen.value || pending.value || saving.value)) {
        syncError.value = "桌面设置已在其他会话发生变化，请先完成当前编辑后重新加载设置";
      } else if (changes.has("preferences")) {
        const previousVersion = preferences.value.version;
        const prefs = await getPreferences();
        if (
          current(expected) &&
          !preferencesOpen.value &&
          !pending.value &&
          !saving.value &&
          preferences.value.version === previousVersion
        ) {
          if (
            JSON.stringify(preferences.value.shortcutAppIds) !==
            JSON.stringify(prefs.shortcutAppIds)
          )
            edits.clear();
          preferences.value = prefs;
          await systemStorage?.set("preferences", prefs, { ttlMs: null });
        }
      }
    } catch (reason) {
      if (current(expected)) {
        message(reason);
        if (changes.has("permissions") || changes.has("session")) auth.clear();
      }
    } finally {
      refreshing = false;
      if (current(expected) && queuedControls.size) void refresh([...queuedControls]);
    }
  }
  let storageInspectGeneration = 0;
  async function inspectStorage() {
    if (!auth.user || !config.value) return;
    const expected = ++storageInspectGeneration;
    storageOpen.value = true;
    const nextRows: typeof storageRows.value = [];
    const seen = new Set<string>();
    try {
      if (systemStorage) {
        nextRows.push({
          id: "__desktop__",
          name: "桌面与公共设置",
          status: await systemStorage.status(),
        });
        seen.add("__desktop__");
      }
      for (const app of availableApps.value) {
        if (expected !== storageInspectGeneration) return;
        if (seen.has(app.id)) continue;
        seen.add(app.id);
        const service = createStorageService({
          accountId: auth.user.id,
          environmentId: config.value.environment,
          appId: app.id,
        });
        try {
          nextRows.push({ id: app.id, name: app.name, status: await service.status() });
        } finally {
          service.dispose?.();
        }
      }
      if (expected === storageInspectGeneration) {
        storageRows.value = nextRows;
      }
    } catch (reason) {
      if (expected === storageInspectGeneration) message(reason);
    }
  }
  async function maintainStorage(
    title: string,
    content: string,
    confirmText: string,
    action: (
      owner: Pick<StorageIdentity, "accountId" | "environmentId">,
      active: () => boolean,
    ) => Promise<void>,
  ) {
    const owner = identity.value,
      expected = generation;
    if (!owner || storageMaintenanceBusy.value || storageCoordinator.state.value === "loading")
      return;
    const operation = ++maintenanceEpoch;
    storageMaintenanceBusy.value = true;
    try {
      if (
        !(await feedback.question(content, title, confirmText)) ||
        !current(expected) ||
        JSON.stringify(identity.value) !== JSON.stringify(owner)
      )
        return;
      await action(
        owner,
        () =>
          operation === maintenanceEpoch &&
          auth.authenticated &&
          JSON.stringify(identity.value) === JSON.stringify(owner),
      );
    } catch (reason) {
      if (auth.user?.id === owner.accountId) message(reason);
    } finally {
      if (operation === maintenanceEpoch) storageMaintenanceBusy.value = false;
    }
  }
  async function clearAppData(id: string) {
    await maintainStorage(
      "清空应用数据",
      "将同时清空此应用在浏览器缓存和服务器上的全部数据，操作不可撤销。确定继续？",
      "清空",
      async (owner, active) => {
        const service = createStorageService({ ...owner, appId: id });
        try {
          await storageCoordinator.clearApp(id, service);
          if (active()) await inspectStorage();
        } finally {
          service.dispose?.();
        }
      },
    );
  }
  async function clearLocalData() {
    await maintainStorage(
      "清空全部应用数据",
      "将同时清空当前账号在浏览器缓存和服务器上的全部应用数据（包括备忘、日历、计算器和锁屏密码）。确定继续？",
      "全部清空",
      async (_owner, active) => {
        workspace.clearTab();
        edits.clear();
        await layoutWrites;
        if (!active()) return;
        boundsTimers.forEach(clearTimeout);
        boundsTimers.clear();
        for (const item of [...windows]) close(item, true);
        await storageCoordinator.clearAll();
        if (!active()) return;
        activateLayouts(new Map());
        await systemStorage?.set("preferences", preferences.value, { ttlMs: null });
        if (!active()) return;
        edits.clear();
        await workspace.load();
        await inspectStorage();
      },
    );
  }
  async function reloadStorageFromServer() {
    await maintainStorage(
      "从服务器重新加载缓存",
      "将使用服务器权威快照覆盖当前浏览器 SQLite 缓存并刷新桌面布局。继续？",
      "重新加载",
      async () => {
        await storageCoordinator.reloadFromServer();
      },
    );
  }
  async function rebuildLocalData() {
    await maintainStorage(
      "重建本地缓存库",
      "重建会重置当前浏览器 SQLite 数据库并从服务器重新加载全部应用数据。请先关闭其他桌面标签页。继续？",
      "重建",
      async (owner, active) => {
        status.value = "loading";
        await nextTick();
        if (!active()) return;
        workspace.clearTab();
        edits.clear();
        await layoutWrites;
        if (!active()) return;
        boundsTimers.forEach(clearTimeout);
        boundsTimers.clear();
        for (const item of [...windows]) close(item, true);
        taskStore.reset();
        await taskService?.dispose();
        if (!active()) return;
        taskService = undefined;
        releaseFrameworkStorage?.();
        releaseFrameworkStorage = undefined;
        systemStorage?.dispose?.();
        systemStorage = undefined;
        lockStorage.value?.dispose?.();
        lockStorage.value = undefined;
        calendarStorage.value?.dispose?.();
        calendarStorage.value = undefined;
        try {
          await resetAccountStorage(owner);
          if (!active()) return;
          storageOpen.value = false;
          await initialize();
        } catch (reason) {
          if (!active()) return;
          message(reason);
          status.value = "failed";
        }
      },
    );
  }
  function resize() {
    checkScreen();
    for (const item of windows) {
      if (item.compactBounds)
        item.compactBounds = clampBounds(item.compactBounds, viewport(), { width: 1, height: 1 });
      item.bounds = item.maximized
        ? clampBounds(
            { x: 0, y: 0, width: innerWidth, height: innerHeight - TASKBAR_HEIGHT },
            viewport(),
            item.app.minSize,
          )
        : item.snapped
          ? (snapBounds(item.snapped, viewport(), item.app.minSize) ??
            clampBounds(item.restoreBounds, viewport(), item.app.minSize))
          : clampBounds(item.bounds, viewport(), item.app.minSize);
      if (item.snapped && !snapBounds(item.snapped, viewport(), item.app.minSize))
        item.snapped = undefined;
    }
  }
  function teardown() {
    clearCompanionState();
    presenceSampler.stop();
    clipboard.clear();
    push.stop(true);
    accountPermissions.clear();
    queuedControls.clear();
    optionCache.clear();
    dataUpdates.reset();
    maintenanceEpoch++;
    storageMaintenanceBusy.value = false;
    storageCoordinator.reset();
    commonServices.reset();
    releaseFrameworkStorage?.();
    releaseFrameworkStorage = undefined;
    lockStorage.value?.dispose?.();
    lockStorage.value = undefined;
    calendarStorage.value?.dispose?.();
    calendarStorage.value = undefined;
    taskStore.reset();
    const closingTasks = taskService;
    taskService = undefined;
    const closingStorage = systemStorage;
    const clearingPermissions = clearModulePermissionCache(closingStorage).catch(() => undefined);
    if (closingTasks)
      void Promise.all([closingTasks.dispose(), clearingPermissions])
        .catch(() => undefined)
        .finally(() => closingStorage?.dispose?.());
    commandRegistry.clear();
    recentAppIds.value = [];
    workspace.reset();
    edits.clear();
    generation++;
    catalogController?.abort();
    refreshController?.abort();
    preferenceState.resetSync();
    boundsTimers.forEach(clearTimeout);
    boundsTimers.clear();
    for (const item of [...windows]) close(item, true);
    if (!closingTasks) void clearingPermissions.finally(() => closingStorage?.dispose?.());
    systemStorage = undefined;
    apps.value = [];
    layouts.clear();
    layout.value = emptyLayout();
    storageRows.value = [];
    pending.value = false;
    saving.value = false;
  }
  function beforeUnload(event: BeforeUnloadEvent) {
    workspace.save();
    if (windows.some((w) => w.dirty) || pending.value) {
      event.preventDefault();
    }
  }
  const visibility = () => {
    if (!document.hidden) {
      push.start();
      void refresh();
    } else push.stop();
  };
  function refreshServerTasks(resource: string): void {
    const mapped: ServerTaskResource[] =
      resource === "audit.export"
        ? ["audit.event-export", "audit.system-export"]
        : resource === "ai.job" || resource === "storage.local-delete"
          ? [resource]
          : [];
    for (const item of mapped) void taskStore.refreshServer(item);
  }
  const serverTaskChanged = (event: Event) => {
    const detail = (event as CustomEvent<{ resource?: string }>).detail;
    if (detail?.resource) refreshServerTasks(detail.resource);
  };
  window.addEventListener("resize", resize);
  window.addEventListener("focus", checkScreen);
  window.addEventListener("beforeunload", beforeUnload);
  document.addEventListener("visibilitychange", visibility);
  window.addEventListener(SERVER_TASK_CHANGED_EVENT, serverTaskChanged);
  watch(
    () => auth.authenticated,
    (value) => {
      if (value) void initialize();
      else teardown();
    },
    { immediate: true },
  );
  onBeforeUnmount(() => {
    disposed = true;
    teardown();
    window.removeEventListener("resize", resize);
    window.removeEventListener("focus", checkScreen);
    window.removeEventListener("beforeunload", beforeUnload);
    document.removeEventListener("visibilitychange", visibility);
    window.removeEventListener(SERVER_TASK_CHANGED_EVENT, serverTaskChanged);
  });
  return {
    fileDialog: fileDialogs.active,
    secretDialog: secretDialogs.active,
    widgets,
    storageCoordinator,
    wrapStorage: storageCoordinator.createSyncedStorage,
    lockStorage,
    calendarStorage,
    reloadStorageFromServer,
    commandRegistry,
    commandRequest,
    recentAppIds,
    openTab: workspace.openTab,
    theme,
    windows,
    availableApps,
    shortcuts,
    preferences,
    background,
    status,
    error,
    syncError,
    saving,
    pending,
    storageStatus,
    storageRows,
    storageMaintenanceBusy,
    preferencesOpen,
    storageOpen,
    initialize,
    layout,
    resolution,
    checkScreen,
    updateLayout,
    applyDesktopEdit,
    edits,
    toggleTop,
    restoreHeader,
    focus,
    minimize,
    maximize,
    snap,
    getTopology,
    choreograph,
    sendDesktopIntent,
    companionState,
    companionProposals,
    refreshCompanionSnapshot,
    decideProposal,
    arrangeProposal,
    setCompanionState,
    clearCompanionState,
    presenceSnapshot,
    setBounds,
    mediaPolicy,
    allowedAppOrigins,
    source,
    builtinStorage,
    builtinParams,
    identity,
    lockRequested,
    setLocked,
    updated,
    open,
    attach,
    close,
    reload,
    openSettings,
    toolbarCommand,
    pinToolbar,
    navigateWindow,
    userInteractionRevision,
    showDesktop,
    persistPreferences,
    pin,
    unpin,
    reorder,
    reloadPreferences,
    inspectStorage,
    clearAppData,
    clearLocalData,
    rebuildLocalData,
    refreshCatalog,
    commonServices,
  };
}

function mutationResource(method: string): string | undefined {
  if (
    /^(storage|tasks|commands|reminders|dataLinks|attachments|workspaces|diagnostics|feedback|window|permissions|badge|notifications|sudo)\./.test(
      method,
    )
  )
    return undefined;
  const parts = method.split(".");
  const action = parts.at(-1) ?? "";
  if (
    !/^(create(?!previewticket|streamticket|downloadticket|mediaticket|sharelink)|update|delete|remove|archive|restore|publish|transition|assign|unassign|save|cancel|enable|disable|reset|unlock|bind|unbind|move|copy|upload|import|sync|control|daemonreload|setfavorite|startjob|starttransfer|apply|confirm|rollback|containeraction|savestack|startstackjob|pullimage|removeimage|prune|terminateprocess|setprocesspriority|togglestartup|writefile|writetext|setpermissions|renameentry|rename|replace|execute|redis(?:savekey|deletekey)|clearhistory|clearcache|transfer|generatesshkey|generateselfsigned|gitstage|gitdiscard|gitcommit|gitcheckout|gitsaveremote|gitremoveremote|gitfetch|gitpull|gitpush|gitstashpush|gitstashapply|gitstashdrop|sendturn|interruptsession|approveaction|localwrite|localcreate(?!mediaticket|downloadticket)|localdelete|localrename|localmove|localcopy|localset|localcompress|localextract|localcancel|localcomplete|localabort)/i.test(
      action,
    )
  )
    return undefined;
  return validMutationResource(parts.slice(0, -1).join("."));
}

function validMutationResource(value: string): string | undefined {
  const result = value.replace(/[^a-zA-Z0-9._:-]/g, "").toLowerCase();
  return result || undefined;
}
