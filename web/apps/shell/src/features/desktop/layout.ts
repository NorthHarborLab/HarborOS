import { restoreGrid, type GridSettings } from "./gridSettings";
import { createSnowflakeId } from "@desktop/core";

export interface GridCell {
  col: number;
  row: number;
}
export type DesktopEntry =
  | { id: string; kind: "app"; appId: string; cell: GridCell }
  | { id: string; kind: "folder"; name: string; appIds: string[]; cell: GridCell };
export interface WidgetPlacement extends GridCell {
  position?: { x: number; y: number };
  appId: string;
  id: string;
  columns: number;
  rows: number;
}
export interface DesktopLayout {
  grid?: GridSettings;
  widgets?: WidgetPlacement[];
  version: 1;
  entries: DesktopEntry[];
  names?: Record<string, string>;
}
export const emptyLayout = (): DesktopLayout => ({ version: 1, entries: [] });
const sameCell = (a: GridCell, b: GridCell) => a.col === b.col && a.row === b.row;
export function freeCell(entries: DesktopEntry[], columns: number): GridCell {
  for (let index = 0; ; index++) {
    const cell = { col: index % columns, row: Math.floor(index / columns) };
    if (!entries.some((entry) => sameCell(entry.cell, cell))) return cell;
  }
}
/** Restore only validated local layout records; this cache never grants app access. */
export function restoreLayout(value: unknown): DesktopLayout {
  if (!value || typeof value !== "object" || !("entries" in value) || !Array.isArray(value.entries))
    return emptyLayout();
  const entries: DesktopEntry[] = [];
  const ids = new Set<string>();
  for (const entry of value.entries as unknown[]) {
    if (
      !entry ||
      typeof entry !== "object" ||
      !("id" in entry) ||
      typeof entry.id !== "string" ||
      ids.has(entry.id) ||
      !("cell" in entry) ||
      !entry.cell ||
      typeof entry.cell !== "object" ||
      !("col" in entry.cell) ||
      !("row" in entry.cell)
    )
      continue;
    const { col, row } = entry.cell;
    if (
      typeof col !== "number" ||
      typeof row !== "number" ||
      !Number.isInteger(col) ||
      !Number.isInteger(row) ||
      col < 0 ||
      row < 0 ||
      col > 255 ||
      row > 255
    )
      continue;
    if (!("kind" in entry)) continue;
    if (entry.kind === "app" && "appId" in entry && typeof entry.appId === "string") {
      entries.push({ id: entry.id, kind: "app", appId: entry.appId, cell: { col, row } });
    } else if (
      entry.kind === "folder" &&
      "name" in entry &&
      typeof entry.name === "string" &&
      entry.name.trim() &&
      "appIds" in entry &&
      Array.isArray(entry.appIds) &&
      entry.appIds.every((id) => typeof id === "string")
    ) {
      entries.push({
        id: entry.id,
        kind: "folder",
        name: entry.name.slice(0, 40),
        appIds: entry.appIds,
        cell: { col, row },
      });
    } else continue;
    ids.add(entry.id);
    if (entries.length >= 1000) break;
  }
  const names =
    "names" in value && value.names && typeof value.names === "object"
      ? Object.fromEntries(
          Object.entries(value.names)
            .filter(
              (pair): pair is [string, string] =>
                typeof pair[1] === "string" && Boolean(pair[1].trim()) && pair[1].length <= 40,
            )
            .slice(0, 1000),
        )
      : {};
  const widgets: WidgetPlacement[] = [];
  if ("widgets" in value && Array.isArray(value.widgets)) {
    for (const raw of value.widgets.slice(0, 64) as unknown[]) {
      if (
        !raw ||
        typeof raw !== "object" ||
        !("id" in raw) ||
        !("appId" in raw) ||
        !("columns" in raw) ||
        !("rows" in raw) ||
        !("col" in raw) ||
        !("row" in raw)
      )
        continue;
      const { id, appId, columns, rows, col, row } = raw;
      if (
        typeof id !== "string" ||
        typeof appId !== "string" ||
        ![id, appId].every((v) => /^[a-z][a-z0-9-]{0,63}$/.test(v)) ||
        widgets.some((w) => w.id === id && w.appId === appId)
      )
        continue;
      if (
        typeof col !== "number" ||
        typeof row !== "number" ||
        typeof columns !== "number" ||
        typeof rows !== "number" ||
        ![col, row, columns, rows].every(Number.isSafeInteger) ||
        col < 0 ||
        row < 0 ||
        row > 255 ||
        col > 255 ||
        columns < 1 ||
        rows < 1 ||
        columns > 12 ||
        rows > 12
      )
        continue;
      const placement: WidgetPlacement = { id, appId, col, row, columns, rows };
      const point = "position" in raw && raw.position;
      if (point && typeof point === "object" && "x" in point && "y" in point) {
        const { x, y } = point;
        if (
          typeof x === "number" &&
          Number.isSafeInteger(x) &&
          x >= 0 &&
          typeof y === "number" &&
          Number.isSafeInteger(y) &&
          y >= 0
        )
          placement.position = { x, y };
      }
      widgets.push(placement);
    }
  }
  const grid = "grid" in value ? restoreGrid(value.grid) : undefined;
  return {
    version: 1,
    ...(grid ? { grid } : {}),
    entries,
    ...(widgets.length ? { widgets } : {}),
    ...(Object.keys(names).length ? { names } : {}),
  };
}
export function reconcileLayout(
  layout: DesktopLayout,
  pinnedIds: string[],
  columns: number,
): DesktopLayout {
  const seen = new Set<string>();
  const wanted = new Set(pinnedIds);
  const entries: DesktopEntry[] = [];
  const take = (id: string) => {
    if (!wanted.has(id) || seen.has(id)) return false;
    seen.add(id);
    return true;
  };
  for (const entry of layout.entries) {
    if (entry.kind === "app") {
      if (take(entry.appId)) entries.push({ ...entry, cell: { ...entry.cell } });
    } else entries.push({ ...entry, appIds: entry.appIds.filter(take), cell: { ...entry.cell } });
  }
  for (const appId of pinnedIds)
    if (take(appId))
      entries.push({ id: `app:${appId}`, kind: "app", appId, cell: freeCell(entries, columns) });
  return { ...layout, version: 1, entries };
}
/** Fit a narrow viewport without losing the user's saved placement on a larger screen. */
export function fitEntries(entries: DesktopEntry[], columns: number): DesktopEntry[] {
  const result: DesktopEntry[] = [];
  for (const entry of entries) {
    let cell = { col: Math.min(entry.cell.col, columns - 1), row: entry.cell.row };
    if (result.some((item) => sameCell(item.cell, cell))) cell = freeCell(result, columns);
    result.push({ ...entry, cell });
  }
  return result;
}
export function moveEntry(layout: DesktopLayout, id: string, cell: GridCell): DesktopLayout {
  const copy = cloneLayout(layout);
  const entry = copy.entries.find((item) => item.id === id);
  if (!entry || cell.col < 0 || cell.row < 0) return layout;
  const occupied = copy.entries.find((item) => item.id !== id && sameCell(item.cell, cell));
  if (occupied) occupied.cell = entry.cell;
  entry.cell = cell;
  return copy;
}
export function groupEntries(layout: DesktopLayout, from: string, to: string): DesktopLayout {
  const copy = cloneLayout(layout);
  const source = copy.entries.find((item) => item.id === from);
  const target = copy.entries.find((item) => item.id === to);
  if (!source || !target || source === target || source.kind !== "app") return layout;
  if (target.kind === "folder") target.appIds.push(source.appId);
  else {
    copy.entries[copy.entries.indexOf(target)] = {
      id: createSnowflakeId(),
      kind: "folder",
      name: "新建文件夹",
      appIds: [target.appId, source.appId],
      cell: target.cell,
    };
  }
  copy.entries = copy.entries.filter((item) => item !== source);
  return copy;
}

export function cloneLayout(layout: DesktopLayout): DesktopLayout {
  return {
    version: 1,
    ...(layout.grid ? { grid: { ...layout.grid } } : {}),
    ...(layout.widgets ? { widgets: layout.widgets.map((w) => ({ ...w })) } : {}),
    ...(layout.names ? { names: { ...layout.names } } : {}),
    entries: layout.entries.map((entry) =>
      entry.kind === "folder"
        ? { ...entry, appIds: [...entry.appIds], cell: { ...entry.cell } }
        : { ...entry, cell: { ...entry.cell } },
    ),
  };
}
