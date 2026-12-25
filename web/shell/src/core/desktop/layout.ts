import { generateSafeId } from "@harbor/app-sdk";
import { restoreGrid, type GridSettings } from "./gridSettings";

export interface GridCell {
  readonly col: number;
  readonly row: number;
}

export type DesktopEntry =
  | { readonly id: string; readonly kind: "app"; readonly appId: string; readonly cell: GridCell }
  | {
      readonly id: string;
      readonly kind: "folder";
      readonly name: string;
      appIds: string[];
      readonly cell: GridCell;
    };

export interface WidgetPlacement extends GridCell {
  readonly appId: string;
  readonly id: string;
  readonly columns: number;
  readonly rows: number;
  readonly position?: { readonly x: number; readonly y: number };
}

export interface DesktopLayout {
  readonly version: 1;
  readonly grid?: GridSettings;
  entries: DesktopEntry[];
  readonly widgets?: WidgetPlacement[];
  readonly names?: Record<string, string>;
}

export function emptyLayout(): DesktopLayout {
  return { version: 1, entries: [] };
}

export function sameCell(a: GridCell, b: GridCell): boolean {
  return a.col === b.col && a.row === b.row;
}

export function freeCell(
  entries: readonly DesktopEntry[],
  widgets: readonly WidgetPlacement[] = [],
  columns = 12,
  preferColumnOrder = true,
): GridCell {
  const maxRows = Math.max(6, Math.ceil((entries.length + 4) / Math.max(1, columns)) + 2);
  const occupied = (c: GridCell) =>
    entries.some((e) => sameCell(e.cell, c)) ||
    widgets.some(
      (w) => c.col >= w.col && c.col < w.col + w.columns && c.row >= w.row && c.row < w.row + w.rows,
    );

  if (preferColumnOrder) {
    // Windows-style top-to-bottom per column
    const rowsPerCol = Math.max(6, Math.min(8, maxRows));
    for (let col = 0; col < Math.max(columns, 1); col++) {
      for (let row = 0; row < rowsPerCol; row++) {
        if (!occupied({ col, row })) {
          return { col, row };
        }
      }
    }
  }

  for (let i = 0; i < 1024; i++) {
    const cell = { col: i % Math.max(1, columns), row: Math.floor(i / Math.max(1, columns)) };
    if (!occupied(cell)) {
      return cell;
    }
  }
  return { col: 0, row: 0 };
}

export function cloneLayout(layout: DesktopLayout): DesktopLayout {
  return {
    version: 1,
    ...(layout.grid ? { grid: { ...layout.grid } } : {}),
    ...(layout.names ? { names: { ...layout.names } } : {}),
    ...(layout.widgets ? { widgets: layout.widgets.map((w) => ({ ...w, ...(w.position ? { position: { ...w.position } } : {}) })) } : {}),
    entries: layout.entries.map((entry) =>
      entry.kind === "folder"
        ? { ...entry, appIds: [...entry.appIds], cell: { ...entry.cell } }
        : { ...entry, cell: { ...entry.cell } },
    ),
  };
}

