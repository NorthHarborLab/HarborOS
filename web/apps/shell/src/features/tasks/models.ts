import type { DesktopTask } from "@desktop/contracts";

export type UnifiedTaskStatus =
  | "queued"
  | "running"
  | "retrying"
  | "succeeded"
  | "published"
  | "failed"
  | "cancelled"
  | "timed-out"
  | "interrupted"
  | "unknown";

export type ServerTaskResource =
  | "storage.local-delete"
  | "ai.job"
  | "audit.event-export"
  | "audit.system-export";

export interface UnifiedTask {
  id: string;
  businessId: string;
  resource: "local" | ServerTaskResource;
  sourceAppId: string | null;
  sourceLabel: string;
  title: string;
  detail: string | null;
  status: UnifiedTaskStatus;
  rawStatus: string | null;
  statusLabel: string;
  statusReadable: boolean;
  progress: number | null;
  error: string | null;
  cancellationRequested: boolean;
  createdAt: string | null;
  updatedAt: string | null;
  completedAt: string | null;
  localTask?: DesktopTask;
  canCancel: boolean;
  canDownload: boolean;
  canOpen: boolean;
  details: ReadonlyArray<{ label: string; value: string }>;
  downloadFormats?: ReadonlyArray<{ label: string; value: string }>;
}

export interface ServerTaskPage {
  items: UnifiedTask[];
  total: number;
}

export interface ServerTaskProvider {
  readonly resource: ServerTaskResource;
  readonly permission: string;
  list(offset: number, limit: number, view: "active" | "history"): Promise<ServerTaskPage>;
  detail(id: string): Promise<UnifiedTask>;
  cancel?(id: string): Promise<void>;
  download?(id: string, format?: string): Promise<ServerTaskDownload[]>;
}

export interface ServerTaskDownload {
  blob: Blob;
  fileName: string;
}

export const ACTIVE_TASK_STATUSES = new Set<UnifiedTaskStatus>(["queued", "running", "retrying"]);

export function isTaskActive(task: Pick<UnifiedTask, "status" | "statusReadable">): boolean {
  return task.statusReadable && ACTIVE_TASK_STATUSES.has(task.status);
}

export function isTaskTerminal(task: Pick<UnifiedTask, "status" | "statusReadable">): boolean {
  return task.statusReadable && !ACTIVE_TASK_STATUSES.has(task.status);
}

export function serverTaskId(resource: ServerTaskResource, businessId: string): string {
  return `${resource}:${businessId}`;
}

export function localTask(task: DesktopTask): UnifiedTask {
  const status: UnifiedTaskStatus = task.status === "completed" ? "succeeded" : task.status;
  return {
    id: `local:${task.id}`,
    businessId: task.id,
    resource: "local",
    sourceAppId: task.sourceAppId,
    sourceLabel: task.sourceAppId,
    title: task.title,
    detail: task.detail,
    status,
    rawStatus: task.status,
    statusLabel: statusText(status),
    statusReadable: true,
    progress: task.progress,
    error: task.error,
    cancellationRequested: false,
    createdAt: task.createdAt,
    updatedAt: task.updatedAt,
    completedAt: task.completedAt,
    localTask: task,
    canCancel: task.status === "running" && task.cancellable === true,
    canDownload: task.status === "completed" && Boolean(task.result?.available),
    canOpen: task.status !== "running" || Boolean(task.result),
    details: [],
  };
}

export function statusText(status: UnifiedTaskStatus): string {
  return (
    {
      queued: "排队中",
      running: "进行中",
      retrying: "等待重试",
      succeeded: "已完成",
      published: "已发布",
      failed: "失败",
      cancelled: "已取消",
      "timed-out": "已超时",
      interrupted: "已中断",
      unknown: "结果未知",
    } satisfies Record<UnifiedTaskStatus, string>
  )[status];
}
