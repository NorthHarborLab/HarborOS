import { createScheduledTasksClient } from "./scheduledTasksClient";
import { createTaskClient } from "./taskClient";
import { bindDesktopFrameworkTasks } from "./frameworkTasks";
import { createCommandsClient } from "./commands";
import { captureGridExport } from "./gridExport";
import type {
  DesktopAppBackend,
  DesktopClipboard,
  DesktopDialogs,
  DesktopPickedSecret,
  DesktopSecretPickerOptions,
  DesktopIntents,
  DesktopMatchedFileHandler,
  DesktopMatchedIntentHandler,
  DesktopOpenWithRequest,
  DesktopSystemStatus,
  DesktopOpenParams,
  DesktopResourceQuerySchema,
  DesktopResourceQueryOptionProvider,
} from "@desktop/contracts";
import { createAppBackendClient } from "./appBackend";
import { createSelfServiceClient } from "./selfServiceClient";
import { createSudoClient } from "./sudoClient";
import { createHostServicesClient } from "./hostServicesClient";
import { createHostPackagesClient } from "./hostPackagesClient";
import { createHostFirewallClient } from "./hostFirewallClient";
import { createHostLadderClient } from "./hostLadderClient";
import { createHostTerminalClient } from "./hostTerminalClient";
import { createHostDockerClient } from "./hostDockerClient";
import { createHostMonitorClient } from "./hostMonitorClient";
import { createHostPortsClient } from "./hostPorts";
import { createHostGatewayClient } from "./hostGateway";
import { createHostLogsClient } from "./hostLogs";
import { createHostBackupClient } from "./hostBackup";
import { createHostDisksClient } from "./hostDisks";
import { createDevWorkbenchClient } from "./devWorkbenchClient";
import { createDevEditorClient } from "./devEditor";
import { createDevDatabaseClient } from "./devDatabase";
import { createDevApiClientClient } from "./devApiClient";
import { createHostSftpClient } from "./hostSftp";
import { encodeAppIntent, type DesktopAppIntent } from "./intents";
import { createAiAdminClient } from "./aiAdminClient";
import { createFoundationAdminClient } from "./foundationAdminClient";
import { createAuditClient } from "./auditClient";
import { createConfigurationClient } from "./configurationClient";
import { bindDesktopEnumDictionaries, createEnumDictionariesClient } from "./enumDictionaries";
import { createIdentityAdministrationClient } from "./identityAdministrationClient";
import { createNotificationsAdminClient } from "./notificationsAdminClient";
import { createBucketsClient } from "./bucketsClient";
import { createStorageAdminClient } from "./storageAdminClient";
import { createSecretManagementClient } from "./secretManagementClient";
import { createRolesClient } from "./rolesClient";
import { createUsersClient } from "./usersClient";
import { createResourceScope } from "./resourceScope";
import { createDesktopOperationClient, type DesktopOperationDeclaration } from "./operations";
import { createFeedbackClient } from "./feedbackClient";
import { bindDesktopFrameworkFeedback } from "./frameworkFeedback";
import { bindDesktopFrameworkStorage } from "./frameworkStorage";
import { bindDesktopFrameworkDataLinks } from "./frameworkDataLinks";
import { bindDesktopFrameworkPermissions } from "./frameworkPermissions";
import {
  DESKTOP_CHANNEL,
  isDesktopChoreographyPlan,
  isDesktopCompanionState,
  isDesktopEnvelope,
  isDesktopNavigationEvent,
  isDesktopSnapSide,
  isDesktopTheme,
  isDesktopTimeZoneEvent,
  type DesktopChoreographyPlan,
  type DesktopChoreographyResult,
  type DesktopCompanionState,
  type DesktopSnapSide,
  type DesktopWindowTopologyItem,
  type DesktopTheme,
  type DesktopTimeZoneEvent,
  type DesktopLocaleEvent,
  type DesktopNavigationDirection,
  type DesktopNavigationEvent,
  type DesktopContext,
  type DesktopWidgetClient,
  type DesktopHostMonitorClient,
  type DesktopWidgetDefinition,
  type WidgetBounds,
  type MonitorSubscription,
  type MonitorFrame,
  type DesktopModulePermissionSnapshot,
  type DesktopProfile,
  type DesktopBadge,
  type DesktopEventName,
  type DesktopMethod,
  type DesktopWindowSettingsState,
  type DesktopWindowToolbarItem,
  type DesktopWindowFrameOptions,
  type DesktopWindowFrameState,
  type DesktopWindowDrag,
  isDesktopWindowFrameState,
  type DesktopNotification,
  type DesktopNotificationPage,
  type DesktopNotificationSummary,
  type DesktopAttachment,
  type DesktopAttachmentPickOptions,
  type DesktopDataInvalidation,
  type DesktopDataGridRegistration,
  type DesktopPushState,
  type DesktopDiagnosticReport,
  type DesktopNamedWorkspace,
  type DesktopReminder,
  type DesktopReminderInput,
  type StorageService,
} from "@desktop/contracts";
import { readDesktopBootstrap, type DesktopBootstrap } from "./bootstrap";
export interface DesktopWindowSettingsOptions {
  enabled?: boolean;
  active?: boolean;
  label?: string;
  onOpen: () => void;
}
export interface DesktopWindowSettingsController {
  setEnabled(enabled: boolean): Promise<void>;
  setActive(active: boolean): Promise<void>;
  update(state: DesktopWindowSettingsState): Promise<void>;
  dispose(): void;
}
export interface DesktopClientOptions {
  hostWindow?: Window;
  hostOrigin?: string;
  bootstrap?: DesktopBootstrap;
  timeoutMs?: number;
}
export function createDesktopClient(options: DesktopClientOptions = {}) {
  const bootstrap = options.bootstrap ?? readDesktopBootstrap();
  const origin = options.hostOrigin ?? bootstrap.hostOrigin;
  const source = options.hostWindow ?? window.parent;
  const timeoutMs = options.timeoutMs ?? 10_000;
  const resources = createResourceScope();
  let destroyed = false,
    sequence = 0;
  let dirty = false;
  let activeMutations = 0;
  let businessFailureRevision = 0;
  let pushState: DesktopPushState = { connected: false, resources: [] };
  const pending = new Map<
    string,
    { resolve(value: unknown): void; reject(reason: unknown): void; timer: number }
  >();
  const listeners = new Map<DesktopEventName, Set<(value: unknown) => void>>();
  const receive = (event: MessageEvent) => {
    if (event.origin !== origin || event.source !== source || !isDesktopEnvelope(event.data))
      return;
    const message = event.data;
    if (
      message.instanceId !== bootstrap.instanceId ||
      message.sessionId !== bootstrap.sessionId ||
      message.generation !== bootstrap.generation
    )
      return;
    if (message.kind === "response") {
      const item = pending.get(message.requestId);
      if (!item) return;
      pending.delete(message.requestId);
      clearTimeout(item.timer);
      if (message.ok) item.resolve(message.result);
      else
        item.reject(
          Object.assign(new Error(message.error?.message ?? "Desktop request failed"), {
            code: message.error?.code,
            status: message.error?.status,
          }),
        );
    } else if (message.kind === "event") {
      if (message.event === "theme-changed" && !isDesktopTheme(message.payload)) return;
      if (message.event === "timezone-changed" && !isDesktopTimeZoneEvent(message.payload)) return;
      if (message.event === "navigation" && !isDesktopNavigationEvent(message.payload)) return;
      if (message.event === "window-frame" && !isDesktopWindowFrameState(message.payload)) return;
      try {
        listeners.get(message.event)?.forEach((listener) => listener(message.payload));
      } finally {
        if (message.event === "session-ended") destroy(new Error("Desktop session ended"));
      }
    }
  };
  window.addEventListener("message", receive);
  let focusing = false;
  const requestFocus = () => {
    if (focusing || destroyed) return;
    focusing = true;
    void call<void>("window.focus")
      .catch(() => undefined)
      .finally(() => {
        focusing = false;
      });
  };
  window.addEventListener("pointerdown", requestFocus, true);
  window.addEventListener("focusin", requestFocus, true);
  const request = <T>(method: DesktopMethod, params?: unknown, requestTimeout = timeoutMs) =>
    new Promise<T>((resolve, reject) => {
      if (destroyed) {
        reject(new Error("Desktop client is destroyed"));
        return;
      }
      if (pending.size >= 128) {
        reject(Object.assign(new Error("Too many pending desktop requests"), { code: "BUSY" }));
        return;
      }
      const requestId = `${Date.now().toString(36)}-${++sequence}`;
      const timer = window.setTimeout(() => {
        pending.delete(requestId);
        reject(new Error(`Desktop request timed out: ${method}`));
      }, requestTimeout);
      pending.set(requestId, { resolve, reject, timer });
      try {
        source.postMessage(
          {
            channel: DESKTOP_CHANNEL,
            kind: "request",
            instanceId: bootstrap.instanceId,
            sessionId: bootstrap.sessionId,
            generation: bootstrap.generation,
            requestId,
            method,
            params: unwrapForPostMessage(params),
          },
          origin,
        );
      } catch (error) {
        clearTimeout(timer);
        pending.delete(requestId);
        reject(error);
      }
    });
  const call = <T>(
    method: DesktopMethod,
    params?: unknown,
    requestTimeout = timeoutMs,
  ): Promise<T> => {
    const capture = captureGridExport(
      method,
      params,
      (next) => request(method, next, requestTimeout),
      (next) =>
        request<string[]>("permissions.exportFields", { method, params: next }, requestTimeout),
    );
    const mutation = isBusinessMutation(method);
    if (mutation) activeMutations++;
    return request<T>(method, params, requestTimeout)
      .then((result) => {
        capture(result);
        return result;
      })
      .catch((error) => {
        if (isBusinessMethod(method)) businessFailureRevision++;
        throw error;
      })
      .finally(() => {
        if (mutation) activeMutations--;
      });
  };
  let retryTimer: number | undefined;
  let cancelRetryWait: (() => void) | undefined;
  const destroy = (reason: unknown = new Error("Desktop client destroyed")) => {
    if (destroyed) return;
    destroyed = true;
    dirty = false;
    if (retryTimer !== undefined) {
      clearTimeout(retryTimer);
      retryTimer = undefined;
    }
    cancelRetryWait?.();
    cancelRetryWait = undefined;
    window.removeEventListener("message", receive);
    window.removeEventListener("pagehide", pageHidden);
    window.removeEventListener("pointerdown", requestFocus, true);
    window.removeEventListener("focusin", requestFocus, true);
    for (const item of pending.values()) {
      clearTimeout(item.timer);
      item.reject(reason);
    }
    pending.clear();
    listeners.clear();
    resources.dispose();
  };
  const pageHidden = () => destroy(new Error("Module page closed"));
  window.addEventListener("pagehide", pageHidden);
  let connectedContext: DesktopContext | undefined;
  let permissionSnapshot: DesktopModulePermissionSnapshot | undefined;
  const permissionListeners = new Set<(value: DesktopModulePermissionSnapshot) => void>();
  resources.onDispose(
    bindDesktopFrameworkPermissions({
      snapshot: () => permissionSnapshot,
      subscribe(listener) {
        permissionListeners.add(listener);
        return () => {
          permissionListeners.delete(listener);
        };
      },
    }),
  );
  resources.onDispose(
    subscribe("permissions-changed", (value) => {
      permissionSnapshot = value as DesktopModulePermissionSnapshot;
      permissionListeners.forEach((listener) => listener(permissionSnapshot!));
    }),
  );
  const connect = async () => {
    const deadline = Date.now() + 15_000;
    let last: unknown;
    while (Date.now() < deadline) {
      const attemptStartedAt = Date.now();
      try {
        connectedContext = await call<DesktopContext>("ready", { manualDataRefresh: true }, 1_000);
        pushState = connectedContext.pushState ?? pushState;
        permissionSnapshot = connectedContext.permissionSnapshot;
        if (permissionSnapshot)
          permissionListeners.forEach((listener) => listener(permissionSnapshot!));
        return connectedContext;
      } catch (error) {
        last = error;
        if (destroyed) throw error;
        const backoffMs = Math.min(50 - (Date.now() - attemptStartedAt), deadline - Date.now());
        if (backoffMs > 0) {
          await new Promise<void>((resolve) => {
            cancelRetryWait = resolve;
            retryTimer = window.setTimeout(() => {
              retryTimer = undefined;
              cancelRetryWait = undefined;
              resolve();
            }, backoffMs);
          });
          if (destroyed) throw error;
        }
      }
    }
    throw last;
  };
  let readyPromise: Promise<DesktopContext> | undefined;
  const ready = () => {
    readyPromise ??= connect().catch((error) => {
      readyPromise = undefined;
      throw error;
    });
    return readyPromise;
  };
  // Grids restore settings while mounting, before the iframe load binds its host.
  const storageCall = async <T>(
    method: DesktopMethod,
    params?: unknown,
    requestTimeout = timeoutMs,
  ): Promise<T> => {
    await ready();
    return call<T>(method, params, requestTimeout);
  };
  const storage: StorageService = {
    get: (key) => storageCall("storage.get", { key }),
    set: (key, value, options) => storageCall("storage.set", { key, value, options }),
    remove: (key, options) => storageCall("storage.remove", { key, options }),
    list: (options) => storageCall("storage.list", { options }),
    batch: (operations) => storageCall("storage.batch", { operations }),
    clear: () => storageCall("storage.clear"),
    status: () => storageCall("storage.status"),
  };
  resources.onDispose(bindDesktopFrameworkStorage(storage));
  const tasks = createTaskClient(storageCall);
  resources.onDispose(bindDesktopFrameworkTasks(tasks));
  const commands = createCommandsClient(storageCall);
  const pendingGrids = new Map<string, boolean>();
  const dataLinks = {
    publish: (resource: string) => call<void>("dataLinks.publish", { resource }),
    subscribe: (listener: (value: DesktopDataInvalidation) => void) =>
      subscribe("data-invalidated", listener),
    connection: () => pushState,
    subscribeConnection: (listener: (value: DesktopPushState) => void) =>
      subscribe("push-state", listener),
    registerGrid: async (input: DesktopDataGridRegistration) => {
      await storageCall<void>("dataLinks.registerGrid", { input });
      if (pendingGrids.has(input.gridId))
        await storageCall<void>("dataLinks.pendingGrid", {
          gridId: input.gridId,
          pending: pendingGrids.get(input.gridId),
        });
    },
    pendingGrid: (gridId: string, pending: boolean) => {
      pendingGrids.set(gridId, pending);
      return storageCall<void>("dataLinks.pendingGrid", { gridId, pending });
    },
    unregisterGrid: (gridId: string) => {
      pendingGrids.delete(gridId);
      return storageCall<void>("dataLinks.unregisterGrid", { gridId });
    },
    onRefreshRequested: (listener: (value: { gridId: string }) => void) =>
      subscribe("data-refresh-requested", listener),
    isBlocked: () => dirty || activeMutations > 0 || !!document.querySelector(".form-modal[open]"),
  };
  resources.onDispose(
    subscribe<DesktopPushState>("push-state", (value) => {
      pushState = value;
    }),
  );
  resources.onDispose(
    bindDesktopFrameworkDataLinks({
      subscribe: (listener) =>
        dataLinks.subscribe((value) => {
          if (value.sourceInstanceId !== bootstrap.instanceId) listener(value);
        }),
      isBlocked: dataLinks.isBlocked,
      failureRevision: () => businessFailureRevision,
      notify: (content, type) => call<void>("feedback.tip", { content, type }),
      pendingGrid: dataLinks.pendingGrid,
      registerGrid(input, refresh) {
        let active = true;
        const stop = dataLinks.onRefreshRequested((value) => {
          if (active && value.gridId === input.gridId) void refresh().catch(() => undefined);
        });
        void dataLinks
          .registerGrid(input)
          .then(() => {
            if (!active) void dataLinks.unregisterGrid(input.gridId).catch(() => undefined);
          })
          .catch(() => undefined);
        return () => {
          active = false;
          stop();
          void dataLinks.unregisterGrid(input.gridId).catch(() => undefined);
        };
      },
    }),
  );
  resources.listen(window, "keydown", (event) => {
    const key = event as KeyboardEvent;
    if (
      (key.ctrlKey || key.metaKey) &&
      !key.altKey &&
      !key.shiftKey &&
      key.key.toLowerCase() === "k" &&
      !key.repeat
    ) {
      key.preventDefault();
      void commands.open().catch(() => undefined);
      return;
    }
    if (
      key.altKey &&
      !key.ctrlKey &&
      !key.metaKey &&
      !key.shiftKey &&
      !key.repeat &&
      !key.defaultPrevented &&
      (key.key === "ArrowLeft" || key.key === "ArrowRight") &&
      !isNavigationShortcutBlockedTarget(key.target)
    ) {
      key.preventDefault();
      const direction: DesktopNavigationDirection = key.key === "ArrowLeft" ? "back" : "forward";
      listeners.get("navigation")?.forEach((listener) => listener({ direction }));
    }
  });
  const appBackend: DesktopAppBackend = createAppBackendClient(call, 60_000);
  const dialogTimeoutMs = 300_000;
  const dialogs: DesktopDialogs = {
    openFile: (options) => call("dialogs.openFile", options, dialogTimeoutMs),
    openFiles: (options) => call("dialogs.openFiles", options, dialogTimeoutMs),
    selectDirectory: (options) => call("dialogs.selectDirectory", options, dialogTimeoutMs),
    saveFile: (options) => call("dialogs.saveFile", options, dialogTimeoutMs),
    pickSecret: (options?: DesktopSecretPickerOptions) =>
      call<DesktopPickedSecret | null>("dialogs.pickSecret", options ?? {}, dialogTimeoutMs),
  };
  const clipboard: DesktopClipboard = {
    readText: () => call("clipboard.readText"),
    writeText: (text) => call("clipboard.writeText", { text }),
  };
  const intents: DesktopIntents = {
    list: (intentId?: string) => call<DesktopMatchedIntentHandler[]>("intents.list", { intentId }),
    send: (envelope) => call("intents.send", envelope),
    onReceive: (listener) => subscribe("intent-received", listener),
  };
  const feedback = createFeedbackClient(call);
  resources.onDispose(bindDesktopFrameworkFeedback(feedback));
  const enumDictionaries = createEnumDictionariesClient(call);
  bindDesktopEnumDictionaries(enumDictionaries);
  return {
    operations: <T extends DesktopOperationDeclaration<T>>(declaration: {
      readonly methods: readonly (keyof T & string)[];
      readonly __contracts?: T;
    }) =>
      createDesktopOperationClient<T>(declaration, (method, input) =>
        call(method as DesktopMethod, input),
      ),
    ready,
    resources,
    tasks: {
      ...tasks,
      onCancelRequested: (listener: (value: { id: string }) => void) =>
        subscribe("task-cancel-requested", listener),
    },
    commands: {
      ...commands,
      onExecute: (listener: (value: { id: string }) => void) =>
        subscribe("command-executed", listener),
    },
    resourceQueries: {
      optionSources: () =>
        call<DesktopResourceQueryOptionProvider[]>("resourceQueries.optionSources"),
      schema: (resource: string, action = "read") =>
        call<DesktopResourceQuerySchema | null>("resourceQueries.schema", { resource, action }),
    },
    window: {
      setTitle: (title: string) => call<void>("window.setTitle", { title }),
      setDirty: (value: boolean) => {
        dirty = value;
        return call<void>("window.setDirty", { dirty: value });
      },
      setSettings: (input: boolean | DesktopWindowSettingsState) => {
        const state: DesktopWindowSettingsState =
          typeof input === "boolean" ? { enabled: input } : input;
        return storageCall<void>("window.setSettings", {
          enabled: state.enabled,
          ...(state.active === undefined ? {} : { active: state.active }),
          ...(state.label === undefined ? {} : { label: state.label }),
        });
      },
      onSettings: (listener: () => void) => subscribe<void>("window-settings", () => listener()),
      configureSettings: (
        config: DesktopWindowSettingsOptions,
      ): DesktopWindowSettingsController => {
        let localDisposed = false;
        let state: DesktopWindowSettingsState = {
          enabled: config.enabled ?? true,
          active: config.active ?? false,
          ...(config.label === undefined ? {} : { label: config.label }),
        };
        const sync = () =>
          storageCall<void>("window.setSettings", {
            enabled: state.enabled,
            active: state.enabled ? Boolean(state.active) : false,
            ...(state.enabled && state.label !== undefined ? { label: state.label } : {}),
          });
        const stopListener = subscribe<void>("window-settings", () => {
          if (!localDisposed && state.enabled) config.onOpen();
        });
        const dispose = () => {
          if (localDisposed) return;
          localDisposed = true;
          stopListener();
        };
        const stopResource = resources.onDispose(dispose);
        void sync().catch(() => undefined);
        return {
          setEnabled: (enabled: boolean) => {
            state = { ...state, enabled, active: enabled ? state.active : false };
            return sync();
          },
          setActive: (active: boolean) => {
            state = { ...state, active: state.enabled ? active : false };
            return sync();
          },
          update: (next: DesktopWindowSettingsState) => {
            state = {
              enabled: next.enabled,
              active: next.enabled ? Boolean(next.active) : false,
              ...(next.label === undefined
                ? state.label === undefined
                  ? {}
                  : { label: state.label }
                : { label: next.label }),
            };
            return sync();
          },
          dispose: () => {
            dispose();
            stopResource();
          },
        };
      },
      focus: () => call<void>("window.focus"),
      close: () => call<void>("window.close"),
      setToolbar: (items: DesktopWindowToolbarItem[]) =>
        storageCall<void>("window.setToolbar", { items }),
      setFrame: (options: DesktopWindowFrameOptions) =>
        storageCall<DesktopWindowFrameState>("window.setFrame", options),
      onFrameChanged: (listener: (state: DesktopWindowFrameState) => void) =>
        subscribe("window-frame", listener),
      minimize: () => call<void>("window.minimize"),
      maximize: () => call<void>("window.maximize"),
      restore: () => call<void>("window.snap", { side: "restore" }),
      drag: (input: DesktopWindowDrag) => call<void>("window.drag", input),
      moveBy: (dx: number, dy: number) => call<void>("window.moveBy", { dx, dy }),
      snap: (side: DesktopSnapSide | "restore") => {
        if (side !== "restore" && !isDesktopSnapSide(side)) {
          return Promise.reject(
            Object.assign(new Error("Invalid snap side"), { code: "INVALID_ARGUMENT" }),
          );
        }
        return call<void>("window.snap", { side });
      },
      subscribeOpened: (listener: (params: DesktopOpenParams) => void) =>
        subscribe("window-opened", listener),
      onOpened: (listener: (params: DesktopOpenParams) => void) =>
        subscribe("window-opened", listener),
      open: (appId: string, params?: DesktopOpenParams) =>
        call<void>("window.open", { appId, params }),
      openIntent: (appId: string, intent: DesktopAppIntent) =>
        call<void>("window.open", { appId, params: encodeAppIntent(intent) }),
    },
    onWindowOpened: (listener: (params: DesktopOpenParams) => void) =>
      subscribe("window-opened", listener),
    navigation: {
      onNavigate: (listener: (event: DesktopNavigationEvent) => void) =>
        subscribe("navigation", listener),
    },
    storage,
    theme: {
      async get(): Promise<DesktopTheme> {
        const value = await call<DesktopTheme>("theme.get");
        if (!isDesktopTheme(value)) throw new Error("Invalid desktop theme");
        return value;
      },
      subscribe(listener: (theme: DesktopTheme) => void) {
        return subscribe("theme-changed", listener);
      },
    },
    timeZone: {
      async get(): Promise<string> {
        const value = await call<string>("timezone.get");
        if (typeof value !== "string" || !value.trim()) throw new Error("Invalid desktop timezone");
        return value;
      },
      subscribe(listener: (timeZone: string) => void) {
        return subscribe<DesktopTimeZoneEvent>("timezone-changed", (event) =>
          listener(event.timeZone),
        );
      },
    },
    locale: {
      async get(): Promise<string> {
        const value = await call<string>("locale.get");
        if (typeof value !== "string" || !value.trim()) throw new Error("Invalid desktop locale");
        return value;
      },
      subscribe(listener: (locale: string) => void) {
        return subscribe<DesktopLocaleEvent>("locale-changed", (event) => listener(event.locale));
      },
    },
    foundationAdmin: createFoundationAdminClient(call),
    aiAdmin: createAiAdminClient(call, subscribe),
    selfService: createSelfServiceClient(call),
    systemStatus: { get: () => call<DesktopSystemStatus>("systemStatus.get", {}, 15_000) },
    sudo: createSudoClient(call),
    hostServices: createHostServicesClient(call),
    hostPackages: createHostPackagesClient(call),
    hostFirewall: createHostFirewallClient(call),
    hostLadder: createHostLadderClient(call),
    hostTerminal: createHostTerminalClient(call),
    hostDocker: createHostDockerClient(call),
    widgets: {
      list: () => storageCall<(DesktopWidgetDefinition & { added: boolean })[]>("widgets.list"),
      add: (id: string) => storageCall<boolean>("widgets.add", { id }, 60000),
      remove: (id: string) => storageCall<boolean>("widgets.remove", { id }, 60000),
      openApp: (params?: DesktopOpenParams) => storageCall<void>("widgets.openApp", { params }),
      openPopover: () => storageCall<void>("widgets.openPopover"),
      closePopover: () => storageCall<void>("widgets.closePopover"),
      onResize: (listener: (bounds: WidgetBounds) => void) => subscribe("widget-resize", listener),
      onVisibilityChange: (listener: (visible: boolean) => void) =>
        subscribe<{ visible: boolean }>("visibility", (v) => listener(v.visible)),
    } satisfies DesktopWidgetClient,
    hostMonitor: {
      ...createHostMonitorClient(call),
      async subscribe(options: MonitorSubscription, listener: (frame: MonitorFrame) => void) {
        const id = String(++sequence);
        const stop = subscribe<{ id: string; frame: MonitorFrame }>("monitor-frame", (event) => {
          if (event.id === id) listener(event.frame);
        });
        try {
          await storageCall<void>("monitor.start", { ...options, id });
        } catch (error) {
          stop();
          throw error;
        }
        return () => {
          stop();
          void call<void>("monitor.stop", { id }).catch(() => undefined);
        };
      },
    } satisfies DesktopHostMonitorClient,
    hostPorts: createHostPortsClient(call),
    hostGateway: createHostGatewayClient(call),
    hostLogs: createHostLogsClient(call),
    hostBackup: createHostBackupClient(call),
    hostDisks: createHostDisksClient(call),
    devWorkbench: createDevWorkbenchClient(call, subscribe),
    devEditor: createDevEditorClient(call),
    devDatabase: createDevDatabaseClient(call),
    devApiClient: createDevApiClientClient(call),
    hostSftp: createHostSftpClient(call),
    audit: createAuditClient(call),
    configuration: createConfigurationClient(call),
    enumDictionaries,
    identityAdministration: createIdentityAdministrationClient(call),
    notificationsAdmin: createNotificationsAdminClient(call),
    notificationAdmin: createNotificationsAdminClient(call),
    buckets: createBucketsClient(call),
    appBackend,
    dialogs,
    clipboard,
    intents,
    fileHandlers: {
      list: (query: { extension?: string; isDirectory?: boolean }) =>
        call<DesktopMatchedFileHandler[]>("fileHandlers.list", query),
      openWith: (input: DesktopOpenWithRequest) => call<void>("fileHandlers.openWith", input),
    },
    storageAdmin: createStorageAdminClient(call),
    secretManagement: createSecretManagementClient(call),
    scheduledTasks: createScheduledTasksClient(call),
    users: createUsersClient(call),
    roles: createRolesClient(call),
    ...feedback,
    profile: {
      get: () => call<DesktopProfile>("profile.get"),
      canEdit: () => call<boolean>("profile.canEdit"),
      update: (displayName: string) => call<DesktopProfile>("profile.update", { displayName }),
    },
    permissions: {
      snapshot: async () => {
        await ready();
        return permissionSnapshot;
      },
      refresh: async () => {
        permissionSnapshot = await call<DesktopModulePermissionSnapshot | undefined>(
          "permissions.snapshot",
        );
        if (permissionSnapshot)
          permissionListeners.forEach((listener) => listener(permissionSnapshot!));
        return permissionSnapshot;
      },
      subscribe(listener: (value: DesktopModulePermissionSnapshot) => void) {
        permissionListeners.add(listener);
        return () => {
          permissionListeners.delete(listener);
        };
      },
      onRevoked(resource: string, action: string, listener: () => void) {
        let allowed = hasPermission(permissionSnapshot, resource, action);
        return subscribe<DesktopModulePermissionSnapshot>("permissions-changed", (snapshot) => {
          const next = hasPermission(snapshot, resource, action);
          if (allowed && !next) listener();
          allowed = next;
        });
      },
      canView: (resource: string, field: string, action = "read") =>
        permissionSnapshot === undefined
          ? true
          : (permissionSnapshot.entries
              .find((entry) => entry.resource === resource && entry.action === action)
              ?.visibleFields.includes(field) ?? false),
      canEdit: (resource: string, field: string, action = "edit") =>
        permissionSnapshot === undefined
          ? true
          : (permissionSnapshot.entries
              .find((entry) => entry.resource === resource && entry.action === action)
              ?.editableFields.includes(field) ?? false),
      can: (resource: string, action?: string) =>
        permissionSnapshot
          ? Promise.resolve(
              permissionSnapshot.entries.some(
                (entry) =>
                  `${entry.resource}/${entry.action}` ===
                  (action ? `${resource}/${action}` : resource),
              ),
            )
          : call<boolean>("permissions.can", {
              permission: action ? `${resource}/${action}` : resource,
            }),
    },
    badge: {
      get: () => call<DesktopBadge>("badge.get"),
      refresh: () => call<DesktopBadge>("badge.refresh"),
      subscribe(listener: (summary: DesktopBadge) => void) {
        return subscribe("badge-changed", listener);
      },
    },
    notifications: {
      list: (cursor?: string, limit?: number, unreadOnly?: boolean) =>
        call<DesktopNotificationPage>("notifications.list", { cursor, limit, unreadOnly }),
      markRead: (ids: string[]) =>
        call<DesktopNotificationSummary>("notifications.markRead", { ids }),
      subscribe(listener: (notification: DesktopNotification) => void) {
        return subscribe("notification", listener);
      },
      onOpen(listener: (value: { notificationId: string }) => void) {
        return subscribe("notification-opened", listener);
      },
    },
    reminders: {
      schedule: (input: DesktopReminderInput) =>
        call<DesktopReminder>("reminders.schedule", { input }),
      list: () => call<DesktopReminder[]>("reminders.list"),
      cancel: (id: string) => call<void>("reminders.cancel", { id }),
      snooze: (id: string, minutes: number) =>
        call<DesktopReminder>("reminders.snooze", { id, minutes }),
      dismiss: (id: string) => call<void>("reminders.dismiss", { id }),
      openCenter: () => call<void>("reminders.openCenter"),
      onFired: (listener: (value: DesktopReminder) => void) =>
        subscribe("reminder-fired", listener),
    },
    dataLinks,
    attachments: {
      pick: (options?: DesktopAttachmentPickOptions) =>
        call<DesktopAttachment[]>("attachments.pick", { options }, 120_000),
      preview: (attachment: DesktopAttachment) =>
        call<void>(
          "attachments.preview",
          {
            attachment: {
              id: attachment.id,
              name: attachment.name,
              type: attachment.type,
              size: attachment.size,
              lastModified: attachment.lastModified,
              blob: attachment.blob,
            },
          },
          120_000,
        ),
    },
    workspaces: {
      list: () => call<DesktopNamedWorkspace[]>("workspaces.list"),
      save: (name: string) => call<DesktopNamedWorkspace>("workspaces.save", { name }),
      rename: (id: string, name: string) =>
        call<DesktopNamedWorkspace>("workspaces.rename", { id, name }),
      apply: (id: string) => call<void>("workspaces.apply", { id }, 120_000),
      remove: (id: string) => call<void>("workspaces.remove", { id }),
      openManager: () => call<void>("workspaces.openManager"),
    },
    diagnostics: {
      report: () => call<DesktopDiagnosticReport>("diagnostics.report"),
      download: () => call<void>("diagnostics.download"),
      openFeedback: (description?: string) =>
        call<void>("diagnostics.openFeedback", { description }),
    },
    desktop: {
      getTopology: () => call<DesktopWindowTopologyItem[]>("desktop.getTopology"),
      choreograph: (plan: DesktopChoreographyPlan) => {
        if (!isDesktopChoreographyPlan(plan)) {
          return Promise.reject(
            Object.assign(new Error("Invalid choreography plan"), { code: "INVALID_ARGUMENT" }),
          );
        }
        return call<DesktopChoreographyResult>("desktop.choreograph", { plan });
      },
    },
    companion: {
      setState: (state: DesktopCompanionState) => {
        if (!isDesktopCompanionState(state)) {
          return Promise.reject(
            Object.assign(new Error("Invalid companion state"), { code: "INVALID_ARGUMENT" }),
          );
        }
        return call<void>("companion.setState", { state });
      },
    },
    on(event: DesktopEventName, listener: (value: unknown) => void) {
      if (destroyed) return () => {};
      let set = listeners.get(event);
      if (!set) {
        set = new Set();
        listeners.set(event, set);
      }
      set.add(listener);
      return () => set?.delete(listener);
    },
    destroy,
  };

  function subscribe<T>(event: DesktopEventName, listener: (value: T) => void) {
    if (destroyed) return () => {};
    let set = listeners.get(event);
    if (!set) {
      set = new Set();
      listeners.set(event, set);
    }
    const wrapped = (value: unknown) => listener(value as T);
    set.add(wrapped);
    return () => set?.delete(wrapped);
  }
}

