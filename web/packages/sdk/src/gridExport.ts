import type { DesktopMethod } from "@desktop/contracts";

export type GridExportSource<Row> = (checkCurrent: () => void) => Promise<Row[]>;
const sources = new WeakMap<object, GridExportSource<object>>();
const fieldSources = new WeakMap<object, () => Promise<string[]>>();

/** Retain the authorized query when a module adapts DTOs to table rows. */
export function mapGridExportRows<Input extends object, Output extends object>(
  rows: Input[],
  map: (row: Input) => Output,
): Output[] {
  const result = rows.map(map);
  const source = getGridExportSource(rows);
  if (source) sources.set(result, async (check) => (await source(check)).map(map));
  const fields = getGridExportFields(rows);
  if (fields) fieldSources.set(result, fields);
  return result;
}

export function getGridExportSource<Row extends object>(
  rows: Row[],
): GridExportSource<Row> | undefined {
  return sources.get(rows) as GridExportSource<Row> | undefined;
}

/** Resolve the authoritative export field policy retained with a list result. */
export function getGridExportFields(rows: object[]): (() => Promise<string[]>) | undefined {
  return fieldSources.get(rows);
}

// Only read-only, paginated list methods may be replayed. Audit uses its separate export authorization.
const methods = new Set<DesktopMethod>([
  "users.list",
  "users.roles",
  "roles.list",
  "roles.modules",
  "configuration.list",
  "configuration.history",
  "configuration.groups",
  "users.sessions",
  "users.devices",
  "foundationAdmin.listPermissions",
  "aiAdmin.jobs.list",
  "aiAdmin.invocations.list",
  "storageAdmin.buckets",
  "storageAdmin.providers",
]);

type Parameters = Record<string, unknown>;
interface Page {
  items: object[];
  total: number | string;
}
function isRecord(value: unknown): value is Parameters {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}
function isPage(value: unknown): value is Page {
  return (
    isRecord(value) &&
    Array.isArray(value.items) &&
    (typeof value.total === "number" || typeof value.total === "string")
  );
}

/** Retain the field policy when a module builds a tree or grouped view from list rows. */
export function retainGridExportFields<Input extends object, Output extends object>(
  source: Input[],
  output: Output[],
): Output[] {
  const fields = getGridExportFields(source);
  if (fields) fieldSources.set(output, fields);
  return output;
}

/** Snapshot before sending; neither editing a draft nor changing the current page changes this export. */
export function captureGridExport(
  method: DesktopMethod,
  params: unknown,
  request: (params: Parameters) => Promise<unknown>,
  exportFields?: (params: Parameters) => Promise<string[]>,
): (response: unknown) => void {
  if (!methods.has(method) || !isRecord(params)) return () => {};
  const snapshot: Parameters = JSON.parse(JSON.stringify(params));
  const nested = method.startsWith("storageAdmin.") && isRecord(snapshot.query);
  const query = nested ? (snapshot.query as Parameters) : snapshot;
  const offsetPaging = "offset" in query || "limit" in query;
  const size = Number(query[offsetPaging ? "limit" : "pageSize"] ?? 20);
  if (!Number.isSafeInteger(size) || size <= 0) return () => {};
  return (response) => {
    if (exportFields && isRecord(response) && Array.isArray(response.items))
      fieldSources.set(response.items, () => exportFields(snapshot));
    if (!isPage(response)) return;
    sources.set(response.items, async (check) => {
      const rows: object[] = [];
      let total: number | undefined;
      for (let page = 1; ; page++) {
        check();
        const pagination = offsetPaging
          ? { offset: rows.length, limit: size }
          : { page, pageSize: size };
        const nextQuery = { ...query, ...pagination };
        const result = await request(nested ? { ...snapshot, query: nextQuery } : nextQuery);
        check();
        if (!isPage(result)) throw new Error("导出失败：列表响应格式无效");
        const count = Number(result.total);
        if (!Number.isSafeInteger(count) || count < 0) throw new Error("导出失败：记录总数无效");
        if (total !== undefined && count !== total)
          throw new Error("导出期间数据数量发生变化，请重试");
        total = count;
        if (
          rows.length + result.items.length > total ||
          (!result.items.length && rows.length < total)
        ) {
          throw new Error("导出失败：分页数据不完整，请刷新后重试");
        }
        rows.push(...result.items);
        if (rows.length === total) return rows;
      }
    });
  };
}
