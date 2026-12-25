import { desktopFrameworkDataLinks, getGridExportFields, getGridExportSource } from "@desktop/sdk";
import type { VxeGridInstance } from "vxe-table";
import { computed, nextTick, reactive, shallowRef, toRaw } from "vue";
import type { VxeGridApi, VxeGridProps, VxeGridQueryResult, VxeTableGridOptions } from "./types";

import type { ActiveFilterItem } from "./activeFilters";
import { stableGridColumns } from "./persistence";

type ProxyQuery<Row extends object> = NonNullable<
  NonNullable<NonNullable<VxeTableGridOptions<Row>["proxyConfig"]>["ajax"]>["query"]
>;

function isQueryResult<Row>(value: unknown): value is VxeGridQueryResult<Row> {
  if (!value || typeof value !== "object") return false;
  const candidate = value as { page?: { total?: unknown }; result?: unknown };
  return Array.isArray(candidate.result) && typeof candidate.page?.total === "number";
}

export class DesktopVxeGridApi<Row extends object> implements VxeGridApi<Row> {
  readonly exportReady = shallowRef(false);
  readonly dataRevision = shallowRef(0);
  readonly loadedRevision = shallowRef(0);
  readonly dataPending = computed(() => this.dataRevision.value > this.loadedRevision.value);
  readonly queryBusy = shallowRef(false);
  readonly silentQuery = shallowRef(false);
  private operation?: Promise<void>;
  readonly appliedFilters = shallowRef<readonly ActiveFilterItem[]>([]);
  private instance?: VxeGridInstance<Row>;
  private lastResult: VxeGridQueryResult<Row> = { page: { total: 0 }, result: [] };
  private queryGeneration = 0;
  private completedGeneration = -1;
  private wrappedQuery?: ProxyQuery<Row>;
  readonly state: VxeGridProps<Row>;

  constructor(options: VxeGridProps<Row>) {
    this.exportReady.value = !options.gridOptions.proxyConfig;
    this.state = reactive({
      ...options,
      gridOptions: this.prepare(options.gridOptions),
    }) as VxeGridProps<Row>;
  }

  get grid(): VxeGridInstance<Row> | undefined {
    return this.instance;
  }

  get isMounted(): boolean {
    return this.instance !== undefined;
  }

  mount(instance: VxeGridInstance<Row>): void {
    this.instance = instance;
  }

  async query(
    params: Record<string, unknown> = {},
    options: { silent?: boolean } = {},
  ): Promise<void> {
    await this.executeQuery("query", params, options.silent === true);
  }

  private async executeQuery(
    code: "query" | "reload",
    params: Record<string, unknown>,
    silent: boolean,
  ): Promise<void> {
    const grid = this.requireGrid();
    const previous = this.operation;
    if (silent && (previous || this.queryBusy.value || this.state.dataRefreshBlocked?.())) return;
    const operation = (async () => {
      if (previous) await previous.catch(() => undefined);
      if (this.instance !== grid) return;
      this.silentQuery.value = silent;
      try {
        // Apply the loading policy before Vxe starts its native proxy request.
        await nextTick();
        if (this.instance !== grid) return;
        await grid.commitProxy(code, toRaw(params));
        if (
          this.instance === grid &&
          this.wrappedQuery &&
          this.completedGeneration !== this.queryGeneration
        )
          throw new Error("表格加载失败，请重试");
      } finally {
        this.silentQuery.value = false;
      }
    })();
    this.operation = operation;
    try {
      await operation;
    } finally {
      if (this.operation === operation) this.operation = undefined;
    }
  }

  invalidate(): void {
    this.dataRevision.value++;
  }

  async refreshPending(): Promise<void> {
    const grid = this.requireGrid();
    const key = this.state.gridOptions.rowConfig?.keyField;
    const rowKey = (row: Row | null) => {
      const value = row && key ? (row as Record<string, unknown>)[key] : undefined;
      return typeof value === "string" || typeof value === "number" ? value : undefined;
    };
    const checked = key
      ? new Set(
          grid
            .getCheckboxRecords()
            .map(rowKey)
            .filter((value) => value !== undefined),
        )
      : new Set();
    const radio = key ? rowKey(grid.getRadioRecord()) : undefined;
    const current = key ? rowKey(grid.getCurrentRecord()) : undefined;
    await this.query();
    const pager = grid.getProxyInfo()?.pager;
    if (
      pager &&
      pager.currentPage > Math.max(1, Math.ceil(this.lastResult.page.total / pager.pageSize))
    ) {
      pager.currentPage = Math.max(1, Math.ceil(this.lastResult.page.total / pager.pageSize));
      await this.query();
    }
    await grid.clearCheckboxRow();
    await grid.clearRadioRow();
    await grid.clearCurrentRow();
    if (!key) return;
    const rows = this.lastResult.result;
    const retained = rows.filter((row) => checked.has(rowKey(row)));
    if (retained.length) await grid.setCheckboxRow(retained, true);
    const selectedRadio = rows.find((row) => radio !== undefined && rowKey(row) === radio);
    if (selectedRadio) await grid.setRadioRow(selectedRadio);
    const selectedCurrent = rows.find((row) => current !== undefined && rowKey(row) === current);
    if (selectedCurrent) await grid.setCurrentRow(selectedCurrent);
  }

