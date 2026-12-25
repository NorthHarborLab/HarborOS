import { describe, expect, it } from "vitest";
import {
  cloneLayout,
  emptyLayout,
  fitEntries,
  groupEntries,
  moveEntry,
  reconcileLayout,
  restoreLayout,
} from "./layout";

import { gridColumns, gridMinimum, gridPresets, restoreGrid } from "./gridSettings";
import { forScreen } from "./screenLayouts";

describe("desktop grid layout", () => {
  it("moves into empty cells and swaps occupied cells without changing the saved input", () => {
    const original = reconcileLayout(emptyLayout(), ["a", "b"], 8);
    const moved = moveEntry(original, "app:a", { col: 5, row: 3 });
    expect(moved.entries[0]?.cell).toEqual({ col: 5, row: 3 });
    const swapped = moveEntry(moved, "app:a", { col: 1, row: 0 });
    expect(swapped.entries[1]?.cell).toEqual({ col: 5, row: 3 });
    expect(original.entries[0]?.cell).toEqual({ col: 0, row: 0 });
  });
  it("preserves named folders through restoration and reconciles pin changes without duplicates", () => {
    const grouped = groupEntries(reconcileLayout(emptyLayout(), ["a", "b"], 8), "app:a", "app:b");
    const folder = grouped.entries[0];
    if (folder?.kind !== "folder") throw new Error("Missing folder");
    folder.name = "日常工作";
    const restored = reconcileLayout(
      restoreLayout(JSON.parse(JSON.stringify(grouped))),
      ["b", "c", "c"],
      8,
    );
    expect(restored.entries).toHaveLength(2);
    expect(restored.entries[0]).toMatchObject({ name: "日常工作", appIds: ["b"] });
    expect(reconcileLayout(restored, [], 8).entries).toMatchObject([
      { name: "日常工作", appIds: [] },
    ]);
  });
  it("fits narrower viewports without losing saved positions and ignores malformed cached cells", () => {
    const saved = moveEntry(reconcileLayout(emptyLayout(), ["a", "b"], 8), "app:a", {
      col: 7,
      row: 0,
    });
    const fitted = fitEntries(saved.entries, 2);
    expect(new Set(fitted.map((entry) => `${entry.cell.col}:${entry.cell.row}`)).size).toBe(2);
    expect(saved.entries[0]?.cell.col).toBe(7);
    expect(
      restoreLayout({
        entries: [{ id: "bad", kind: "app", appId: "a", cell: { col: -1, row: 0 } }],
      }).entries,
    ).toEqual([]);
  });
});

describe("resolution-specific desktop grids", () => {
  it("keeps grid metrics through edits while fitting the viewport independently", () => {
    for (const { grid } of gridPresets) {
      const layout = restoreLayout({ version: 1, entries: [], grid });
      const copy = cloneLayout(layout);
      expect(copy.grid).toEqual(grid);
      expect(copy.grid).not.toBe(layout.grid);
      expect(gridColumns(48 + grid.cellWidth * 6, copy.grid)).toBe(6);
      expect(gridColumns(48 + grid.cellWidth * 6 - 1, copy.grid)).toBe(5);
      expect(gridColumns(0, copy.grid)).toBe(1);
    }
  });
  it("rejects out-of-range, fractional and overlapping sizes without dropping shortcuts", () => {
    const original = reconcileLayout(emptyLayout(), ["mail"], 4);
    for (const grid of [
      { iconSize: 32, cellWidth: 70, cellHeight: 80 },
      { iconSize: 88, cellWidth: 108, cellHeight: 133 },
      { iconSize: 88, cellWidth: 107, cellHeight: 134 },
      { iconSize: 89, cellWidth: 160, cellHeight: 176 },
      { iconSize: 34, cellWidth: 120.5, cellHeight: 140 },
      { iconSize: 34, cellWidth: Infinity, cellHeight: 140 },
      { iconSize: "40" },
      null,
    ]) {
      expect(restoreLayout({ ...original, grid })).toEqual(original);
    }
    for (const iconSize of [32, 88]) {
      const grid = { iconSize, ...gridMinimum(iconSize) };
      expect(restoreGrid(grid)).toEqual(grid);
    }
  });
  it("inherits folders from another screen layout without inheriting its icon size", () => {
    const pins = ["a", "b"];
    const original = reconcileLayout(emptyLayout(), pins, 8);
    const grouped = groupEntries(original, "app:a", "app:b");
    const wide = { ...grouped, grid: { iconSize: 72, cellWidth: 120, cellHeight: 128 } };
    const screens = new Map([["1920x1080", wide]]);
    expect(forScreen(screens, "1920x1080", pins, 700)).toEqual(wide);
    expect(forScreen(screens, "1080x1920", pins, 700)).toEqual(grouped);
    screens.clear();
    expect(forScreen(screens, "1366x768", pins, 700)).toEqual(original);
    expect(wide.grid.iconSize).toBe(72);
  });
});
