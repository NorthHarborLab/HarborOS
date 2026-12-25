import { describe, expect, it } from "vitest";
import {
  moveSettingsColumn,
  settingsColumnState,
  validSettingsDraft,
  type GridSettingsColumn,
} from "./settingsColumns";

function column(key: string, parentKey: string | null = null, group = false): GridSettingsColumn {
  return {
    key,
    parentKey,
    group,
    depth: parentKey ? 1 : 0,
    title: key,
    visible: true,
    locked: false,
    width: 160,
    minWidth: 40,
    fixed: "",
  };
}

describe("unified grid settings", () => {
  it("saves width, visibility, fixed position and nested order together", () => {
    const rows = [
      column("group", null, true),
      column("name", "group"),
      { ...column("secret", "group"), locked: true },
      { ...column("actions"), fixed: "right" as const },
    ];
    expect(settingsColumnState(rows)).toEqual({
      fixedData: { group: null, name: null, secret: null, actions: "right" },
      resizableData: { name: 160, secret: 160, actions: 160 },
      sortData: [{ k: "group", c: [{ k: "name" }, { k: "secret" }] }, { k: "actions" }],
      visibleData: { group: true, name: true, secret: false, actions: true },
    });
  });

  it("moves a column group with its children and keeps sibling boundaries", () => {
    const rows = [
      column("first"),
      column("group", null, true),
      column("name", "group"),
      column("email", "group"),
      column("last"),
    ];
    expect(moveSettingsColumn(rows, "group", -1).map((row) => row.key)).toEqual([
      "group",
      "name",
      "email",
      "first",
      "last",
    ]);
    expect(moveSettingsColumn(rows, "name", 1).map((row) => row.key)).toEqual([
      "first",
      "group",
      "email",
      "name",
      "last",
    ]);
    expect(moveSettingsColumn(rows, "name", -1)).toEqual(rows);
  });

  it("rejects an empty visible layout or invalid widths without exposing locked columns", () => {
    const allowed = column("name");
    const appearance = { border: true, stripe: true };
    expect(
      validSettingsDraft({
        ...appearance,
        columns: [{ ...allowed, width: 4000 }],
        density: "compact",
      }),
    ).toBe(true);
    expect(
      validSettingsDraft({
        ...appearance,
        columns: [{ ...allowed, visible: false }],
        density: "standard",
      }),
    ).toBe(false);
    expect(
      validSettingsDraft({
        ...appearance,
        columns: [{ ...allowed, locked: true }],
        density: "standard",
      }),
    ).toBe(false);
    expect(
      validSettingsDraft({
        ...appearance,
        columns: [{ ...allowed, width: 0 }],
        density: "standard",
      }),
    ).toBe(false);
  });
});
