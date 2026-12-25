export type DesktopTaskStatus = "running" | "completed" | "failed" | "interrupted";

export interface DesktopTaskResult {
  fileName: string;
  mediaType: string;
  size: number;
  available: boolean;
}

export interface DesktopTask {
  id: string;
  sourceAppId: string;
  title: string;
  detail: string | null;
  status: DesktopTaskStatus;
  progress: number | null;
  error: string | null;
  retryable: boolean;
  cancellable?: boolean;
  createdAt: string;
  updatedAt: string;
  completedAt: string | null;
  result: DesktopTaskResult | null;
}

export interface DesktopTaskCreateInput {
  title: string;
  detail?: string;
  retryable?: boolean;
  cancellable?: boolean;
}

export interface DesktopTaskUpdateInput {
  title?: string;
  detail?: string | null;
  progress?: number | null;
}

export interface DesktopTaskCompletion {
  fileName?: string;
  mediaType?: string;
  bytes?: Uint8Array;
  size?: number;
  unavailableReason?: string;
}

export interface DesktopTaskListOptions {
  cursor?: string;
  limit?: number;
  status?: DesktopTaskStatus;
}

export interface DesktopTaskPage {
  items: DesktopTask[];
  cursor: string | null;
}

export interface DesktopTasks {
  create(input: DesktopTaskCreateInput): Promise<DesktopTask>;
  update(id: string, input: DesktopTaskUpdateInput): Promise<DesktopTask>;
  complete(id: string, completion?: DesktopTaskCompletion): Promise<DesktopTask>;
  fail(id: string, error: string, retryable?: boolean): Promise<DesktopTask>;
  list(options?: DesktopTaskListOptions): Promise<DesktopTaskPage>;
  open(id: string): Promise<void>;
}

export type DesktopTaskMethod =
  | "tasks.create"
  | "tasks.update"
  | "tasks.complete"
  | "tasks.fail"
  | "tasks.list"
  | "tasks.open";
