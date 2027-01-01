import { dispatchScheduledTasks } from "./scheduledTasks";
import type { DesktopScheduledTasks, DesktopScheduledTaskMethod } from "@desktop/contracts";
import { dispatchTasks } from "./taskHost";
import type { DesktopTaskMethod, DesktopTasks } from "@desktop/contracts";
import { dispatchCommands } from "./commands";
import type { DesktopCommandMethod, DesktopCommands } from "@desktop/contracts";
import type {
  DesktopAiStreamEvent,
  DesktopDevSessionStreamEvent,
  DesktopOpenParams,
  DesktopResourceQuerySchema,
  DesktopResourceQueryOptionProvider,
} from "@desktop/contracts";
import { resourceQueryIdentifier } from "./resourceQuery";
import type {
  DesktopSelfService,
  DesktopSelfServiceMethod,
  DesktopSystemStatusApi,
  DesktopSudo,
  DesktopSudoMethod,
  DesktopHostServices,
  DesktopHostServicesMethod,
  DesktopHostPackages,
  DesktopHostPackagesMethod,
  DesktopHostFirewall,
  DesktopHostLadder,
  DesktopHostLadderMethod,
  DesktopHostFirewallMethod,
  DesktopHostTerminal,
  DesktopHostTerminalMethod,
  DesktopHostDocker,
  DesktopHostDockerMethod,
  DesktopHostMonitor,
  DesktopHostMonitorMethod,
  DesktopHostPorts,
  DesktopHostGateway,
  DesktopHostLogs,
  DesktopHostBackup,
  DesktopHostDisks,
  DesktopHostPortsMethod,
  DesktopHostGatewayMethod,
  DesktopHostLogsMethod,
  DesktopHostBackupMethod,
  DesktopHostDisksMethod,
  DesktopDevWorkbench,
  DesktopDevWorkbenchMethod,
  DesktopDevEditor,
  DesktopDevEditorMethod,
  DesktopDevDatabase,
  DesktopDevDatabaseMethod,
  DesktopDevApiClient,
  DesktopDevApiClientMethod,
  DesktopHostSftp,
  DesktopHostSftpMethod,
} from "@desktop/contracts";
import { dispatchSelfService } from "./selfService";
import { dispatchSudo } from "./sudo";
import { dispatchHostServices } from "./hostServices";
import { dispatchHostPackages } from "./hostPackages";
import { dispatchHostFirewall } from "./hostFirewall";
import { dispatchHostLadder } from "./hostLadder";
import { dispatchHostTerminal } from "./hostTerminal";
import { dispatchHostDocker } from "./hostDocker";
import { dispatchHostMonitor, snapshotQuery } from "./hostMonitor";
import { dispatchHostPorts } from "./hostPorts";
import { dispatchHostGateway } from "./hostGateway";
import { dispatchHostLogs } from "./hostLogs";
import { dispatchHostBackup } from "./hostBackup";
import { dispatchHostDisks } from "./hostDisks";
import { dispatchDevWorkbench } from "./devWorkbench";
import { dispatchDevEditor } from "./devEditor";
import { dispatchDevDatabase } from "./devDatabase";
import { dispatchDevApiClient } from "./devApiClient";
import { dispatchHostSftp } from "./hostSftp";
import type { DesktopAiAdmin, DesktopAiAdminMethod } from "@desktop/contracts";
import { dispatchAiAdmin } from "./aiAdmin";
import type { DesktopFoundationAdmin, DesktopFoundationAdminMethod } from "@desktop/contracts";
import { dispatchFoundationAdmin } from "./foundationAdmin";
import { dispatchAudit } from "./audit";
import { dispatchConfiguration } from "./configuration";
import { dispatchEnumDictionaries } from "./enumDictionaries";
import { dispatchIdentityAdministration } from "./identityAdministration";
import { dispatchNotificationsAdmin } from "./notificationsAdmin";
import { dispatchBuckets } from "./buckets";
import { dispatchStorageAdmin } from "./storageAdmin";
import { dispatchSecretManagement } from "./secretManagement";
import type {
  DesktopAudit,
  DesktopAuditMethod,
  DesktopConfiguration,
  DesktopEnumDictionaries,
  DesktopIdentityAdministration,
  DesktopIdentityAdministrationMethod,
  DesktopNotificationsAdmin,
  DesktopNotificationsAdminMethod,
  DesktopBuckets,
  DesktopBucketsMethod,
  DesktopStorageAdmin,
  DesktopStorageAdminMethod,
  DesktopSecretManagement,
  DesktopSecretManagementMethod,
} from "@desktop/contracts";
import { dispatchRoles } from "./roles";
import { dispatchUsers } from "./users";
import { dispatchFeedback } from "./feedback";
import type { DesktopRoles, DesktopUsers, DesktopError } from "@desktop/contracts";
import { createResourceScope } from "./resourceScope";
import type { DesktopOperationBridge } from "./operations";
import {
  DESKTOP_CHANNEL,
  isDesktopChoreographyPlan,
  isDesktopCompanionState,
  isDesktopEnvelope,
  isDesktopSnapSide,
  isDesktopTheme,
  type DesktopChoreographyPlan,
  type DesktopChoreographyResult,
  type DesktopCompanionState,
  type DesktopSnapSide,
  type DesktopWindowTopologyItem,
  type DesktopTheme,
  type DesktopContext,
  type DesktopModulePermissionSnapshot,
  type DesktopBadge,
  type DesktopEventName,
  type DesktopMethod,
  type DesktopNavigationDirection,
  type DesktopWindowSettingsState,
  type DesktopWindowToolbarItem,
  type DesktopWindowFrameOptions,
  type DesktopWindowFrameState,
  type DesktopWindowDrag,
  type DesktopNotification,
  type DesktopNotificationPage,
  type DesktopNotificationSummary,
  type DesktopRequest,
  type StorageBatchOperation,
  type StorageService,
  type DesktopProfile,
  type DesktopFeedback,
  type DesktopAttachments,
  type DesktopDataInvalidation,
  type DesktopDataLinks,
  type DesktopPushState,
  type DesktopDiagnostics,
  type DesktopReminder,
  type DesktopReminders,
  type DesktopWorkspaces,
} from "@desktop/contracts";
import type {
  DesktopWidgets,
  DesktopAppBackendHost,
  DesktopAppBackendStreamTicketRequest,
  DesktopAppIntentEnvelope,
  DesktopClipboard,
  DesktopDialogs,
  DesktopSecretPickerOptions,
  DesktopIntents,
  DesktopFileHandlers,
  DesktopSaveFileDialogOptions,
  WidgetBounds,
  MonitorFrame,
  MonitorSubscription,
} from "@desktop/contracts";
export interface DesktopHostOptions {
  widgets?: DesktopWidgets;
  appBackend?: DesktopAppBackendHost;
  dialogs?: DesktopDialogs;
  clipboard?: DesktopClipboard;
  intents?: DesktopIntents;
  fileHandlers?: DesktopFileHandlers;
  monitor?: (id: string, options?: MonitorSubscription) => void;
  operationBridges?: readonly DesktopOperationBridge[];
  tasks?: DesktopTasks;
  commands?: DesktopCommands;
  targetWindow: Window;
  targetOrigin: string;
  context: DesktopContext;
  storage: StorageService;
  permissions: {
    snapshot?(): Promise<DesktopModulePermissionSnapshot | undefined>;
    can(permission: string): boolean | Promise<boolean>;
    exportFields?(method: DesktopMethod, params: unknown): Promise<string[]>;
  };
  resourceQueries?: {
    schema(resource: string, action: string): Promise<DesktopResourceQuerySchema | null>;
    optionSources?(): Promise<DesktopResourceQueryOptionProvider[]>;
  };
  foundationAdmin?: DesktopFoundationAdmin;
  aiAdmin?: DesktopAiAdmin;
  selfService?: DesktopSelfService;
  systemStatus?: DesktopSystemStatusApi;
  sudo?: DesktopSudo;
  hostServices?: DesktopHostServices;
  hostPackages?: DesktopHostPackages;
  hostFirewall?: DesktopHostFirewall;
  hostLadder?: DesktopHostLadder;
  hostTerminal?: DesktopHostTerminal;
  hostDocker?: DesktopHostDocker;
  hostMonitor?: DesktopHostMonitor;
  hostPorts?: DesktopHostPorts;
  hostGateway?: DesktopHostGateway;
  hostLogs?: DesktopHostLogs;
  hostBackup?: DesktopHostBackup;
  hostDisks?: DesktopHostDisks;
  devWorkbench?: DesktopDevWorkbench;
  devEditor?: DesktopDevEditor;
  devDatabase?: DesktopDevDatabase;
  devApiClient?: DesktopDevApiClient;
  hostSftp?: DesktopHostSftp;
  audit?: DesktopAudit;
  configuration?: DesktopConfiguration;
  enumDictionaries?: DesktopEnumDictionaries;
  identityAdministration?: DesktopIdentityAdministration;
  notificationsAdmin?: DesktopNotificationsAdmin;
  buckets?: DesktopBuckets;
  storageAdmin?: DesktopStorageAdmin;
  secretManagement?: DesktopSecretManagement;
  scheduledTasks?: DesktopScheduledTasks;
  users?: DesktopUsers;
  roles?: DesktopRoles;
  feedback?: DesktopFeedback;
  reminders?: DesktopReminders;
  dataLinks?: DesktopDataLinks;
  attachments?: DesktopAttachments;
  workspaces?: DesktopWorkspaces;
  diagnostics?: DesktopDiagnostics;
  profile?: {
    get(): Promise<DesktopProfile>;
    canEdit(): boolean | Promise<boolean>;
    update(displayName: string): Promise<DesktopProfile>;
  };
  badge?: {
    get(): DesktopBadge | Promise<DesktopBadge>;
    refresh(): DesktopBadge | Promise<DesktopBadge>;
  };
  notifications?: {
    list(
      cursor?: string,
      limit?: number,
      unreadOnly?: boolean,
    ): DesktopNotificationPage | Promise<DesktopNotificationPage>;
    markRead(ids: string[]): DesktopNotificationSummary | Promise<DesktopNotificationSummary>;
  };
  window: {
    setTitle(title: string): void | Promise<void>;
    setDirty(dirty: boolean): void | Promise<void>;
    setSettings?(state: DesktopWindowSettingsState): void | Promise<void>;
    setToolbar?(items: DesktopWindowToolbarItem[]): void | Promise<void>;
    setFrame?(
      options: DesktopWindowFrameOptions,
    ): DesktopWindowFrameState | Promise<DesktopWindowFrameState>;
    minimize?(): void | Promise<void>;
    maximize?(): void | Promise<void>;
    drag?(input: DesktopWindowDrag): void | Promise<void>;
    moveBy?(dx: number, dy: number): void | Promise<void>;
    focus(): void | Promise<void>;
    close(): void | Promise<void>;
    snap?(side: DesktopSnapSide | "restore"): void | Promise<void>;
    open(appId: string, params?: DesktopOpenParams): void | Promise<void>;
  };
  desktop?: {
    getTopology(): DesktopWindowTopologyItem[] | Promise<DesktopWindowTopologyItem[]>;
    choreograph(
      plan: DesktopChoreographyPlan,
    ): DesktopChoreographyResult | Promise<DesktopChoreographyResult>;
  };
  companion?: {
    setState(state: DesktopCompanionState): void | Promise<void>;
  };
  onReady?(context: DesktopContext): void | Promise<void>;
  onRequestSuccess?(method: DesktopMethod): void | Promise<void>;
}
export function createDesktopHost(options: DesktopHostOptions) {
  let destroyed = false;
  const resources = createResourceScope();
  let inFlight = 0;
  let manualDataRefresh = false;
  const context = options.context;
  context.mode = context.widget?.mode ?? "window";
  const currentTheme = (): DesktopTheme => {
    const value = { mode: context.theme ?? "light", accentColor: context.accentColor ?? "#2674df" };
    if (!isDesktopTheme(value)) throw invalid("Invalid desktop theme");
    return value;
  };
  const initialTheme = currentTheme();
  context.theme = initialTheme.mode;
  context.accentColor = initialTheme.accentColor;
  const emit = (event: DesktopEventName, payload?: unknown) => {
    if (destroyed) return;
    options.targetWindow.postMessage(
      {
        channel: DESKTOP_CHANNEL,
        kind: "event",
        instanceId: context.instanceId,
        sessionId: context.sessionId,
        generation: context.generation,
        event,
        payload,
      },
      options.targetOrigin,
    );
  };
  const dispatch = async (method: DesktopMethod, raw: unknown) => {
    if (
      context.widget &&
      ![
        "ready",
        "theme.get",
        "timezone.get",
        "locale.get",
        "window.focus",
        "widgets.openPopover",
        "widgets.closePopover",
        "widgets.openApp",
        "monitor.start",
        "monitor.stop",
        "permissions.can",
        "appBackend.request",
        "aiAdmin.usage.overview",
        "aiAdmin.usage.cliQuotasGet",
      ].includes(method)
    )
      throw Object.assign(new Error("小组件不允许此操作"), { code: "FORBIDDEN" });
    const operationBridge = options.operationBridges?.find((bridge) =>
      bridge.methods.includes(method),
    );
    if (operationBridge) return operationBridge.dispatch(method, raw);
    if (method.startsWith("tasks."))
      return dispatchTasks(method as DesktopTaskMethod, raw, options.tasks);
    if (method.startsWith("commands."))
      return dispatchCommands(method as DesktopCommandMethod, raw, options.commands);
    if (method.startsWith("foundationAdmin."))
      return dispatchFoundationAdmin(
        method as DesktopFoundationAdminMethod,
        raw,
        requireCapability(options.foundationAdmin),
      );
    if (method.startsWith("aiAdmin."))
      return dispatchAiAdmin(method as DesktopAiAdminMethod, raw, options.aiAdmin);
    if (method.startsWith("selfService."))
      return dispatchSelfService(
        method as DesktopSelfServiceMethod,
        raw,
        requireCapability(options.selfService),
      );
    if (method.startsWith("sudo."))
      return dispatchSudo(method as DesktopSudoMethod, raw, options.sudo);
    if (method.startsWith("hostServices."))
      return dispatchHostServices(method as DesktopHostServicesMethod, raw, options.hostServices);
    if (method.startsWith("hostPackages."))
      return dispatchHostPackages(method as DesktopHostPackagesMethod, raw, options.hostPackages);
    if (method.startsWith("hostFirewall."))
      return dispatchHostFirewall(method as DesktopHostFirewallMethod, raw, options.hostFirewall);
    if (method.startsWith("hostLadder."))
      return dispatchHostLadder(method as DesktopHostLadderMethod, raw, options.hostLadder);
    if (method.startsWith("hostTerminal."))
      return dispatchHostTerminal(method as DesktopHostTerminalMethod, raw, options.hostTerminal);
    if (method.startsWith("hostDocker."))
      return dispatchHostDocker(method as DesktopHostDockerMethod, raw, options.hostDocker);
    if (method.startsWith("hostMonitor."))
      return dispatchHostMonitor(method as DesktopHostMonitorMethod, raw, options.hostMonitor);
    if (method.startsWith("hostPorts."))
      return dispatchHostPorts(method as DesktopHostPortsMethod, raw, options.hostPorts);
    if (method.startsWith("hostGateway."))
      return dispatchHostGateway(method as DesktopHostGatewayMethod, raw, options.hostGateway);
    if (method.startsWith("hostLogs."))
      return dispatchHostLogs(method as DesktopHostLogsMethod, raw, options.hostLogs);
    if (method.startsWith("hostBackup."))
      return dispatchHostBackup(method as DesktopHostBackupMethod, raw, options.hostBackup);
    if (method.startsWith("hostDisks."))
      return dispatchHostDisks(method as DesktopHostDisksMethod, raw, options.hostDisks);
    if (method.startsWith("devWorkbench."))
      return dispatchDevWorkbench(method as DesktopDevWorkbenchMethod, raw, options.devWorkbench);
    if (method.startsWith("devEditor."))
      return dispatchDevEditor(method as DesktopDevEditorMethod, raw, options.devEditor);
    if (method.startsWith("devDatabase."))
      return dispatchDevDatabase(method as DesktopDevDatabaseMethod, raw, options.devDatabase);
    if (method.startsWith("devApiClient."))
      return dispatchDevApiClient(method as DesktopDevApiClientMethod, raw, options.devApiClient);
    if (method.startsWith("hostSftp."))
      return dispatchHostSftp(method as DesktopHostSftpMethod, raw, options.hostSftp);
    if (method.startsWith("audit."))
      return dispatchAudit(method as DesktopAuditMethod, raw, options.audit);
    if (method.startsWith("configuration."))
      return dispatchConfiguration(method, raw, options.configuration);
    if (method.startsWith("enumDictionaries."))
      return dispatchEnumDictionaries(method, raw, options.enumDictionaries);
    if (method.startsWith("identityAdministration."))
      return dispatchIdentityAdministration(
        method as DesktopIdentityAdministrationMethod,
        raw,
        options.identityAdministration,
      );
    if (method.startsWith("notificationsAdmin."))
      return dispatchNotificationsAdmin(
        method as DesktopNotificationsAdminMethod,
        raw,
        options.notificationsAdmin,
      );
    if (method.startsWith("buckets."))
      return dispatchBuckets(method as DesktopBucketsMethod, raw, options.buckets);
    if (method.startsWith("storageAdmin."))
      return dispatchStorageAdmin(method as DesktopStorageAdminMethod, raw, options.storageAdmin);
    if (method.startsWith("scheduledTasks."))
      return dispatchScheduledTasks(
        method as DesktopScheduledTaskMethod,
        raw,
        options.scheduledTasks,
      );
    if (method.startsWith("secretManagement."))
      return dispatchSecretManagement(
        method as DesktopSecretManagementMethod,
        raw,
        options.secretManagement,
      );
    if (method.startsWith("roles.")) return dispatchRoles(method, raw, options.roles);
    if (method.startsWith("users.")) return dispatchUsers(method, raw, options.users);
    if (method === "feedback.message" || method === "feedback.tip")
      return dispatchFeedback(method, raw, options.feedback);
    const params = record(raw);
    switch (method) {
      case "appBackend.request": {
        exactKeys(params, [
          "method",
          "path",
          "query",
          "headers",
          "body",
          "timeoutMs",
          "responseType",
        ]);
        const path = requireString(params.path, "path");
        let timeoutMs: number | undefined;
        if (params.timeoutMs !== undefined) {
          if (
            typeof params.timeoutMs !== "number" ||
            !Number.isFinite(params.timeoutMs) ||
            params.timeoutMs <= 0
          ) {
            throw invalid("timeoutMs must be a positive number");
          }
          timeoutMs = params.timeoutMs;
        }
        let responseType: "text" | "bytes" | undefined;
        if (params.responseType !== undefined) {
          if (params.responseType !== "text" && params.responseType !== "bytes") {
            throw invalid("responseType must be text or bytes");
          }
          responseType = params.responseType;
        }
        return requireCapability(options.appBackend).request({
          method: params.method as "GET" | "POST" | "PUT" | "PATCH" | "DELETE" | undefined,
          path,
          query: params.query as
            | Record<string, string | number | boolean | null | undefined>
            | undefined,
          headers: params.headers as Record<string, string> | undefined,
          body: params.body,
          ...(timeoutMs !== undefined ? { timeoutMs } : {}),
          ...(responseType !== undefined ? { responseType } : {}),
        });
      }
      case "appBackend.createStreamTicket": {
        exactKeys(params, ["path", "query"]);
        const backend = requireCapability(options.appBackend);
        return requireCapability(backend.createStreamTicket).call(backend, {
          path: requireString(params.path, "path"),
          query: streamQuery(params.query),
        });
      }
      case "dialogs.openFile":
        return requireCapability(options.dialogs).openFile(fileDialogOptions(raw));
      case "dialogs.openFiles":
        return requireCapability(options.dialogs).openFiles(fileDialogOptions(raw));
      case "dialogs.selectDirectory":
        return requireCapability(options.dialogs).selectDirectory(fileDialogOptions(raw));
      case "dialogs.saveFile":
        return requireCapability(options.dialogs).saveFile(fileDialogOptions(raw, true));
      case "dialogs.pickSecret": {
        const dialogsApi = requireCapability(options.dialogs);
        if (!dialogsApi.pickSecret) {
          throw Object.assign(new Error("Secret picker is unavailable"), { code: "NOT_SUPPORTED" });
        }
        return dialogsApi.pickSecret(secretPickerOptions(raw));
      }
      case "clipboard.readText":
        exactKeys(params, []);
        return requireCapability(options.clipboard).readText();
      case "clipboard.writeText":
        exactKeys(params, ["text"]);
        if (typeof params.text !== "string") throw invalid("text must be a string");
        return requireCapability(options.clipboard).writeText(params.text);
      case "intents.list":
        exactKeys(params, ["intentId"]);
        return requireCapability(options.intents).list(optionalString(params.intentId, "intentId"));
      case "intents.send":
        exactKeys(params, ["appId", "intent", "payload"]);
        return requireCapability(options.intents).send({
          appId: requireString(params.appId, "appId"),
          intent: requireString(params.intent, "intent"),
          payload: params.payload,
        });
      case "fileHandlers.list":
        exactKeys(params, ["extension", "isDirectory"]);
        return requireCapability(options.fileHandlers).list({
          extension:
            typeof params.extension === "string" && params.extension.length > 0
              ? params.extension
              : undefined,
          isDirectory: typeof params.isDirectory === "boolean" ? params.isDirectory : undefined,
        });
      case "fileHandlers.openWith":
        exactKeys(params, ["appId", "handlerId", "path", "isDirectory"]);
        return requireCapability(options.fileHandlers).openWith({
          appId: requireString(params.appId, "appId"),
          handlerId: requireString(params.handlerId, "handlerId"),
          path: requireString(params.path, "path"),
          isDirectory: typeof params.isDirectory === "boolean" ? params.isDirectory : undefined,
        });
      case "reminders.schedule":
        exactKeys(params, ["input"]);
        return requireCapability(options.reminders).schedule(reminderInput(params.input));
      case "reminders.list":
        exactKeys(params, []);
        return requireCapability(options.reminders).list();
      case "reminders.cancel":
        exactKeys(params, ["id"]);
        return requireCapability(options.reminders).cancel(requireString(params.id, "id"));
      case "reminders.snooze":
        exactKeys(params, ["id", "minutes"]);
        if (
          !Number.isSafeInteger(params.minutes) ||
          Number(params.minutes) < 1 ||
          Number(params.minutes) > 10_080
        )
          throw invalid("minutes must be between 1 and 10080");
        return requireCapability(options.reminders).snooze(
          requireString(params.id, "id"),
          Number(params.minutes),
        );
      case "reminders.dismiss":
        exactKeys(params, ["id"]);
        return requireCapability(options.reminders).dismiss(requireString(params.id, "id"));
      case "reminders.openCenter":
        exactKeys(params, []);
        return requireCapability(options.reminders).openCenter();
      case "dataLinks.publish":
        exactKeys(params, ["resource"]);
        return requireCapability(options.dataLinks).publish(
          requireString(params.resource, "resource"),
        );
      case "dataLinks.registerGrid": {
        exactKeys(params, ["input"]);
        const input = record(params.input);
        exactKeys(input, ["gridId", "title", "resources"]);
        const gridId = requireString(input.gridId, "gridId");
        const title = requireString(input.title, "title");
        if (gridId.length > 240 || title.length > 100) throw invalid("表格标识或标题过长");
        const gridResources = stringArray(input.resources, "resources");
        return requireCapability(requireCapability(options.dataLinks).registerGrid)({
          gridId,
          title,
          resources: gridResources,
        });
      }
      case "dataLinks.pendingGrid":
        exactKeys(params, ["gridId", "pending"]);
        return requireCapability(requireCapability(options.dataLinks).pendingGrid)(
          requireString(params.gridId, "gridId"),
          requireBoolean(params.pending, "pending"),
        );
      case "dataLinks.unregisterGrid":
        exactKeys(params, ["gridId"]);
        return requireCapability(requireCapability(options.dataLinks).unregisterGrid)(
          requireString(params.gridId, "gridId"),
        );
      case "attachments.pick":
        exactKeys(params, ["options"]);
        return requireCapability(options.attachments).pick(attachmentOptions(params.options));
      case "attachments.preview":
        exactKeys(params, ["attachment"]);
        return requireCapability(options.attachments).preview(attachment(params.attachment));
      case "workspaces.list":
        exactKeys(params, []);
        return requireCapability(options.workspaces).list();
      case "workspaces.save":
        exactKeys(params, ["name"]);
        return requireCapability(options.workspaces).save(requireString(params.name, "name"));
      case "workspaces.rename":
        exactKeys(params, ["id", "name"]);
        return requireCapability(options.workspaces).rename(
          requireString(params.id, "id"),
          requireString(params.name, "name"),
        );
      case "workspaces.apply":
        exactKeys(params, ["id"]);
        return requireCapability(options.workspaces).apply(requireString(params.id, "id"));
      case "workspaces.remove":
        exactKeys(params, ["id"]);
        return requireCapability(options.workspaces).remove(requireString(params.id, "id"));
      case "workspaces.openManager":
        exactKeys(params, []);
        return requireCapability(options.workspaces).openManager();
      case "diagnostics.report":
        exactKeys(params, []);
        return requireCapability(options.diagnostics).report();
      case "diagnostics.download":
        exactKeys(params, []);
        return requireCapability(options.diagnostics).download();
      case "diagnostics.openFeedback":
        exactKeys(params, ["description"]);
        return requireCapability(options.diagnostics).openFeedback(
          optionalString(params.description, "description"),
        );
      case "resourceQueries.optionSources":
        exactKeys(params, []);
        return requireCapability(requireCapability(options.resourceQueries).optionSources)();
      case "resourceQueries.schema":
        exactKeys(params, ["resource", "action"]);
        return requireCapability(options.resourceQueries).schema(
          resourceQueryIdentifier(params.resource, true),
          resourceQueryIdentifier(params.action, true),
        );
      case "systemStatus.get":
        exactKeys(params, []);
        return requireCapability(options.systemStatus).get();
      case "theme.get":
        if (Object.keys(params).length) throw invalid("theme.get does not accept parameters");
        return currentTheme();
      case "timezone.get":
        if (Object.keys(params).length) throw invalid("timezone.get does not accept parameters");
        return context.timeZone ?? "Asia/Shanghai";
      case "locale.get":
        if (Object.keys(params).length) throw invalid("locale.get does not accept parameters");
        return context.locale ?? "zh-CN";
      case "profile.get":
        exactKeys(params, []);
        return requireCapability(options.profile).get();
      case "profile.canEdit":
        exactKeys(params, []);
        return requireCapability(options.profile).canEdit();
      case "profile.update": {
        exactKeys(params, ["displayName"]);
        const name = requireString(params.displayName, "displayName");
        if (!name.trim() || name.length > 100) throw invalid("显示名称需要填写且最多 100 个字符");
        return requireCapability(options.profile).update(name.trim());
      }
      case "widgets.list":
        return requireCapability(options.widgets).list();
      case "widgets.add":
      case "widgets.remove":
        exactKeys(params, ["id"]);
        return requireCapability(options.widgets)[method === "widgets.add" ? "add" : "remove"](
          requireString(params.id, "id"),
        );
      case "widgets.openApp":
        return requireCapability(options.widgets).openApp(openParams(params.params));
      case "widgets.openPopover":
        return requireCapability(options.widgets).openPopover();
      case "widgets.closePopover":
        return requireCapability(options.widgets).closePopover();
      case "monitor.stop":
        return requireCapability(options.monitor)(requireString(params.id, "id"));
      case "monitor.start": {
        exactKeys(params, ["id", "interval", "query"]);
        const interval = params.interval;
        if (interval !== 0 && interval !== 1000 && interval !== 2000 && interval !== 5000)
          throw invalid("采样间隔无效");
        const query = snapshotQuery(params.query);
        if (
          (context.widget && query) ||
          (query?.limit ?? 0) > 2000 ||
          (query?.state?.length ?? 0) > 32
        )
          throw invalid("订阅范围无效");
        return requireCapability(options.monitor)(requireString(params.id, "id"), {
          interval,
          query,
        });
      }
      case "ready":
        manualDataRefresh = params.manualDataRefresh === true;
        if (options.permissions.snapshot)
          context.permissionSnapshot = await options.permissions.snapshot();
        await options.onReady?.(context);
        return context;
      case "window.setTitle":
        return options.window.setTitle(requireString(params.title, "title"));
      case "window.setDirty":
        return options.window.setDirty(requireBoolean(params.dirty, "dirty"));
      case "window.setSettings": {
        exactKeys(params, ["enabled", "active", "label"]);
        const enabled = requireBoolean(params.enabled, "enabled");
        const active =
          params.active === undefined ? false : requireBoolean(params.active, "active");
        const label = optionalString(params.label, "label");
        if (label !== undefined && (!label.trim() || label.length > 40))
          throw invalid("设置按钮名称无效");
        return options.window.setSettings?.({
          enabled,
          active: enabled ? active : false,
          ...(enabled && label ? { label: label.trim() } : {}),
        });
      }
      case "window.focus":
        return options.window.focus();
      case "window.close":
        return options.window.close();
      case "window.setToolbar":
        exactKeys(portalParams(params), ["items"]);
        return requireCapability(options.window.setToolbar)(toolbarItems(params.items));
      case "window.setFrame": {
        exactKeys(portalParams(params), ["header", "compactSize"]);
        const header = requireBoolean(params.header, "header");
        const setFrame = requireCapability(options.window.setFrame);
        if (params.compactSize === undefined) return setFrame({ header });
        if (header) throw invalid("紧凑窗口必须由应用绘制标题栏");
        const size = portalParams(params.compactSize);
        exactKeys(size, ["width", "height"]);
        const width = frameInteger(size.width, 240, 960);
        const height = frameInteger(size.height, 40, 640);
        return setFrame({ header, compactSize: { width, height } });
      }
      case "window.minimize":
      case "window.maximize":
        exactKeys(portalParams(params), []);
        return requireCapability(
          method === "window.minimize" ? options.window.minimize : options.window.maximize,
        )();
      case "window.drag": {
        exactKeys(portalParams(params), ["phase", "pointerId", "screenX", "screenY", "x", "y"]);
        const phase = params.phase;
        if (phase !== "prepare" && phase !== "move" && phase !== "finish" && phase !== "cancel")
          throw invalid("未知的窗口拖动阶段");
        return requireCapability(options.window.drag)({
          phase,
          pointerId: frameInteger(params.pointerId, 0, 2147483647),
          screenX: frameInteger(params.screenX, -131072, 131072),
          screenY: frameInteger(params.screenY, -131072, 131072),
          x: frameInteger(params.x, 0, 32768),
          y: frameInteger(params.y, 0, 32768),
        });
      }
      case "window.moveBy": {
        exactKeys(portalParams(params), ["dx", "dy"]);
        const dx = frameInteger(params.dx, -16384, 16384);
        const dy = frameInteger(params.dy, -16384, 16384);
        return requireCapability(options.window.moveBy)(dx, dy);
      }
      case "window.snap": {
        exactKeys(portalParams(params), ["side"]);
        if (params.side !== "restore" && !isDesktopSnapSide(params.side)) {
          throw invalid("无效的分屏方向");
        }
        return requireCapability(options.window.snap)(params.side);
      }
      case "desktop.getTopology":
        exactKeys(portalParams(params), []);
        return requireCapability(options.desktop).getTopology();
      case "desktop.choreograph": {
        exactKeys(portalParams(params), ["plan"]);
        if (!isDesktopChoreographyPlan(params.plan)) {
          throw invalid("窗口编排计划无效");
        }
        return requireCapability(options.desktop).choreograph(params.plan);
      }
      case "companion.setState": {
        exactKeys(portalParams(params), ["state"]);
        if (
          !isDesktopCompanionState(params.state) ||
          (params.state.appId !== undefined && params.state.appId !== context.appId)
        ) {
          throw invalid("伴生状态参数无效");
        }
        return requireCapability(options.companion).setState({
          ...params.state,
          appId: context.appId,
        });
      }
      case "window.open":
        return options.window.open(requireString(params.appId, "appId"), openParams(params.params));
      case "permissions.can":
        return options.permissions.can(requireString(params.permission, "permission"));
      case "permissions.snapshot":
        exactKeys(params, []);
        return requireCapability(options.permissions.snapshot)();
      case "permissions.exportFields":
        exactKeys(params, ["method", "params"]);
        return requireCapability(options.permissions.exportFields)(
          requireString(params.method, "method") as DesktopMethod,
          params.params,
        );
      case "badge.get":
        return requireCapability(options.badge).get();
      case "badge.refresh":
        return requireCapability(options.badge).refresh();
      case "notifications.list":
        return requireCapability(options.notifications).list(
          optionalString(params.cursor, "cursor"),
          optionalLimit(params.limit),
          params.unreadOnly === undefined
            ? undefined
            : requireBoolean(params.unreadOnly, "unreadOnly"),
        );
      case "notifications.markRead":
        return requireCapability(options.notifications).markRead(stringArray(params.ids, "ids"));
      case "storage.get":
        return options.storage.get(requireString(params.key, "key"));
      case "storage.set":
        return options.storage.set(
          requireString(params.key, "key"),
          params.value,
          storageOptions(params.options),
        );
      case "storage.remove":
        return options.storage.remove(
          requireString(params.key, "key"),
          storageOptions(params.options),
        );
      case "storage.list":
        return options.storage.list(listOptions(params.options));
      case "storage.batch":
        return options.storage.batch(batchOperations(params.operations));
      case "storage.clear":
        return options.storage.clear();
      case "storage.status":
        return options.storage.status();
      default:
        throw invalid("Unknown desktop method");
    }
  };
  const receive = async (event: MessageEvent) => {
    if (
      destroyed ||
      event.origin !== options.targetOrigin ||
      event.source !== options.targetWindow ||
      !isDesktopEnvelope(event.data) ||
      event.data.kind !== "request"
    )
      return;
    const request = event.data as DesktopRequest;
    if (
      request.instanceId !== context.instanceId ||
      request.sessionId !== context.sessionId ||
      request.generation !== context.generation
    )
      return;
    if (inFlight >= 128) {
      respond(request, false, undefined, {
        code: "BUSY",
        message: "Too many pending desktop requests",
      });
      return;
    }
    inFlight++;
    try {
      const result = await dispatch(request.method, request.params);
      await options.onRequestSuccess?.(request.method);
      respond(request, true, result);
    } catch (error) {
      const value = error as Partial<DesktopError>;
      respond(request, false, undefined, {
        code: value.code ?? "DESKTOP_ERROR",
        message: value.message ?? "Desktop request failed",
        ...(Number.isInteger(value.status) && value.status! >= 400 && value.status! <= 599
          ? { status: value.status }
          : {}),
      });
    } finally {
      inFlight--;
    }
  };
  const respond = (
    request: DesktopRequest,
    ok: boolean,
    result?: unknown,
    error?: DesktopError,
  ) => {
    if (!destroyed)
      options.targetWindow.postMessage(
        {
          channel: DESKTOP_CHANNEL,
          kind: "response",
          instanceId: context.instanceId,
          sessionId: context.sessionId,
          generation: context.generation,
          requestId: request.requestId,
          ok,
          result,
          error,
        },
        options.targetOrigin,
      );
  };
  resources.listen(window, "message", (event) => {
    void receive(event as MessageEvent);
  });
  const emitIntent = (envelope: DesktopAppIntentEnvelope) => {
    if (!context.widget && envelope.appId === context.appId) emit("intent-received", envelope);
  };
  if (!context.widget && options.intents)
    resources.onDispose(options.intents.onReceive(emitIntent));
  const stopStorage = options.storage.onChange?.((value) => emit("storage-invalidated", value));
  if (stopStorage) resources.onDispose(stopStorage);
  let stopBadge: (() => void) | undefined;
  let stopNotifications: (() => void) | undefined;
  return {
    emitIntent,
    emitWidgetResize(value: WidgetBounds) {
      if (context.widget) Object.assign(context.widget, value);
      emit("widget-resize", value);
    },
    emitMonitor(id: string, frame: MonitorFrame) {
      emit("monitor-frame", { id, frame });
    },
    emitTaskCancelRequested(id: string) {
      emit("task-cancel-requested", { id });
    },
    emitCommand(id: string) {
      emit("command-executed", { id });
    },
    emitAiStream(value: DesktopAiStreamEvent) {
      emit("ai-stream", value);
    },
    emitDevSessionStream(value: DesktopDevSessionStreamEvent) {
      emit("dev-session-stream", value);
    },
    emitTheme(value: DesktopTheme) {
      if (destroyed) return;
      if (!isDesktopTheme(value)) throw invalid("Invalid desktop theme");
      context.theme = value.mode;
      context.accentColor = value.accentColor;
      emit("theme-changed", { mode: value.mode, accentColor: value.accentColor });
    },
    emitTimeZone(timeZone: string) {
      if (destroyed) return;
      const trimmed = timeZone.trim();
      if (!trimmed || trimmed.length > 100) throw invalid("Invalid desktop timezone");
      context.timeZone = trimmed;
      emit("timezone-changed", { timeZone: trimmed });
    },
    emitLocale(locale: string) {
      if (destroyed) return;
      const trimmed = locale.trim();
      if (!trimmed || trimmed.length > 32) throw invalid("Invalid desktop locale");
      context.locale = trimmed;
      emit("locale-changed", { locale: trimmed });
    },
    emitVisibility(visible: boolean) {
      emit("visibility", { visible });
    },
    emitBadge(value: DesktopBadge) {
      emit("badge-changed", value);
    },
    emitNotification(value: DesktopNotification) {
      emit("notification", value);
    },
    emitWindowOpened(params: DesktopOpenParams) {
      if (destroyed) return;
      context.params = openParams(params);
      emit("window-opened", context.params);
    },
    emitWindowSettings() {
      emit("window-settings");
    },
    emitWindowFrame(state: DesktopWindowFrameState) {
      context.windowFrame = state;
      emit("window-frame", state);
    },
    emitNavigation(direction: DesktopNavigationDirection) {
      if (destroyed) return;
      if (direction !== "back" && direction !== "forward") {
        throw invalid("Invalid navigation direction");
      }
      emit("navigation", { direction });
    },
    emitNotificationOpened(notificationId: string) {
      emit("notification-opened", { notificationId });
    },
    emitReminder(value: DesktopReminder) {
      emit("reminder-fired", value);
    },
    emitPermissions(value: DesktopModulePermissionSnapshot) {
      emit("permissions-changed", value);
    },
    emitDataInvalidation(value: DesktopDataInvalidation) {
      if (value.eventId && !manualDataRefresh) return;
      emit("data-invalidated", value);
    },
    emitDataRefreshRequest(value: { gridId: string }) {
      if (manualDataRefresh) emit("data-refresh-requested", value);
    },
    emitPushState(value: DesktopPushState) {
      context.pushState = value;
      if (manualDataRefresh) emit("push-state", value);
    },
    bindNotifications(badge: () => void, notifications: () => void) {
      stopBadge?.();
      stopNotifications?.();
      stopBadge = resources.onDispose(badge);
      stopNotifications = resources.onDispose(notifications);
    },
    destroy(reason = "host-destroyed") {
      if (destroyed) return;
      try {
        emit("session-ended", { reason });
      } finally {
        destroyed = true;
        resources.dispose();
        stopBadge = undefined;
        stopNotifications = undefined;
      }
    },
  };
}
function requireString(value: unknown, name: string): string {
  if (typeof value !== "string" || !value)
    throw Object.assign(new Error(`${name} must be a non-empty string`), {
      code: "INVALID_ARGUMENT",
    });
  return value;
}
function requireBoolean(value: unknown, name: string): boolean {
  if (typeof value !== "boolean")
    throw Object.assign(new Error(`${name} must be a boolean`), { code: "INVALID_ARGUMENT" });
  return value;
}
function optionalString(value: unknown, name: string): string | undefined {
  if (value === undefined) return undefined;
  return requireString(value, name);
}
function optionalLimit(value: unknown): number | undefined {
  if (value === undefined) return undefined;
  if (!Number.isSafeInteger(value) || Number(value) < 1 || Number(value) > 100)
    throw invalid("limit must be between 1 and 100");
  return Number(value);
}
function stringArray(value: unknown, name: string): string[] {
  if (
    !Array.isArray(value) ||
    value.length === 0 ||
    value.length > 100 ||
    !value.every((item) => typeof item === "string" && item)
  )
    throw invalid(`${name} must be a non-empty string array`);
  return value;
}
function record(value: unknown): Record<string, unknown> {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw invalid("params must be an object");
  return value as Record<string, unknown>;
}
function invalid(message: string) {
  return Object.assign(new Error(message), { code: "INVALID_ARGUMENT" });
}
function exactKeys(params: Record<string, unknown>, allowed: string[]) {
  if (Object.keys(params).some((key) => !allowed.includes(key)))
    throw invalid("请求包含未允许字段");
}
function requireCapability<T>(value: T | undefined): T {
  if (!value)
    throw Object.assign(new Error("Desktop capability is unavailable"), { code: "NOT_SUPPORTED" });
  return value;
}

