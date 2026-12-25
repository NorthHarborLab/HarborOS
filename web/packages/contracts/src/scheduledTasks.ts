export type ScheduledTaskState =
  | "queued"
  | "running"
  | "retrying"
  | "succeeded"
  | "failed"
  | "cancelled";
export type ScheduledTaskSourceFilter = "all" | "user" | "app" | "memo";
export type ScheduledTaskManagementMode = "user" | "app";
export type ConfiguredTaskExecutorKind = "http-webhook" | "host-command" | "notification-message";
export interface ScheduledTaskQuery {
  page: number;
  pageSize: number;
  query?: string;
  status?: ScheduledTaskState;
  source?: ScheduledTaskSourceFilter;
}
export interface ScheduledTaskConfiguration {
  name: string;
  description: string | null;
  configuredExecutorId?: string | null;
  targetService: string;
  executorKey: string;
  scheduleKind: "interval" | "cron" | "once";
  intervalSeconds: number;
  cronExpression: string | null;
  runAt?: string | null;
  timeZoneId: string;
  enabled: boolean;
  timeoutSeconds: number;
  maxAttempts: number;
  retryDelaySeconds: number;
  parametersJson: string;
}
/** Server-side field projection intentionally omits unauthorized properties. */
export interface ScheduledTaskRecord extends Partial<ScheduledTaskConfiguration> {
  id: string;
  managementMode?: ScheduledTaskManagementMode;
  ownerService?: string | null;
  ownerAppId?: string | null;
  ownerResourceKey?: string | null;
  revision?: string;
  appliedRevision?: string;
  nextRunAt?: string | null;
  lastAttemptAt?: string | null;
  lastSucceededAt?: string | null;
  lastStatus?: ScheduledTaskState | null;
  lastErrorCode?: string | null;
  lastErrorMessage?: string | null;
  successCount?: number;
  failureCount?: number;
  createdAt?: string;
  updatedAt?: string;
}
export interface ScheduledTaskExecution {
  id: string;
  taskId: string;
  source?: "scheduled" | "manual";
  status?: ScheduledTaskState;
  attempts?: number;
  scheduledAt?: string;
  startedAt?: string | null;
  completedAt?: string | null;
  httpStatusCode?: number | null;
  errorCode?: string | null;
  errorMessage?: string | null;
}
export interface ScheduledTaskExecutor {
  serviceId: string;
  key: string;
  name: string;
  description: string | null;
  allowManualSchedule?: boolean;
}
export interface ConfiguredTaskExecutorRecord {
  id: string;
  code: string;
  name: string;
  description: string;
  kind: ConfiguredTaskExecutorKind;
  enabled: boolean;
  configurationJson: string;
  revision: string;
  createdAt: string;
  updatedAt: string;
}
export interface ConfiguredTaskExecutorInput {
  code: string;
  name: string;
  description?: string | null;
  kind: ConfiguredTaskExecutorKind;
  enabled: boolean;
  configurationJson: string;
  revision?: string;
}
export interface ScheduledTaskPage<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}
export interface ScheduledTaskMutation {
  id: string;
  revision: string;
}
export interface ScheduledTaskAccess {
  editableFields: string[];
  managementMode?: ScheduledTaskManagementMode;
}
export interface DesktopScheduledTasks {
  list(query: ScheduledTaskQuery): Promise<ScheduledTaskPage<ScheduledTaskRecord>>;
  get(id: string): Promise<ScheduledTaskRecord>;
  executors(query: ScheduledTaskQuery): Promise<ScheduledTaskPage<ScheduledTaskExecutor>>;
  history(
    id: string,
    query: ScheduledTaskQuery,
  ): Promise<ScheduledTaskPage<ScheduledTaskExecution>>;
  createAccess(): Promise<ScheduledTaskAccess>;
  editAccess(id: string): Promise<ScheduledTaskAccess>;
  create(input: Partial<ScheduledTaskConfiguration>): Promise<ScheduledTaskMutation>;
  update(
    id: string,
    input: Partial<ScheduledTaskConfiguration> & { revision: string },
  ): Promise<ScheduledTaskMutation>;
  remove(id: string, revision: string): Promise<{ deleted: boolean; id: string }>;
  run(
    id: string,
    revision: string,
  ): Promise<{ executionId: string; taskId: string; status: "queued" }>;
  listConfiguredExecutors(enabledOnly?: boolean): Promise<ConfiguredTaskExecutorRecord[]>;
  getConfiguredExecutor(id: string): Promise<ConfiguredTaskExecutorRecord>;
  createConfiguredExecutor(
    input: ConfiguredTaskExecutorInput,
  ): Promise<ConfiguredTaskExecutorRecord>;
  updateConfiguredExecutor(
    id: string,
    input: ConfiguredTaskExecutorInput,
  ): Promise<ConfiguredTaskExecutorRecord>;
  deleteConfiguredExecutor(id: string): Promise<{ deleted: boolean; id: string }>;
  secretOptions(): Promise<string[]>;
}
export type DesktopScheduledTaskMethod = `scheduledTasks.${keyof DesktopScheduledTasks}`;
