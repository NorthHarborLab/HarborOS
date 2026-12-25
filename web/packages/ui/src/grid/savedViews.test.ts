import type { StorageService } from "@desktop/contracts";
import { bindDesktopFrameworkStorage } from "@desktop/sdk";
import { describe, expect, it, vi } from "vitest";
import type { VxeGridInstance } from "vxe-table";
import { ref } from "vue";
import {
  applyGridView,
  captureGridView,
  createGridView,
  loadGridViews,
  loadGridViewPreferences,
  parseGridViews,
  saveGridViews,
  textRecordGridViewAdapter,
  textRefGridViewAdapter,
} from "./savedViews";

describe("saved grid views", () => {
  it("restores only declared text filter fields", async () => {
    const filters = { status: "open", query: "before" };
    const recordAdapter = textRecordGridViewAdapter(filters);
    await recordAdapter.apply({ status: "closed", query: 12, denied: "secret" });
    expect(filters).toEqual({ status: "closed", query: "" });
    expect(filters).not.toHaveProperty("denied");

    const search = ref("before");
    const refAdapter = textRefGridViewAdapter(search);
    await refAdapter.apply("after");
    expect(search.value).toBe("after");
    await refAdapter.apply({ unsafe: true });
    expect(search.value).toBe("");
  });

  it("sanitizes persisted views and rejects unsupported values", () => {
    expect(
      parseGridViews({
        version: 1,
        views: [
          {
            id: "view-1",
            name: "  Operations   view ",
            updatedAt: "invalid",
            state: {
              columns: {
                fixedData: { action: "right", unsafe: "middle" },
                resizableData: { name: 240, unsafe: -2 },
                visibleData: { name: true, unsafe: "true" },
              },
              density: "huge",
              pageSize: 10_000,
              sorting: [
                { field: "name", order: "asc" },
                { field: "unsafe", order: "sideways" },
              ],
            },
          },
        ],
      }),
    ).toEqual([
      expect.objectContaining({
        id: "view-1",
        name: "Operations view",
        state: {
          columns: {
            fixedData: { action: "right" },
            resizableData: { name: 240 },
            sortData: [],
            visibleData: { name: true },
          },
          density: "standard",
          border: true,
          pageSize: undefined,
          sorting: [{ field: "name", order: "asc" }],
          stripe: true,
        },
      }),
    ]);
    expect(parseGridViews({ version: 2, views: [] })).toEqual([]);
  });

  it("captures and applies columns, sorting, density, page size and filters", async () => {
    const columns = [
      { field: "name", getKey: () => "name" },
      { field: "status", getKey: () => "status", visible: false },
    ];
    const grid = {
      clearSort: vi.fn(),
      // VXE omits custom-hidden columns from getColumns(), but keeps them in fullColumn.
      getColumns: vi.fn(() => [columns[0]]),
      getTableColumn: vi.fn(() => ({
        collectColumn: columns,
        fullColumn: columns,
        tableColumn: [columns[0]],
        visibleColumn: [columns[0]],
      })),
      getCustomStoreData: vi.fn(() => ({ visibleData: { status: false } })),
      getPageSize: vi.fn(() => 50),
      getSortColumns: vi.fn(() => [{ field: "name", order: "desc" }]),
      hideColumn: vi.fn(),
      reloadColumn: vi.fn(),
      setColumnFixed: vi.fn(),
      setColumnWidth: vi.fn(),
      setPageSize: vi.fn(),
      showColumn: vi.fn(),
      sort: vi.fn(),
    } as unknown as VxeGridInstance<{ name: string; status: string }>;
    const apply = vi.fn();
    const state = captureGridView(
      grid,
      { border: false, cellConfig: { height: 30 }, stripe: false },
      {
        apply,
        capture: () => ({ keyword: "open" }),
      },
    );
    expect(state).toMatchObject({
      border: false,
      density: "compact",
      filters: { keyword: "open" },
      pageSize: 50,
      sorting: [{ field: "name", order: "desc" }],
      stripe: false,
    });
    state.columns.visibleData = { ...state.columns.visibleData, deniedAfterSave: true };
    state.columns.fixedData = { ...state.columns.fixedData, deniedAfterSave: "left" };
    state.columns.resizableData = { ...state.columns.resizableData, deniedAfterSave: 999 };
    state.columns.sortData = [{ k: "deniedAfterSave" }, ...(state.columns.sortData ?? [])];
    state.sorting.push({ field: "deniedAfterSave", order: "asc" });
    await expect(applyGridView(grid, state, { apply, capture: vi.fn() })).resolves.toEqual({
      border: false,
      cellConfig: { height: 30, padding: false },
      stripe: false,
    });
    expect(grid.hideColumn).toHaveBeenCalledWith(columns[1]);
    expect(grid.reloadColumn).toHaveBeenCalledWith(columns);
    expect(grid.getColumns()).toEqual([columns[0]]);
    expect(grid.setPageSize).toHaveBeenCalledWith(50);
    expect(grid.sort).toHaveBeenCalledWith([{ field: "name", order: "desc" }]);
    expect(
      vi.mocked(grid.showColumn).mock.calls.every(([column]) => columns.includes(column as never)),
    ).toBe(true);
    expect(
      vi
        .mocked(grid.setColumnFixed)
        .mock.calls.every(([column]) => columns.includes(column as never)),
    ).toBe(true);
    expect(apply).toHaveBeenCalledWith({ keyword: "open" });
  });

  it("preserves hidden columns and grouped hierarchy while applying saved order", async () => {
    const name = { field: "name", getKey: () => "name", visible: true };
    const description = { field: "description", getKey: () => "description", visible: false };
    const group = {
      field: "",
      getKey: () => "details-group",
      children: [name, description],
    };
    const grid = {
      clearSort: vi.fn(),
      getTableColumn: vi.fn(() => ({
        collectColumn: [group],
        fullColumn: [name, description],
        tableColumn: [name],
        visibleColumn: [name],
      })),
      hideColumn: vi.fn(),
      reloadColumn: vi.fn(),
      setColumnFixed: vi.fn(),
      setColumnWidth: vi.fn(),
      setPageSize: vi.fn(),
      showColumn: vi.fn(),
      sort: vi.fn(),
    } as unknown as VxeGridInstance<{ description: string; name: string }>;

    await applyGridView(grid, {
      border: true,
      columns: {
        sortData: [{ k: "details-group", c: [{ k: "description" }, { k: "name" }] }],
        visibleData: { description: false, name: true },
      },
      density: "standard",
      sorting: [],
      stripe: true,
    });

    expect(group.children).toEqual([description, name]);
    expect(grid.reloadColumn).toHaveBeenCalledWith([group]);
    expect(grid.hideColumn).toHaveBeenCalledWith(description);
  });

  it("does not reveal columns configured hidden by the current authorization view", async () => {
    const protectedColumn = {
      defaultVisible: false,
      field: "secret",
      getKey: () => "secret",
      visible: false,
    };
    const grid = {
      clearSort: vi.fn(),
      getTableColumn: vi.fn(() => ({
        collectColumn: [protectedColumn],
        fullColumn: [protectedColumn],
        tableColumn: [],
        visibleColumn: [],
      })),
      hideColumn: vi.fn(),
      reloadColumn: vi.fn(),
      setColumnFixed: vi.fn(),
      setColumnWidth: vi.fn(),
      setPageSize: vi.fn(),
      showColumn: vi.fn(),
      sort: vi.fn(),
    } as unknown as VxeGridInstance<{ secret: string }>;

    await applyGridView(grid, {
      border: true,
      columns: { visibleData: { secret: true } },
      density: "standard",
      sorting: [],
      stripe: true,
    });

    expect(grid.hideColumn).toHaveBeenCalledWith(protectedColumn);
    expect(grid.showColumn).not.toHaveBeenCalledWith(protectedColumn);
  });

  it("uses framework storage scoped by the grid identity", async () => {
    const view = createGridView("My view", {
      border: true,
      columns: {},
      density: "standard",
      sorting: [],
      stripe: true,
    });
    const storage = {
      get: vi.fn().mockResolvedValue({ value: { version: 1, views: [view] } }),
      set: vi.fn(),
      remove: vi.fn(),
      list: vi.fn(),
      batch: vi.fn(),
      clear: vi.fn(),
      status: vi.fn(),
    } as unknown as StorageService;
    const release = bindDesktopFrameworkStorage(storage);
    try {
      await expect(loadGridViews("configuration-grid")).resolves.toEqual([
        expect.objectContaining({ id: view.id, name: "My view" }),
      ]);
      await saveGridViews("configuration-grid", [view]);
      expect(storage.get).toHaveBeenCalledWith("framework:grid-views:v1:configuration-grid");
      expect(storage.set).toHaveBeenCalledWith(
        "framework:grid-views:v1:configuration-grid",
        { version: 1, views: [view] },
        { ttlMs: null },
      );
      vi.mocked(storage.get).mockResolvedValue({
        value: { version: 1, views: [view], activeViewId: view.id },
      } as never);
      await expect(loadGridViewPreferences("configuration-grid")).resolves.toMatchObject({
        activeViewId: view.id,
      });
      await saveGridViews("configuration-grid", [view], view.id);
      expect(storage.set).toHaveBeenLastCalledWith(
        "framework:grid-views:v1:configuration-grid",
        { version: 1, views: [view], activeViewId: view.id },
        { ttlMs: null },
      );
    } finally {
      release();
    }
  });
});