function toolbarItems(value: unknown): DesktopWindowToolbarItem[] {
  if (!Array.isArray(value) || value.length > 8) throw invalid("工具栏按钮数量无效");
  const ids = new Set<string>();
  function text(raw: unknown) {
    if (typeof raw !== "string" || !raw.trim() || raw.length > 100) throw invalid("工具栏文本无效");
    return raw.trim();
  }
  function command(item: Record<string, unknown>) {
    const id = text(item.id);
    if (!/^[a-zA-Z0-9_.:-]{1,80}$/.test(id) || ids.has(id)) throw invalid("工具栏命令无效");
    ids.add(id);
    return { id, title: text(item.title) };
  }
  return Array.from(value, (raw: unknown) => {
    const item = portalParams(raw);
    exactKeys(item, ["id", "title", "icon", "label", "pressed", "menu"]);
    const icon = text(item.icon);
    if (!/^[a-z][a-z0-9-]{0,39}$/.test(icon)) throw invalid("工具栏图标无效");
    const button: DesktopWindowToolbarItem = { ...command(item), icon };
    if (item.label !== undefined) button.label = text(item.label);
    if (item.pressed !== undefined) button.pressed = requireBoolean(item.pressed, "pressed");
    if (item.menu !== undefined) {
      if (!Array.isArray(item.menu) || !item.menu.length || item.menu.length > 32)
        throw invalid("工具栏菜单数量无效");
      button.menu = Array.from(item.menu, (entry: unknown) => {
        const choice = portalParams(entry);
        exactKeys(choice, ["id", "title"]);
        return command(choice);
      });
    }
    return button;
  });
}

