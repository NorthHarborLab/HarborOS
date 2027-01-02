import type { DesktopWidgetContext, DesktopWidgets } from "./widgets";
import type {
  DesktopAppBackendMethod,
  DesktopClipboardMethod,
  DesktopDialogsMethod,
  DesktopFileHandlersMethod,
  DesktopIntentsMethod,
} from "./appBackend";
export * from "./id";
export * from "./intents";
export * from "./choreography";
import type { DesktopChoreographyMethod } from "./choreography";
export type * from "./appBackend";
import type { DesktopScheduledTaskMethod } from "./scheduledTasks";
export type * from "./scheduledTasks";
import type { DesktopTaskMethod } from "./tasks";
export * from "./tasks";
import type { DesktopCommandMethod } from "./commands";
export * from "./commands";
import type { DesktopSelfServiceMethod } from "./selfService";
export * from "./selfService";
export * from "./systemStatus";
import type { DesktopSudoMethod } from "./sudo";
export * from "./sudo";
import type { DesktopHostServicesMethod } from "./hostServices";
export * from "./hostServices";
import type { DesktopHostPackagesMethod } from "./hostPackages";
export * from "./hostPackages";
import type { DesktopHostFirewallMethod } from "./hostFirewall";
import type { DesktopHostLadderMethod } from "./hostLadder";
export * from "./hostFirewall";
export * from "./hostLadder";
import type { DesktopHostTerminalMethod } from "./hostTerminal";
export * from "./hostTerminal";
import type { DesktopHostDockerMethod } from "./hostDocker";
export * from "./hostDocker";
import type { DesktopHostMonitorMethod } from "./hostMonitor";
export * from "./hostMonitor";
import type { DesktopHostPortsMethod } from "./hostPorts";
import type { DesktopHostGatewayMethod } from "./hostGateway";
import type { DesktopHostLogsMethod } from "./hostLogs";
import type { DesktopHostBackupMethod } from "./hostBackup";
import type { DesktopHostDisksMethod } from "./hostDisks";
export * from "./hostPorts";
export * from "./hostGateway";
export * from "./hostLogs";
export * from "./hostBackup";
export * from "./hostDisks";
import type { DesktopDevWorkbenchMethod } from "./devWorkbench";
export * from "./devWorkbench";
import type { DesktopDevEditorMethod } from "./devEditor";
export * from "./devEditor";
import type { DesktopDevDatabaseMethod } from "./devDatabase";
export * from "./devDatabase";
import type { DesktopDevApiClientMethod } from "./devApiClient";
export * from "./devApiClient";
import type { DesktopHostSftpMethod } from "./hostSftp";
export * from "./hostSftp";
import type { DesktopAiAdminMethod } from "./aiAdmin";
export * from "./aiAdmin";
import type { DesktopFoundationAdminMethod } from "./foundationAdmin";
export * from "./foundationAdmin";
import type { DesktopAuditMethod } from "./audit";
export type * from "./audit";
import type { DesktopConfigurationMethod } from "./configuration";
export type * from "./configuration";
import type { DesktopEnumDictionariesMethod } from "./enumDictionaries";
export type * from "./enumDictionaries";
import type { DesktopIdentityAdministrationMethod } from "./identityAdministration";
export type * from "./identityAdministration";
import type { DesktopNotificationsAdminMethod } from "./notificationsAdmin";
export type * from "./notificationsAdmin";
import type { DesktopBucketsMethod } from "./buckets";
export type * from "./buckets";
import type { DesktopStorageAdminMethod } from "./storageAdmin";
export type * from "./storageAdmin";
import type { DesktopSecretManagementMethod } from "./secretManagement";
export type * from "./secretManagement";
import type { DesktopFeedbackMethod } from "./feedback";
export type * from "./feedback";
import type { DesktopRolesMethod } from "./roles";
export type * from "./roles";
import type { DesktopUsersMethod } from "./users";
export type * from "./users";
import type {
  DesktopAttachmentMethod,
  DesktopDataLinkMethod,
  DesktopPushState,
  DesktopDiagnosticMethod,
  DesktopReminderMethod,
  DesktopWorkspaceMethod,
} from "./commonServices";
export type * from "./commonServices";
export type * from "./resourceQuery";
export const DESKTOP_CHANNEL = "mistyberry.desktop.v1" as const;

