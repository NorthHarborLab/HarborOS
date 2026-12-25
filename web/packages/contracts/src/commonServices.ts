export interface DesktopReminderInput {
  title: string;
  body?: string;
  dueAt: string;
  openParams?: Record<string, string | number | boolean | null>;
}

export interface DesktopReminder extends DesktopReminderInput {
  id: string;
  appId: string;
  createdAt: string;
  status: "scheduled" | "fired" | "dismissed";
}

export interface DesktopReminders {
  schedule(input: DesktopReminderInput): Promise<DesktopReminder>;
  list(): Promise<DesktopReminder[]>;
  cancel(id: string): Promise<void>;
  snooze(id: string, minutes: number): Promise<DesktopReminder>;
  dismiss(id: string): Promise<void>;
  openCenter(): Promise<void>;
}

export type DesktopReminderMethod = `reminders.${keyof DesktopReminders}`;

export interface DesktopDataInvalidation {
  resource: string;
  sourceAppId: string;
  occurredAt: string;
  eventId?: string;
  cursor?: string;
  taskId?: string;
  resourceVersion?: string;
  operationId?: string;
  sourceInstanceId?: string;
  reason?: "changed" | "replay";
}

export interface DesktopPushState {
  connected: boolean;
  resources: readonly string[];
}

export interface DesktopDataGridRegistration {
  gridId: string;
  title: string;
  resources: readonly string[];
}

export interface DesktopDataLinks {
  publish(resource: string): Promise<void>;
  registerGrid?(input: DesktopDataGridRegistration): Promise<void>;
  pendingGrid?(gridId: string, pending: boolean): Promise<void>;
  unregisterGrid?(gridId: string): Promise<void>;
}

export type DesktopDataLinkMethod = `dataLinks.${keyof DesktopDataLinks}`;

export interface DesktopAttachmentPickOptions {
  title?: string;
  accept?: string[];
  multiple?: boolean;
  maxFiles?: number;
  maxFileBytes?: number;
}

export interface DesktopAttachment {
  id: string;
  name: string;
  type: string;
  size: number;
  lastModified: number;
  blob: Blob;
}

export interface DesktopAttachments {
  pick(options?: DesktopAttachmentPickOptions): Promise<DesktopAttachment[]>;
  preview(attachment: DesktopAttachment): Promise<void>;
}

export type DesktopAttachmentMethod = `attachments.${keyof DesktopAttachments}`;

export interface DesktopNamedWorkspace {
  id: string;
  name: string;
  windowCount: number;
  createdAt: string;
  updatedAt: string;
}

export interface DesktopWorkspaces {
  list(): Promise<DesktopNamedWorkspace[]>;
  save(name: string): Promise<DesktopNamedWorkspace>;
  rename(id: string, name: string): Promise<DesktopNamedWorkspace>;
  apply(id: string): Promise<void>;
  remove(id: string): Promise<void>;
  openManager(): Promise<void>;
}

export type DesktopWorkspaceMethod = `workspaces.${keyof DesktopWorkspaces}`;

export interface DesktopDiagnosticReport {
  generatedAt: string;
  desktopVersion: string;
  environmentId: string;
  browser: string;
  online: boolean;
  storage: {
    backend: "opfs-sqlite" | "indexeddb" | "memory";
    persistent: boolean;
    usedBytes: number;
    quotaBytes: number;
  } | null;
  modules: Array<{ id: string; version: string; state: "available" | "open" }>;
  windows: Array<{ appId: string; status: string; dirty: boolean }>;
}

export interface DesktopDiagnostics {
  report(): Promise<DesktopDiagnosticReport>;
  download(): Promise<void>;
  openFeedback(description?: string): Promise<void>;
}

export type DesktopDiagnosticMethod = `diagnostics.${keyof DesktopDiagnostics}`;