function frameInteger(value: unknown, min: number, max: number) {
  if (typeof value !== "number" || !Number.isInteger(value) || value < min || value > max)
    throw invalid("窗口尺寸或位移无效");
  return value;
}

function portalParams(value: unknown) {
  const params = record(value);
  const prototype: unknown = Object.getPrototypeOf(params);
  if (prototype !== null && prototype !== Object.prototype)
    throw invalid("Expected a plain object");
  return params;
}

function streamQuery(value: unknown): DesktopAppBackendStreamTicketRequest["query"] {
  if (value === undefined) return undefined;
  const query = portalParams(value);
  if (
    Object.values(query).some(
      (item) =>
        item !== null &&
        item !== undefined &&
        typeof item !== "string" &&
        typeof item !== "boolean" &&
        !Number.isFinite(item),
    )
  )
    throw invalid("Invalid stream query");
  return query as DesktopAppBackendStreamTicketRequest["query"];
}

function secretPickerOptions(value: unknown): DesktopSecretPickerOptions | undefined {
  if (value === undefined) return undefined;
  const options = portalParams(value);
  exactKeys(options, ["title", "category", "allowCreate"]);
  optionalString(options.title, "title");
  optionalString(options.category, "category");
  if (options.allowCreate !== undefined && typeof options.allowCreate !== "boolean") {
    throw invalid("Invalid allowCreate option");
  }
  return options as DesktopSecretPickerOptions;
}