export function restoreLayout(raw: unknown): DesktopLayout {
  if (!raw || typeof raw !== "object" || !("entries" in raw) || !Array.isArray(raw.entries)) {
    return emptyLayout();
  }
  const source = raw as Record<string, unknown>;
  const entries: DesktopEntry[] = [];
  const seenIds = new Set<string>();

  for (const item of source.entries as unknown[]) {
    if (!item || typeof item !== "object") continue;
    const obj = item as Record<string, unknown>;
    if (typeof obj.id !== "string" || !obj.id || seenIds.has(obj.id)) continue;
    if (!obj.cell || typeof obj.cell !== "object") continue;
    const cellObj = obj.cell as Record<string, unknown>;
    const col = Number(cellObj.col);
    const row = Number(cellObj.row);
    if (!Number.isInteger(col) || !Number.isInteger(row) || col < 0 || row < 0 || col > 64 || row > 128) {
      continue;
    }

    if (obj.kind === "app" && typeof obj.appId === "string" && obj.appId) {
      entries.push({ id: obj.id, kind: "app", appId: obj.appId, cell: { col, row } });
      seenIds.add(obj.id);
    } else if (
      obj.kind === "folder" &&
      typeof obj.name === "string" &&
      obj.name.trim() &&
      Array.isArray(obj.appIds) &&
      obj.appIds.every((id) => typeof id === "string")
    ) {
      entries.push({
        id: obj.id,
        kind: "folder",
        name: obj.name.slice(0, 40),
        appIds: [...obj.appIds] as string[],
        cell: { col, row },
      });
      seenIds.add(obj.id);
    }
  }

  const widgets: WidgetPlacement[] = [];
  if (Array.isArray(source.widgets)) {
    for (const rawWidget of source.widgets.slice(0, 32) as unknown[]) {
      if (!rawWidget || typeof rawWidget !== "object") continue;
      const w = rawWidget as Record<string, unknown>;
      if (typeof w.appId !== "string" || typeof w.id !== "string") continue;
      const col = Number(w.col);
      const row = Number(w.row);
      const columns = Number(w.columns);
      const rows = Number(w.rows);
      if (
        ![col, row, columns, rows].every(Number.isInteger) ||
        col < 0 ||
        row < 0 ||
        columns < 1 ||
        rows < 1 ||
        columns > 12 ||
        rows > 12
      ) {
        continue;
      }
      if (widgets.some((existing) => existing.appId === w.appId && existing.id === w.id)) {
        continue;
      }
      widgets.push({ appId: w.appId, id: w.id, col, row, columns, rows });
    }
  }

  const names =
    source.names && typeof source.names === "object"
      ? Object.fromEntries(
          Object.entries(source.names as Record<string, unknown>).filter(
            (pair): pair is [string, string] =>
              typeof pair[1] === "string" && pair[1].trim().length > 0 && pair[1].length <= 40,
          ),
        )
      : undefined;

  const grid = restoreGrid(source.grid);
  return {
    version: 1,
    ...(grid ? { grid } : {}),
    entries,
    ...(widgets.length > 0 ? { widgets } : {}),
    ...(names && Object.keys(names).length > 0 ? { names } : {}),
  };
}

export function reconcileLayout(
  layout: DesktopLayout,
  pinnedAppIds: readonly string[],
  availableAppIds: ReadonlySet<string>,
  columns: number,
): DesktopLayout {
  const seen = new Set<string>();
  const wanted = new Set(pinnedAppIds.filter((id) => availableAppIds.has(id)));
  const widgets = (layout.widgets ?? []).filter((w) => availableAppIds.has(w.appId));
  const entries: DesktopEntry[] = [];

  const claim = (appId: string) => {
    if (!wanted.has(appId) || seen.has(appId)) {
      return false;
    }
    seen.add(appId);
    return true;
  };

  for (const entry of layout.entries) {
    if (entry.kind === "app") {
      if (claim(entry.appId)) {
        entries.push({ ...entry, cell: { ...entry.cell } });
      }
    } else {
      const kept = entry.appIds.filter(claim);
      if (kept.length > 0 || entry.appIds.length === 0) {
        entries.push({ ...entry, appIds: kept, cell: { ...entry.cell } });
      }
    }
  }

  for (const appId of pinnedAppIds) {
    if (claim(appId)) {
      entries.push({
        id: `app:${appId}`,
        kind: "app",
        appId,
        cell: freeCell(entries, widgets, columns),
      });
    }
  }

  return {
    version: 1,
    ...(layout.grid ? { grid: { ...layout.grid } } : {}),
    ...(layout.names ? { names: { ...layout.names } } : {}),
    entries,
    ...(widgets.length > 0 ? { widgets } : {}),
  };
}

/**
 * 卸载软件包后，从布局中强制移除该 appId 的所有快捷方式与已放置桌面小组件。
 */
