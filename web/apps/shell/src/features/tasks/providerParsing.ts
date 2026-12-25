import type { DesktopAiCompletion } from "@desktop/contracts";

interface PageEnvelope<T> {
  items: T[];
  total: number;
  readableFields: string[];
  exportableFields: string[];
}

export interface AiJobDto {
  id: string;
  invocationId?: string;
  status?: string;
  cancellationRequested?: boolean;
  attemptCount?: number;
  result?: DesktopAiCompletion | null;
  errorCode?: string | null;
  createdAt?: string | null;
  completedAt?: string | null;
}

export interface AuditExportDto {
  id: string;
  status: string;
  rowCount: number;
  progress: number;
  attemptCount: number;
  cancellationRequested: boolean;
  createdAt: string;
  completedAt: string | null;
  expiresAt: string;
  errorCode: string | null;
  errorMessage: string | null;
}

export function pageEnvelope<T>(value: unknown, parse: (value: unknown) => T): PageEnvelope<T> {
  const source = record(value);
  if (!Array.isArray(source.items)) throw new Error("任务分页响应缺少 items");
  return {
    items: source.items.map(parse),
    total: integer(source.total),
    readableFields: stringArray(source.readableFields),
    exportableFields: stringArray(source.exportableFields),
  };
}

export function record(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw new Error("任务响应格式错误");
  return value as Record<string, unknown>;
}

export function stringArray(value: unknown): string[] {
  if (value === undefined) return [];
  if (!Array.isArray(value) || !value.every((item) => typeof item === "string"))
    throw new Error("任务字段授权响应格式错误");
  return value;
}

export function identifier(value: unknown): string {
  if (typeof value !== "string" || !value) throw new Error("任务响应缺少 id");
  return value;
}

export function integer(value: unknown): number {
  if (typeof value === "number" && Number.isSafeInteger(value) && value >= 0) return value;
  if (typeof value === "string" && /^\d+$/u.test(value)) {
    const result = Number(value);
    if (Number.isSafeInteger(result)) return result;
  }
  throw new Error("任务数值字段格式错误");
}

export function optionalInteger(value: unknown): number | undefined {
  return value === undefined || value === null ? undefined : integer(value);
}

export function optionalText(value: unknown): string | undefined {
  return typeof value === "string" && value ? value : undefined;
}

export function optionalTimestamp(value: unknown): string | null {
  if (value === undefined || value === null) return null;
  if (typeof value !== "string" || Number.isNaN(Date.parse(value)))
    throw new Error("任务时间字段格式错误");
  return value;
}

export function visibleTimestamp(
  value: unknown,
  readableFields: readonly string[],
  field: "completedAt" | "createdAt",
): string | null {
  return readableFields.includes(field) ? optionalTimestamp(value) : null;
}

export function labelValue(label: string, value: string | undefined): string | null {
  return value ? `${label}：${value}` : null;
}

export function fieldDetail(
  label: string,
  value: unknown,
): { label: string; value: string } | undefined {
  if (value === undefined || value === null || value === "") return undefined;
  return {
    label,
    value: typeof value === "object" ? JSON.stringify(value, null, 2) : String(value),
  };
}

export function defined<T>(value: T | undefined): value is T {
  return value !== undefined;
}

export function parseAiJob(value: unknown): AiJobDto {
  const source = record(value);
  return {
    id: identifier(source.id),
    invocationId: optionalText(source.invocationId),
    status: optionalText(source.status),
    cancellationRequested: optionalBoolean(source.cancellationRequested),
    attemptCount: optionalInteger(source.attemptCount),
    result: parseAiCompletion(source.result),
    errorCode: optionalNullableText(source.errorCode),
    createdAt: optionalTimestamp(source.createdAt),
    completedAt: optionalTimestamp(source.completedAt),
  };
}

function parseAiCompletion(value: unknown): DesktopAiCompletion | null | undefined {
  if (value === undefined || value === null) return value;
  const source = record(value);
  const result: DesktopAiCompletion = {
    model: requiredText(source.model, "result.model"),
    provider: requiredText(source.provider, "result.provider"),
  };
  if (typeof source.finishReason === "string") result.finishReason = source.finishReason;
  if (typeof source.providerRequestId === "string")
    result.providerRequestId = source.providerRequestId;
  if (source.usage !== undefined && source.usage !== null) {
    const usage = record(source.usage);
    result.usage = {
      inputTokens: requiredText(usage.inputTokens, "result.usage.inputTokens"),
      outputTokens: requiredText(usage.outputTokens, "result.usage.outputTokens"),
      totalTokens: requiredText(usage.totalTokens, "result.usage.totalTokens"),
    };
  }
  if (source.message !== undefined && source.message !== null) {
    const message = record(source.message);
    if (!Array.isArray(message.parts)) throw new Error("任务结果消息缺少 parts");
    const role = requiredText(message.role, "result.message.role");
    if (!["Assistant", "System", "Tool", "User"].includes(role))
      throw new Error("任务结果消息角色无效");
    result.message = {
      role: role as "Assistant" | "System" | "Tool" | "User",
      parts: message.parts.map((value) => {
        const part = record(value);
        const type = requiredText(part.type, "result.message.parts.type");
        if (type !== "text" && type !== "image") throw new Error("任务结果消息类型无效");
        return {
          type,
          ...(typeof part.text === "string" ? { text: part.text } : {}),
          ...(typeof part.url === "string" ? { url: part.url } : {}),
          ...(part.detail === "auto" || part.detail === "high" || part.detail === "low"
            ? { detail: part.detail }
            : {}),
        };
      }),
    };
  }
  return result;
}

export function parseAuditExport(value: unknown): AuditExportDto {
  const source = record(value);
  return {
    id: identifier(source.id),
    status: requiredText(source.status, "status"),
    rowCount: integer(source.rowCount),
    progress: integer(source.progress),
    attemptCount: integer(source.attemptCount),
    cancellationRequested: requiredBoolean(source.cancellationRequested, "cancellationRequested"),
    createdAt: requiredTimestamp(source.createdAt, "createdAt"),
    completedAt: optionalTimestamp(source.completedAt),
    expiresAt: requiredTimestamp(source.expiresAt, "expiresAt"),
    errorCode: optionalNullableText(source.errorCode) ?? null,
    errorMessage: optionalNullableText(source.errorMessage) ?? null,
  };
}

function optionalBoolean(value: unknown): boolean | undefined {
  if (value === undefined || value === null) return undefined;
  if (typeof value !== "boolean") throw new Error("任务布尔字段格式错误");
  return value;
}

function requiredBoolean(value: unknown, field: string): boolean {
  const result = optionalBoolean(value);
  if (result === undefined) throw new Error(`任务响应缺少 ${field}`);
  return result;
}

function optionalNullableText(value: unknown): string | null | undefined {
  if (value === undefined) return undefined;
  if (value === null) return null;
  if (typeof value !== "string") throw new Error("任务文本字段格式错误");
  return value;
}

function requiredText(value: unknown, field: string): string {
  const result = optionalText(value);
  if (!result) throw new Error(`任务响应缺少 ${field}`);
  return result;
}

function requiredTimestamp(value: unknown, field: string): string {
  const result = optionalTimestamp(value);
  if (!result) throw new Error(`任务响应缺少 ${field}`);
  return result;
}