function fileDialogOptions(value: unknown, save = false): DesktopSaveFileDialogOptions | undefined {
  if (value === undefined) return undefined;
  const options = portalParams(value);
  exactKeys(options, [
    "title",
    "initialPath",
    "backgroundIndex",
    "accept",
    ...(save ? ["suggestedName"] : []),
  ]);
  optionalString(options.title, "title");
  if (options.backgroundIndex !== undefined && typeof options.backgroundIndex !== "boolean")
    throw invalid("Invalid indexing permission");
  optionalString(options.initialPath, "initialPath");
  optionalString(options.suggestedName, "suggestedName");
  if (
    options.accept !== undefined &&
    (!Array.isArray(options.accept) ||
      !options.accept.every((entry) => typeof entry === "string" && entry.length > 0))
  )
    throw invalid("Invalid file types");
  return options;
}

function storageOptions(value: unknown) {
  const item = record(value);
  if (
    item.ttlMs !== undefined &&
    item.ttlMs !== null &&
    (typeof item.ttlMs !== "number" || !Number.isFinite(item.ttlMs) || item.ttlMs < 0)
  )
    throw invalid("Invalid ttlMs");
  if (
    item.expectedRevision !== undefined &&
    item.expectedRevision !== null &&
    (!Number.isSafeInteger(item.expectedRevision) || Number(item.expectedRevision) < 0)
  )
    throw invalid("Invalid expectedRevision");
  return {
    ttlMs: item.ttlMs as number | null | undefined,
    expectedRevision: item.expectedRevision as number | null | undefined,
  };
}
function listOptions(value: unknown) {
  const item = record(value);
  if (item.prefix !== undefined && typeof item.prefix !== "string") throw invalid("Invalid prefix");
  if (item.cursor !== undefined && typeof item.cursor !== "string") throw invalid("Invalid cursor");
  if (item.limit !== undefined && (!Number.isSafeInteger(item.limit) || Number(item.limit) < 1))
    throw invalid("Invalid limit");
  return item as { prefix?: string; cursor?: string; limit?: number };
}
function batchOperations(value: unknown): StorageBatchOperation[] {
  if (!Array.isArray(value) || value.length > 1000)
    throw invalid("operations must be an array of at most 1000 items");
  return value.map((operation) => {
    const item = record(operation);
    const key = requireString(item.key, "key");
    const options = storageOptions(item);
    if (item.type === "set") return { type: "set", key, value: item.value, ...options };
    if (item.type === "remove")
      return { type: "remove", key, expectedRevision: options.expectedRevision };
    throw invalid("Invalid batch operation type");
  });
}