function unwrapForPostMessage(value: unknown, seen = new Map<object, unknown>()): unknown {
  if (value === null || typeof value !== "object") return value;
  if (
    (typeof Blob !== "undefined" && value instanceof Blob) ||
    value instanceof ArrayBuffer ||
    ArrayBuffer.isView(value) ||
    value instanceof Date ||
    value instanceof RegExp
  ) {
    return value;
  }
  if (seen.has(value)) return seen.get(value);
  if (Array.isArray(value)) {
    const copy: unknown[] = [];
    seen.set(value, copy);
    for (const item of value) copy.push(unwrapForPostMessage(item, seen));
    return copy;
  }
  const proto: unknown = Object.getPrototypeOf(value);
  if (proto === null || proto === Object.prototype) {
    const copy: Record<string, unknown> = proto === null ? Object.create(null) : {};
    seen.set(value, copy);
    for (const [key, entry] of Object.entries(value)) {
      copy[key] = unwrapForPostMessage(entry, seen);
    }
    return copy;
  }
  return value;
}

function isBusinessMutation(method: DesktopMethod): boolean {
  if (
    !isBusinessMethod(method) ||
    method.startsWith("hostLogs.") ||
    method === "hostGateway.renderConfig" ||
    method === "hostBackup.verify" ||
    method === "hostDisks.previewOperation" ||
    method === "hostDisks.getTopology" ||
    method === "hostDisks.getSmartOverview"
  )
    return false;
  return !/\.(?:get|list|detail|logs|status|schema|history|options|executors|catalog|canEdit|createAccess|editAccess|download|exportFields|overview|installed|upgradable|search|getJob|state|preview|remoteHosts|secretOptions|probeRemoteHost|createTerminalTicket|createPreviewTicket|containers|containerLogs|createExecTicket|stacks|readStack|getStackJob|images|getImageJob|networks|volumes|snapshot|processDetail|startupItems|engines|projects|workspaces|inspectPath|tree|readFile|fileDiff|inspectSolution|listLspServers|listDapAdapters|listSshKeys|gitStatus|gitDiff|gitLog|gitCommitDetail|gitCompare|gitBranches|gitRemotes|testGitConnection|gitStashes|sessions|devices|sessionDetail|sessionEvents|streamSession|stopSessionStream|connections|testConnection|inspectSqlite|listObjects|describeTable|browseTableRows|redisKeys|redisGetKey|workspace|historyDetail|createStreamTicket|hosts|listEntries|readText|readBlob|stat|createMediaTicket|createDownloadTicket|createShareLink|listTransfers|bucketAccountOptions|bucketPermissions|cacheStatus|transferJobStatus|localPlaces|localEntries|localTree|localProperties|localSearch|localReadContent|localCreateMediaTicket|localIndexStatus|localArchiveEntries|localArchiveJob|localGetUploadSession|localCreateDownloadTicket|renewalSchedule|schedule|refreshSchedule|localTrashPolicy|maintenancePolicy|maintenanceSettings|permissionMaintenanceSettings|listConfiguredExecutors|getConfiguredExecutor|[A-Za-z]*Status|[A-Za-z]*List|[A-Za-z]*Get)$/.test(
    method,
  );
}

function isBusinessMethod(method: DesktopMethod): boolean {
  return /^(configuration|audit|aiAdmin|foundationAdmin|hostServices|hostPackages|hostFirewall|hostLadder|hostTerminal|hostDocker|hostMonitor|hostPorts|hostGateway|hostLogs|hostBackup|hostDisks|hostSftp|devWorkbench|devEditor|devDatabase|devApiClient|identityAdministration|notificationsAdmin|buckets|storageAdmin|secretManagement|scheduledTasks|users|roles|selfService|profile)\./.test(
    method,
  );
}

function hasPermission(
  snapshot: DesktopModulePermissionSnapshot | undefined,
  resource: string,
  action: string,
): boolean {
  return (
    snapshot?.entries.some((entry) => entry.resource === resource && entry.action === action) ??
    false
  );
}

function isNavigationShortcutBlockedTarget(target: EventTarget | null): boolean {
  if (!target || typeof Element === "undefined" || !(target instanceof Element)) return false;
  if (
    target.closest(
      "input, textarea, select, [contenteditable=''], [contenteditable='true'], .xterm, .monaco-editor",
    )
  ) {
    return true;
  }
  return target instanceof HTMLElement && target.isContentEditable;
}
