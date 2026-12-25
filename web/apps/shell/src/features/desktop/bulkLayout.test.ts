import { describe, expect, it } from "vitest";
import { collectEntries, deleteEntries, moveEntries } from "./bulkLayout";
import { useDesktopEdits } from "./useDesktopEdits";
import type { DesktopLayout } from "./layout";
function layout(): DesktopLayout {
  return {
    version: 1,
    names: { a: "我的应用" },
    entries: ["a", "b", "c"].map((appId, col) => ({
      id: appId,
      appId,
      kind: "app",
      cell: { col, row: 0 },
    })),
  };
}
describe("bulk desktop edits", () => {
  it("moves selected icons together, clamps edges and displaces collisions without duplicates", () => {
    const original = layout();
    const result = moveEntries(original, ["a", "b"], "a", { col: 3, row: 2 }, 4);
    expect(result.entries.map((entry) => entry.cell)).toEqual([
      { col: 2, row: 2 },
      { col: 3, row: 2 },
      { col: 2, row: 0 },
    ]);
    const collided = moveEntries(original, ["a", "b"], "a", { col: 1, row: 0 }, 4);
    expect(collided.entries.map((entry) => entry.cell)).toEqual([
      { col: 1, row: 0 },
      { col: 2, row: 0 },
      { col: 0, row: 0 },
    ]);
    expect(original.entries[0]?.cell).toEqual({ col: 0, row: 0 });
  });
  it("collects applications into a new or existing folder and rejects nested folders", () => {
    const grouped = collectEntries(layout(), ["a", "b"], "c");
    expect(grouped.entries).toHaveLength(1);
    expect(grouped.entries[0]).toMatchObject({ kind: "folder", appIds: ["c", "a", "b"] });
    expect(grouped.names).toEqual({ a: "我的应用" });
    const folderId = grouped.entries[0]!.id;
    expect(collectEntries(grouped, [folderId])).toBe(grouped);
    const withFolder: DesktopLayout = {
      ...layout(),
      entries: [
        ...layout().entries,
        { id: "folder", kind: "folder", name: "工具", appIds: ["d"], cell: { col: 4, row: 0 } },
      ],
    };
    expect(
      collectEntries(withFolder, ["a", "b"], "folder").entries.find(
        (entry) => entry.id === "folder",
      ),
    ).toMatchObject({ appIds: ["d", "a", "b"] });
  });
  it("deleting a folder releases its children while deleting apps only unpins selected shortcuts", () => {
    const original = collectEntries(layout(), ["a", "b"]);
    const folder = original.entries.find((entry) => entry.kind === "folder")!;
    const result = deleteEntries(original, [folder.id, "c"], 4);
    expect(result.unpinIds).toEqual(["c"]);
    expect(result.layout.entries.map((entry) => entry.kind === "app" && entry.appId)).toEqual([
      "a",
      "b",
    ]);
    expect(result.layout.names).toEqual(original.names);
  });
  it("undo restores layout and pins atomically, redo replays, a new edit discards the redo branch", () => {
    let state = { layout: layout(), pins: ["a", "b", "c"] };
    const history = useDesktopEdits({
      read: () => state,
      write: (value) => {
        state = value;
      },
    });
    history.record();
    state = { layout: deleteEntries(state.layout, ["a"], 4).layout, pins: ["b", "c"] };
    history.undo();
    expect(state.pins).toEqual(["a", "b", "c"]);
    expect(state.layout.entries).toHaveLength(3);
    history.redo();
    expect(state.pins).toEqual(["b", "c"]);
    history.undo();
    history.record();
    expect(history.canRedo.value).toBe(false);
    history.clear();
    expect(history.canUndo.value).toBe(false);
  });
});
