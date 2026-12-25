import { createSnowflakeId } from "@desktop/core";
import { cloneLayout, freeCell, type DesktopLayout, type GridCell } from "./layout";

export function moveEntries(
  layout: DesktopLayout,
  ids: string[],
  anchorId: string,
  target: GridCell,
  columns: number,
) {
  const selected = new Set(ids);
  const anchor = layout.entries.find((entry) => entry.id === anchorId);
  const moving = layout.entries.filter((entry) => selected.has(entry.id));
  if (!anchor || !moving.length) return layout;
  const left = Math.min(...moving.map((entry) => entry.cell.col));
  const right = Math.max(...moving.map((entry) => entry.cell.col));
  const top = Math.min(...moving.map((entry) => entry.cell.row));
  const bottom = Math.max(...moving.map((entry) => entry.cell.row));
  const dx = Math.max(-left, Math.min(target.col - anchor.cell.col, columns - 1 - right));
  const dy = Math.max(-top, Math.min(target.row - anchor.cell.row, 255 - bottom));
  const next = cloneLayout(layout);
  const occupied = new Set<string>();
  for (const entry of next.entries.filter((item) => selected.has(item.id))) {
    entry.cell = { col: entry.cell.col + dx, row: entry.cell.row + dy };
    occupied.add(`${entry.cell.col}:${entry.cell.row}`);
  }
  const displaced = next.entries.filter(
    (entry) => !selected.has(entry.id) && occupied.has(`${entry.cell.col}:${entry.cell.row}`),
  );
  const stable = next.entries.filter((entry) => !displaced.includes(entry));
  for (const entry of displaced) {
    entry.cell = freeCell(stable, columns);
    stable.push(entry);
  }
  return next;
}

export function collectEntries(
  layout: DesktopLayout,
  ids: string[],
  targetId?: string,
): DesktopLayout {
  const next = cloneLayout(layout);
  const selected = new Set(ids);
  const sources = next.entries.filter((entry) => selected.has(entry.id) && entry.id !== targetId);
  if (!sources.length || sources.some((entry) => entry.kind !== "app")) return layout;
  let folder = next.entries.find((entry) => entry.id === targetId);
  if (folder?.kind === "app") {
    folder = {
      id: createSnowflakeId(),
      kind: "folder",
      name: "新建文件夹",
      appIds: [folder.appId],
      cell: { ...folder.cell },
    };
    next.entries = next.entries.filter((entry) => entry.id !== targetId);
    next.entries.push(folder);
  } else if (!folder) {
    folder = {
      id: createSnowflakeId(),
      kind: "folder",
      name: "新建文件夹",
      appIds: [],
      cell: { ...sources[0]!.cell },
    };
    next.entries.push(folder);
  }
  for (const source of sources)
    if (source.kind === "app" && !folder.appIds.includes(source.appId))
      folder.appIds.push(source.appId);
  next.entries = next.entries.filter((entry) => !sources.includes(entry));
  return next;
}

export function deleteEntries(layout: DesktopLayout, ids: string[], columns: number) {
  const selected = new Set(ids);
  const next = cloneLayout(layout);
  const removed = next.entries.filter((entry) => selected.has(entry.id));
  const appIds = removed.flatMap((entry) => (entry.kind === "app" ? [entry.appId] : []));
  next.entries = next.entries.filter((entry) => !selected.has(entry.id));
  for (const folder of removed)
    if (folder.kind === "folder") {
      for (const appId of folder.appIds)
        if (!appIds.includes(appId))
          next.entries.push({
            id: `app:${appId}`,
            kind: "app",
            appId,
            cell: freeCell(next.entries, columns),
          });
    }
  return { layout: next, unpinIds: appIds };
}
