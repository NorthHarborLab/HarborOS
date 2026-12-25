import { desktopFrameworkStorage } from "@desktop/sdk";
import type { VxeTableDefines } from "vxe-table";
import type { VxeGridInstance } from "vxe-table";
import type { Ref } from "vue";
import { sanitizeGridStoreData } from "./persistence";
import type { DesktopGridViewAdapter, VxeTableGridOptions } from "./types";

export type DesktopGridDensity = "comfortable" | "compact" | "standard";

export interface DesktopGridSavedView {
  id: string;
  name: string;
  state: DesktopGridViewState;
  updatedAt: string;
}

export interface DesktopGridViewState {
  border: boolean;
  columns: VxeTableDefines.CustomStoreData;
  density: DesktopGridDensity;
  filters?: unknown;
  pageSize?: number;
  sorting: Array<{ field: string; order: "asc" | "desc" }>;
  stripe: boolean;
}

interface StoredViews {
  version: 1;
  views: DesktopGridSavedView[];
  activeViewId?: string;
}

const prefix = "framework:grid-views:v1:";
const maximumViews = 20;

export function textRecordGridViewAdapter(target: Record<string, string>): DesktopGridViewAdapter {
  return {
    capture: () => ({ ...target }),
    apply: (value) => {
      const source = record(value) ? value : {};
      for (const key of Object.keys(target))
        target[key] = typeof source[key] === "string" ? source[key].slice(0, 2_000) : "";
    },
  };
}

export function textRefGridViewAdapter(target: Ref<string>): DesktopGridViewAdapter {
  return {
    capture: () => target.value,
    apply: (value) => {
      target.value = typeof value === "string" ? value.slice(0, 2_000) : "";
    },
  };
}

export async function loadGridViews(gridId: string): Promise<DesktopGridSavedView[]> {
  return (await loadGridViewPreferences(gridId)).views;
}

export async function loadGridViewPreferences(
  gridId: string,
): Promise<{ views: DesktopGridSavedView[]; activeViewId: string }> {
  const storage = desktopFrameworkStorage();
  if (!storage) return { views: [], activeViewId: "" };
  try {
    const stored = await storage.get<StoredViews>(`${prefix}${gridId}`);
    const views = parseGridViews(stored?.value);
    const activeViewId = stored?.value?.activeViewId;
    return {
      views,
      activeViewId: views.some((view) => view.id === activeViewId) ? activeViewId! : "",
    };
  } catch (error) {
    console.warn("Unable to restore desktop grid views", error);
    return { views: [], activeViewId: "" };
  }
}

export async function saveGridViews(
  gridId: string,
  views: readonly DesktopGridSavedView[],
  activeViewId?: string,
): Promise<void> {
  const storage = desktopFrameworkStorage();
  if (!storage) return;
  const plainViews = JSON.parse(
    JSON.stringify(views.slice(0, maximumViews)),
  ) as DesktopGridSavedView[];
  await storage.set(
    `${prefix}${gridId}`,
    {
      version: 1,
      views: plainViews,
      ...(activeViewId === undefined ? {} : { activeViewId }),
    } satisfies StoredViews,
    { ttlMs: null },
  );
}

export function captureGridView<Row extends object>(
  grid: VxeGridInstance<Row>,
  options: VxeTableGridOptions<Row>,
  adapter?: DesktopGridViewAdapter,
): DesktopGridViewState {
  const height = Number(options.cellConfig?.height ?? 36);
  const tableColumns = grid.getTableColumn();
  const columns = flattenColumnTree(tableColumns.collectColumn).filter((column) =>
    Boolean(column.getKey()),
  );
  const custom = sanitizeGridStoreData(grid.getCustomStoreData());
  return {
    border: options.border !== false,
    columns: {
      fixedData: Object.fromEntries(
        columns.map((column) => [column.getKey(), column.fixed ?? null]),
      ),
      resizableData: Object.fromEntries(
        columns
          .filter(
            (column) =>
              Number.isFinite(column.resizeWidth || column.renderWidth) &&
              (column.resizeWidth || column.renderWidth) > 0,
          )
          .map((column) => [column.getKey(), column.resizeWidth || column.renderWidth]),
      ),
      sortData:
        (custom.sortData?.length ?? 0) > 0
          ? custom.sortData
          : columnOrder(tableColumns.collectColumn),
      visibleData: Object.fromEntries(
        columns.map((column) => [
          column.getKey(),
          column.defaultVisible === false ? false : column.visible !== false,
        ]),
      ),
    },
    density: height <= 32 ? "compact" : height >= 44 ? "comfortable" : "standard",
    ...(adapter ? { filters: safeJson(adapter.capture()) } : {}),
    pageSize: validPageSize(grid.getPageSize()),
    sorting: grid
      .getSortColumns()
      .flatMap(({ field, order }) =>
        typeof field === "string" && (order === "asc" || order === "desc")
          ? [{ field, order }]
          : [],
      ),
    stripe: options.stripe !== false,
  };
}

