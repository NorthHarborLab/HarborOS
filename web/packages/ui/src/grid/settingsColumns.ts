import type { VxeGridInstance, VxeTableDefines } from "vxe-table";
import type { DesktopGridDensity, DesktopGridViewState } from "./savedViews";

export interface GridSettingsColumn {
  key: string;
  title: string;
  parentKey: string | null;
  depth: number;
  group: boolean;
  visible: boolean;
  locked: boolean;
  width: number;
  minWidth: number;
  fixed: "" | "left" | "right";
}

export interface GridSettingsDraft {
  border: boolean;
  columns: GridSettingsColumn[];
  density: DesktopGridDensity;
  stripe: boolean;
}

export function gridSettingsColumns<Row extends object>(
  grid: VxeGridInstance<Row>,
): GridSettingsColumn[] {
  const rows: GridSettingsColumn[] = [];
  const visit = (
    columns: VxeTableDefines.ColumnInfo<Row>[],
    parentKey: string | null,
    depth: number,
  ) => {
    for (const column of columns) {
      const key = column.getKey();
      if (!key) continue;
      rows.push({
        key,
        title: column.getTitle() || column.field || column.type || "列",
        parentKey,
        depth,
        group: Boolean(column.children?.length),
        visible: column.defaultVisible !== false && column.visible !== false,
        locked: column.defaultVisible === false,
        width: Math.round(column.resizeWidth || column.renderWidth || Number(column.width) || 120),
        minWidth: Math.max(40, Number(column.minWidth) || 40),
        fixed: column.fixed === "left" || column.fixed === "right" ? column.fixed : "",
      });
      if (column.children?.length) visit(column.children, key, depth + 1);
    }
  };
  visit(grid.getTableColumn().collectColumn, null, 0);
  return rows;
}

export function settingsColumnState(
  rows: readonly GridSettingsColumn[],
): DesktopGridViewState["columns"] {
  const items = new Map<string, VxeTableDefines.CustomSortStoreObj>();
  const sortData: VxeTableDefines.CustomSortStoreObj[] = [];
  for (const row of rows) {
    const entry: VxeTableDefines.CustomSortStoreObj = { k: row.key };
    items.set(row.key, entry);
    const parent = row.parentKey ? items.get(row.parentKey) : undefined;
    if (parent) (parent.c ??= []).push(entry);
    else sortData.push(entry);
  }
  const leaves = rows.filter((row) => !row.group);
  return {
    fixedData: Object.fromEntries(rows.map((row) => [row.key, row.fixed || null])),
    resizableData: Object.fromEntries(leaves.map((row) => [row.key, row.width])),
    sortData,
    visibleData: Object.fromEntries(rows.map((row) => [row.key, row.visible && !row.locked])),
  };
}

export function moveSettingsColumn(
  rows: readonly GridSettingsColumn[],
  key: string,
  direction: -1 | 1,
): GridSettingsColumn[] {
  const index = rows.findIndex((row) => row.key === key);
  const selected = rows[index];
  if (!selected) return [...rows];
  const siblings = rows.flatMap((row, position) =>
    row.parentKey === selected.parentKey ? [position] : [],
  );
  const target = siblings[siblings.indexOf(index) + direction];
  if (target === undefined) return [...rows];
  const subtreeEnd = (start: number) => {
    let end = start + 1;
    while (end < rows.length && rows[end]!.depth > rows[start]!.depth) end++;
    return end;
  };
  if (direction === -1)
    return [
      ...rows.slice(0, target),
      ...rows.slice(index, subtreeEnd(index)),
      ...rows.slice(target, index),
      ...rows.slice(subtreeEnd(index)),
    ];
  return [
    ...rows.slice(0, index),
    ...rows.slice(subtreeEnd(index), subtreeEnd(target)),
    ...rows.slice(index, subtreeEnd(index)),
    ...rows.slice(subtreeEnd(target)),
  ];
}

export function validSettingsDraft(draft: GridSettingsDraft): boolean {
  return (
    draft.columns.some((row) => !row.group && row.visible && !row.locked) &&
    draft.columns.every(
      (row) =>
        row.group ||
        (Number.isInteger(row.width) && row.width >= row.minWidth && row.width <= 10000),
    )
  );
}
