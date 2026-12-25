import { describe, expect, it, vi } from "vitest";
import {
  captureGridExport,
  getGridExportFields,
  getGridExportSource,
  mapGridExportRows,
  retainGridExportFields,
} from "./gridExport";

describe("filtered grid export", () => {
  it("replays all pages with the submitted filters and order, preserving decimal strings", async () => {
    const params = {
      page: 3,
      pageSize: 2,
      search: "submitted",
      enabled: false,
      query: { filters: [{ field: "sort", value: 0 }], sort: [{ field: "id", direction: "desc" }] },
    };
    // Resource queries are nested objects too; only storage transports pagination inside query.
    const request = vi.fn(async (input: Record<string, unknown>) => ({
      total: 3,
      items:
        input.page === 1
          ? [{ id: "3", amount: "9007199254740993.123456" }, { id: "2" }]
          : [{ id: "1" }],
    }));
    const rows = [{ id: "old" }];
    captureGridExport("configuration.list", params, request)({ items: rows, total: 3 });
    params.search = "draft";
    params.query.filters[0]!.value = 42;
    const result = await getGridExportSource(rows)!(vi.fn());
    expect(result).toEqual([
      { id: "3", amount: "9007199254740993.123456" },
      { id: "2" },
      { id: "1" },
    ]);
    expect(request.mock.calls.map(([query]) => query.page)).toEqual([1, 2]);
    expect(request.mock.calls[1]?.[0]).toMatchObject({
      search: "submitted",
      enabled: false,
      query: { filters: [{ value: 0 }] },
    });
    expect(params.page).toBe(3);
  });

  it("retains nested storage scope and pagination", async () => {
    const request = vi
      .fn()
      .mockResolvedValueOnce({ items: [{ id: "a" }], total: 2 })
      .mockResolvedValueOnce({ items: [{ id: "b" }], total: 2 });
    const rows: object[] = [];
    captureGridExport(
      "storageAdmin.buckets",
      { query: { page: 4, pageSize: 1, search: "backup" } },
      request,
    )({ items: rows, total: 2 });
    await getGridExportSource(rows)!(vi.fn());
    expect(request.mock.calls[1]?.[0]).toEqual({
      query: { page: 2, pageSize: 1, search: "backup" },
    });
  });

  it("preserves offset/limit contracts and row adapters", async () => {
    const request = vi
      .fn()
      .mockResolvedValueOnce({ items: [{ id: "a" }], total: 2 })
      .mockResolvedValueOnce({ items: [{ id: "b" }], total: 2 });
    const rows = [{ id: "old" }];
    captureGridExport(
      "users.devices",
      { offset: 4, limit: 1, status: "failed" },
      request,
    )({ items: rows, total: 2 });
    const adapted = mapGridExportRows(rows, (row) => ({ ...row, key: row.id }));
    expect(await getGridExportSource(adapted)!(vi.fn())).toEqual([
      { id: "a", key: "a" },
      { id: "b", key: "b" },
    ]);
    expect(request.mock.calls[1]?.[0]).toEqual({ offset: 1, limit: 1, status: "failed" });
  });

  it("retains the authoritative export fields through row adapters", async () => {
    const rows = [{ id: "visible", secret: "hidden" }];
    const fields = vi.fn(async () => ["id"]);
    captureGridExport(
      "users.list",
      { page: 1, pageSize: 20 },
      vi.fn(),
      fields,
    )({
      items: rows,
      total: 1,
    });

    const adapted = mapGridExportRows(rows, (row) => ({ ...row, label: row.id }));

    await expect(getGridExportFields(adapted)!()).resolves.toEqual(["id"]);
    expect(fields).toHaveBeenCalledWith({ page: 1, pageSize: 20 });
  });

  it("retains field policy for non-paginated tree adapters without replaying a list", async () => {
    const rows = [{ resource: "identity.person" }];
    captureGridExport("foundationAdmin.listPermissions", {}, vi.fn(), async () => ["resource"])({
      items: rows,
    });
    const tree = retainGridExportFields(rows, [{ ...rows[0], children: [] }]);

    await expect(getGridExportFields(tree)!()).resolves.toEqual(["resource"]);
    expect(getGridExportSource(tree)).toBeUndefined();
  });

  it.each([
    [{ items: [], total: 2 }, "不完整"],
    [{ items: [{ id: "b" }], total: 3 }, "发生变化"],
    [{ items: [], total: "9007199254740993" }, "总数无效"],
    [{ invalid: true }, "格式无效"],
  ])(
    "rejects incomplete or inconsistent results without returning a partial file: %j",
    async (second, message) => {
      const request = vi
        .fn()
        .mockResolvedValueOnce({ items: [{ id: "a" }], total: 2 })
        .mockResolvedValueOnce(second);
      const rows: object[] = [];
      captureGridExport("users.list", { page: 1, pageSize: 1 }, request)({ items: rows, total: 2 });
      await expect(getGridExportSource(rows)!(vi.fn())).rejects.toThrow(message);
    },
  );

  it("propagates permission failures instead of exporting cached or partial rows", async () => {
    const denied = Object.assign(new Error("Forbidden"), { status: 403 });
    const request = vi
      .fn()
      .mockResolvedValueOnce({ items: [{ id: "a" }], total: 2 })
      .mockRejectedValueOnce(denied);
    const rows = [{ id: "cached" }];
    captureGridExport("users.list", { page: 1, pageSize: 1 }, request)({ items: rows, total: 2 });
    await expect(getGridExportSource(rows)!(vi.fn())).rejects.toBe(denied);
  });

  it("cancels if the grid changes while a request is in flight", async () => {
    let current = true;
    const request = vi.fn(async () => {
      current = false;
      return { items: [], total: 0 };
    });
    const rows: object[] = [];
    captureGridExport("users.list", { page: 1, pageSize: 20 }, request)({ items: rows, total: 0 });
    await expect(
      getGridExportSource(rows)!(() => {
        if (!current) throw new Error("cancelled");
      }),
    ).rejects.toThrow("cancelled");
  });

  it("never replays a write or bypasses the dedicated audit export", () => {
    for (const method of ["users.create", "audit.list"] as const) {
      const rows: object[] = [];
      captureGridExport(method, { page: 1 }, vi.fn())({ items: rows, total: 0 });
      expect(getGridExportSource(rows)).toBeUndefined();
    }
  });
});

it.each(["users.sessions", "users.devices"] as const)(
  "retains account scope on every %s export page",
  async (method) => {
    const rows = [{ id: "1" }];
    const request = vi.fn().mockResolvedValue({ items: rows, total: 1 });
    captureGridExport(
      method,
      { accountId: "42", page: 3, pageSize: 10 },
      request,
    )({ items: rows, total: 1 });
    await getGridExportSource(rows)!(vi.fn());
    expect(request).toHaveBeenCalledWith({ accountId: "42", page: 1, pageSize: 10 });
  },
);
