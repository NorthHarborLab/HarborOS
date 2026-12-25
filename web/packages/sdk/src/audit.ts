import { isEntityId } from "@desktop/contracts";
import type {
  DesktopAudit,
  DesktopAuditExportCreate,
  DesktopAuditFieldName,
  DesktopAuditFilters,
  DesktopAuditKind,
  DesktopAuditListQuery,
  DesktopAuditMethod,
} from "@desktop/contracts";

const utc = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$/;
const auditKinds = ["person", "system"] as const satisfies readonly DesktopAuditKind[];
const categories = ["authorization", "login", "operation", "sensitive"] as const;
const outcomes = ["Denied", "Failed", "Succeeded"] as const;
const fieldNames = [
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
] as const satisfies readonly DesktopAuditFieldName[];

function invalid(): Error {
  return Object.assign(new Error("审计请求参数无效"), { code: "INVALID_ARGUMENT", status: 400 });
}

function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exactKeys(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function requiredText(value: unknown, maximum: number): string {
  if (typeof value !== "string" || !value.trim() || value.length > maximum) throw invalid();
  return value;
}

function optionalText(
  source: Record<string, unknown>,
  key: string,
  maximum: number,
): string | undefined {
  return source[key] === undefined ? undefined : requiredText(source[key], maximum);
}

function eventId(value: unknown): string {
  const result = requiredText(value, 36);
  if (!isEntityId(result)) throw invalid();
  return result;
}

function filters(value: unknown): DesktopAuditFilters {
  const source = object(value);
  exactKeys(source, [
    "actorId",
    "category",
    "from",
    "operation",
    "outcome",
    "sourceService",
    "targetId",
    "targetResource",
    "to",
  ]);
  const from = optionalText(source, "from", 40);
  const to = optionalText(source, "to", 40);
  if ((from !== undefined && !utc.test(from)) || (to !== undefined && !utc.test(to)))
    throw invalid();
  if (from !== undefined && to !== undefined && Date.parse(from) >= Date.parse(to)) throw invalid();
  const category = optionalText(source, "category", 32);
  const outcome = optionalText(source, "outcome", 16);
  if (category !== undefined && !categories.includes(category as never)) throw invalid();
  if (outcome !== undefined && !outcomes.includes(outcome as never)) throw invalid();
  const result: DesktopAuditFilters = {};
  if (from !== undefined) result.from = from;
  if (to !== undefined) result.to = to;
  if (category !== undefined) result.category = category as DesktopAuditFilters["category"];
  if (outcome !== undefined) result.outcome = outcome as DesktopAuditFilters["outcome"];
  for (const key of [
    "actorId",
    "operation",
    "sourceService",
    "targetId",
    "targetResource",
  ] as const) {
    const text = optionalText(source, key, 500);
    if (text !== undefined) result[key] = text;
  }
  return result;
}

function optionalKind(source: Record<string, unknown>): DesktopAuditKind | undefined {
  if (source.kind === undefined) return undefined;
  if (typeof source.kind !== "string" || !auditKinds.includes(source.kind as DesktopAuditKind))
    throw invalid();
  return source.kind as DesktopAuditKind;
}

function listQuery(value: unknown): DesktopAuditListQuery {
  const source = object(value);
  exactKeys(source, [
    "actorId",
    "category",
    "from",
    "kind",
    "limit",
    "offset",
    "operation",
    "outcome",
    "sourceService",
    "targetId",
    "targetResource",
    "to",
  ]);
  const kind = optionalKind(source);
  if (
    typeof source.offset !== "number" ||
    !Number.isSafeInteger(source.offset) ||
    source.offset < 0 ||
    typeof source.limit !== "number" ||
    !Number.isSafeInteger(source.limit) ||
    source.limit < 1 ||
    source.limit > 100
  )
    throw invalid();
  const filterInput = Object.fromEntries(
    Object.entries(source).filter(([key]) => key !== "limit" && key !== "offset" && key !== "kind"),
  );
  return {
    ...filters(filterInput),
    ...(kind === undefined ? {} : { kind }),
    offset: source.offset,
    limit: source.limit,
  };
}

function exportInput(value: unknown): DesktopAuditExportCreate {
  const source = object(value);
  exactKeys(source, ["fields", "filters"]);
  if (
    !Array.isArray(source.fields) ||
    source.fields.length < 1 ||
    source.fields.length > fieldNames.length ||
    !source.fields.every((field) => fieldNames.includes(field as never)) ||
    new Set(source.fields).size !== source.fields.length
  )
    throw invalid();
  return { fields: source.fields as DesktopAuditFieldName[], filters: filters(source.filters) };
}

export function dispatchAudit(
  method: DesktopAuditMethod,
  raw: unknown,
  audit?: DesktopAudit,
): Promise<unknown> | unknown {
  if (!audit)
    throw Object.assign(new Error("模块未声明审计管理能力"), { code: "FORBIDDEN", status: 403 });
  const params = object(raw);
  switch (method) {
    case "audit.stats": {
      const { kind, windowDays, ...input } = params;
      if (
        windowDays !== undefined &&
        (typeof windowDays !== "number" ||
          !Number.isInteger(windowDays) ||
          windowDays < 1 ||
          windowDays > 366)
      )
        throw invalid();
      return audit.stats({
        ...filters(input),
        ...(kind === undefined ? {} : { kind: optionalKind(params) }),
        ...(windowDays === undefined ? {} : { windowDays }),
      });
    }
    case "audit.list":
      return audit.list(listQuery(params));
    case "audit.detail":
      exactKeys(params, ["eventId", "kind"]);
      return audit.detail(eventId(params.eventId), optionalKind(params));
    case "audit.exportOptions":
      exactKeys(params, ["kind"]);
      return audit.exportOptions(optionalKind(params));
    case "audit.createExport":
      exactKeys(params, ["input", "kind"]);
      return audit.createExport(exportInput(params.input), optionalKind(params));
    case "audit.exportStatus":
      exactKeys(params, ["id", "kind"]);
      return audit.exportStatus(eventId(params.id), optionalKind(params));
    case "audit.exportHistory":
      exactKeys(params, ["kind"]);
      return audit.exportHistory(optionalKind(params));
    case "audit.cancelExport":
      exactKeys(params, ["id", "kind"]);
      return audit.cancelExport(eventId(params.id), optionalKind(params));
    case "audit.publishExport":
      exactKeys(params, ["id", "kind"]);
      return audit.publishExport(eventId(params.id), optionalKind(params));
    case "audit.downloadExport":
      exactKeys(params, ["id", "kind"]);
      return audit.downloadExport(eventId(params.id), optionalKind(params));
  }
}