export interface DesktopTheme {
  mode: "light" | "dark";
  accentColor: string;
}

export type DesktopOpenParams = Record<string, string | number | boolean | null>;

export type * from "./widgets";
export interface DesktopTimeZoneEvent {
  timeZone: string;
}
export interface DesktopLocaleEvent {
  locale: string;
}
export type DesktopNavigationDirection = "back" | "forward";
export interface DesktopNavigationEvent {
  direction: DesktopNavigationDirection;
}
export interface DesktopContext {
  mode?: "window" | "widget" | "widget-popover";
  /** Present when this window supports app-drawn controls. */
  windowFrame?: DesktopWindowFrameState;
  /** Shell can render a detached command bar for this window. */
  windowToolbar?: true;
  /** The Shell can continue a confirmed title drag beyond this embedded frame. */
  windowDrag?: true;
  widget?: DesktopWidgetContext;
  pushState?: DesktopPushState;
  permissionSnapshot?: DesktopModulePermissionSnapshot;
  params?: DesktopOpenParams;
  accountId: string;
  environmentId: string;
  appId: string;
  instanceId: string;
  sessionId: string;
  generation: number;
  locale?: string;
  timeZone?: string;
  theme?: "light" | "dark";
  accentColor?: string;
}

export interface DesktopError {
  code: string;
  message: string;
  details?: unknown;
  status?: number;
}

interface EnvelopeBase {
  channel: typeof DESKTOP_CHANNEL;
  instanceId: string;
  sessionId: string;
  generation: number;
}

export interface DesktopRequest extends EnvelopeBase {
  kind: "request";
  requestId: string;
  method: DesktopMethod;
  params?: unknown;
}

export interface DesktopResponse extends EnvelopeBase {
  kind: "response";
  requestId: string;
  ok: boolean;
  result?: unknown;
  error?: DesktopError;
}

export interface DesktopEvent extends EnvelopeBase {
  kind: "event";
  event: DesktopEventName;
  payload?: unknown;
}

export type DesktopEnvelope = DesktopRequest | DesktopResponse | DesktopEvent;
export interface DesktopWindowToolbarItem {
  id: string;
  title: string;
  /** Name of a bundled Lucide icon, without the namespace. */
  icon: string;
  label?: string;
  pressed?: boolean;
  menu?: { id: string; title: string }[];
}

export interface DesktopWindowFrameOptions {
  header: boolean;
  /** Temporary outer size in CSS pixels. Omit to resume the normal layout. */
  compactSize?: { width: number; height: number };
}

export interface DesktopWindowDrag {
  phase: "prepare" | "move" | "finish" | "cancel";
  pointerId: number;
  screenX: number;
  screenY: number;
  /** Original pointer position inside the app in CSS pixels. */
  x: number;
  y: number;
}

export interface DesktopWindowFrameState {
  header: boolean;
  compact: boolean;
  maximized: boolean;
}

export function isDesktopWindowFrameState(value: unknown): value is DesktopWindowFrameState {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const state = value as Partial<DesktopWindowFrameState>;
  return (
    typeof state.header === "boolean" &&
    typeof state.compact === "boolean" &&
    typeof state.maximized === "boolean" &&
    !(state.compact && (state.header || state.maximized))
  );
}

export interface DesktopWindowSettingsState {
  enabled: boolean;
  active?: boolean;
  label?: string;
}

export type DesktopEventName =
  | "permissions-changed"
  | "task-cancel-requested"
  | "command-executed"
  | "ai-stream"
  | "dev-session-stream"
  | "theme-changed"
  | "timezone-changed"
  | "locale-changed"
  | "visibility"
  | "session-ended"
  | "storage-invalidated"
  | "badge-changed"
  | "notification"
  | "notification-opened"
  | "intent-received"
  | "window-opened"
  | "window-settings"
  | "window-frame"
  | "navigation"
  | "reminder-fired"
  | "data-refresh-requested"
  | "widget-resize"
  | "monitor-frame"
  | "push-state"
  | "data-invalidated"
  | "companion-state-changed"
  | "presence-changed";
