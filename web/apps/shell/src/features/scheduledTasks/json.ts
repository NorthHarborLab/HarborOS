import type {
  ConfiguredTaskExecutorKind,
  ConfiguredTaskExecutorRecord,
  ScheduledTaskAccess,
  ScheduledTaskExecution,
  ScheduledTaskExecutor,
  ScheduledTaskMutation,
  ScheduledTaskPage,
  ScheduledTaskRecord,
  ScheduledTaskState,
} from "@desktop/contracts";

const invalid = () =>
  Object.assign(new Error("任务管理响应格式无效"), { code: "INVALID_RESPONSE", status: 502 });
export function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}
export function text(value: unknown): string {
  if (typeof value !== "string") throw invalid();
  return value;
}
function integer(value: unknown): number {
  if (!Number.isSafeInteger(value) || Number(value) < 0) throw invalid();
  return Number(value);
}
function state(value: unknown): ScheduledTaskState {
  if (
    value !== "queued" &&
    value !== "running" &&
    value !== "retrying" &&
    value !== "succeeded" &&
    value !== "failed" &&
    value !== "cancelled"
  )
    throw invalid();
  return value;
}
export function taskRecord(raw: unknown): ScheduledTaskRecord {
  const value = object(raw);
  const result: ScheduledTaskRecord = { id: text(value.id) };
  for (const key of [
    "name",
    "targetService",
    "executorKey",
    "timeZoneId",
    "parametersJson",
    "revision",
    "appliedRevision",
    "createdAt",
    "updatedAt",
  ] as const)
    if (value[key] !== undefined) result[key] = text(value[key]);
  for (const key of [
    "description",
    "configuredExecutorId",
    "cronExpression",
    "runAt",
    "ownerService",
    "ownerAppId",
    "ownerResourceKey",
    "nextRunAt",
    "lastAttemptAt",
    "lastSucceededAt",
    "lastErrorCode",
    "lastErrorMessage",
  ] as const)
    if (value[key] !== undefined) result[key] = value[key] === null ? null : text(value[key]);
  if (value.managementMode !== undefined) {
    if (value.managementMode !== "user" && value.managementMode !== "app") throw invalid();
    result.managementMode = value.managementMode;
  }
  for (const key of [
    "intervalSeconds",
    "timeoutSeconds",
    "maxAttempts",
    "retryDelaySeconds",
    "successCount",
    "failureCount",
  ] as const)
    if (value[key] !== undefined) result[key] = integer(value[key]);
  if (value.enabled !== undefined) {
    if (typeof value.enabled !== "boolean") throw invalid();
    result.enabled = value.enabled;
  }
  if (value.scheduleKind !== undefined) {
    if (
      value.scheduleKind !== "cron" &&
      value.scheduleKind !== "interval" &&
      value.scheduleKind !== "once"
    )
      throw invalid();
    result.scheduleKind = value.scheduleKind;
  }
  if (value.lastStatus !== undefined)
    result.lastStatus = value.lastStatus === null ? null : state(value.lastStatus);
  return result;
}
export function taskExecution(raw: unknown): ScheduledTaskExecution {
  const value = object(raw);
  const result: ScheduledTaskExecution = { id: text(value.id), taskId: text(value.taskId) };
  if (value.source !== undefined) {
    if (value.source !== "scheduled" && value.source !== "manual") throw invalid();
    result.source = value.source;
  }
  if (value.status !== undefined) result.status = state(value.status);
  if (value.attempts !== undefined) result.attempts = integer(value.attempts);
  if (value.scheduledAt !== undefined) result.scheduledAt = text(value.scheduledAt);
  for (const key of ["startedAt", "completedAt", "errorCode", "errorMessage"] as const)
    if (value[key] !== undefined) result[key] = value[key] === null ? null : text(value[key]);
  if (value.httpStatusCode !== undefined)
    result.httpStatusCode = value.httpStatusCode === null ? null : integer(value.httpStatusCode);
  return result;
}
export function taskExecutor(raw: unknown): ScheduledTaskExecutor {
  const value = object(raw);
  return {
    serviceId: text(value.serviceId),
    key: text(value.key),
    name: text(value.name),
    description: value.description === null ? null : text(value.description),
    ...(typeof value.allowManualSchedule === "boolean"
      ? { allowManualSchedule: value.allowManualSchedule }
      : {}),
  };
}
export function configuredExecutor(raw: unknown): ConfiguredTaskExecutorRecord {
  const value = object(raw);
  const kind = text(value.kind);
  if (kind !== "http-webhook" && kind !== "host-command" && kind !== "notification-message")
    throw invalid();
  if (typeof value.enabled !== "boolean") throw invalid();
  return {
    id: text(value.id),
    code: text(value.code),
    name: text(value.name),
    description: text(value.description),
    kind: kind as ConfiguredTaskExecutorKind,
    enabled: value.enabled,
    configurationJson: text(value.configurationJson),
    revision: text(value.revision),
    createdAt: text(value.createdAt),
    updatedAt: text(value.updatedAt),
  };
}
export function configuredExecutorList(raw: unknown): ConfiguredTaskExecutorRecord[] {
  const value = object(raw);
  if (!Array.isArray(value.items)) throw invalid();
  return value.items.map(configuredExecutor);
}
export function secretOptionList(raw: unknown): string[] {
  const value = object(raw);
  if (!Array.isArray(value.items)) throw invalid();
  return value.items.map(text);
}
export function taskDeleteResult(raw: unknown): { deleted: boolean; id: string } {
  const value = object(raw);
  if (typeof value.deleted !== "boolean") throw invalid();
  return { deleted: value.deleted, id: text(value.id) };
}
export function taskPage<T>(parse: (value: unknown) => T): (raw: unknown) => ScheduledTaskPage<T> {
  return (raw) => {
    const value = object(raw);
    if (!Array.isArray(value.items)) throw invalid();
    return {
      items: value.items.map(parse),
      total: integer(value.total),
      page: integer(value.page),
      pageSize: integer(value.pageSize),
    };
  };
}
export function taskAccess(raw: unknown): ScheduledTaskAccess {
  const value = object(raw);
  if (!Array.isArray(value.editableFields)) throw invalid();
  const mode = value.managementMode;
  return {
    editableFields: value.editableFields.map(text),
    ...(mode === "user" || mode === "app" ? { managementMode: mode } : {}),
  };
}
export function taskMutation(raw: unknown): ScheduledTaskMutation {
  const value = object(raw);
  return { id: text(value.id), revision: text(value.revision) };
}
export function taskRun(raw: unknown): { executionId: string; taskId: string; status: "queued" } {
  const value = object(raw);
  if (value.status !== "queued") throw invalid();
  return { executionId: text(value.executionId), taskId: text(value.taskId), status: "queued" };
}
