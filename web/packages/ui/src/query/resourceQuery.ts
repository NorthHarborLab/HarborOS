import { isEntityId } from "@desktop/contracts";
import type {
  DesktopResourceFilter,
  DesktopResourceFilterScalar,
  DesktopResourceFilterView,
  DesktopResourceQuery,
  DesktopResourceQueryField,
  DesktopResourceQuerySchema,
  DesktopResourceSort,
} from "@desktop/contracts";

export type ResourceFilterDraft = Record<string, boolean | null | string | string[] | undefined>;

export interface VxeRemoteSortInput {
  field?: string | null;
  order?: string | null;
}

export interface VxeRemoteQueryInput {
  code?: string;
  sort?: VxeRemoteSortInput;
  sorts?: VxeRemoteSortInput[];
}

const dateControls = new Set(["date", "date-range"]);

export function normalizeResourceFilters(
  schema: DesktopResourceQuerySchema,
  draft: ResourceFilterDraft,
): DesktopResourceFilter[] {
  const capabilities = new Map(schema.fields.map((field) => [field.name, field]));
  return schema.view.filters.flatMap((view) => {
    const capability = capabilities.get(view.field);
    if (!capability || !capability.operators.includes(view.operator)) return [];
    if (view.control === "date-range") {
      const raw = draft[view.field];
      if (raw === undefined || (Array.isArray(raw) && raw.every((value) => !value))) return [];
      if (
        view.operator !== "gte" ||
        !capability.operators.includes("lte") ||
        !Array.isArray(raw) ||
        raw.length !== 2
      )
        throw new Error(`${view.label}需要有效的开始和结束日期`);
      const from = beijingIso(String(raw[0] ?? ""));
      const to = beijingIso(String(raw[1] ?? ""), true);
      if (!from || !to) throw new Error(`${view.label}需要有效的开始和结束日期`);
      if (from > to) throw new Error(`${view.label}的开始日期不能晚于结束日期`);
      return [
        { field: view.field, operator: "gte", value: from },
        { field: view.field, operator: "lte", value: to },
      ];
    }
    const normalized = normalizeFilterValue(view, capability, draft[view.field]);
    return normalized === undefined
      ? []
      : [{ field: view.field, operator: view.operator, value: normalized }];
  });
}

export function normalizeRemoteSort(
  input: VxeRemoteQueryInput,
  schema: DesktopResourceQuerySchema,
): DesktopResourceSort[] {
  const capable = new Set(
    schema.fields.filter((field) => field.sortable).map((field) => field.name),
  );
  const visible = new Set(schema.view.sortableFields.filter((field) => capable.has(field)));
  const explicitlyCleared =
    (input.code === "query" && input.sorts?.length === 0 && !input.sort?.order) ||
    (input.sorts?.some((item) => Boolean(item.field) && !item.order) ?? false) ||
    Boolean(input.sort?.field && !input.sort.order);
  if (explicitlyCleared) return [];
  const requested = input.sorts?.length
    ? input.sorts
    : input.sort?.field && input.sort.order
      ? [input.sort]
      : [];
  const source: VxeRemoteSortInput[] = requested.length
    ? requested
    : schema.view.defaultSort.map((item) => ({ field: item.field, order: item.direction }));
  const result: DesktopResourceSort[] = [];
  for (const item of source) {
    if (!item.field || (item.order !== "asc" && item.order !== "desc") || !visible.has(item.field))
      continue;
    if (result.some((sort) => sort.field === item.field)) continue;
    result.push({ field: item.field, direction: item.order });
    if (result.length === 3) break;
  }
  return result;
}

export function resourceQuery(
  schema: DesktopResourceQuerySchema,
  draft: ResourceFilterDraft,
  input: VxeRemoteQueryInput,
): DesktopResourceQuery {
  return {
    filters: normalizeResourceFilters(schema, draft),
    sort: normalizeRemoteSort(input, schema),
  };
}

