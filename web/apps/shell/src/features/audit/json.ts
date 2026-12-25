import { isEntityId } from "@desktop/contracts";
import type {
  DesktopAuditActorSnapshot,
  DesktopAuditCategory,
  DesktopAuditExport,
  DesktopAuditExportField,
  DesktopAuditFieldName,
  DesktopAuditOutcome,
  DesktopAuditPage,
  DesktopAuditPublishedExport,
  DesktopAuditRecord,
  DesktopAuditStats,
  DesktopAuditOutcomeCounts,
} from "@desktop/contracts";

const fields = new Set<DesktopAuditFieldName>([
  "actorId",
  "actorName",
  "authorizationDecisionId",
  "category",
  "changedFields",
  "correlationId",
  "errorCode",
  "eventId",
  "initiator",
  "occurredAtUtc",
  "operation",
  "outcome",
  "reason",
  "receivedAtUtc",
  "sourceService",
  "targetId",
  "targetResource",
]);
const categories = new Set<DesktopAuditCategory>([
  "authorization",
  "login",
  "operation",
  "sensitive",
]);
const outcomes = new Set<DesktopAuditOutcome>(["Denied", "Failed", "Succeeded"]);

function invalid(): Error {
  return Object.assign(new Error("审计服务响应格式错误"), { code: "INVALID_RESPONSE" });
}

function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function text(value: unknown): string {
  if (typeof value !== "string") throw invalid();
  return value;
}

function nullableText(value: unknown): string | null {
  if (value === null) return null;
  return text(value);
}

function integer(value: unknown): number {
  if (typeof value !== "number" || !Number.isSafeInteger(value) || value < 0) throw invalid();
  return value;
}

function identifier(value: unknown): string {
  const result = text(value);
  if (!isEntityId(result)) throw invalid();
  return result;
}

function timestamp(value: unknown): string {
  const result = text(value);
  if (Number.isNaN(Date.parse(result))) throw invalid();
  return result;
}

function actor(value: unknown): DesktopAuditActorSnapshot {
  const source = object(value);
  if (
    Object.keys(source).some((key) => !["actorId", "displayName", "kind"].includes(key)) ||
    !(typeof source.kind === "number" || typeof source.kind === "string")
  )
    throw invalid();
  return {
    actorId: text(source.actorId),
    displayName: text(source.displayName),
    kind: source.kind,
  };
}

export function parseAuditRecord(value: unknown): DesktopAuditRecord {
  const source = object(value);
  if (Object.keys(source).some((key) => !fields.has(key as DesktopAuditFieldName))) throw invalid();
  const result: DesktopAuditRecord = {};
  for (const key of ["authorizationDecisionId", "errorCode", "reason"] as const)
    if (key in source) result[key] = nullableText(source[key]);
  for (const key of [
    "actorId",
    "actorName",
    "correlationId",
    "occurredAtUtc",
    "operation",
    "receivedAtUtc",
    "sourceService",
    "targetId",
    "targetResource",
  ] as const)
    if (key in source) result[key] = text(source[key]);
  if ("eventId" in source) result.eventId = identifier(source.eventId);
  if ("category" in source) {
    const category = text(source.category) as DesktopAuditCategory;
    if (!categories.has(category)) throw invalid();
    result.category = category;
  }
  if ("outcome" in source) {
    const outcome = text(source.outcome) as DesktopAuditOutcome;
    if (!outcomes.has(outcome)) throw invalid();
    result.outcome = outcome;
  }
  if ("changedFields" in source) {
    if (
      !Array.isArray(source.changedFields) ||
      !source.changedFields.every((item) => typeof item === "string")
    )
      throw invalid();
    result.changedFields = source.changedFields;
  }
  if ("initiator" in source)
    result.initiator = source.initiator === null ? null : actor(source.initiator);
  return result;
}

export function parseAuditPage(value: unknown): DesktopAuditPage {
  const source = object(value);
  if (
    !Array.isArray(source.items) ||
    Object.keys(source).some((key) => !["items", "total"].includes(key))
  )
    throw invalid();
  return { items: source.items.map(parseAuditRecord), total: integer(source.total) };
}

export function parseAuditExportOptions(value: unknown): { fields: DesktopAuditExportField[] } {
  const source = object(value);
  if (!Array.isArray(source.fields) || Object.keys(source).some((key) => key !== "fields"))
    throw invalid();
  return {
    fields: source.fields.map((value) => {
      const item = object(value);
      const name = text(item.name) as DesktopAuditFieldName;
      if (!fields.has(name) || Object.keys(item).some((key) => !["label", "name"].includes(key)))
        throw invalid();
      return { label: text(item.label), name };
    }),
  };
}

