import { describe, expect, it } from "vitest";
import {
  collectAppIdsIntoFolder,
  createEmptyFolder,
  extractAppFromFolder,
  groupEntriesIntoFolder,
  moveEntry,
  purgeAppFromLayout,
  reconcileLayout,
  restoreLayout,
} from "./layout";
import { matchFileHandlers } from "./fileHandlers";

describe("desktop layout & widget lifecycle", () => {
  it("reconciles pinned apps, moves cells, groups into folders, and extracts cleanly", () => {
    const initial = reconcileLayout(
      { version: 1, entries: [] },
      ["harbor-file", "harbor-terminal", "calculator"],
      new Set(["harbor-file", "harbor-terminal", "calculator"]),
      12,
    );
    expect(initial.entries).toHaveLength(3);

    const moved = moveEntry(initial, "app:calculator", { col: 5, row: 2 });
    expect(moved.entries.find((e) => e.id === "app:calculator")?.cell).toEqual({ col: 5, row: 2 });

    const grouped = groupEntriesIntoFolder(moved, "app:harbor-terminal", "app:harbor-file", "Tools");
    const folder = grouped.entries.find((e) => e.kind === "folder");
    expect(folder).toBeDefined();
    expect(folder?.kind === "folder" ? folder.appIds : []).toEqual(["harbor-file", "harbor-terminal"]);

    const extracted = extractAppFromFolder(grouped, folder!.id, "harbor-terminal", 12);
    expect(extracted.entries.some((e) => e.id === "app:harbor-terminal")).toBe(true);

    const empty = createEmptyFolder(extracted, 12, "Empty");
    expect(empty.entries.some((e) => e.kind === "folder" && e.name === "Empty")).toBe(true);

    const collected = collectAppIdsIntoFolder(initial, ["harbor-file", "calculator"], 12, "Collected");
    expect(collected.entries.some((e) => e.kind === "folder" && e.appIds.length === 2)).toBe(true);
  });

  it("purges uninstalled .hpkg shortcuts and placed desktop widgets", () => {
    const restored = restoreLayout({
      version: 1,
      entries: [
        { id: "app:harbor-devkit", kind: "app", appId: "harbor-devkit", cell: { col: 0, row: 0 } },
        { id: "app:calculator", kind: "app", appId: "calculator", cell: { col: 0, row: 1 } },
      ],
      widgets: [
        { appId: "harbor-devkit", id: "devkit-snippets", col: 4, row: 0, columns: 2, rows: 2 },
        { appId: "harbor-resources", id: "system-vitals", col: 6, row: 0, columns: 2, rows: 2 },
      ],
    });
    const purged = purgeAppFromLayout(restored, "harbor-devkit");
    expect(purged.entries.map((e) => e.id)).toEqual(["app:calculator"]);
    expect(purged.widgets?.map((w) => w.appId)).toEqual(["harbor-resources"]);
  });

  it("matches registered file extension and directory handlers accurately", () => {
    const catalog = [
      {
        id: "harbor-terminal",
        name: "Harbor Terminal",
        icon: "lucide:terminal",
        fileHandlers: [
          { id: "open-terminal-here", name: "Open Terminal Here", supportsDirectories: true },
        ],
      },
      {
        id: "harbor-devkit",
        name: "Harbor DevKit",
        icon: "lucide:blocks",
        fileHandlers: [
          { id: "open-in-devkit", name: "Open in DevKit", extensions: [".md", ".json"] },
        ],
      },
      {
        id: "app-store",
        name: "Harbor Store",
        icon: "lucide:package-plus",
        fileHandlers: [
          { id: "sideload-hpkg", name: "Install .hpkg", extensions: [".hpkg"] },
        ],
      },
    ];

    expect(matchFileHandlers(catalog, "/workspace/demo", true).map((m) => m.appId)).toEqual(["harbor-terminal"]);
    expect(matchFileHandlers(catalog, "/workspace/config.JSON", false).map((m) => m.appId)).toEqual(["harbor-devkit"]);
    expect(matchFileHandlers(catalog, "/workspace/app.hpkg", false).map((m) => m.appId)).toEqual(["app-store"]);
    expect(matchFileHandlers(catalog, "/workspace/photo.png", false)).toEqual([]);
  });
});