export function remoteSortableColumns<Column extends { field?: unknown }>(
  columns: Column[],
  schema: DesktopResourceQuerySchema,
  fieldAliases: Readonly<Record<string, string>> = {},
): Array<Column & { sortable?: boolean }> {
  const capable = new Set(
    schema.fields.filter((field) => field.sortable).map((field) => field.name),
  );
  const visible = new Set(schema.view.sortableFields.filter((field) => capable.has(field)));
  const protectedFields = new Set(schema.resourceFields ?? []);
  const readable = new Set(schema.visibleFields ?? []);
  return columns
    .filter((column) => {
      if (typeof column.field !== "string") return true;
      const field = fieldAliases[column.field] ?? column.field;
      return !protectedFields.has(field) || readable.has(field);
    })
    .map((column) => ({
      ...column,
      ...(typeof column.field === "string" ? { sortable: visible.has(column.field) } : {}),
    }));
}

export function remoteSortConfig(defaultSort: DesktopResourceSort[] = []): {
  allowBtn: true;
  defaultSort: Array<{ field: string; order: "asc" | "desc" }>;
  multiple: true;
  remote: true;
  trigger: "cell";
} {
  return {
    allowBtn: true,
    defaultSort: defaultSort.map((item) => ({ field: item.field, order: item.direction })),
    multiple: true,
    remote: true,
    trigger: "cell",
  };
}

function normalizeFilterValue(
  view: DesktopResourceFilterView,
  capability: DesktopResourceQueryField,
  raw: ResourceFilterDraft[string],
): DesktopResourceFilter["value"] | undefined {
  if (view.operator === "isNull" || view.operator === "isNotNull")
    return raw === true ? null : undefined;
  if (raw === undefined || raw === null || raw === "") return undefined;
  if (Array.isArray(raw)) {
    if (view.operator !== "in") throw new Error(`${view.label}不接受多个值`);
    const values = raw
      .filter((value) => value !== "")
      .map((value) => normalizeScalar(view, capability, value));
    if (!values.length) return undefined;
    if (values.some((value) => value === undefined)) throw new Error(`${view.label}包含无效值`);
    return values as DesktopResourceFilterScalar[];
  }
  if (view.operator === "in") throw new Error(`${view.label}必须选择至少一个值`);
  const value = normalizeScalar(view, capability, raw);
  if (value === undefined) throw new Error(`${view.label}格式无效`);
  return value;
}

function normalizeScalar(
  view: DesktopResourceFilterView,
  capability: DesktopResourceQueryField,
  raw: boolean | string,
): DesktopResourceFilterScalar | undefined {
  if (typeof raw === "boolean") return capability.valueType === "boolean" ? raw : undefined;
  if (dateControls.has(view.control)) return beijingIso(raw);
  if (capability.valueType === "integer") {
    if (!/^-?\d+$/.test(raw)) return undefined;
    return raw;
  }
  if (capability.valueType === "boolean") {
    if (raw === "true") return true;
    if (raw === "false") return false;
    return undefined;
  }
  if (capability.valueType === "decimal" && !/^-?\d+(?:\.\d+)?$/.test(raw)) return undefined;
  if (capability.valueType === "guid" && !isEntityId(raw)) return undefined;
  if (raw.length > 2_000) return undefined;
  // Decimal stays a string so browser floating point cannot change its value.
  return raw;
}

function beijingIso(value: string, endOfDay = false): string | undefined {
  const match = /^(\d{4}-\d{2}-\d{2})(?:T(\d{2}:\d{2})(?::(\d{2}))?)?$/.exec(value);
  if (!match) return undefined;
  const timestamp = `${match[1]}T${match[2] ?? (endOfDay ? "23:59" : "00:00")}:${match[3] ?? (endOfDay ? "59.999" : "00")}+08:00`;
  const date = new Date(timestamp);
  if (Number.isNaN(date.getTime())) return undefined;
  const iso = date.toISOString();
  return endOfDay ? iso.replace(/\.999Z$/, ".999999Z") : iso;
}