export type DesktopMethod =
  | `widgets.${keyof DesktopWidgets}`
  | DesktopChoreographyMethod
  | DesktopAppBackendMethod
  | DesktopClipboardMethod
  | DesktopDialogsMethod
  | DesktopFileHandlersMethod
  | DesktopIntentsMethod
  | "monitor.start"
  | "monitor.stop"
  | DesktopScheduledTaskMethod
  | DesktopTaskMethod
  | DesktopCommandMethod
  | "resourceQueries.schema"
  | "resourceQueries.optionSources"
  | DesktopSelfServiceMethod
  | "systemStatus.get"
  | DesktopSudoMethod
  | DesktopHostServicesMethod
  | DesktopHostPackagesMethod
  | DesktopHostFirewallMethod
  | DesktopHostLadderMethod
  | DesktopHostTerminalMethod
  | DesktopHostDockerMethod
  | DesktopHostMonitorMethod
  | DesktopHostPortsMethod
  | DesktopHostGatewayMethod
  | DesktopHostLogsMethod
  | DesktopHostBackupMethod
  | DesktopHostDisksMethod
  | DesktopDevWorkbenchMethod
  | DesktopDevEditorMethod
  | DesktopDevDatabaseMethod
  | DesktopDevApiClientMethod
  | DesktopHostSftpMethod
  | DesktopAiAdminMethod
  | DesktopFoundationAdminMethod
  | DesktopAuditMethod
  | DesktopConfigurationMethod
  | DesktopEnumDictionariesMethod
  | DesktopIdentityAdministrationMethod
  | DesktopNotificationsAdminMethod
  | DesktopBucketsMethod
  | DesktopStorageAdminMethod
  | DesktopSecretManagementMethod
  | DesktopFeedbackMethod
  | DesktopRolesMethod
  | DesktopUsersMethod
  | DesktopReminderMethod
  | DesktopDataLinkMethod
  | DesktopAttachmentMethod
  | DesktopWorkspaceMethod
  | DesktopDiagnosticMethod
  | "theme.get"
  | "timezone.get"
  | "locale.get"
  | "ready"
  | "window.setTitle"
  | "window.setDirty"
  | "window.setSettings"
  | "window.setToolbar"
  | "window.setFrame"
  | "window.minimize"
  | "window.maximize"
  | "window.moveBy"
  | "window.drag"
  | "window.focus"
  | "window.close"
  | "window.open"
  | "storage.get"
  | "storage.set"
  | "storage.remove"
  | "storage.list"
  | "storage.batch"
  | "storage.clear"
  | "storage.status"
  | "permissions.can"
  | "permissions.snapshot"
  | "permissions.exportFields"
  | "badge.get"
  | "badge.refresh"
  | "notifications.list"
  | "notifications.markRead"
  | "profile.get"
  | "profile.canEdit"
  | "profile.update";

/** The authenticated administrator's own profile; never an arbitrary account lookup. */
export interface DesktopProfile {
  id: string;
  username: string;
  displayName: string;
  email: string | null;
  hasAvatar: boolean;
}

export interface DesktopNotification {
  id: string;
  appId: string;
  type: "module" | "system";
  title: string | null;
  body: string | null;
  reference: { entityId: string } | null;
  showToast: boolean;
  showInInbox: boolean;
  countsTowardBadge: boolean;
  createdAt: string;
  expiresAt: string | null;
  readAt: string | null;
}

export interface DesktopNotificationSummary {
  cursor: string;
  inboxUnreadCount: number;
  modules: Array<{ appId: string; unreadCount: number }>;
}

export interface DesktopBadge {
  cursor: string;
  unreadCount: number;
}

export interface DesktopNotificationPage {
  items: DesktopNotification[];
  nextCursor: string | null;
  summary: DesktopNotificationSummary;
}