  clearProtected(): void {
    this.queryGeneration++;
    this.queryBusy.value = false;
    this.exportReady.value = false;
    this.lastResult = { page: { total: 0 }, result: [] };
    void this.instance?.loadData([]);
  }

  async reload(params: Record<string, unknown> = {}): Promise<void> {
    await this.executeQuery("reload", params, false);
  }

  setGridOptions(options: Partial<VxeTableGridOptions<Row>>): void {
    this.state.gridOptions = this.prepare({ ...this.state.gridOptions, ...options });
  }

  setProps(options: Partial<VxeGridProps<Row>>): void {
    if (options.gridOptions) this.setGridOptions(options.gridOptions);
    if (options.gridEvents !== undefined) this.state.gridEvents = options.gridEvents;
    if (options.tableTitle !== undefined) this.state.tableTitle = options.tableTitle;
    if (options.class !== undefined) this.state.class = options.class;
    if (options.gridClass !== undefined) this.state.gridClass = options.gridClass;
    if (options.dataResources !== undefined) this.state.dataResources = options.dataResources;
    if (options.dataRefreshBlocked !== undefined)
      this.state.dataRefreshBlocked = options.dataRefreshBlocked;
  }

  unmount(): void {
    this.exportReady.value = false;
    this.appliedFilters.value = [];
    this.queryGeneration += 1;
    this.loadedRevision.value = this.dataRevision.value;
    this.queryBusy.value = false;
    this.lastResult = { page: { total: 0 }, result: [] };
    this.instance = undefined;
  }

  async exportRows(): Promise<{ data: Row[] | undefined; exportableFields?: string[] }> {
    this.requireGrid();
    if (!this.state.gridOptions.proxyConfig) return { data: undefined };
    if (this.completedGeneration !== this.queryGeneration)
      throw new Error("请等待列表加载完成后再导出");
    const generation = this.queryGeneration;
    const check = () => {
      if (!this.instance || generation !== this.queryGeneration)
        throw new Error("列表条件已变化，导出已取消，请重试");
    };
    const result = this.lastResult;
    const source = getGridExportSource(toRaw(result.result));
    const fieldSource = getGridExportFields(toRaw(result.result));
    const rows = result.exportRows
      ? await result.exportRows()
      : source
        ? await source(check)
        : result.result;
    check();
    if (
      !source &&
      !result.exportRows &&
      !this.state.gridOptions.treeConfig &&
      rows.length !== result.page.total
    ) {
      throw new Error("此列表尚未提供完整导出数据，已取消导出以避免遗漏记录");
    }
    const exportableFields = fieldSource ? await fieldSource() : undefined;
    check();
    return { data: rows, exportableFields };
  }

  private prepare(options: VxeTableGridOptions<Row>): VxeTableGridOptions<Row> {
    if (options.columns) options = { ...options, columns: stableGridColumns(options.columns) };
    if (!options.proxyConfig) return options;
    const proxyConfig = {
      ...options.proxyConfig,
      autoLoad: false,
      response: {
        result: "result",
        total: "page.total",
        ...options.proxyConfig.response,
      },
    };
    const query = proxyConfig.ajax?.query;
    if (!query || query === this.wrappedQuery) return { ...options, proxyConfig };
    const wrapped = (async (...args: Parameters<ProxyQuery<Row>>) => {
      const generation = ++this.queryGeneration;
      const dataRevision = this.dataRevision.value;
      const failures = desktopFrameworkDataLinks()?.failureRevision?.();
      this.queryBusy.value = true;
      this.exportReady.value = false;
      this.appliedFilters.value = this.state.activeFilters?.() ?? [];
      let result: unknown;
      try {
        result = await query(...args);
      } catch (error) {
        if (generation === this.queryGeneration) this.queryBusy.value = false;
        if (generation !== this.queryGeneration) return this.lastResult;
        if (!this.silentQuery.value) this.lastResult = { page: { total: 0 }, result: [] };
        throw error;
      }
      if (generation !== this.queryGeneration) return this.lastResult;
      if (!isQueryResult<Row>(result)) {
        this.queryBusy.value = false;
        this.lastResult = { page: { total: 0 }, result: [] };
        throw new Error("VxeGrid proxy query 必须返回 { result, page: { total } }");
      }
      this.lastResult = result;
      this.queryBusy.value = false;
      if (failures === desktopFrameworkDataLinks()?.failureRevision?.())
        this.loadedRevision.value = dataRevision;
      this.completedGeneration = generation;
      this.exportReady.value = true;
      return result;
    }) as ProxyQuery<Row>;
    this.wrappedQuery = wrapped;
    return {
      ...options,
      proxyConfig: {
        ...proxyConfig,
        ajax: { ...proxyConfig.ajax, query: wrapped },
      },
    };
  }

  private requireGrid(): VxeGridInstance<Row> {
    if (!this.instance) throw new Error("VxeGrid 尚未挂载，首次查询请放在 onMounted 中执行");
    return this.instance;
  }
}
