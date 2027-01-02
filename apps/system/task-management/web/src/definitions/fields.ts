import { isValidIanaTimeZone, validateCronExpression } from "@mistyberry/desktop-sdk";
import { inputFields } from "./permissions";
import type { TaskDraft } from "./types";

export function emptyDraft(): TaskDraft {
  return {
    name: "",
    description: null,
    targetService: "",
    executorKey: "",
    configuredExecutorId: null,
    scheduleKind: "interval",
    intervalSeconds: 60,
    cronExpression: null,
    runAt: null,
    timeZoneId: "Asia/Shanghai",
    enabled: true,
    timeoutSeconds: 30,
    maxAttempts: 3,
    retryDelaySeconds: 10,
    parametersJson: "{}",
  };
}

export function permittedDraft(draft: TaskDraft, fields: string[]): TaskDraft {
  return Object.fromEntries(
    Object.entries(draft).filter(
      ([key]) =>
        key === "revision" ||
        (fields.includes(key) && inputFields.includes(key as (typeof inputFields)[number])),
    ),
  );
}

export function validDraft(draft: TaskDraft, fields: string[], creating: boolean): boolean {
  const hasExecutor = Boolean(
    draft.configuredExecutorId || (draft.targetService && draft.executorKey),
  );
  if (creating && (!draft.name?.trim() || !hasExecutor)) return false;
  if (fields.includes("name") && !draft.name?.trim()) return false;
  if (
    fields.includes("scheduleKind") &&
    draft.scheduleKind !== "interval" &&
    draft.scheduleKind !== "cron" &&
    draft.scheduleKind !== "once"
  ) {
    return false;
  }
  if (
    draft.scheduleKind === "cron" &&
    fields.includes("cronExpression") &&
    !validateCronExpression(draft.cronExpression).valid
  ) {
    return false;
  }
  if (fields.includes("timeZoneId") && !isValidIanaTimeZone(draft.timeZoneId)) {
    return false;
  }
  if (
    draft.scheduleKind === "once" &&
    (!draft.runAt || !Number.isFinite(Date.parse(draft.runAt)))
  ) {
    return false;
  }
  for (const [field, min, max] of [
    ["intervalSeconds", 1, 31536000],
    ["timeoutSeconds", 1, 300],
    ["maxAttempts", 1, 10],
    ["retryDelaySeconds", 1, 3600],
  ] as const) {
    const value = draft[field];
    if (
      field === "intervalSeconds" &&
      (draft.scheduleKind === "cron" || draft.scheduleKind === "once")
    ) {
      continue;
    }
    if (fields.includes(field) && (!Number.isInteger(value) || value! < min || value! > max)) {
      return false;
    }
  }
  if (fields.includes("parametersJson")) {
    try {
      const value: unknown = JSON.parse(draft.parametersJson ?? "");
      if (!value || typeof value !== "object" || Array.isArray(value)) return false;
    } catch {
      return false;
    }
  }
  return true;
}