export interface StorageValue<T = unknown> {
  value: T;
  revision: number;
  expiresAt: number | null;
}
export interface StorageSetOptions {
  ttlMs?: number | null;
  expectedRevision?: number | null;
}
export interface StorageMutationResult {
  revision: number;
}
export interface StorageListOptions {
  prefix?: string;
  cursor?: string;
  limit?: number;
}
export interface StorageListEntry<T = unknown> extends StorageValue<T> {
  key: string;
}
export interface StorageListResult<T = unknown> {
  items: StorageListEntry<T>[];
  cursor: string | null;
}
export type StorageBatchOperation =
  | {
      type: "set";
      key: string;
      value: unknown;
      ttlMs?: number | null;
      expectedRevision?: number | null;
    }
  | { type: "remove"; key: string; expectedRevision?: number | null };
export interface StorageStatus {
  persistent: boolean;
  backend: "opfs-sqlite" | "indexeddb" | "memory";
  usedBytes: number;
  quotaBytes: number;
  reason?: string;
}
export interface StorageInvalidation {
  key: string | "*";
  source: "local" | "remote";
}
export interface StorageService {
  get<T = unknown>(key: string): Promise<StorageValue<T> | null>;
  set(key: string, value: unknown, options?: StorageSetOptions): Promise<StorageMutationResult>;
  remove(key: string, options?: Pick<StorageSetOptions, "expectedRevision">): Promise<boolean>;
  list<T = unknown>(options?: StorageListOptions): Promise<StorageListResult<T>>;
  batch(operations: StorageBatchOperation[]): Promise<void>;
  clear(): Promise<void>;
  status(): Promise<StorageStatus>;
  onChange?(listener: (event: StorageInvalidation) => void): () => void;
  dispose?(): void;
}

export function isDesktopEnvelope(value: unknown): value is DesktopEnvelope {
  if (!value || typeof value !== "object") return false;
  const candidate = value as Record<string, unknown>;
  const base =
    candidate.channel === DESKTOP_CHANNEL &&
    (candidate.kind === "request" || candidate.kind === "response" || candidate.kind === "event") &&
    typeof candidate.instanceId === "string" &&
    typeof candidate.sessionId === "string" &&
    Number.isSafeInteger(candidate.generation);
  if (!base) return false;
  if (candidate.kind === "request")
    return typeof candidate.requestId === "string" && typeof candidate.method === "string";
  if (candidate.kind === "response")
    return typeof candidate.requestId === "string" && typeof candidate.ok === "boolean";
  return DESKTOP_EVENTS.has(candidate.event);
}

export function isDesktopTheme(value: unknown): value is DesktopTheme {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const theme = value as Record<string, unknown>;
  return (
    (theme.mode === "light" || theme.mode === "dark") &&
    typeof theme.accentColor === "string" &&
    /^#[0-9a-f]{6}$/i.test(theme.accentColor)
  );
}

export function isDesktopTimeZoneEvent(value: unknown): value is DesktopTimeZoneEvent {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const event = value as Record<string, unknown>;
  return typeof event.timeZone === "string" && event.timeZone.trim().length > 0;
}

export function isDesktopNavigationEvent(value: unknown): value is DesktopNavigationEvent {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const event = value as Record<string, unknown>;
  return event.direction === "back" || event.direction === "forward";
}

const DESKTOP_EVENTS = new Set<unknown>([
  "permissions-changed",
  "task-cancel-requested",
  "command-executed",
  "ai-stream",
  "dev-session-stream",
  "theme-changed",
  "timezone-changed",
  "locale-changed",
  "visibility",
  "session-ended",
  "storage-invalidated",
  "badge-changed",
  "notification",
  "notification-opened",
  "intent-received",
  "window-opened",
  "window-settings",
  "window-frame",
  "navigation",
  "reminder-fired",
  "data-refresh-requested",
  "widget-resize",
  "monitor-frame",
  "push-state",
  "data-invalidated",
  "companion-state-changed",
  "presence-changed",
]);
export * from "./modulePermissions";
import type { DesktopModulePermissionSnapshot } from "./modulePermissions";
