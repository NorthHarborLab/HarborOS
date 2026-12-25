import type {
  ConfiguredTaskExecutorInput,
  ConfiguredTaskExecutorKind,
  DesktopScheduledTasks,
  DesktopScheduledTaskMethod,
  ScheduledTaskConfiguration,
  ScheduledTaskQuery,
  ScheduledTaskSourceFilter,
  ScheduledTaskState,
} from "@desktop/contracts";

const invalid = () =>
  Object.assign(new Error("任务管理请求参数无效"), { code: "INVALID_ARGUMENT", status: 400 });
const fields = [
  "name",
  "description",
  "configuredExecutorId",
  "targetService",
  "executorKey",
  "scheduleKind",
  "intervalSeconds",
  "cronExpression",
  "runAt",
  "timeZoneId",
  "enabled",
  "timeoutSeconds",
  "maxAttempts",
  "retryDelaySeconds",
  "parametersJson",
];
function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}
function exact(value: Record<string, unknown>, allowed: string[]): void {
  if (Object.keys(value).some((key) => !allowed.includes(key))) throw invalid();
}
function text(value: unknown, max: number): string {
  if (typeof value !== "string" || value.length > max) throw invalid();
  return value;
}
function id(value: unknown): string {
  const parsed = text(value, 100);
  if (!/^[a-zA-Z0-9._-]+$/.test(parsed)) throw invalid();
  return parsed;
}
function integer(value: unknown, minimum: number, maximum: number): number {
  if (!Number.isSafeInteger(value) || Number(value) < minimum || Number(value) > maximum)
    throw invalid();
  return Number(value);
}
function revision(value: unknown): string {
  const parsed = text(value, 20);
  if (!/^[1-9][0-9]*$/.test(parsed)) throw invalid();
  return parsed;
}
function query(raw: unknown): ScheduledTaskQuery {
  const value = record(raw);
  exact(value, ["page", "pageSize", "query", "status", "source"]);
  const status = value.status === undefined ? undefined : text(value.status, 20);
  if (
    status !== undefined &&
    !["queued", "running", "retrying", "succeeded", "failed", "cancelled"].includes(status)
  )
    throw invalid();
  const source = value.source === undefined ? undefined : text(value.source, 20);
  if (source !== undefined && !["all", "user", "app", "memo"].includes(source)) throw invalid();
  return {
    page: integer(value.page, 1, 1000000),
    pageSize: integer(value.pageSize, 1, 100),
    ...(value.query === undefined ? {} : { query: text(value.query, 200) }),
    ...(status === undefined ? {} : { status: status as ScheduledTaskState }),
    ...(source === undefined ? {} : { source: source as ScheduledTaskSourceFilter }),
  };
}
function input(
  raw: unknown,
  editing: boolean,
): Partial<ScheduledTaskConfiguration> & { revision?: string } {
  const value = record(raw);
  exact(value, editing ? [...fields, "revision"] : fields);
  const result: Partial<ScheduledTaskConfiguration> & { revision?: string } = {};
  for (const key of [
    "name",
    "targetService",
    "executorKey",
    "timeZoneId",
    "parametersJson",
  ] as const)
    if (key in value)
      result[key] = text(value[key], key === "parametersJson" ? 16384 : key === "name" ? 200 : 100);
  if ("description" in value)
    result.description = value.description === null ? null : text(value.description, 2000);
  if ("cronExpression" in value)
    result.cronExpression = value.cronExpression === null ? null : text(value.cronExpression, 200);
  if ("configuredExecutorId" in value)
    result.configuredExecutorId =
      value.configuredExecutorId === null ? null : text(value.configuredExecutorId, 40);
  if ("runAt" in value) result.runAt = value.runAt === null ? null : text(value.runAt, 64);
  if ("scheduleKind" in value) {
    if (
      value.scheduleKind !== "cron" &&
      value.scheduleKind !== "interval" &&
      value.scheduleKind !== "once"
    )
      throw invalid();
    result.scheduleKind = value.scheduleKind;
  }
  if ("enabled" in value) {
    if (typeof value.enabled !== "boolean") throw invalid();
    result.enabled = value.enabled;
  }
  if ("intervalSeconds" in value)
    result.intervalSeconds = integer(value.intervalSeconds, 1, 31536000);
  if ("timeoutSeconds" in value) result.timeoutSeconds = integer(value.timeoutSeconds, 1, 300);
  if ("maxAttempts" in value) result.maxAttempts = integer(value.maxAttempts, 1, 10);
  if ("retryDelaySeconds" in value)
    result.retryDelaySeconds = integer(value.retryDelaySeconds, 1, 3600);
  if (editing) result.revision = revision(value.revision);
  return result;
}
function configuredExecutorInput(raw: unknown): ConfiguredTaskExecutorInput {
  const value = record(raw);
  exact(value, ["code", "name", "description", "kind", "enabled", "configurationJson", "revision"]);
  const kind = text(value.kind, 40);
  if (kind !== "http-webhook" && kind !== "host-command" && kind !== "notification-message")
    throw invalid();
  if (typeof value.enabled !== "boolean") throw invalid();
  return {
    code: text(value.code, 100),
    name: text(value.name, 200),
    ...(value.description === undefined
      ? {}
      : { description: value.description === null ? null : text(value.description, 2000) }),
    kind: kind as ConfiguredTaskExecutorKind,
    enabled: value.enabled,
    configurationJson: text(value.configurationJson, 16384),
    ...(value.revision === undefined ? {} : { revision: revision(value.revision) }),
  };
}
export async function dispatchScheduledTasks(
  method: DesktopScheduledTaskMethod,
  raw: unknown,
  capability?: DesktopScheduledTasks,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("任务管理能力不可用"), { code: "FORBIDDEN", status: 403 });
  const params = record(raw);
  switch (method) {
    case "scheduledTasks.list":
      exact(params, ["query"]);
      return capability.list(query(params.query));
    case "scheduledTasks.executors":
      exact(params, ["query"]);
      return capability.executors(query(params.query));
    case "scheduledTasks.get":
      exact(params, ["id"]);
      return capability.get(id(params.id));
    case "scheduledTasks.history":
      exact(params, ["id", "query"]);
      return capability.history(id(params.id), query(params.query));
    case "scheduledTasks.createAccess":
      exact(params, []);
      return capability.createAccess();
    case "scheduledTasks.editAccess":
      exact(params, ["id"]);
      return capability.editAccess(id(params.id));
    case "scheduledTasks.create":
      exact(params, ["input"]);
      return capability.create(input(params.input, false));
    case "scheduledTasks.update": {
      exact(params, ["id", "input"]);
      const value = input(params.input, true);
      return capability.update(id(params.id), { ...value, revision: value.revision! });
    }
    case "scheduledTasks.remove":
      exact(params, ["id", "revision"]);
      return capability.remove(id(params.id), revision(params.revision));
    case "scheduledTasks.run":
      exact(params, ["id", "revision"]);
      return capability.run(id(params.id), revision(params.revision));
    case "scheduledTasks.listConfiguredExecutors":
      exact(params, ["enabledOnly"]);
      if (params.enabledOnly !== undefined && typeof params.enabledOnly !== "boolean")
        throw invalid();
      return capability.listConfiguredExecutors(params.enabledOnly);
    case "scheduledTasks.getConfiguredExecutor":
      exact(params, ["id"]);
      return capability.getConfiguredExecutor(id(params.id));
    case "scheduledTasks.createConfiguredExecutor":
      exact(params, ["input"]);
      return capability.createConfiguredExecutor(configuredExecutorInput(params.input));
    case "scheduledTasks.updateConfiguredExecutor":
      exact(params, ["id", "input"]);
      return capability.updateConfiguredExecutor(
        id(params.id),
        configuredExecutorInput(params.input),
      );
    case "scheduledTasks.deleteConfiguredExecutor":
      exact(params, ["id"]);
      return capability.deleteConfiguredExecutor(id(params.id));
    case "scheduledTasks.secretOptions":
      exact(params, []);
      return capability.secretOptions();
    default:
      throw invalid();
  }
}
