import type { VxeGridInstance } from "vxe-table";
import { describe, expect, it, vi } from "vitest";
import { activeFilterItems } from "./activeFilters";
import { DesktopVxeGridApi } from "./api";
import type { VxeGridQueryResult } from "./types";

interface Row {
  id: string;
  name: string;
}

type Query = (input: object) => Promise<VxeGridQueryResult<Row>>;

function queryOf(grid: DesktopVxeGridApi<Row>): Query {
  return grid.state.gridOptions.proxyConfig?.ajax?.query as unknown as Query;
}

function api() {
  return new DesktopVxeGridApi<Row>({
    gridOptions: {
      columns: [
        { field: "name", title: "名称" },
        { field: "id", slots: { default: "actions" }, title: "操作" },
      ],
      height: "100%",
      pagerConfig: { enabled: true, pageSize: 20 },
    },
  });
}

describe("DesktopVxeGridApi", () => {
  it("serializes a foreground reload after silent polling and keeps proxy settings", async () => {
    let resolve!: (value: VxeGridQueryResult<Row>) => void;
    const source = vi
      .fn()
      .mockImplementationOnce(
        () =>
          new Promise<VxeGridQueryResult<Row>>((done) => {
            resolve = done;
          }),
      )
      .mockResolvedValue({ page: { total: 1 }, result: [{ id: "1", name: "fresh" }] });
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: { proxyConfig: { showLoading: true, ajax: { query: source } } },
    });
    const requests: { code: string; params: Record<string, unknown> }[] = [];
    const commitProxy = vi.fn(async (code: string, params: Record<string, unknown>) => {
      requests.push({ code, params });
      await queryOf(grid)({});
    });
    grid.mount({ commitProxy } as unknown as VxeGridInstance<Row>);
    const polling = grid.query({}, { silent: true });
    await vi.waitFor(() => expect(source).toHaveBeenCalledTimes(1));
    expect(grid.silentQuery.value).toBe(true);
    expect(grid.state.gridOptions.proxyConfig?.showLoading).toBe(true);
    const foreground = grid.reload({ query: "new filter" });
    await grid.query({}, { silent: true });
    expect(source).toHaveBeenCalledTimes(1);
    resolve({ page: { total: 1 }, result: [{ id: "1", name: "polled" }] });
    await polling;
    await foreground;
    expect(requests).toEqual([
      { code: "query", params: {} },
      { code: "reload", params: { query: "new filter" } },
    ]);
    expect(grid.silentQuery.value).toBe(false);
  });

  it("retains the last page after a failed background request and restores the loading policy", async () => {
    let resolveOlder!: (value: VxeGridQueryResult<Row>) => void;
    const older = new Promise<VxeGridQueryResult<Row>>((done) => {
      resolveOlder = done;
    });
    const accepted = { page: { total: 1 }, result: [{ id: "1", name: "retained" }] };
    const source = vi
      .fn()
      .mockResolvedValueOnce(accepted)
      .mockReturnValueOnce(older)
      .mockRejectedValue(new Error("offline"));
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: { proxyConfig: { ajax: { query: source } } },
    });
    const commitProxy = vi.fn(async () => {
      try {
        await queryOf(grid)({});
      } catch {
        return;
      }
    });
    grid.mount({ commitProxy } as unknown as VxeGridInstance<Row>);
    await grid.query();
    const outdated = queryOf(grid)({});
    await expect(grid.query({}, { silent: true })).resolves.toBeUndefined();
    // Polls skip an already busy query. Force a genuine subsequent background failure.
    resolveOlder(accepted);
    await outdated;
    await expect(grid.query({}, { silent: true })).rejects.toThrow("表格加载失败");
    expect(grid.silentQuery.value).toBe(false);
    expect(grid.queryBusy.value).toBe(false);
  });

  it("skips polling while editing and does not query an unmounted grid", async () => {
    const source = vi.fn().mockResolvedValue({ page: { total: 0 }, result: [] });
    const grid = new DesktopVxeGridApi<Row>({
      dataRefreshBlocked: () => true,
      gridOptions: { proxyConfig: { ajax: { query: source } } },
    });
    const commitProxy = vi.fn(async () => {
      await queryOf(grid)({});
    });
    grid.mount({ commitProxy } as unknown as VxeGridInstance<Row>);
    await grid.query({}, { silent: true });
    expect(commitProxy).not.toHaveBeenCalled();
    grid.setProps({ dataRefreshBlocked: () => false });
    const polling = grid.query({}, { silent: true });
    grid.unmount();
    await polling;
    expect(commitProxy).not.toHaveBeenCalled();
    expect(grid.silentQuery.value).toBe(false);
  });

  it("marks external changes without querying and keeps later events pending during a query", async () => {
    let resolve!: (value: VxeGridQueryResult<Row>) => void;
    const source = vi.fn(
      () =>
        new Promise<VxeGridQueryResult<Row>>((done) => {
          resolve = done;
        }),
    );
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: { proxyConfig: { ajax: { query: source } } },
    });
    grid.invalidate();
    expect(grid.dataPending.value).toBe(true);
    expect(source).not.toHaveBeenCalled();
    const request = queryOf(grid)({});
    grid.invalidate();
    resolve({ result: [{ id: "1", name: "value" }], page: { total: 1 } });
    await request;
    expect(grid.dataPending.value).toBe(true);
    expect(grid.loadedRevision.value).toBe(1);
  });
  it("does not acknowledge updates when the user query fails", async () => {
    const source = vi
      .fn()
      .mockRejectedValueOnce(new Error("offline"))
      .mockResolvedValueOnce({ result: [], page: { total: 0 } });
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: { proxyConfig: { ajax: { query: source } } },
    });
    grid.invalidate();
    await expect(queryOf(grid)({})).rejects.toThrow("offline");
    expect(grid.dataPending.value).toBe(true);
    await queryOf(grid)({});
    expect(grid.dataPending.value).toBe(false);
  });
  it("preserves the page and restores only selected stable row identities", async () => {
    const rows = [
      { id: "1", name: "changed" },
      { id: "3", name: "new" },
    ];
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: {
        rowConfig: { keyField: "id" },
        proxyConfig: { ajax: { query: async () => ({ result: rows, page: { total: 30 } }) } },
      },
    });
    const setCheckboxRow = vi.fn().mockResolvedValue(undefined);
    const setRadioRow = vi.fn().mockResolvedValue(undefined);
    const pager = { currentPage: 2, pageSize: 20, total: 30 };
    const instance = {
      commitProxy: vi.fn(async () => {
        await queryOf(grid)({});
      }),
      getProxyInfo: () => ({ pager }),
      getCheckboxRecords: () => [
        { id: "1", name: "old" },
        { id: "2", name: "deleted" },
      ],
      getRadioRecord: () => ({ id: "2", name: "deleted" }),
      getCurrentRecord: () => null,
      clearCheckboxRow: vi.fn(),
      clearRadioRow: vi.fn(),
      clearCurrentRow: vi.fn(),
      setCheckboxRow,
      setRadioRow,
      setCurrentRow: vi.fn(),
    };
    grid.mount(instance as unknown as VxeGridInstance<Row>);
    grid.invalidate();
    await grid.refreshPending();
    expect(instance.commitProxy).toHaveBeenCalledWith("query", {});
    expect(pager.currentPage).toBe(2);
    expect(setCheckboxRow).toHaveBeenCalledWith([rows[0]], true);
    expect(setRadioRow).not.toHaveBeenCalled();
    expect(grid.dataPending.value).toBe(false);
  });
  it("moves an empty deleted last page to the last valid page", async () => {
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: {
        proxyConfig: { ajax: { query: async () => ({ result: [], page: { total: 21 } }) } },
      },
    });
    const pager = { currentPage: 3, pageSize: 20, total: 40 };
    const instance = {
      commitProxy: vi.fn(async () => {
        await queryOf(grid)({});
      }),
      getProxyInfo: () => ({ pager }),
      clearCheckboxRow: vi.fn(),
      clearRadioRow: vi.fn(),
      clearCurrentRow: vi.fn(),
    };
    grid.mount(instance as unknown as VxeGridInstance<Row>);
    grid.invalidate();
    await grid.refreshPending();
    expect(pager.currentPage).toBe(2);
    expect(instance.commitProxy).toHaveBeenCalledTimes(2);
  });
  it("summarizes submitted criteria, not unsubmitted input, and clears before reload", async () => {
    let search = "applied";
    const requested: string[] = [];
    const grid = new DesktopVxeGridApi<Row>({
      activeFilters: () =>
        activeFilterItems([
          {
            key: "search",
            label: "搜索",
            value: search,
            clear: () => {
              search = "";
            },
          },
        ]),
      gridOptions: {
        proxyConfig: {
          ajax: {
            query: async () => {
              requested.push(search);
              return { page: { total: 0 }, result: [] };
            },
          },
        },
      },
    });
    await queryOf(grid)({});
    search = "draft";
    expect(grid.appliedFilters.value[0]?.value).toBe("applied");
    grid.appliedFilters.value[0]?.clear();
    await queryOf(grid)({});
    expect(requested).toEqual(["applied", ""]);
    expect(grid.appliedFilters.value).toEqual([]);
  });

  it("requires mounting before the first query", async () => {
    const grid = api();
    await expect(grid.reload()).rejects.toThrow("onMounted");
  });

  it("delegates query and reload without maintaining duplicate row state", async () => {
    const commitProxy = vi.fn().mockResolvedValue(undefined);
    const grid = api();
    grid.mount({ commitProxy } as unknown as VxeGridInstance<Row>);

    await grid.query({ query: "alice" });
    await grid.reload({ status: "enabled" });

    expect(commitProxy).toHaveBeenNthCalledWith(1, "query", { query: "alice" });
    expect(commitProxy).toHaveBeenNthCalledWith(2, "reload", { status: "enabled" });
    expect(grid.isMounted).toBe(true);
  });

  it("updates grid options and safely detaches the mounted instance", async () => {
    const grid = api();
    const commitProxy = vi.fn().mockResolvedValue(undefined);
    grid.mount({ commitProxy } as unknown as VxeGridInstance<Row>);
    grid.setGridOptions({ loading: true });
    expect(grid.state.gridOptions.loading).toBe(true);
    expect(grid.state.gridOptions.columns).toHaveLength(2);

    grid.unmount();
    expect(grid.isMounted).toBe(false);
    await expect(grid.query()).rejects.toThrow("尚未挂载");
    expect(commitProxy).not.toHaveBeenCalled();
  });

  it("keeps a late proxy response from replacing the latest page", async () => {
    let resolveFirst!: (value: VxeGridQueryResult<Row>) => void;
    let resolveSecond!: (value: VxeGridQueryResult<Row>) => void;
    const first = new Promise<VxeGridQueryResult<Row>>((resolve) => (resolveFirst = resolve));
    const second = new Promise<VxeGridQueryResult<Row>>((resolve) => (resolveSecond = resolve));
    const source = vi.fn().mockReturnValueOnce(first).mockReturnValueOnce(second);
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: { proxyConfig: { ajax: { query: source } } },
    });
    const query = queryOf(grid);
    const older = query({ page: 1 });
    const newer = query({ page: 2 });
    const current = { page: { total: 1 }, result: [{ id: "2", name: "new" }] };
    resolveSecond(current);
    await expect(newer).resolves.toEqual(current);
    resolveFirst({ page: { total: 1 }, result: [{ id: "1", name: "old" }] });
    await expect(older).resolves.toEqual(current);
    expect(grid.state.gridOptions.proxyConfig).toMatchObject({
      autoLoad: false,
      response: { result: "result", total: "page.total" },
    });
  });

  it("drops accepted row references when unmounted while a query is pending", async () => {
    let resolvePending!: (value: VxeGridQueryResult<Row>) => void;
    const pending = new Promise<VxeGridQueryResult<Row>>((resolve) => (resolvePending = resolve));
    const source = vi
      .fn()
      .mockResolvedValueOnce({ page: { total: 1 }, result: [{ id: "1", name: "held" }] })
      .mockReturnValueOnce(pending);
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: { proxyConfig: { ajax: { query: source } } },
    });
    const query = queryOf(grid);
    await query({ page: 1 });
    const result = query({ page: 2 });
    grid.unmount();
    resolvePending({ page: { total: 1 }, result: [{ id: "2", name: "late" }] });
    await expect(result).resolves.toEqual({ page: { total: 0 }, result: [] });
  });

  it("clears accepted rows when the latest query fails", async () => {
    let resolveOlder!: (value: VxeGridQueryResult<Row>) => void;
    const olderSource = new Promise<VxeGridQueryResult<Row>>((resolve) => (resolveOlder = resolve));
    const source = vi
      .fn()
      .mockResolvedValueOnce({ page: { total: 1 }, result: [{ id: "1", name: "held" }] })
      .mockReturnValueOnce(olderSource)
      .mockRejectedValueOnce(new Error("request failed"));
    const grid = new DesktopVxeGridApi<Row>({
      gridOptions: { proxyConfig: { ajax: { query: source } } },
    });
    const query = queryOf(grid);
    await query({ page: 0 });
    const older = query({ page: 1 });
    await expect(query({ page: 2 })).rejects.toThrow("request failed");
    resolveOlder({ page: { total: 1 }, result: [{ id: "2", name: "old" }] });
    await expect(older).resolves.toEqual({ page: { total: 0 }, result: [] });
  });
});