function openParams(value: unknown): DesktopOpenParams | undefined {
  if (value === undefined) return undefined;
  const values = record(value);
  if (
    Object.keys(values).length > 16 ||
    Object.entries(values).some(
      ([key, item]) =>
        key.length > 64 ||
        (typeof item !== "string" &&
          typeof item !== "boolean" &&
          typeof item !== "number" &&
          item !== null) ||
        (typeof item === "string" && item.length > 2048) ||
        (typeof item === "number" && !Number.isFinite(item)),
    )
  )
    throw invalid("窗口启动参数无效");
  return { ...values } as DesktopOpenParams;
}

function reminderInput(value: unknown) {
  const item = record(value);
  exactKeys(item, ["title", "body", "dueAt", "openParams"]);
  const title = requireString(item.title, "title");
  const dueAt = requireString(item.dueAt, "dueAt");
  if (title.length > 60 || !Number.isFinite(Date.parse(dueAt))) throw invalid("提醒参数无效");
  const body = optionalString(item.body, "body");
  if (body && body.length > 500) throw invalid("提醒内容最多 500 个字符");
  return {
    title,
    dueAt,
    ...(body ? { body } : {}),
    ...(item.openParams === undefined ? {} : { openParams: openParams(item.openParams) }),
  };
}

function attachmentOptions(value: unknown) {
  if (value === undefined) return undefined;
  const item = record(value);
  exactKeys(item, ["title", "accept", "multiple", "maxFiles", "maxFileBytes"]);
  const title = optionalString(item.title, "title");
  if (title && title.length > 100) throw invalid("附件选择器标题过长");
  if (
    item.accept !== undefined &&
    (!Array.isArray(item.accept) ||
      item.accept.length > 20 ||
      !item.accept.every((entry) => typeof entry === "string" && entry.length <= 100))
  )
    throw invalid("附件类型列表无效");
  for (const key of ["maxFiles", "maxFileBytes"] as const)
    if (item[key] !== undefined && (!Number.isSafeInteger(item[key]) || Number(item[key]) < 1))
      throw invalid(`${key} 无效`);
  if (item.multiple !== undefined && typeof item.multiple !== "boolean")
    throw invalid("multiple 无效");
  return item as never;
}

function attachment(value: unknown) {
  const item = record(value);
  exactKeys(item, ["id", "name", "type", "size", "lastModified", "blob"]);
  for (const key of ["id", "name", "type"] as const) {
    const text = requireString(item[key], key);
    if (text.length > 255) throw invalid("附件元数据无效");
  }
  if (!(item.blob instanceof Blob) || item.blob.size > 20 * 1024 * 1024)
    throw invalid("附件数据无效");
  if (item.size !== item.blob.size || !Number.isSafeInteger(item.lastModified))
    throw invalid("附件元数据无效");
  return item as never;
}
