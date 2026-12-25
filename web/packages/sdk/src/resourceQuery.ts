import type {
  DesktopResourceFilter,
  DesktopResourceQuery,
  DesktopResourceSort,
} from "@desktop/contracts";

const operators = new Set([
  "eq",
  "ne",
  "contains",
  "startsWith",
  "gt",
  "gte",
  "lt",
  "lte",
  "in",
  "isNull",
  "isNotNull",
]);
function invalid(): Error {
  return Object.assign(new Error("筛选或排序条件无效"), { code: "INVALID_ARGUMENT", status: 400 });
}
function record(value: unknown, keys: string[]): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  if (Object.keys(value).some((key) => !keys.includes(key))) throw invalid();
  return value as Record<string, unknown>;
}
export function resourceQueryIdentifier(value: unknown, resource = false): string {
  if (
    typeof value !== "string" ||
    value.length > 150 ||
    !(resource ? /^[a-z][a-z0-9._-]*$/ : /^[A-Za-z][A-Za-z0-9_]*$/).test(value)
  )
    throw invalid();
  return value;
}
function scalar(value: unknown): string | number | boolean | null {
  if (value === null || typeof value === "boolean") return value;
  if (typeof value === "string" && value.length <= 2000) return value;
  if (
    typeof value === "number" &&
    Number.isFinite(value) &&
    Math.abs(value) <= Number.MAX_SAFE_INTEGER
  )
    return value;
  throw invalid();
}
/** 校验跨 iframe 查询边界；字段查询能力与行字段权限由资源服务再次执行。 */
export function parseResourceQuery(value: unknown): DesktopResourceQuery {
  const source = record(value, ["filters", "sort"]);
  if (
    !Array.isArray(source.filters) ||
    source.filters.length > 20 ||
    !Array.isArray(source.sort) ||
    source.sort.length > 3
  )
    throw invalid();
  const filterKeys = new Set<string>();
  const filters: DesktopResourceFilter[] = source.filters.map((raw) => {
    const filter = record(raw, ["field", "operator", "value"]);
    const field = resourceQueryIdentifier(filter.field);
    if (typeof filter.operator !== "string" || !operators.has(filter.operator)) throw invalid();
    const key = `${field}/${filter.operator}`;
    if (filterKeys.has(key)) throw invalid();
    filterKeys.add(key);
    let parsed: DesktopResourceFilter["value"];
    if (Array.isArray(filter.value)) {
      if (filter.operator !== "in" || !filter.value.length || filter.value.length > 100)
        throw invalid();
      parsed = filter.value.map(scalar);
    } else {
      if (filter.operator === "in") throw invalid();
      parsed = scalar(filter.value);
      if (["isNull", "isNotNull"].includes(filter.operator) && parsed !== null) throw invalid();
    }
    return { field, operator: filter.operator as DesktopResourceFilter["operator"], value: parsed };
  });
  const sortKeys = new Set<string>();
  const sort: DesktopResourceSort[] = source.sort.map((raw) => {
    const item = record(raw, ["field", "direction"]);
    const field = resourceQueryIdentifier(item.field);
    if (sortKeys.has(field) || (item.direction !== "asc" && item.direction !== "desc"))
      throw invalid();
    sortKeys.add(field);
    return { field, direction: item.direction };
  });
  const result = { filters, sort };
  if (new TextEncoder().encode(JSON.stringify(result)).byteLength > 65536) throw invalid();
  return result;
}
