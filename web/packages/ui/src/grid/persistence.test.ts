import type { StorageService } from "@desktop/contracts";
import { bindDesktopFrameworkStorage } from "@desktop/sdk";
import { describe, expect, it, vi } from "vitest";
import {
  gridPersistenceScope,
  loadGridPresentation,
  persistentGridId,
  persistentGridOptions,
  stableGridColumns,
} from "./persistence";

function frameworkStorage(value: unknown = null) {
  const get = vi.fn().mockResolvedValue(value);
  const set = vi.fn().mockResolvedValue({ revision: 1 });
  const remove = vi.fn().mockResolvedValue(true);
  const storage = {
    get,
    set,
    remove,
    list: vi.fn(),
    batch: vi.fn(),
    clear: vi.fn(),
    status: vi.fn(),
  } as StorageService;
  return { get, set, remove, storage };
}

describe("grid persistence", () => {
  it("assigns stable keys to slot-only columns so views can retain their settings", () => {
    const columns = [
      { title: "名称", field: "name" },
      { title: "操作", slots: { default: "actions" } },
    ];
    const first = stableGridColumns(columns)!;
    const next = stableGridColumns(columns)!;
    expect(first[1]?.field).toMatch(/^__desktop_column_/);
    expect(next[1]?.field).toBe(first[1]?.field);
    expect(columns[1]?.field).toBeUndefined();
    expect(stableGridColumns(first)).toBe(first);
  });
  it("keeps package preferences stable across package versions", () => {
    expect(
      gridPersistenceScope({
        pathname: "/packages/secret-management/1.0.0/index.html",
        port: "8445",
      }),
    ).toBe("secret-management");
    expect(
      gridPersistenceScope({
        pathname: "/packages/secret-management/1.1.0/index.html",
        port: "8445",
      }),
    ).toBe("secret-management");
  });

  it("uses a stable development port scope outside packaged routes", () => {
    expect(gridPersistenceScope({ pathname: "/", port: "5687" })).toBe("port-5687");
  });

  it("enables visibility, width, order and fixed-column storage without overriding callers", () => {
    expect(persistentGridOptions({}, "generated-grid")).toEqual({
      id: "generated-grid",
      customConfig: {
        allowFixed: true,
        allowResizable: true,
        allowSort: true,
        allowVisible: true,
        immediate: false,
        mode: "modal",
        showFooter: true,
        showSortDragButton: true,
        showSortMoveButton: true,
        showSortPutButton: true,
        storage: { fixed: true, resizable: true, sort: true, visible: true },
      },
    });
    expect(
      persistentGridOptions(
        { customConfig: { storage: false }, id: "explicit-grid" },
        "generated-grid",
      ),
    ).toMatchObject({ id: "explicit-grid", customConfig: { storage: false } });
  });

  it("builds stable module-scoped ids from explicit keys or column signatures", () => {
    const location = {
      pathname: "/packages/secret-management/1.0.0/index.html",
      port: "8445",
    };
    expect(persistentGridId({}, "parameter-list", location)).toBe(
      persistentGridId({}, "parameter-list", location),
    );
    expect(
      persistentGridId({ columns: [{ field: "name", title: "名称" }] }, undefined, location),
    ).not.toBe(
      persistentGridId({ columns: [{ field: "code", title: "代码" }] }, undefined, location),
    );
  });

  it("stores and restores settings through the framework module storage", async () => {
    const saved = {
      value: {
        version: 1,
        border: false,
        density: "compact",
        stripe: false,
        data: {
          fixedData: { action: "right", invalid: "center" },
          resizableData: { name: 240, invalid: -1 },
          sortData: [{ k: "name" }],
          visibleData: { description: false, invalid: "no" },
        },
      },
      revision: 2,
      expiresAt: null,
    };
    const { get, remove, set, storage } = frameworkStorage(saved);
    const release = bindDesktopFrameworkStorage(storage);
    try {
      const result = persistentGridOptions({}, "role-grid");
      const restore = result.customConfig?.restoreStore;
      const update = result.customConfig?.updateStore;
      expect(restore).toBeTypeOf("function");
      expect(update).toBeTypeOf("function");

      await expect(
        restore?.({ $table: {} as never, id: "role-grid", type: "restore", storeData: {} }),
      ).resolves.toEqual({
        fixedData: { action: "right" },
        resizableData: { name: 240 },
        sortData: [{ k: "name" }],
        visibleData: { description: false },
      });
      expect(get).toHaveBeenCalledWith("framework:grid-settings:v1:role-grid");
      await expect(loadGridPresentation("role-grid")).resolves.toEqual({
        border: false,
        density: "compact",
        stripe: false,
      });

      await update?.({
        $table: {} as never,
        id: "role-grid",
        type: "confirm",
        storeData: { visibleData: { description: false } },
      });
      expect(set).toHaveBeenCalledWith(
        "framework:grid-settings:v1:role-grid",
        {
          version: 1,
          border: false,
          density: "compact",
          stripe: false,
          data: {
            fixedData: {},
            resizableData: {},
            sortData: [],
            visibleData: { description: false },
          },
        },
        { ttlMs: null },
      );

      await update?.({ $table: {} as never, id: "role-grid", type: "reset", storeData: {} });
      expect(remove).toHaveBeenCalledWith("framework:grid-settings:v1:role-grid");
    } finally {
      release();
    }
  });

  it("keeps explicit persistence opt-out under framework control", () => {
    const { storage } = frameworkStorage();
    const release = bindDesktopFrameworkStorage(storage);
    try {
      const result = persistentGridOptions(
        { customConfig: { storage: false }, id: "explicit-grid" },
        "generated-grid",
      );
      expect(result.customConfig?.storage).toBe(false);
      expect(result.customConfig?.restoreStore).toBeUndefined();
      expect(result.customConfig?.updateStore).toBeUndefined();
    } finally {
      release();
    }
  });
});
