export const resource = "task.schedule";
export const executorResource = "task.executor";
export const actions = ["read", "create", "edit", "delete", "run"] as const;
export const executorActions = ["read", "create", "edit", "delete"] as const;
export const inputFields = [
  "name",
  "description",
  "targetService",
  "executorKey",
  "configuredExecutorId",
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
] as const;