export function purgeAppFromLayout(layout: DesktopLayout, appId: string): DesktopLayout {
  const nextWidgets = (layout.widgets ?? []).filter((w) => w.appId !== appId);
  const nextEntries: DesktopEntry[] = [];
  for (const entry of layout.entries) {
    if (entry.kind === "app") {
      if (entry.appId !== appId) {
        nextEntries.push(entry);
      }
    } else {
      const filtered = entry.appIds.filter((id) => id !== appId);
      nextEntries.push({ ...entry, appIds: filtered });
    }
  }
  const nextNames = layout.names ? { ...layout.names } : undefined;
  if (nextNames) {
    delete nextNames[appId];
  }
  return {
    version: 1,
    ...(layout.grid ? { grid: { ...layout.grid } } : {}),
    entries: nextEntries,
    ...(nextWidgets.length > 0 ? { widgets: nextWidgets } : {}),
    ...(nextNames && Object.keys(nextNames).length > 0 ? { names: nextNames } : {}),
  };
}

export function moveEntry(layout: DesktopLayout, id: string, cell: GridCell): DesktopLayout {
  if (cell.col < 0 || cell.row < 0) {
    return layout;
  }
  const copy = cloneLayout(layout);
  const entry = copy.entries.find((item) => item.id === id);
  if (!entry) {
    return layout;
  }
  const occupied = copy.entries.find((item) => item.id !== id && sameCell(item.cell, cell));
  if (occupied) {
    (occupied as { cell: GridCell }).cell = entry.cell;
  }
  (entry as { cell: GridCell }).cell = cell;
  return copy;
}

export function groupEntriesIntoFolder(
  layout: DesktopLayout,
  sourceId: string,
  targetId: string,
  defaultFolderName = "新建文件夹",
): DesktopLayout {
  const copy = cloneLayout(layout);
  const source = copy.entries.find((item) => item.id === sourceId);
  const target = copy.entries.find((item) => item.id === targetId);
  if (!source || !target || source === target || source.kind !== "app") {
    return layout;
  }
  if (target.kind === "folder") {
    if (!target.appIds.includes(source.appId)) {
      target.appIds.push(source.appId);
    }
  } else {
    const idx = copy.entries.indexOf(target);
    copy.entries[idx] = {
      id: `folder:${generateSafeId(6)}`,
      kind: "folder",
      name: defaultFolderName,
      appIds: [target.appId, source.appId],
      cell: target.cell,
    };
  }
  copy.entries = copy.entries.filter((item) => item.id !== source.id);
  return copy;
}

export function collectAppIdsIntoFolder(
  layout: DesktopLayout,
  appIds: readonly string[],
  columns: number,
  folderName = "新建文件夹",
): DesktopLayout {
  const wanted = new Set(appIds);
  if (wanted.size < 2) {
    return layout;
  }
  const copy = cloneLayout(layout);
  const firstEntry = copy.entries.find((e) => e.kind === "app" && wanted.has(e.appId));
  const targetCell = firstEntry?.cell ?? freeCell(copy.entries, copy.widgets, columns);
  copy.entries = copy.entries.filter((e) => !(e.kind === "app" && wanted.has(e.appId)));
  copy.entries.push({
    id: `folder:${generateSafeId(6)}`,
    kind: "folder",
    name: folderName,
    appIds: [...wanted],
    cell: targetCell,
  });
  return copy;
}

export function createEmptyFolder(
  layout: DesktopLayout,
  columns: number,
  folderName = "新建文件夹",
): DesktopLayout {
  const copy = cloneLayout(layout);
  copy.entries.push({
    id: `folder:${generateSafeId(6)}`,
    kind: "folder",
    name: folderName,
    appIds: [],
    cell: freeCell(copy.entries, copy.widgets, columns),
  });
  return copy;
}

export function extractAppFromFolder(
  layout: DesktopLayout,
  folderId: string,
  appId: string,
  columns: number,
): DesktopLayout {
  const copy = cloneLayout(layout);
  const folder = copy.entries.find((e) => e.id === folderId && e.kind === "folder");
  if (!folder || folder.kind !== "folder" || !folder.appIds.includes(appId)) {
    return layout;
  }
  folder.appIds = folder.appIds.filter((id) => id !== appId);
  copy.entries.push({
    id: `app:${appId}`,
    kind: "app",
    appId,
    cell: freeCell(copy.entries, copy.widgets, columns),
  });
  if (folder.appIds.length === 0) {
    copy.entries = copy.entries.filter((e) => e.id !== folderId);
  }
  return copy;
}