export async function applyGridView<Row extends object>(
  grid: VxeGridInstance<Row>,
  state: DesktopGridViewState,
  adapter?: DesktopGridViewAdapter,
  restoreQuery = true,
): Promise<Partial<VxeTableGridOptions<Row>>> {
  const tableColumns = grid.getTableColumn();
  const columns = flattenColumnTree(tableColumns.collectColumn);
  const visible = state.columns.visibleData ?? {};
  const fixed = state.columns.fixedData ?? {};
  const widths = state.columns.resizableData ?? {};
  const ordered = orderColumnTree(tableColumns.collectColumn, state.columns.sortData ?? []);
  await grid.reloadColumn(ordered);
  for (const column of columns) {
    const key = column.getKey();
    if (column.defaultVisible === false || visible[key] === false) await grid.hideColumn(column);
    else await grid.showColumn(column);
    if (typeof widths[key] === "number") await grid.setColumnWidth(column, widths[key]!);
    if (!column.parentId) await grid.setColumnFixed(column, fixed[key] ?? null);
  }
  if (restoreQuery) {
    await grid.clearSort();
    const liveFields = new Set(columns.flatMap((column) => (column.field ? [column.field] : [])));
    const sorting = state.sorting.filter((item) => liveFields.has(item.field));
    if (sorting.length) await grid.sort(sorting);
    if (state.pageSize) await grid.setPageSize(state.pageSize);
    if (adapter && state.filters !== undefined) await adapter.apply(safeJson(state.filters));
  }
  return gridPresentationOptions(state);
}

export function gridPresentationOptions<Row extends object>(
  presentation: Pick<DesktopGridViewState, "border" | "density" | "stripe">,
): Partial<VxeTableGridOptions<Row>> {
  const height =
    presentation.density === "compact" ? 30 : presentation.density === "comfortable" ? 44 : 36;
  return {
    border: presentation.border,
    cellConfig: { height, padding: false },
    stripe: presentation.stripe,
  };
}

export function createGridView(name: string, state: DesktopGridViewState): DesktopGridSavedView {
  const normalized = normalizeName(name);
  return {
    id: `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 10)}`,
    name: normalized,
    state,
    updatedAt: new Date().toISOString(),
  };
}

export function normalizeName(value: string): string {
  const result = value.trim().replace(/\s+/g, " ").slice(0, 80);
  if (!result) throw new Error("视图名称不能为空");
  return result;
}

export function parseGridViews(value: unknown): DesktopGridSavedView[] {
  if (!record(value) || value.version !== 1 || !Array.isArray(value.views)) return [];
  return value.views.slice(0, maximumViews).flatMap((candidate) => {
    if (
      !record(candidate) ||
      typeof candidate.id !== "string" ||
      typeof candidate.name !== "string"
    )
      return [];
    const state = parseState(candidate.state);
    if (!state) return [];
    try {
      return [
        {
          id: candidate.id.slice(0, 100),
          name: normalizeName(candidate.name),
          state,
          updatedAt:
            typeof candidate.updatedAt === "string" &&
            !Number.isNaN(Date.parse(candidate.updatedAt))
              ? candidate.updatedAt
              : new Date(0).toISOString(),
        },
      ];
    } catch {
      return [];
    }
  });
}

function parseState(value: unknown): DesktopGridViewState | undefined {
  if (!record(value)) return undefined;
  const density = ["compact", "standard", "comfortable"].includes(String(value.density))
    ? (value.density as DesktopGridDensity)
    : "standard";
  const sorting = Array.isArray(value.sorting)
    ? value.sorting.slice(0, 20).flatMap((item) =>
        record(item) &&
        typeof item.field === "string" &&
        (item.order === "asc" || item.order === "desc")
          ? [
              {
                field: item.field.slice(0, 200),
                order: item.order as "asc" | "desc",
              },
            ]
          : [],
      )
    : [];
  return {
    border: typeof value.border === "boolean" ? value.border : true,
    columns: sanitizeGridStoreData(record(value.columns) ? value.columns : {}),
    density,
    ...(value.filters === undefined ? {} : { filters: safeJson(value.filters) }),
    pageSize: validPageSize(value.pageSize),
    sorting,
    stripe: typeof value.stripe === "boolean" ? value.stripe : true,
  };
}

function columnOrder<Row extends object>(
  columns: VxeTableDefines.ColumnInfo<Row>[],
): VxeTableDefines.CustomSortStoreObj[] {
  return columns.map((column) => {
    const children = column.children?.length ? columnOrder(column.children) : [];
    return { k: column.getKey(), ...(children.length ? { c: children } : {}) };
  });
}

function flattenColumnTree<Row extends object>(
  columns: VxeTableDefines.ColumnInfo<Row>[],
): VxeTableDefines.ColumnInfo<Row>[] {
  return columns.flatMap((column) => [
    column,
    ...(column.children?.length ? flattenColumnTree(column.children) : []),
  ]);
}

function orderColumnTree<Row extends object>(
  columns: VxeTableDefines.ColumnInfo<Row>[],
  order: VxeTableDefines.CustomSortStoreObj[],
): VxeTableDefines.ColumnInfo<Row>[] {
  const configured = new Map(order.map((item) => [item.k, item]));
  const byKey = new Map(columns.map((column) => [column.getKey(), column]));
  const result = order.flatMap((item) => {
    const column = byKey.get(item.k);
    return column ? [column] : [];
  });
  for (const column of columns) if (!result.includes(column)) result.push(column);
  for (const column of result) {
    if (!column.children?.length) continue;
    const item = configured.get(column.getKey());
    column.children = orderColumnTree(column.children, item?.c ?? []);
  }
  return result;
}

function safeJson(value: unknown): unknown {
  try {
    const serialized = JSON.stringify(value);
    if (serialized === undefined || serialized.length > 100_000) return undefined;
    return JSON.parse(serialized) as unknown;
  } catch {
    return undefined;
  }
}

function validPageSize(value: unknown): number | undefined {
  return typeof value === "number" && Number.isSafeInteger(value) && value >= 1 && value <= 500
    ? value
    : undefined;
}

function record(value: unknown): value is Record<string, unknown> {
  return Boolean(value) && typeof value === "object" && !Array.isArray(value);
}