export function parseAuditExport(value: unknown): DesktopAuditExport {
  const source = object(value);
  if (
    ![
      "cancelled",
      "failed",
      "published",
      "queued",
      "retrying",
      "running",
      "succeeded",
      "timed-out",
    ].includes(text(source.status)) ||
    Object.keys(source).some(
      (key) =>
        ![
          "attemptCount",
          "cancellationRequested",
          "createdAt",
          "completedAt",
          "errorCode",
          "errorMessage",
          "expiresAt",
          "id",
          "progress",
          "rowCount",
          "status",
        ].includes(key),
    )
  )
    throw invalid();
  return {
    createdAt: timestamp(source.createdAt),
    completedAt:
      source.completedAt === undefined || source.completedAt === null
        ? null
        : timestamp(source.completedAt),
    expiresAt: timestamp(source.expiresAt),
    id: identifier(source.id),
    rowCount: integer(source.rowCount),
    status: source.status as DesktopAuditExport["status"],
    progress: integer(source.progress),
    attemptCount: integer(source.attemptCount),
    cancellationRequested: source.cancellationRequested === true,
    errorCode: source.errorCode === null ? null : text(source.errorCode),
    errorMessage: source.errorMessage === null ? null : text(source.errorMessage),
  };
}

export function parseAuditExportPage(value: unknown): {
  items: DesktopAuditExport[];
  total: number;
} {
  const source = object(value);
  if (
    !Array.isArray(source.items) ||
    Object.keys(source).some((key) => !["items", "total"].includes(key))
  )
    throw invalid();
  return { items: source.items.map(parseAuditExport), total: integer(source.total) };
}

export function parsePublishedAuditExport(value: unknown): DesktopAuditPublishedExport {
  const source = object(value);
  if (
    source.status !== "published" ||
    Object.keys(source).some((key) => !["downloadUrl", "id", "status"].includes(key))
  )
    throw invalid();
  const id = identifier(source.id);
  if (text(source.downloadUrl) !== `/api/audit/exports/${id}/download`) throw invalid();
  return { id, status: "published" };
}

function onlyKeys(source: Record<string, unknown>, allowed: string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

const countKeys = ["succeeded", "failed", "denied"] as const;
function outcomeCounts(row: Record<string, unknown>, total: number): DesktopAuditOutcomeCounts {
  const succeeded = integer(row.succeeded);
  const failed = integer(row.failed);
  const denied = integer(row.denied);
  if (succeeded + failed + denied > total) throw invalid();
  return { succeeded, failed, denied };
}

const dimensions = {
  categories: ["category", 4],
  topServices: ["sourceService", 8],
  topOperations: ["operation", 10],
  topResources: ["targetResource", 8],
  topActors: ["actorId", 8],
} as const;

export function parseAuditStats(value: unknown): DesktopAuditStats {
  const source = object(value);
  onlyKeys(source, [
    "from",
    "to",
    "total",
    "readableFields",
    "outcomes",
    "dailyTrend",
    ...Object.keys(dimensions),
  ]);
  if (!Array.isArray(source.readableFields)) throw invalid();
  const readableFields = source.readableFields.map((item) => {
    const field = text(item) as DesktopAuditFieldName;
    if (!fields.has(field)) throw invalid();
    return field;
  });
  const readable = new Set(readableFields);
  const from = timestamp(source.from);
  const to = timestamp(source.to);
  const utc = /^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,7})?(?:Z|\+00:00)$/;
  const duration = Date.parse(to) - Date.parse(from);
  if (
    !utc.test(from) ||
    !utc.test(to) ||
    duration <= 0 ||
    duration > 366 * 86400000 ||
    readable.size !== readableFields.length
  )
    throw invalid();
  const total = integer(source.total);
  const result: DesktopAuditStats = { from, to, total, readableFields };
  if (source.outcomes != null) {
    if (!readable.has("outcome")) throw invalid();
    const row = object(source.outcomes);
    onlyKeys(row, [...countKeys]);
    result.outcomes = outcomeCounts(row, total);
  }
  if (source.dailyTrend != null) {
    if (
      !readable.has("occurredAtUtc") ||
      !Array.isArray(source.dailyTrend) ||
      source.dailyTrend.length > 367
    )
      throw invalid();
    let previous = "";
    result.dailyTrend = source.dailyTrend.map((item) => {
      const row = object(item);
      onlyKeys(row, ["date", "total", ...countKeys]);
      const date = text(row.date);
      if (
        !/^\d{4}-\d\d-\d\d$/.test(date) ||
        date <= previous ||
        !Number.isFinite(Date.parse(date)) ||
        new Date(date).toISOString().slice(0, 10) !== date
      )
        throw invalid();
      previous = date;
      const count = integer(row.total);
      if (count > total) throw invalid();
      if (!countKeys.some((key) => key in row)) return { date, total: count };
      if (!readable.has("outcome")) throw invalid();
      return { date, total: count, ...outcomeCounts(row, count) };
    });
  }
  for (const name of Object.keys(dimensions) as (keyof typeof dimensions)[]) {
    const items = source[name];
    if (items == null) continue;
    const [field, limit] = dimensions[name];
    if (!readable.has(field) || !Array.isArray(items) || items.length > limit) throw invalid();
    const keys = new Set<string>();
    result[name] = items.map((item) => {
      const row = object(item);
      onlyKeys(row, ["key", "count", "label"]);
      const key = text(row.key);
      const count = integer(row.count);
      if (
        !key.trim() ||
        keys.has(key) ||
        count > total ||
        (name === "categories" && !categories.has(key as DesktopAuditCategory))
      )
        throw invalid();
      keys.add(key);
      if (row.label === undefined) return { key, count };
      const label = nullableText(row.label);
      if (label !== null && (name !== "topActors" || !readable.has("actorName"))) throw invalid();
      return { key, count, label };
    });
  }
  return result;
}
