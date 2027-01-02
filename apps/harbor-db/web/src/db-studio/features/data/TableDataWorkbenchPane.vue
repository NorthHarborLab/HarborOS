<script setup lang="ts">
import { createFallbackUuid } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid, type VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import {
  AlertCircle,
  ArrowDown,
  ArrowUp,
  ArrowUpDown,
  ArrowUpRight,
  BarChart3,
  Bookmark,
  Check,
  ChevronFirst,
  ChevronLast,
  ChevronLeft,
  ChevronRight,
  Columns3,
  Database,
  Download,
  FileCode2,
  Filter,
  GripVertical,
  LayoutGrid,
  LayoutList,
  Loader2,
  Minus,
  MoreHorizontal,
  PanelBottomOpen,
  Plus,
  RefreshCw,
  RotateCcw,
  Save,
  Settings,
  Trash2,
  Upload,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import {
  columnFieldKey,
  sanitizeExportFileName,
  serializeRowsToCsv,
  serializeRowsToJson,
  triggerTextFileDownload,
} from "../../helpers/exportAndGrid";
import { executeWithWriteConfirmation, extractErrorMessage } from "../../helpers/writeConfirmation";
import { isCellLikelyTruncated, resolveSemanticTypeBadge } from "./cellCodecAndMagic";
import CellEditorDock from "./CellEditorDock.vue";
import DataAnalysisDrawer from "./DataAnalysisDrawer.vue";
import type { DataWorkbenchApi } from "./dataApi";
import { dt } from "./dataLocale";
import type {
  CellEditorDockPlacement,
  CellEditorSelection,
  DesktopDbCellValue,
  DesktopDbEngine,
  DesktopDbSortOrder,
  DesktopDbTarget,
  FilterGroupNode,
  FilterOperatorCode,
  ForeignKeyDrilldownEvent,
  RichTableColumnMeta,
  SortRuleItem,
  TableViewProfile,
  TransactionIsolationLevel,
  TransactionSessionInfo,
  WorkbenchViewMode,
} from "./dataTypes";
import {
  buildClientPreviewSql,
  buildMutationChangeset,
  coerceEditedTextToCellValue,
  createInsertedWorkbenchRow,
  createWorkbenchRowsFromPositional,
  extractPrimaryKeyMap,
  formatRowAsCsv,
  formatRowAsInsertSql,
  formatRowAsJson,
  formatRowAsUpdateSql,
  isBooleanColumnType,
  isWorkbenchCellDirty,
  isWorkbenchRowModified,
  type WorkbenchRowState,
} from "./dirtyChangeset";
import FilterSortBuilder from "./FilterSortBuilder.vue";
import {
  cloneFilterGroup,
  cloneSortRules,
  countActiveFilterConditions,
  countActiveSortRules,
  createEmptyFilterGroup,
  createFilterCondition,
  cycleColumnSortRule,
  getColumnSortState,
  serializeFilterGroupForApi,
  serializeSortRulesForApi,
  toggleColumnSortDirection,
  type ColumnSortIndicator,
} from "./filterTreeUtils";

const ROW_LIMIT_PRESETS = [50, 100, 500, 1000, 5000, 10000] as const;
const MAX_ROW_LIMIT_CAP = 50_000;
const TABLE_CONFIG_LOAD_TIMEOUT_MS = 3000;

type BrowseLoadingStage = "open" | "filter" | "sort" | "page" | "refresh" | "mutate";

interface WorkbenchGridFlatRow extends Record<string, unknown> {
  __rowKey: string;
  __rowIndex: number;
}

interface InlineEditingCellState {
  rowKey: string;
  columnName: string;
  draft: string;
  isNull: boolean;
  isBoolean: boolean;
  boolSelect: "true" | "false" | "__NULL__";
}

const vInlineFocus = {
  mounted(el: HTMLElement) {
    el.focus({ preventScroll: true });
    if (el instanceof HTMLInputElement) {
      el.select();
    }
  },
};

const props = withDefaults(
  defineProps<{
    tabId: string;
    engine: DesktopDbEngine;
    target: DesktopDbTarget;
    targetKey: string;
    targetLabel: string;
    database?: string | null;
    schema?: string | null;
    table: string;
    dataApi: DataWorkbenchApi;
    readOnly?: boolean;
    canQuery?: boolean;
    canWrite?: boolean;
    initialFilterColumn?: string | null;
    initialFilterValue?: DesktopDbCellValue;
    requestWriteConfirmation?: (info: {
      title: string;
      operationKindLabel: string;
      previewText: string;
      serverMessage: string;
    }) => Promise<boolean>;
  }>(),
  {
    database: null,
    schema: null,
    readOnly: false,
    canQuery: true,
    canWrite: false,
    initialFilterColumn: null,
    initialFilterValue: undefined,
    requestWriteConfirmation: undefined,
  },
);

const emit = defineEmits<{
  "open-select-sql": [columnNames: string[]];
  "open-export-wizard": [
    payload: { database: string | null; schema: string | null; table: string },
  ];
  "open-import-wizard": [
    payload: { database: string | null; schema: string | null; table: string },
  ];
  "navigate-foreign-key": [payload: ForeignKeyDrilldownEvent];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const stageRef = ref<HTMLElement | null>(null);
const inlineInputEl = ref<HTMLInputElement | HTMLSelectElement | null>(null);

// Columns, Row State, Request Cancellation & Error State
const columnsMeta = ref<RichTableColumnMeta[]>([]);
const rowsState = ref<WorkbenchRowState[]>([]);
const loadingRows = ref(true);
const loadingStage = ref<BrowseLoadingStage>("open");
const hasLoadedOnce = ref(false);
const loadError = ref<string | null>(null);
const durationMs = ref(0);
let browseRequestSeq = 0;
let activeBrowseAbortController: AbortController | null = null;
let configLoadAbortController: AbortController | null = null;
let lastGridColumnsSignature = "";

// Pagination & Row Limit State (Default skip blocking full-table COUNT(*) for instant open!)
const currentPage = ref(1);
const limitConfig = reactive({
  limitEnabled: true,
  pageSize: 100,
  maxRows: 1000,
  includeTotalCount: false,
});
const totalRows = ref(0);
const totalIsExact = ref(false);
const hasMoreRows = ref(false);
const countingExact = ref(false);

// Three-Line Rich Header & Column Order / Visibility Config
const headerDisplay = reactive({
  showFieldName: true,
  showDataType: true,
  showComment: true,
});
const columnOrder = ref<string[]>([]);
const hiddenColumns = ref<string[]>([]);

// Table Profiles
const profiles = ref<TableViewProfile[]>([]);
const activeProfileId = ref<string | null>(null);
const newProfileName = ref("");

// Filter & Sort State
const filterTreeDraft = ref<FilterGroupNode>(createEmptyFilterGroup("AND"));
const sortsDraft = ref<SortRuleItem[]>([]);
const appliedFilterTree = ref<FilterGroupNode>(createEmptyFilterGroup("AND"));
const appliedSorts = ref<SortRuleItem[]>([]);

// Toolbar Popovers & Independent Slide-Over Drawers
const filterPanelOpen = ref(false);
const columnsDrawerOpen = ref(false);
const analysisDrawerOpen = ref(false);
const cellDockOpen = ref(false);
const cellDockPlacement = ref<CellEditorDockPlacement>("bottom");
const moreMenuOpen = ref(false);
const limitPopoverOpen = ref(false);
const viewMode = ref<WorkbenchViewMode>("grid");

// Selection & Inline Editing State
const selectedRowKey = ref<string | null>(null);
const selectedColumnName = ref<string | null>(null);
const editingCell = ref<InlineEditingCellState | null>(null);
const formRecordIndex = ref(0);

// Drag-and-Drop Column Reorder State
const draggingColName = ref<string | null>(null);
const dragOverColName = ref<string | null>(null);

// Context Menu State
const contextMenu = reactive({
  open: false,
  x: 0,
  y: 0,
  rowKey: "" as string,
  columnName: "" as string,
});

// Stateful Interactive Transaction State
const activeTx = ref<TransactionSessionInfo | null>(null);
const txIsolation = ref<TransactionIsolationLevel>("default");
const txBusy = ref(false);
const txElapsedSeconds = ref(0);
let txTimerHandle: number | undefined;

// Modals: SQL Mutation Preview, MySQL Physical Column Reorder, Fallback 428 Confirm, Uncommitted Close Guard
const mutatePreviewOpen = ref(false);
const mutateBusy = ref(false);
const mutatePreviewSqlList = ref<string[]>([]);

const mysqlReorderModalOpen = ref(false);
const mysqlReorderBusy = ref(false);
const mysqlReorderSqlList = ref<string[]>([]);

const fallbackConfirmOpen = ref(false);
const fallbackConfirmInfo = ref<{
  title: string;
  serverMessage: string;
  previewText: string;
} | null>(null);
let fallbackConfirmResolver: ((ok: boolean) => void) | null = null;

const closeGuardOpen = ref(false);
let closeGuardResolver: ((allow: boolean) => void) | null = null;

const isWorkbenchBusy = computed(() => loadingRows.value || mutateBusy.value);

watch(
  isWorkbenchBusy,
  (busy) => {
    emit("loading-change", busy);
  },
  { immediate: true },
);

const loadingOverlayText = computed(() => {
  if (mutateBusy.value) {
    return dt("正在生成 SQL 并提交变更…");
  }
  if (!hasLoadedOnce.value || loadingStage.value === "open") {
    return dt("正在打开表并读取数据…");
  }
  if (loadingStage.value === "filter" || loadingStage.value === "sort") {
    return dt("正在应用筛选与排序…");
  }
  if (loadingStage.value === "page") {
    return dt("正在加载分页数据…");
  }
  return dt("正在刷新表数据…");
});

const orderedAllColumns = computed<RichTableColumnMeta[]>(() => {
  const map = new Map(columnsMeta.value.map((c) => [c.name, c]));
  const result: RichTableColumnMeta[] = [];
  for (const name of columnOrder.value) {
    const col = map.get(name);
    if (col) {
      result.push(col);
      map.delete(name);
    }
  }
  for (const col of map.values()) {
    result.push(col);
  }
  return result;
});

const visibleColumns = computed<RichTableColumnMeta[]>(() => {
  const hiddenSet = new Set(hiddenColumns.value);
  const filtered = orderedAllColumns.value.filter((c) => !hiddenSet.has(c.name));
  return filtered.length > 0 ? filtered : orderedAllColumns.value;
});

const columnByFieldKey = computed<Map<string, RichTableColumnMeta>>(() => {
  const m = new Map<string, RichTableColumnMeta>();
  visibleColumns.value.forEach((col, idx) => {
    m.set(columnFieldKey(idx), col);
  });
  return m;
});

const changeset = computed(() => buildMutationChangeset(columnsMeta.value, rowsState.value));

const activeFilterCount = computed(() => countActiveFilterConditions(appliedFilterTree.value));
const activeSortCount = computed(() => countActiveSortRules(appliedSorts.value));

const sortIndicatorByColumn = computed<Map<string, ColumnSortIndicator>>(() => {
  const map = new Map<string, ColumnSortIndicator>();
  for (const col of columnsMeta.value) {
    map.set(col.name, getColumnSortState(appliedSorts.value, col.name));
  }
  return map;
});

function getColSort(colName: string): ColumnSortIndicator {
  return (
    sortIndicatorByColumn.value.get(colName) ?? {
      direction: null,
      priority: null,
      totalActive: activeSortCount.value,
    }
  );
}

const effectivePageSize = computed(() =>
  limitConfig.limitEnabled
    ? Math.max(1, Math.min(limitConfig.pageSize, limitConfig.maxRows, MAX_ROW_LIMIT_CAP))
    : MAX_ROW_LIMIT_CAP,
);

const totalPages = computed(() => {
  if (!limitConfig.limitEnabled) return 1;
  const basePages = Math.max(
    1,
    Math.ceil(Math.max(totalRows.value, rowsState.value.length) / effectivePageSize.value),
  );
  return hasMoreRows.value ? Math.max(basePages, currentPage.value + 1) : basePages;
});

const selectedRowState = computed<WorkbenchRowState | null>(() => {
  if (!selectedRowKey.value) return rowsState.value[0] ?? null;
  return (
    rowsState.value.find((r) => r.rowKey === selectedRowKey.value) ?? rowsState.value[0] ?? null
  );
});

const formCurrentRow = computed<WorkbenchRowState | null>(() => {
  if (rowsState.value.length === 0) return null;
  const clamped = Math.max(0, Math.min(formRecordIndex.value, rowsState.value.length - 1));
  return rowsState.value[clamped] ?? null;
});

const activeCellEditorSelection = computed<CellEditorSelection | null>(() => {
  const row = viewMode.value === "form" ? formCurrentRow.value : selectedRowState.value;
  if (!row) return null;
  const colName = selectedColumnName.value ?? visibleColumns.value[0]?.name ?? null;
  if (!colName) return null;
  const col = columnsMeta.value.find((c) => c.name === colName);
  if (!col) return null;
  const rowIndex = rowsState.value.findIndex((r) => r.rowKey === row.rowKey);

  return {
    rowKey: row.rowKey,
    rowIndex: Math.max(0, rowIndex),
    rowLocator: row.rowLocator,
    column: col,
    value: row.currentValues[col.name] ?? null,
    originalValue: row.originalValues[col.name] ?? null,
    isInsertedRow: row.isInserted,
    isDeletedRow: row.isDeleted,
    primaryKeyValues: extractPrimaryKeyMap(columnsMeta.value, row.originalValues),
    originalRowValues: { ...row.originalValues },
  };
});

const txTimerFormatted = computed(() => {
  const mins = Math.floor(txElapsedSeconds.value / 60);
  const secs = txElapsedSeconds.value % 60;
  return `${String(mins).padStart(2, "0")}:${String(secs).padStart(2, "0")}`;
});

const activeProfileName = computed(() => {
  if (!activeProfileId.value) return dt("默认视图");
  return profiles.value.find((p) => p.id === activeProfileId.value)?.name ?? dt("默认视图");
});

const serializedAppliedFilter = computed(() => serializeFilterGroupForApi(appliedFilterTree.value));

function computeGridColumnsSignature(): string {
  const flags = `${headerDisplay.showFieldName ? 1 : 0}${headerDisplay.showDataType ? 1 : 0}${headerDisplay.showComment ? 1 : 0}`;
  return `${flags}|${visibleColumns.value.map((c) => `${c.name}:${c.dataType}:${c.comment ?? ""}`).join("|")}`;
}

function buildGridColumns(): NonNullable<VxeTableGridOptions<WorkbenchGridFlatRow>["columns"]> {
  const cols = visibleColumns.value;
  if (cols.length === 0) {
    return [
      {
        field: "__rowKey",
        title: dt("状态"),
        minWidth: 160,
      },
    ];
  }
  return [
    {
      type: "seq",
      title: dt("序号"),
      width: 58,
      fixed: "left",
    },
    ...cols.map((col, idx) => ({
      field: columnFieldKey(idx),
      title: col.name,
      minWidth: Math.min(310, Math.max(154, col.name.length * 10 + 82)),
      slots: {
        header: "colHeader",
        default: "cell",
      },
    })),
  ];
}

function buildFlatGridRows(): WorkbenchGridFlatRow[] {
  const cols = visibleColumns.value;
  return rowsState.value.map((row, rIdx) => {
    const flat: WorkbenchGridFlatRow = {
      __rowKey: row.rowKey,
      __rowIndex: rIdx,
    };
    for (let cIdx = 0; cIdx < cols.length; cIdx += 1) {
      const col = cols[cIdx]!;
      flat[columnFieldKey(cIdx)] = row.currentValues[col.name] ?? null;
    }
    return flat;
  });
}

const [DataGrid, gridApi] = useVbenVxeGrid<WorkbenchGridFlatRow>({
  persistenceKey: `db-studio-v2-workbench-${props.targetKey}-${props.schema ?? "default"}-${props.table}`,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: buildGridColumns(),
    height: "100%",
    columnConfig: { resizable: true },
    virtualYConfig: { enabled: true, gt: 80 },
    rowConfig: { keyField: "__rowKey", isHover: true },
    rowClassName: ({ row }) => {
      const st = rowsState.value[row.__rowIndex];
      if (!st) return "";
      if (st.isDeleted) return "dw-row-deleted";
      if (st.isInserted) return "dw-row-inserted";
      if (st.rowKey === selectedRowKey.value) return "dw-row-selected";
      return "";
    },
    showOverflow: "ellipsis",
    showHeaderOverflow: false,
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          const flat = buildFlatGridRows();
          return {
            result: flat,
            page: { total: flat.length },
          };
        },
      },
    },
  },
});

async function refreshGridDisplay(forceColumnsRebuild = false): Promise<void> {
  if (!gridApi.isMounted) return;
  const nextSig = computeGridColumnsSignature();
  if (forceColumnsRebuild || nextSig !== lastGridColumnsSignature) {
    lastGridColumnsSignature = nextSig;
    gridApi.setGridOptions({
      columns: buildGridColumns(),
    });
    await nextTick();
  }
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
}

function closeFloatingPopovers(): void {
  closeContextMenu();
  moreMenuOpen.value = false;
  limitPopoverOpen.value = false;
}

function toggleColumnsDrawer(): void {
  columnsDrawerOpen.value = !columnsDrawerOpen.value;
  if (columnsDrawerOpen.value) {
    analysisDrawerOpen.value = false;
  }
}

function toggleAnalysisDrawer(): void {
  analysisDrawerOpen.value = !analysisDrawerOpen.value;
  if (analysisDrawerOpen.value) {
    columnsDrawerOpen.value = false;
  }
}

function askWriteConfirmation(info: {
  title: string;
  operationKindLabel: string;
  previewText: string;
  serverMessage: string;
}): Promise<boolean> {
  if (props.requestWriteConfirmation) {
    return props.requestWriteConfirmation(info);
  }
  return new Promise<boolean>((resolve) => {
    fallbackConfirmResolver = resolve;
    fallbackConfirmInfo.value = {
      title: info.title,
      serverMessage: info.serverMessage,
      previewText: info.previewText,
    };
    fallbackConfirmOpen.value = true;
  });
}

function resolveFallbackConfirm(ok: boolean): void {
  fallbackConfirmOpen.value = false;
  fallbackConfirmInfo.value = null;
  const r = fallbackConfirmResolver;
  fallbackConfirmResolver = null;
  r?.(ok);
}

/**
 * Loads saved table view config with a 3-second timeout fallback so slow storage/backend
 * never blocks first-paint table row rendering.
 */
async function loadSavedTableConfig(): Promise<void> {
  configLoadAbortController?.abort();
  const controller = new AbortController();
  configLoadAbortController = controller;
  const timeoutHandle = window.setTimeout(() => {
    controller.abort();
  }, TABLE_CONFIG_LOAD_TIMEOUT_MS);

  try {
    const cfg = await props.dataApi.getTableConfig(
      {
        ...props.target,
        database: props.database ?? null,
        schema: props.schema ?? null,
        table: props.table,
      },
      controller.signal,
    );
    if (!cfg || controller.signal.aborted) return;

    headerDisplay.showFieldName = cfg.showFieldName;
    headerDisplay.showDataType = cfg.showDataType;
    headerDisplay.showComment = cfg.showComment;
    if (cfg.columnOrder.length > 0) {
      columnOrder.value = [...cfg.columnOrder];
    }
    hiddenColumns.value = [...cfg.hiddenColumns];
    limitConfig.limitEnabled = cfg.limitEnabled;
    limitConfig.maxRows = Math.max(1, Math.min(MAX_ROW_LIMIT_CAP, cfg.rowLimit));
    limitConfig.pageSize = Math.max(1, Math.min(MAX_ROW_LIMIT_CAP, cfg.pageSize));
    limitConfig.includeTotalCount = Boolean(cfg.includeTotalCount);
    profiles.value = [...cfg.profiles];
    activeProfileId.value = cfg.activeProfileId;
  } catch {
    // Proceed immediately with fast defaults (includeTotalCount: false) on timeout or absence.
  } finally {
    window.clearTimeout(timeoutHandle);
    if (configLoadAbortController === controller) {
      configLoadAbortController = null;
    }
  }
}

async function persistTableConfig(): Promise<void> {
  try {
    await props.dataApi.saveTableConfig({
      ...props.target,
      database: props.database ?? null,
      schema: props.schema ?? null,
      table: props.table,
      showFieldName: headerDisplay.showFieldName,
      showDataType: headerDisplay.showDataType,
      showComment: headerDisplay.showComment,
      columnOrder: columnOrder.value,
      hiddenColumns: hiddenColumns.value,
      limitEnabled: limitConfig.limitEnabled,
      rowLimit: limitConfig.maxRows,
      pageSize: limitConfig.pageSize,
      includeTotalCount: limitConfig.includeTotalCount,
      activeProfileId: activeProfileId.value,
      profiles: profiles.value,
    });
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("保存表配置失败")), "warning");
  }
}

/**
 * Fetches table rows with monotonic request sequence & AbortController:
 * automatically cancels any in-flight request when user rapidly paginates, sorts, or filters.
 */
async function fetchTableRows(stage: BrowseLoadingStage = "refresh"): Promise<void> {
  const seq = ++browseRequestSeq;
  activeBrowseAbortController?.abort();
  const controller = new AbortController();
  activeBrowseAbortController = controller;

  loadingStage.value = stage;
  loadingRows.value = true;
  loadError.value = null;
  editingCell.value = null;
  closeContextMenu();

  try {
    const res = await props.dataApi.browseRowsV2(
      {
        ...props.target,
        database: props.database ?? null,
        schema: props.schema ?? null,
        table: props.table,
        transactionId: activeTx.value?.transactionId ?? null,
        page: limitConfig.limitEnabled ? currentPage.value : 1,
        pageSize: effectivePageSize.value,
        limitEnabled: limitConfig.limitEnabled,
        maxRows: Math.max(1, Math.min(MAX_ROW_LIMIT_CAP, limitConfig.maxRows)),
        includeTotalCount: limitConfig.includeTotalCount,
        filterTree: serializeFilterGroupForApi(appliedFilterTree.value),
        sorts: serializeSortRulesForApi(appliedSorts.value),
      },
      controller.signal,
    );

    if (seq !== browseRequestSeq || controller.signal.aborted) {
      return;
    }

    columnsMeta.value = res.columns;
    if (columnOrder.value.length === 0) {
      columnOrder.value = res.columns.map((c) => c.name);
    } else {
      const known = new Set(columnOrder.value);
      for (const col of res.columns) {
        if (!known.has(col.name)) {
          columnOrder.value.push(col.name);
        }
      }
    }

    rowsState.value = createWorkbenchRowsFromPositional(
      res.columns,
      res.rows,
      `p${res.page}`,
      res.rowLocators,
    );
    totalRows.value = res.total;
    totalIsExact.value = res.totalIsExact;
    hasMoreRows.value = res.hasMore;
    durationMs.value = res.durationMs;
    hasLoadedOnce.value = true;

    if (rowsState.value.length > 0) {
      selectedRowKey.value = rowsState.value[0]!.rowKey;
      formRecordIndex.value = 0;
      if (!selectedColumnName.value && visibleColumns.value[0]) {
        selectedColumnName.value = visibleColumns.value[0].name;
      }
    } else {
      selectedRowKey.value = null;
      formRecordIndex.value = 0;
    }

    await refreshGridDisplay();
  } catch (err) {
    if (
      controller.signal.aborted ||
      (err instanceof Error && err.name === "AbortError") ||
      seq !== browseRequestSeq
    ) {
      return;
    }
    const errMsg = extractErrorMessage(err, dt("读取表数据失败"));
    loadError.value = errMsg;
    emit("notify", errMsg, "error");
  } finally {
    if (seq === browseRequestSeq) {
      if (activeBrowseAbortController === controller) {
        activeBrowseAbortController = null;
      }
      loadingRows.value = false;
    }
  }
}

async function handleCountExactTotal(): Promise<void> {
  if (countingExact.value) return;
  countingExact.value = true;
  try {
    const res = await props.dataApi.countTableRows({
      ...props.target,
      database: props.database ?? null,
      schema: props.schema ?? null,
      table: props.table,
      transactionId: activeTx.value?.transactionId ?? null,
      filterTree: serializeFilterGroupForApi(appliedFilterTree.value),
    });
    totalRows.value = res.total;
    totalIsExact.value = true;
    emit("notify", dt("已更新精确总行数"), "success");
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("操作执行失败")), "error");
  } finally {
    countingExact.value = false;
  }
}

// Column Visibility & Dual-Track Drag Reorder
function isColumnVisible(colName: string): boolean {
  return !hiddenColumns.value.includes(colName);
}

async function toggleColumnVisibility(colName: string, visible: boolean): Promise<void> {
  const set = new Set(hiddenColumns.value);
  if (visible) {
    set.delete(colName);
  } else if (columnsMeta.value.length - set.size > 1) {
    set.add(colName);
  }
  hiddenColumns.value = [...set];
  await refreshGridDisplay(true);
  void persistTableConfig();
}

async function showAllColumns(): Promise<void> {
  hiddenColumns.value = [];
  await refreshGridDisplay(true);
  void persistTableConfig();
}

async function resetDefaultColumnOrder(): Promise<void> {
  columnOrder.value = columnsMeta.value.map((c) => c.name);
  await refreshGridDisplay(true);
  void persistTableConfig();
}

function handleColDragStart(colName: string): void {
  draggingColName.value = colName;
}

function handleColDragOver(colName: string): void {
  if (draggingColName.value && draggingColName.value !== colName) {
    dragOverColName.value = colName;
  }
}

async function handleColDrop(targetColName: string): Promise<void> {
  const src = draggingColName.value;
  draggingColName.value = null;
  dragOverColName.value = null;
  if (!src || src === targetColName) return;

  const order = orderedAllColumns.value.map((c) => c.name);
  const fromIdx = order.indexOf(src);
  const toIdx = order.indexOf(targetColName);
  if (fromIdx < 0 || toIdx < 0) return;

  order.splice(fromIdx, 1);
  order.splice(toIdx, 0, src);
  columnOrder.value = order;

  await refreshGridDisplay(true);
  void persistTableConfig();
}

function handleColDragEnd(): void {
  draggingColName.value = null;
  dragOverColName.value = null;
}

async function handleHeaderDisplayToggle(): Promise<void> {
  if (!headerDisplay.showFieldName && !headerDisplay.showDataType && !headerDisplay.showComment) {
    headerDisplay.showFieldName = true;
  }
  await refreshGridDisplay(true);
  void persistTableConfig();
}

// 3-Way Direct Column Sorting (Table Header <-> Columns & Sort Drawer <-> FilterSortBuilder)
async function applySortRulesImmediate(nextSorts: SortRuleItem[]): Promise<void> {
  const prevSerialized = JSON.stringify(serializeSortRulesForApi(appliedSorts.value));
  sortsDraft.value = cloneSortRules(nextSorts);
  appliedSorts.value = cloneSortRules(nextSorts);
  const nextSerialized = JSON.stringify(serializeSortRulesForApi(appliedSorts.value));
  if (prevSerialized === nextSerialized) {
    return;
  }
  currentPage.value = 1;
  await fetchTableRows("sort");
}

function handleHeaderSortClick(event: MouseEvent, colName: string): void {
  const nextSorts = cycleColumnSortRule(appliedSorts.value, colName, event.shiftKey);
  void applySortRulesImmediate(nextSorts);
}

function handleDrawerSortToggle(colName: string, direction: DesktopDbSortOrder): void {
  const nextSorts = toggleColumnSortDirection(appliedSorts.value, colName, direction, true);
  void applySortRulesImmediate(nextSorts);
}

function handleClearAllSorts(): void {
  void applySortRulesImmediate([]);
}

function handleBuilderSortSync(nextSorts: SortRuleItem[]): void {
  void applySortRulesImmediate(nextSorts);
}

// MySQL Physical Column Order Persistence (`ALTER TABLE ... MODIFY COLUMN ... FIRST/AFTER`)
async function openMysqlPhysicalReorderPreview(): Promise<void> {
  if (props.engine !== "mysql" || mysqlReorderBusy.value) return;
  mysqlReorderBusy.value = true;
  try {
    const res = await props.dataApi.reorderPhysicalColumns({
      ...props.target,
      database: props.database ?? null,
      schema: props.schema ?? null,
      table: props.table,
      columnOrder: orderedAllColumns.value.map((c) => c.name),
      previewOnly: true,
    });
    if (!res.supportedPhysically) {
      emit("notify", dt("当前引擎不支持物理重排表字段顺序"), "warning");
      return;
    }
    mysqlReorderSqlList.value = res.statements;
    mysqlReorderModalOpen.value = true;
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("操作执行失败")), "error");
  } finally {
    mysqlReorderBusy.value = false;
  }
}

async function confirmMysqlPhysicalReorder(): Promise<void> {
  if (mysqlReorderBusy.value) return;
  mysqlReorderBusy.value = true;
  try {
    const targetOrder = orderedAllColumns.value.map((c) => c.name);
    const outcome = await executeWithWriteConfirmation({
      attempt: (confirmWrite) =>
        props.dataApi.reorderPhysicalColumns({
          ...props.target,
          database: props.database ?? null,
          schema: props.schema ?? null,
          table: props.table,
          columnOrder: targetOrder,
          previewOnly: false,
          ...(confirmWrite ? { confirmWrite: true } : {}),
        }),
      requestConfirmation: (serverMessage) =>
        askWriteConfirmation({
          title: dt("确认物理调整 MySQL 字段顺序"),
          operationKindLabel: "MYSQL ALTER TABLE REORDER",
          previewText: mysqlReorderSqlList.value.join("\n"),
          serverMessage,
        }),
    });
    if (!outcome.confirmed) return;
    mysqlReorderModalOpen.value = false;
    emit("notify", dt("已将字段顺序物理保存至数据库表结构"), "success");
    await fetchTableRows("refresh");
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("操作执行失败")), "error");
  } finally {
    mysqlReorderBusy.value = false;
  }
}

// Table Profiles Management (housed cleanly under `更多` menu)
async function handleSaveNewProfile(): Promise<void> {
  const cleanName = newProfileName.value.trim();
  if (!cleanName) {
    emit("notify", dt("请输入配置文件名称"), "warning");
    return;
  }
  const profile: TableViewProfile = {
    id: `prof_${createFallbackUuid()}`,
    name: cleanName,
    filterTree: cloneFilterGroup(filterTreeDraft.value),
    sorts: cloneSortRules(sortsDraft.value),
    columnOrder: [...columnOrder.value],
    hiddenColumns: [...hiddenColumns.value],
    updatedAt: new Date().toISOString(),
  };
  profiles.value.push(profile);
  activeProfileId.value = profile.id;
  newProfileName.value = "";
  await persistTableConfig();
  emit("notify", dt("已保存表配置文件"), "success");
}

async function handleSwitchProfile(profile: TableViewProfile | null): Promise<void> {
  if (!profile) {
    activeProfileId.value = null;
    filterTreeDraft.value = createEmptyFilterGroup("AND");
    appliedFilterTree.value = createEmptyFilterGroup("AND");
    sortsDraft.value = [];
    appliedSorts.value = [];
    hiddenColumns.value = [];
    columnOrder.value = columnsMeta.value.map((c) => c.name);
  } else {
    activeProfileId.value = profile.id;
    if (profile.filterTree && "children" in profile.filterTree) {
      filterTreeDraft.value = cloneFilterGroup(profile.filterTree as FilterGroupNode);
      appliedFilterTree.value = cloneFilterGroup(profile.filterTree as FilterGroupNode);
    }
    sortsDraft.value = (profile.sorts as SortRuleItem[]).map((s) => ({
      id: s.id || `sort_${createFallbackUuid()}`,
      enabled: s.enabled ?? true,
      column: s.column,
      direction: String(s.direction).toLowerCase() === "desc" ? "desc" : "asc",
    }));
    appliedSorts.value = cloneSortRules(sortsDraft.value);
    columnOrder.value = [...profile.columnOrder];
    hiddenColumns.value = [...profile.hiddenColumns];
  }

  moreMenuOpen.value = false;
  currentPage.value = 1;
  void persistTableConfig();
  await fetchTableRows("filter");
  emit("notify", dt("已切换表配置文件"), "info");
}

async function handleDeleteProfile(id: string): Promise<void> {
  profiles.value = profiles.value.filter((p) => p.id !== id);
  if (activeProfileId.value === id) {
    activeProfileId.value = null;
  }
  await persistTableConfig();
  emit("notify", dt("已删除表配置文件"), "info");
}

// Filter & Sort Actions
async function handleApplyFilterAndSort(): Promise<void> {
  appliedFilterTree.value = cloneFilterGroup(filterTreeDraft.value);
  appliedSorts.value = cloneSortRules(sortsDraft.value);
  currentPage.value = 1;
  await fetchTableRows("filter");
}

async function handleResetFilterAndSort(): Promise<void> {
  filterTreeDraft.value = createEmptyFilterGroup("AND");
  sortsDraft.value = [];
  appliedFilterTree.value = createEmptyFilterGroup("AND");
  appliedSorts.value = [];
  currentPage.value = 1;
  await fetchTableRows("filter");
}

async function quickFilterByCellValue(
  columnName: string,
  value: DesktopDbCellValue,
  exclude = false,
): Promise<void> {
  closeContextMenu();
  const op: FilterOperatorCode =
    value === null ? (exclude ? "isNotNull" : "isNull") : exclude ? "neq" : "eq";
  const cond = createFilterCondition(columnName, op, value === null ? "" : String(value));
  filterTreeDraft.value.enabled = true;
  filterTreeDraft.value.children.push(cond);
  filterPanelOpen.value = true;
  await handleApplyFilterAndSort();
}

// Cell Selection & Smooth In-Place Direct Editing
function selectCell(rowKey: string, columnName: string, focusStage = false): void {
  selectedRowKey.value = rowKey;
  selectedColumnName.value = columnName;
  const idx = rowsState.value.findIndex((r) => r.rowKey === rowKey);
  if (idx >= 0) {
    formRecordIndex.value = idx;
  }
  if (focusStage && !editingCell.value) {
    stageRef.value?.focus({ preventScroll: true });
  }
}

function startInlineCellEdit(row: WorkbenchRowState, columnName: string): void {
  if (props.readOnly || row.isDeleted) return;
  const col = columnsMeta.value.find((c) => c.name === columnName);
  if (!col) return;

  selectCell(row.rowKey, columnName, false);
  const val = row.currentValues[columnName];
  const isBool = isBooleanColumnType(col.dataType);
  const isNullVal = val === null || val === undefined;
  const normalizedBool: "true" | "false" | "__NULL__" = isNullVal
    ? "__NULL__"
    : val === true || String(val).toLowerCase() === "true" || String(val) === "1"
      ? "true"
      : "false";

  editingCell.value = {
    rowKey: row.rowKey,
    columnName,
    draft: isNullVal ? "" : String(val),
    isNull: isNullVal,
    isBoolean: isBool,
    boolSelect: normalizedBool,
  };

  void nextTick(() => {
    const el = inlineInputEl.value;
    if (el) {
      el.focus({ preventScroll: true });
      if (el instanceof HTMLInputElement) {
        el.select();
      }
    }
  });
}

function commitInlineCellEditSync(returnFocusToStage = false): void {
  const active = editingCell.value;
  if (!active) return;
  editingCell.value = null;

  const row = rowsState.value.find((r) => r.rowKey === active.rowKey);
  const col = columnsMeta.value.find((c) => c.name === active.columnName);
  if (!row || !col) return;

  if (active.isBoolean) {
    if (active.boolSelect === "__NULL__") {
      row.currentValues[col.name] = null;
    } else {
      row.currentValues[col.name] = active.boolSelect === "true";
    }
  } else if (active.isNull) {
    row.currentValues[col.name] = null;
  } else {
    row.currentValues[col.name] = coerceEditedTextToCellValue(active.draft, col);
  }

  if (returnFocusToStage) {
    void nextTick(() => {
      stageRef.value?.focus({ preventScroll: true });
    });
  }
}

function commitInlineCellNull(): void {
  const active = editingCell.value;
  if (!active) return;
  editingCell.value = null;
  const row = rowsState.value.find((r) => r.rowKey === active.rowKey);
  if (row) {
    row.currentValues[active.columnName] = null;
  }
  void nextTick(() => {
    stageRef.value?.focus({ preventScroll: true });
  });
}

function cancelInlineCellEdit(): void {
  editingCell.value = null;
  void nextTick(() => {
    stageRef.value?.focus({ preventScroll: true });
  });
}

function handleInlineEditTab(reverse: boolean): void {
  const active = editingCell.value;
  if (!active) return;
  const currentRowIdx = rowsState.value.findIndex((r) => r.rowKey === active.rowKey);
  const currentColIdx = visibleColumns.value.findIndex((c) => c.name === active.columnName);
  commitInlineCellEditSync(false);

  if (currentRowIdx < 0 || currentColIdx < 0 || visibleColumns.value.length === 0) {
    return;
  }

  let nextRowIdx = currentRowIdx;
  let nextColIdx = currentColIdx + (reverse ? -1 : 1);

  if (nextColIdx >= visibleColumns.value.length) {
    nextColIdx = 0;
    nextRowIdx += 1;
    while (nextRowIdx < rowsState.value.length && rowsState.value[nextRowIdx]?.isDeleted) {
      nextRowIdx += 1;
    }
  } else if (nextColIdx < 0) {
    nextColIdx = visibleColumns.value.length - 1;
    nextRowIdx -= 1;
    while (nextRowIdx >= 0 && rowsState.value[nextRowIdx]?.isDeleted) {
      nextRowIdx -= 1;
    }
  }

  const nextRow = rowsState.value[nextRowIdx];
  const nextCol = visibleColumns.value[nextColIdx];
  if (nextRow && nextCol && !nextRow.isDeleted) {
    void nextTick(() => {
      startInlineCellEdit(nextRow, nextCol.name);
    });
  }
}

function handleWorkbenchKeydown(event: KeyboardEvent): void {
  // Ctrl+S / Cmd+S: Commit active cell edit and directly trigger Save Changes (SQL commit)
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "s") {
    event.preventDefault();
    if (editingCell.value) {
      commitInlineCellEditSync(false);
    }
    if (changeset.value.hasChanges && !props.readOnly && !mutateBusy.value) {
      void handleApplyMutations();
    }
    return;
  }

  if (editingCell.value) return;

  const targetEl = event.target as HTMLElement | null;
  if (
    targetEl &&
    (targetEl.tagName === "INPUT" ||
      targetEl.tagName === "TEXTAREA" ||
      targetEl.tagName === "SELECT" ||
      targetEl.isContentEditable)
  ) {
    return;
  }

  // Enter / F2 on selected cell: immediately enter in-place cell editing
  if (
    (event.key === "Enter" || event.key === "F2") &&
    viewMode.value === "grid" &&
    !props.readOnly &&
    selectedRowState.value &&
    selectedColumnName.value
  ) {
    if (targetEl?.tagName === "BUTTON") return;
    event.preventDefault();
    startInlineCellEdit(selectedRowState.value, selectedColumnName.value);
  }
}

function applyCellValueByKey(rowKey: string, columnName: string, value: DesktopDbCellValue): void {
  if (props.readOnly) return;
  const row = rowsState.value.find((r) => r.rowKey === rowKey);
  if (!row) return;
  row.currentValues[columnName] = value;
}

async function handleInsertNewRow(): Promise<void> {
  if (props.readOnly || columnsMeta.value.length === 0) return;
  if (editingCell.value) {
    commitInlineCellEditSync(false);
  }
  const newRow = createInsertedWorkbenchRow(columnsMeta.value);
  rowsState.value.unshift(newRow);
  selectedRowKey.value = newRow.rowKey;
  formRecordIndex.value = 0;
  const firstCol = visibleColumns.value[0]?.name ?? null;
  selectedColumnName.value = firstCol;
  await refreshGridDisplay();
  if (viewMode.value === "grid" && firstCol) {
    startInlineCellEdit(newRow, firstCol);
  }
}

async function handleToggleDeleteSelectedRow(): Promise<void> {
  if (props.readOnly) return;
  if (editingCell.value) {
    commitInlineCellEditSync(false);
  }
  const targetRow = viewMode.value === "form" ? formCurrentRow.value : selectedRowState.value;
  if (!targetRow) return;

  if (targetRow.isInserted) {
    rowsState.value = rowsState.value.filter((r) => r.rowKey !== targetRow.rowKey);
    selectedRowKey.value = rowsState.value[0]?.rowKey ?? null;
    formRecordIndex.value = Math.min(
      formRecordIndex.value,
      Math.max(0, rowsState.value.length - 1),
    );
  } else {
    targetRow.isDeleted = !targetRow.isDeleted;
  }
  await refreshGridDisplay();
}

async function handleDiscardChanges(): Promise<void> {
  editingCell.value = null;
  const hadInserted = rowsState.value.some((r) => r.isInserted);
  const hadDeleted = rowsState.value.some((r) => r.isDeleted);
  rowsState.value = rowsState.value
    .filter((r) => !r.isInserted)
    .map((r) => ({
      ...r,
      isDeleted: false,
      currentValues: { ...r.originalValues },
    }));
  if (hadInserted || hadDeleted) {
    await refreshGridDisplay();
  }
  emit("notify", dt("已放弃所有未提交的行内修改"), "info");
}

async function handleOpenMutateSqlPreview(): Promise<void> {
  if (editingCell.value) {
    commitInlineCellEditSync(false);
  }
  if (!changeset.value.hasChanges) {
    emit("notify", dt("没有待提交的修改"), "info");
    return;
  }
  mutatePreviewSqlList.value = buildClientPreviewSql({
    engine: props.engine,
    schema: props.schema,
    table: props.table,
    changeset: changeset.value,
  });
  mutatePreviewOpen.value = true;
}

/**
 * Generates dialect-escaped parameterized INSERT / UPDATE / DELETE SQL from dirty changeset,
 * passes live SQL preview directly to `requestWriteConfirmation` (or commits immediately inside
 * an active transaction / confirmed context), then refreshes current page and notifies affected rows.
 */
async function handleApplyMutations(): Promise<void> {
  if (editingCell.value) {
    commitInlineCellEditSync(false);
  }
  if (!changeset.value.hasChanges || mutateBusy.value || props.readOnly) return;

  mutateBusy.value = true;
  const generatedSqlList = buildClientPreviewSql({
    engine: props.engine,
    schema: props.schema,
    table: props.table,
    changeset: changeset.value,
  });
  const previewText = generatedSqlList.join("\n");

  try {
    const outcome = await executeWithWriteConfirmation({
      attempt: (confirmWrite) =>
        props.dataApi.mutateTableRows({
          ...props.target,
          database: props.database ?? null,
          schema: props.schema ?? null,
          table: props.table,
          transactionId: activeTx.value?.transactionId ?? null,
          inserts: changeset.value.inserts,
          updates: changeset.value.updates,
          deletes: changeset.value.deletes,
          previewOnly: false,
          ...(confirmWrite ? { confirmWrite: true } : {}),
        }),
      requestConfirmation: (serverMessage) =>
        askWriteConfirmation({
          title: dt("审阅并应用行内变更SQL"),
          operationKindLabel: "TABLE INLINE CRUD",
          previewText,
          serverMessage,
        }),
    });

    if (!outcome.confirmed) return;
    mutatePreviewOpen.value = false;
    const affected =
      outcome.value.totalAffectedRows ||
      outcome.value.insertedCount + outcome.value.updatedCount + outcome.value.deletedCount;
    emit("notify", `${dt("已应用数据变更")} (${dt("影响行数")}: ${affected})`, "success");
    await fetchTableRows("mutate");
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("应用数据变更失败")), "error");
  } finally {
    mutateBusy.value = false;
  }
}

// Foreign Key Drill-Down & Context Menu Actions
function handleForeignKeyDrilldown(col: RichTableColumnMeta, value: DesktopDbCellValue): void {
  if (!col.isForeignKey || !col.fkTargetTable || value === null) return;
  emit("navigate-foreign-key", {
    sourceTable: props.table,
    sourceColumn: col.name,
    targetSchema: col.fkTargetSchema ?? props.schema ?? null,
    targetTable: col.fkTargetTable,
    targetColumn: col.fkTargetColumn ?? "id",
    value,
  });
}

function openCellContextMenu(event: MouseEvent, rowKey: string, columnName: string): void {
  selectCell(rowKey, columnName);
  const vw = typeof window !== "undefined" ? window.innerWidth : 1200;
  const vh = typeof window !== "undefined" ? window.innerHeight : 800;
  contextMenu.x = Math.min(event.clientX, vw - 230);
  contextMenu.y = Math.min(event.clientY, vh - 320);
  contextMenu.rowKey = rowKey;
  contextMenu.columnName = columnName;
  contextMenu.open = true;
}

function closeContextMenu(): void {
  contextMenu.open = false;
}

const contextMenuRow = computed(
  () => rowsState.value.find((r) => r.rowKey === contextMenu.rowKey) ?? null,
);

async function copyContextRowAs(
  mode: "cell" | "insert" | "update" | "json" | "csv",
): Promise<void> {
  const row = contextMenuRow.value;
  closeContextMenu();
  if (!row) return;

  let text = "";
  if (mode === "cell") {
    const val = row.currentValues[contextMenu.columnName];
    text = val === null || val === undefined ? "NULL" : String(val);
  } else if (mode === "insert") {
    text = formatRowAsInsertSql({
      engine: props.engine,
      schema: props.schema,
      table: props.table,
      columns: visibleColumns.value,
      values: row.currentValues,
    });
  } else if (mode === "update") {
    text = formatRowAsUpdateSql({
      engine: props.engine,
      schema: props.schema,
      table: props.table,
      columns: columnsMeta.value,
      values: row.currentValues,
      originalValues: row.originalValues,
    });
  } else if (mode === "json") {
    text = formatRowAsJson(visibleColumns.value, row.currentValues);
  } else {
    text = formatRowAsCsv(visibleColumns.value, row.currentValues);
  }

  const ok = await props.dataApi.copyText(text);
  emit("notify", ok ? dt("已复制到剪贴板") : dt("剪贴板不可用"), ok ? "success" : "warning");
}

// Stateful Interactive Transactions
function startTxTimer(): void {
  stopTxTimer();
  txElapsedSeconds.value = 0;
  txTimerHandle = window.setInterval(() => {
    txElapsedSeconds.value += 1;
  }, 1000);
}

function stopTxTimer(): void {
  if (txTimerHandle !== undefined) {
    window.clearInterval(txTimerHandle);
    txTimerHandle = undefined;
  }
}

async function handleBeginTransaction(): Promise<void> {
  if (txBusy.value || activeTx.value) return;
  if (props.readOnly) {
    emit("notify", dt("只读连接不支持开启写入事务"), "warning");
    return;
  }
  txBusy.value = true;
  try {
    activeTx.value = await props.dataApi.beginTransaction({
      ...props.target,
      database: props.database ?? null,
      schema: props.schema ?? null,
      isolationLevel: txIsolation.value,
    });
    startTxTimer();
    emit("notify", dt("已开启交互式事务"), "success");
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("开启事务失败")), "error");
  } finally {
    txBusy.value = false;
  }
}

async function handleCommitTransaction(): Promise<void> {
  const tx = activeTx.value;
  if (!tx || txBusy.value) return;
  txBusy.value = true;
  try {
    const outcome = await executeWithWriteConfirmation({
      attempt: (confirmWrite) =>
        props.dataApi.commitTransaction({
          transactionId: tx.transactionId,
          ...(confirmWrite ? { confirmWrite: true } : {}),
        }),
      requestConfirmation: (serverMessage) =>
        askWriteConfirmation({
          title: dt("提交"),
          operationKindLabel: "COMMIT TRANSACTION",
          previewText: `COMMIT /* tx: ${tx.transactionId} */`,
          serverMessage,
        }),
    });
    if (!outcome.confirmed) return;
    activeTx.value = null;
    stopTxTimer();
    emit("notify", dt("事务已成功提交"), "success");
    await fetchTableRows("refresh");
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("提交事务失败")), "error");
  } finally {
    txBusy.value = false;
  }
}

async function handleRollbackTransaction(): Promise<void> {
  const tx = activeTx.value;
  if (!tx || txBusy.value) return;
  txBusy.value = true;
  try {
    await props.dataApi.rollbackTransaction({ transactionId: tx.transactionId });
    activeTx.value = null;
    stopTxTimer();
    emit("notify", dt("事务已安全回滚"), "info");
    await fetchTableRows("refresh");
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("回滚事务失败")), "error");
  } finally {
    txBusy.value = false;
  }
}

// Pagination & Limit Popover (Allows immediate page jumps cancelling in-flight requests!)
async function goToPage(nextPage: number): Promise<void> {
  const clamped = Math.max(1, Math.min(nextPage, totalPages.value));
  if (clamped === currentPage.value && !loadError.value) return;
  currentPage.value = clamped;
  await fetchTableRows("page");
}

async function applyLimitSettings(): Promise<void> {
  limitConfig.maxRows = Math.max(
    1,
    Math.min(MAX_ROW_LIMIT_CAP, Math.round(limitConfig.maxRows || 1000)),
  );
  limitConfig.pageSize = Math.max(
    1,
    Math.min(limitConfig.maxRows, MAX_ROW_LIMIT_CAP, Math.round(limitConfig.pageSize || 100)),
  );
  limitPopoverOpen.value = false;
  currentPage.value = 1;
  void persistTableConfig();
  await fetchTableRows("page");
}

function selectLimitPreset(preset: number): void {
  limitConfig.limitEnabled = true;
  limitConfig.pageSize = preset;
  if (limitConfig.maxRows < preset) {
    limitConfig.maxRows = preset;
  }
}

function exportCurrentPageLocal(format: "csv" | "json"): void {
  moreMenuOpen.value = false;
  const cols = visibleColumns.value;
  if (cols.length === 0) return;
  const posRows = rowsState.value.map((r) => cols.map((c) => r.currentValues[c.name] ?? null));
  const stem = `${props.table}_page${currentPage.value}`;
  if (format === "csv") {
    triggerTextFileDownload(
      serializeRowsToCsv(cols, posRows, true),
      sanitizeExportFileName(stem, "csv"),
      "text/csv;charset=utf-8",
    );
  } else {
    triggerTextFileDownload(
      serializeRowsToJson(cols, posRows),
      sanitizeExportFileName(stem, "json"),
      "application/json;charset=utf-8",
    );
  }
}

// Uncommitted Transaction / Dirty Edits Close Guard
async function confirmBeforeClose(): Promise<boolean> {
  if (!activeTx.value && !changeset.value.hasChanges) return true;
  return new Promise<boolean>((resolve) => {
    closeGuardResolver = resolve;
    closeGuardOpen.value = true;
  });
}

async function handleRollbackAndClose(): Promise<void> {
  closeGuardOpen.value = false;
  if (activeTx.value) {
    await handleRollbackTransaction();
  }
  const r = closeGuardResolver;
  closeGuardResolver = null;
  r?.(true);
}

function handleKeepOpen(): void {
  closeGuardOpen.value = false;
  const r = closeGuardResolver;
  closeGuardResolver = null;
  r?.(false);
}

defineExpose({
  hasUncommittedState: () => Boolean(activeTx.value || changeset.value.hasChanges),
  confirmBeforeClose,
  reload: () => fetchTableRows("refresh"),
});

watch(
  () => [props.initialFilterColumn, props.initialFilterValue] as const,
  ([col, val]) => {
    if (col && val !== undefined) {
      const op: FilterOperatorCode = val === null ? "isNull" : "eq";
      const cond = createFilterCondition(col, op, val === null ? "" : String(val));
      const grp = createEmptyFilterGroup("AND");
      grp.children.push(cond);
      filterTreeDraft.value = grp;
      appliedFilterTree.value = cloneFilterGroup(grp);
      filterPanelOpen.value = true;
    }
  },
  { immediate: true },
);

onMounted(async () => {
  loadingStage.value = "open";
  loadingRows.value = true;
  await loadSavedTableConfig();
  await fetchTableRows("open");
});

onBeforeUnmount(() => {
  configLoadAbortController?.abort();
  activeBrowseAbortController?.abort();
  stopTxTimer();
  if (isWorkbenchBusy.value) {
    emit("loading-change", false);
  }
  if (activeTx.value) {
    void props.dataApi
      .rollbackTransaction({ transactionId: activeTx.value.transactionId })
      .catch(() => undefined);
  }
});
</script>

<template>
  <section
    class="dw-root"
    :aria-label="dt('数据浏览工作台')"
    data-testid="table-data-workbench-pane"
    @click="closeFloatingPopovers"
    @keydown="handleWorkbenchKeydown"
  >
    <!-- 1. Cleanly Partitioned Top Workbench Toolbar -->
    <div class="dw-toolbar">
      <!-- Left Core Status & Action Zone: Transaction + Save Changes (N) / Preview SQL / Discard -->
      <div class="dw-toolbar-group">
        <template v-if="!activeTx">
          <select
            v-model="txIsolation"
            class="db-compact-select"
            :disabled="props.readOnly || txBusy"
            :aria-label="dt('事务隔离级别')"
          >
            <option value="default">{{ dt("数据库默认") }}</option>
            <option value="readCommitted">{{ dt("读已提交") }}</option>
            <option value="repeatableRead">{{ dt("可重复读") }}</option>
            <option value="serializable">{{ dt("串行化") }}</option>
            <option value="readUncommitted">{{ dt("读未提交") }}</option>
          </select>

          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="props.readOnly || txBusy"
            data-testid="btn-begin-transaction"
            @click="handleBeginTransaction"
          >
            <span>{{ dt("开始事务") }}</span>
          </button>
        </template>

        <div v-else class="dw-tx-strip dw-tabular" data-testid="tx-active-badge">
          <span class="dw-tx-badge">
            <span class="dw-tx-dot" />
            <span>{{ dt("事务中") }} {{ txTimerFormatted }}</span>
          </span>

          <button
            type="button"
            class="button db-toolbar-btn dw-btn-commit"
            :disabled="txBusy || mutateBusy"
            data-testid="btn-commit-transaction"
            @click="handleCommitTransaction"
          >
            <Check :size="14" />
            <span>{{ dt("提交") }}</span>
          </button>

          <button
            type="button"
            class="button db-toolbar-btn dw-btn-rollback"
            :disabled="txBusy || mutateBusy"
            data-testid="btn-rollback-transaction"
            @click="handleRollbackTransaction"
          >
            <RotateCcw :size="14" />
            <span>{{ dt("回滚") }}</span>
          </button>
        </div>

        <!-- Staged Inline Edits Prominent Primary Save CTA + SQL Preview + Discard -->
        <template v-if="changeset.hasChanges">
          <span class="dw-divider" />

          <button
            type="button"
            class="button db-toolbar-btn primary dw-tabular"
            :disabled="props.readOnly || mutateBusy"
            :title="dt('保存修改 (Ctrl+S)')"
            data-testid="btn-toolbar-save-changes"
            @click="handleApplyMutations"
          >
            <Loader2 v-if="mutateBusy" :size="14" class="db-spin" />
            <Save v-else :size="14" />
            <span>{{ dt("保存修改") }} ({{ changeset.totalDirtyCount }})</span>
          </button>

          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="mutateBusy"
            data-testid="btn-toolbar-preview-sql"
            @click="handleOpenMutateSqlPreview"
          >
            <FileCode2 :size="14" />
            <span>{{ dt("预览 SQL") }}</span>
          </button>

          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="mutateBusy"
            data-testid="btn-toolbar-discard-changes"
            @click="handleDiscardChanges"
          >
            <X :size="14" />
            <span>{{ dt("放弃") }}</span>
          </button>
        </template>
      </div>

      <!-- Right On-Demand Panel Switch Zone -->
      <div class="dw-toolbar-group">
        <!-- Filter Toggle -->
        <button
          type="button"
          class="button db-toolbar-btn dw-toggle-btn"
          :class="{ 'is-active': filterPanelOpen || activeFilterCount > 0 }"
          data-testid="btn-toggle-filter-sort"
          @click="filterPanelOpen = !filterPanelOpen"
        >
          <Filter :size="14" />
          <span>{{ dt("筛选") }}</span>
          <span v-if="activeFilterCount > 0" class="db-count-pill">
            {{ activeFilterCount }}
          </span>
        </button>

        <!-- Columns & Sort Right Slide-Over Drawer Toggle -->
        <button
          type="button"
          class="button db-toolbar-btn dw-toggle-btn"
          :class="{ 'is-active': columnsDrawerOpen || activeSortCount > 0 }"
          data-testid="btn-toggle-columns-config"
          @click="toggleColumnsDrawer"
        >
          <Columns3 :size="14" />
          <span>{{ dt("列与排序") }}</span>
          <span v-if="activeSortCount > 0" class="db-count-pill">
            {{ activeSortCount }}
          </span>
          <span v-else-if="hiddenColumns.length > 0" class="db-count-pill">
            {{ visibleColumns.length }}/{{ columnsMeta.length }}
          </span>
        </button>

        <!-- Cell Editor Dock Toggle -->
        <button
          type="button"
          class="button db-toolbar-btn dw-toggle-btn"
          :class="{ 'is-active': cellDockOpen }"
          data-testid="btn-toggle-cell-editor"
          @click="cellDockOpen = !cellDockOpen"
        >
          <PanelBottomOpen :size="14" />
          <span>{{ dt("单元格编辑器") }}</span>
        </button>

        <!-- Data Analysis Right Drawer Toggle -->
        <button
          type="button"
          class="button db-toolbar-btn dw-toggle-btn"
          :class="{ 'is-active': analysisDrawerOpen }"
          data-testid="btn-toggle-data-analysis"
          @click="toggleAnalysisDrawer"
        >
          <BarChart3 :size="14" />
          <span>{{ dt("数据分析") }}</span>
        </button>

        <!-- More Menu (Table Profiles / Import / Export / Generate SELECT) -->
        <div class="dw-popover-anchor">
          <button
            type="button"
            class="button db-toolbar-btn dw-toggle-btn"
            :class="{ 'is-active': moreMenuOpen || Boolean(activeProfileId) }"
            data-testid="btn-toggle-more-tools"
            @click.stop="
              limitPopoverOpen = false;
              moreMenuOpen = !moreMenuOpen;
            "
          >
            <MoreHorizontal :size="14" />
            <span>{{ dt("更多") }}</span>
            <span v-if="activeProfileId" class="db-count-pill">
              {{ activeProfileName }}
            </span>
          </button>

          <div v-if="moreMenuOpen" class="dw-popover is-right" @click.stop>
            <!-- Table Profiles Section -->
            <div class="dw-popover-head">
              <span class="dw-popover-title">
                <Bookmark :size="14" style="display: inline; vertical-align: -2px" />
                {{ dt("表配置文件") }} ({{ activeProfileName }})
              </span>
              <button
                type="button"
                class="db-mini-icon-btn"
                :aria-label="dt('关闭配置文件面板')"
                @click="moreMenuOpen = false"
              >
                <X :size="14" />
              </button>
            </div>

            <div class="dw-menu-list">
              <button
                type="button"
                class="dw-menu-item"
                :class="{ 'is-active': !activeProfileId }"
                @click="handleSwitchProfile(null)"
              >
                <span>{{ dt("默认视图") }}</span>
              </button>

              <div
                v-for="prof in profiles"
                :key="prof.id"
                class="dw-menu-item"
                :class="{ 'is-active': activeProfileId === prof.id }"
              >
                <button
                  type="button"
                  class="table-row-action dw-menu-item-left"
                  @click="handleSwitchProfile(prof)"
                >
                  <span>{{ prof.name }}</span>
                </button>
                <button
                  type="button"
                  class="db-mini-icon-btn is-danger"
                  :aria-label="dt('删除此配置文件')"
                  @click="handleDeleteProfile(prof.id)"
                >
                  <Trash2 :size="14" />
                </button>
              </div>
            </div>

            <div class="dw-col-config-section">
              <div class="dw-toolbar-group">
                <input
                  v-model="newProfileName"
                  type="text"
                  class="db-compact-input"
                  style="flex: 1"
                  :placeholder="dt('输入配置方案名称（如：近7天活跃用户）…')"
                  :aria-label="dt('配置文件名称')"
                  @keydown.enter.prevent="handleSaveNewProfile"
                />
                <button
                  type="button"
                  class="button db-toolbar-btn primary"
                  @click="handleSaveNewProfile"
                >
                  <span>{{ dt("保存配置") }}</span>
                </button>
              </div>
            </div>

            <div class="dw-context-sep" />

            <!-- Import / Export / Generate SELECT Section -->
            <span class="dw-section-caption">{{ dt("数据导入与导出") }}</span>
            <div class="dw-menu-list">
              <button
                type="button"
                class="dw-menu-item"
                :disabled="props.readOnly"
                @click="
                  moreMenuOpen = false;
                  emit('open-import-wizard', {
                    database: props.database ?? null,
                    schema: props.schema ?? null,
                    table: props.table,
                  });
                "
              >
                <span class="dw-menu-item-left">
                  <Upload :size="14" />
                  <span>{{ dt("导入数据到此表") }}</span>
                </span>
              </button>

              <button
                type="button"
                class="dw-menu-item"
                @click="
                  moreMenuOpen = false;
                  emit('open-export-wizard', {
                    database: props.database ?? null,
                    schema: props.schema ?? null,
                    table: props.table,
                  });
                "
              >
                <span class="dw-menu-item-left">
                  <Download :size="14" />
                  <span>{{ dt("导出当前表数据") }}</span>
                </span>
              </button>

              <button type="button" class="dw-menu-item" @click="exportCurrentPageLocal('csv')">
                <span class="dw-menu-item-left">
                  <Download :size="14" />
                  <span>{{ dt("导出当前页为CSV") }}</span>
                </span>
              </button>

              <button type="button" class="dw-menu-item" @click="exportCurrentPageLocal('json')">
                <span class="dw-menu-item-left">
                  <Download :size="14" />
                  <span>{{ dt("导出当前页为JSON") }}</span>
                </span>
              </button>

              <button
                type="button"
                class="dw-menu-item"
                @click="
                  moreMenuOpen = false;
                  emit(
                    'open-select-sql',
                    visibleColumns.map((c) => c.name),
                  );
                "
              >
                <span class="dw-menu-item-left">
                  <FileCode2 :size="14" />
                  <span>{{ dt("生成SELECT查询") }}</span>
                </span>
              </button>
            </div>
          </div>
        </div>
      </div>
    </div>

    <!-- 2. Collapsible Navicat 18 Token-Pill Filter & Synced Multi-Column Sort Bar -->
    <FilterSortBuilder
      v-if="filterPanelOpen"
      :filter-tree="filterTreeDraft"
      :sorts="sortsDraft"
      :columns="orderedAllColumns"
      :engine="props.engine"
      :busy="mutateBusy"
      @update:filter-tree="filterTreeDraft = $event"
      @update:sorts="sortsDraft = $event"
      @sort-change="handleBuilderSortSync"
      @apply="handleApplyFilterAndSort"
      @reset="handleResetFilterAndSort"
    />

    <!-- 3. Main Split Workspace: Data Stage + 4-in-1 Cell Editor Dock + Slide-Over Drawers -->
    <div
      class="dw-body-split"
      :class="cellDockPlacement === 'right' ? 'is-dock-right' : 'is-dock-bottom'"
    >
      <div ref="stageRef" class="dw-data-stage" tabindex="-1">
        <!-- Prominent Fluent Semi-Transparent Loading Overlay -->
        <div
          v-if="loadingRows || mutateBusy"
          class="dw-loading-overlay"
          role="status"
          aria-busy="true"
          aria-live="polite"
          data-testid="table-loading-overlay"
        >
          <div class="dw-loading-card">
            <Loader2 :size="20" class="db-spin dw-loading-spinner" />
            <span>{{ loadingOverlayText }}</span>
          </div>
        </div>

        <!-- Centered Error Card when Loading Fails with No Data (Never Blank!) -->
        <div
          v-else-if="loadError && columnsMeta.length === 0 && rowsState.length === 0"
          class="dw-error-stage"
          role="alert"
          data-testid="table-load-error-card"
        >
          <div class="dw-error-card">
            <AlertCircle :size="24" class="dw-error-icon" />
            <strong class="dw-error-title">{{ dt("读取表数据失败") }}</strong>
            <p class="dw-error-desc">{{ loadError }}</p>
            <button
              type="button"
              class="button primary"
              data-testid="btn-retry-load-table"
              @click="fetchTableRows('open')"
            >
              <RefreshCw :size="14" />
              <span>{{ dt("重新加载") }}</span>
            </button>
          </div>
        </div>

        <!-- Mode A: Virtualized Data Grid with 3-Line Configurable Rich Header + Direct Header Sort -->
        <div v-show="viewMode === 'grid'" class="dw-grid-container">
          <DataGrid>
            <template #colHeader="{ column }">
              <div
                v-if="columnByFieldKey.get(column.field)"
                class="dw-rich-th"
                :class="{
                  'is-drag-over': dragOverColName === columnByFieldKey.get(column.field)?.name,
                }"
                draggable="true"
                :title="dt('拖拽列头调整字段显示顺序')"
                @dragstart="handleColDragStart(columnByFieldKey.get(column.field)!.name)"
                @dragover.prevent="handleColDragOver(columnByFieldKey.get(column.field)!.name)"
                @drop.prevent="handleColDrop(columnByFieldKey.get(column.field)!.name)"
                @dragend="handleColDragEnd"
              >
                <!-- Line 1: Field Name + PK / FK Badges + Dedicated Direct Sort Button -->
                <div class="dw-th-line-name">
                  <template v-if="headerDisplay.showFieldName">
                    <span
                      v-if="columnByFieldKey.get(column.field)!.isPrimaryKey"
                      class="dw-key-badge is-pk"
                      :title="dt('主键字段')"
                    >
                      🔑{{
                        columnByFieldKey.get(column.field)!.primaryKeyOrder
                          ? columnByFieldKey.get(column.field)!.primaryKeyOrder
                          : ""
                      }}
                    </span>
                    <span
                      v-if="columnByFieldKey.get(column.field)!.isForeignKey"
                      class="dw-key-badge is-fk"
                      :title="`${dt('外键引用')}: ${columnByFieldKey.get(column.field)!.fkTargetTable ?? ''}.${columnByFieldKey.get(column.field)!.fkTargetColumn ?? ''}`"
                    >
                      🔗
                    </span>
                    <span class="dw-th-col-text" :title="columnByFieldKey.get(column.field)!.name">
                      {{ columnByFieldKey.get(column.field)!.name }}
                    </span>
                  </template>

                  <button
                    type="button"
                    class="dw-th-sort-btn dw-tabular"
                    :class="{
                      'is-sorted':
                        getColSort(columnByFieldKey.get(column.field)!.name).direction !== null,
                    }"
                    draggable="false"
                    :aria-label="dt('排序方式')"
                    :title="dt('点击切换升序/降序/取消排序（按住 Shift 点击叠加多列排序）')"
                    data-testid="btn-col-header-sort"
                    @mousedown.stop
                    @dragstart.stop.prevent
                    @click.stop="
                      handleHeaderSortClick($event, columnByFieldKey.get(column.field)!.name)
                    "
                  >
                    <ArrowUp
                      v-if="
                        getColSort(columnByFieldKey.get(column.field)!.name).direction === 'asc'
                      "
                      :size="14"
                    />
                    <ArrowDown
                      v-else-if="
                        getColSort(columnByFieldKey.get(column.field)!.name).direction === 'desc'
                      "
                      :size="14"
                    />
                    <ArrowUpDown v-else :size="14" class="dw-th-sort-idle" />
                    <span
                      v-if="
                        getColSort(columnByFieldKey.get(column.field)!.name).priority !== null &&
                        getColSort(columnByFieldKey.get(column.field)!.name).totalActive > 1
                      "
                      class="dw-th-sort-num"
                    >
                      {{ getColSort(columnByFieldKey.get(column.field)!.name).priority }}
                    </span>
                  </button>
                </div>

                <!-- Line 2: Semantic Type Icon + Data Type -->
                <div v-if="headerDisplay.showDataType" class="dw-th-line-type">
                  <span class="dw-type-symbol">
                    {{
                      resolveSemanticTypeBadge(columnByFieldKey.get(column.field)!.dataType).symbol
                    }}
                  </span>
                  <span
                    class="dw-th-type-text"
                    :title="columnByFieldKey.get(column.field)!.dataType"
                  >
                    {{ columnByFieldKey.get(column.field)!.dataType }}
                  </span>
                </div>

                <!-- Line 3: Column Description / Comment -->
                <div
                  v-if="headerDisplay.showComment && columnByFieldKey.get(column.field)!.comment"
                  class="dw-th-line-comment"
                  :title="columnByFieldKey.get(column.field)!.comment ?? ''"
                >
                  {{ columnByFieldKey.get(column.field)!.comment }}
                </div>
              </div>
              <span v-else>{{ column.title }}</span>
            </template>

            <!-- Grid Data Cell: Reactive In-Place Direct Edit, Bool Select, NULL Quick Btn, FK Drill-Down -->
            <template #cell="{ row, column }">
              <div
                v-if="rowsState[row.__rowIndex] && columnByFieldKey.get(column.field)"
                class="dw-cell-box"
                :class="{
                  'is-dirty': isWorkbenchCellDirty(
                    rowsState[row.__rowIndex]!,
                    columnByFieldKey.get(column.field)!.name,
                  ),
                  'is-active-cell':
                    selectedRowKey === row.__rowKey &&
                    selectedColumnName === columnByFieldKey.get(column.field)!.name,
                  'is-editing':
                    editingCell?.rowKey === row.__rowKey &&
                    editingCell?.columnName === columnByFieldKey.get(column.field)!.name,
                }"
                :title="props.readOnly ? undefined : dt('双击编辑单元格')"
                @click="selectCell(row.__rowKey, columnByFieldKey.get(column.field)!.name, true)"
                @dblclick.stop="
                  startInlineCellEdit(
                    rowsState[row.__rowIndex]!,
                    columnByFieldKey.get(column.field)!.name,
                  )
                "
                @contextmenu.prevent.stop="
                  openCellContextMenu(
                    $event,
                    row.__rowKey,
                    columnByFieldKey.get(column.field)!.name,
                  )
                "
              >
                <!-- Smooth In-Place Editor -->
                <div
                  v-if="
                    editingCell &&
                    editingCell.rowKey === row.__rowKey &&
                    editingCell.columnName === columnByFieldKey.get(column.field)!.name
                  "
                  class="dw-inline-edit-wrap"
                  @mousedown.stop
                  @click.stop
                  @dblclick.stop
                >
                  <!-- Boolean Column Intuitive Dropdown (true / false / NULL) -->
                  <select
                    v-if="editingCell.isBoolean"
                    ref="inlineInputEl"
                    v-inline-focus
                    v-model="editingCell.boolSelect"
                    class="dw-cell-inline-select dw-mono"
                    :aria-label="dt('选择布尔值或NULL')"
                    data-testid="inline-cell-bool-select"
                    @keydown.enter.prevent.stop="commitInlineCellEditSync(true)"
                    @keydown.esc.prevent.stop="cancelInlineCellEdit"
                    @keydown.tab.prevent.stop="handleInlineEditTab($event.shiftKey)"
                    @keydown.stop
                    @blur="commitInlineCellEditSync(false)"
                  >
                    <option value="true">true</option>
                    <option value="false">false</option>
                    <option value="__NULL__">NULL</option>
                  </select>

                  <!-- Regular Column Input + Compact NULL Clear Button -->
                  <template v-else>
                    <input
                      ref="inlineInputEl"
                      v-inline-focus
                      v-model="editingCell.draft"
                      type="text"
                      class="dw-cell-inline-input"
                      :placeholder="editingCell.isNull ? 'NULL' : ''"
                      :aria-label="columnByFieldKey.get(column.field)!.name"
                      data-testid="inline-cell-input"
                      @input="editingCell.isNull = false"
                      @keydown.enter.prevent.stop="commitInlineCellEditSync(true)"
                      @keydown.esc.prevent.stop="cancelInlineCellEdit"
                      @keydown.tab.prevent.stop="handleInlineEditTab($event.shiftKey)"
                      @keydown.stop
                      @blur="commitInlineCellEditSync(false)"
                    />
                    <button
                      type="button"
                      class="dw-inline-null-btn dw-mono"
                      :class="{ 'is-active': editingCell.isNull }"
                      :title="dt('设为 NULL')"
                      :aria-label="dt('设为 NULL')"
                      data-testid="btn-inline-cell-null"
                      @mousedown.prevent.stop="commitInlineCellNull"
                    >
                      NULL
                    </button>
                  </template>
                </div>

                <!-- Standard Cell Display (Reads directly from reactive rowsState!) -->
                <template v-else>
                  <div class="dw-cell-val">
                    <span
                      v-if="
                        rowsState[row.__rowIndex]!.currentValues[
                          columnByFieldKey.get(column.field)!.name
                        ] === null ||
                        rowsState[row.__rowIndex]!.currentValues[
                          columnByFieldKey.get(column.field)!.name
                        ] === undefined
                      "
                      class="db-null-badge dw-mono"
                    >
                      NULL
                    </span>
                    <span
                      v-else-if="
                        typeof rowsState[row.__rowIndex]!.currentValues[
                          columnByFieldKey.get(column.field)!.name
                        ] === 'number' ||
                        typeof rowsState[row.__rowIndex]!.currentValues[
                          columnByFieldKey.get(column.field)!.name
                        ] === 'boolean'
                      "
                      class="dw-mono dw-tabular"
                    >
                      {{
                        String(
                          rowsState[row.__rowIndex]!.currentValues[
                            columnByFieldKey.get(column.field)!.name
                          ],
                        )
                      }}
                    </span>
                    <span v-else class="db-cell-text">
                      {{
                        rowsState[row.__rowIndex]!.currentValues[
                          columnByFieldKey.get(column.field)!.name
                        ]
                      }}
                    </span>
                  </div>

                  <span
                    v-if="
                      isCellLikelyTruncated(
                        rowsState[row.__rowIndex]!.currentValues[
                          columnByFieldKey.get(column.field)!.name
                        ] ?? null,
                      )
                    "
                    class="db-tag"
                    data-tone="warning"
                  >
                    {{ dt("已截断大字段") }}
                  </span>

                  <!-- Foreign Key One-Click Drill-Down Button -->
                  <button
                    v-if="
                      columnByFieldKey.get(column.field)!.isForeignKey &&
                      columnByFieldKey.get(column.field)!.fkTargetTable &&
                      rowsState[row.__rowIndex]!.currentValues[
                        columnByFieldKey.get(column.field)!.name
                      ] !== null &&
                      rowsState[row.__rowIndex]!.currentValues[
                        columnByFieldKey.get(column.field)!.name
                      ] !== undefined
                    "
                    type="button"
                    class="dw-fk-jump-btn"
                    :aria-label="dt('点击穿透查看父表关联记录')"
                    :title="`${dt('点击穿透查看父表关联记录')}: ${columnByFieldKey.get(column.field)!.fkTargetTable}`"
                    data-testid="btn-fk-drilldown"
                    @click.stop="
                      handleForeignKeyDrilldown(
                        columnByFieldKey.get(column.field)!,
                        rowsState[row.__rowIndex]!.currentValues[
                          columnByFieldKey.get(column.field)!.name
                        ] ?? null,
                      )
                    "
                  >
                    <ArrowUpRight :size="14" />
                  </button>
                </template>
              </div>
            </template>
          </DataGrid>
        </div>

        <!-- Mode B: Single-Record Two-Column Detail Form View -->
        <div
          v-if="viewMode === 'form'"
          class="dw-form-view"
          :aria-label="dt('单记录表单详情编辑')"
          data-testid="workbench-form-view"
        >
          <div class="dw-form-nav dw-tabular">
            <div class="dw-toolbar-group">
              <button
                type="button"
                class="db-icon-btn"
                :disabled="formRecordIndex <= 0"
                :aria-label="dt('首条记录')"
                @click="formRecordIndex = 0"
              >
                <ChevronFirst :size="14" />
              </button>
              <button
                type="button"
                class="db-icon-btn"
                :disabled="formRecordIndex <= 0"
                :aria-label="dt('上一条记录')"
                @click="formRecordIndex = Math.max(0, formRecordIndex - 1)"
              >
                <ChevronLeft :size="14" />
              </button>
              <span class="db-stat-chip">
                {{ dt("当前记录") }}
                {{ rowsState.length > 0 ? formRecordIndex + 1 : 0 }} / {{ rowsState.length }}
              </span>
              <button
                type="button"
                class="db-icon-btn"
                :disabled="formRecordIndex >= rowsState.length - 1"
                :aria-label="dt('下一条记录')"
                @click="formRecordIndex = Math.min(rowsState.length - 1, formRecordIndex + 1)"
              >
                <ChevronRight :size="14" />
              </button>
              <button
                type="button"
                class="db-icon-btn"
                :disabled="formRecordIndex >= rowsState.length - 1"
                :aria-label="dt('末条记录')"
                @click="formRecordIndex = Math.max(0, rowsState.length - 1)"
              >
                <ChevronLast :size="14" />
              </button>
            </div>

            <div v-if="formCurrentRow" class="dw-toolbar-group">
              <span v-if="formCurrentRow.isInserted" class="db-pill" data-tone="success">
                {{ dt("新增草稿记录") }}
              </span>
              <span v-else-if="formCurrentRow.isDeleted" class="db-pill" data-tone="danger">
                {{ dt("已标记删除") }}
              </span>
              <span
                v-else-if="isWorkbenchRowModified(formCurrentRow, columnsMeta)"
                class="db-pill"
                data-tone="warning"
              >
                {{ dt("已修改") }}
              </span>
            </div>
          </div>

          <div v-if="formCurrentRow" class="dw-form-scroll">
            <div class="dw-form-grid">
              <div
                v-for="col in visibleColumns"
                :key="col.name"
                class="dw-form-card"
                :class="{ 'is-dirty': isWorkbenchCellDirty(formCurrentRow, col.name) }"
                @click="selectCell(formCurrentRow.rowKey, col.name)"
              >
                <div class="dw-form-card-head">
                  <div class="dw-form-col-title dw-mono">
                    <span v-if="col.isPrimaryKey" class="dw-key-badge is-pk">🔑</span>
                    <span v-if="col.isForeignKey" class="dw-key-badge is-fk">🔗</span>
                    <span>{{ col.name }}</span>
                    <span class="dw-type-symbol">
                      {{ resolveSemanticTypeBadge(col.dataType).symbol }}
                    </span>
                    <small class="db-muted-text">{{ col.dataType }}</small>
                  </div>

                  <div class="dw-form-card-actions">
                    <button
                      v-if="
                        col.isForeignKey &&
                        col.fkTargetTable &&
                        formCurrentRow.currentValues[col.name] !== null
                      "
                      type="button"
                      class="table-row-action"
                      @click.stop="
                        handleForeignKeyDrilldown(
                          col,
                          formCurrentRow.currentValues[col.name] ?? null,
                        )
                      "
                    >
                      {{ col.fkTargetTable }}
                    </button>

                    <button
                      type="button"
                      class="table-row-action"
                      :disabled="props.readOnly"
                      @click.stop="applyCellValueByKey(formCurrentRow.rowKey, col.name, null)"
                    >
                      NULL
                    </button>

                    <button
                      type="button"
                      class="table-row-action"
                      @click.stop="
                        selectCell(formCurrentRow.rowKey, col.name);
                        cellDockOpen = true;
                      "
                    >
                      {{ dt("打开四合一编辑器") }}
                    </button>
                  </div>
                </div>

                <p v-if="col.comment" class="dw-form-comment">{{ col.comment }}</p>

                <select
                  v-if="isBooleanColumnType(col.dataType)"
                  class="db-compact-select dw-mono"
                  :disabled="props.readOnly || formCurrentRow.isDeleted"
                  :aria-label="col.name"
                  :value="
                    formCurrentRow.currentValues[col.name] === null ||
                    formCurrentRow.currentValues[col.name] === undefined
                      ? '__NULL__'
                      : formCurrentRow.currentValues[col.name] === true ||
                          String(formCurrentRow.currentValues[col.name]).toLowerCase() === 'true'
                        ? 'true'
                        : 'false'
                  "
                  @change="
                    applyCellValueByKey(
                      formCurrentRow.rowKey,
                      col.name,
                      ($event.target as HTMLSelectElement).value === '__NULL__'
                        ? null
                        : ($event.target as HTMLSelectElement).value === 'true',
                    )
                  "
                >
                  <option value="true">true</option>
                  <option value="false">false</option>
                  <option value="__NULL__">NULL</option>
                </select>

                <input
                  v-else
                  type="text"
                  class="db-compact-input dw-mono"
                  :value="
                    formCurrentRow.currentValues[col.name] === null ||
                    formCurrentRow.currentValues[col.name] === undefined
                      ? ''
                      : String(formCurrentRow.currentValues[col.name])
                  "
                  :placeholder="formCurrentRow.currentValues[col.name] === null ? 'NULL' : ''"
                  :readonly="props.readOnly || formCurrentRow.isDeleted"
                  :aria-label="col.name"
                  @input="
                    applyCellValueByKey(
                      formCurrentRow.rowKey,
                      col.name,
                      coerceEditedTextToCellValue(($event.target as HTMLInputElement).value, col),
                    )
                  "
                />
              </div>
            </div>
          </div>

          <div v-else class="db-pane-placeholder">
            {{ dt("暂无记录可展示") }} {{ dt("可点击底部 + 新增记录，或调整筛选条件后刷新。") }}
          </div>
        </div>
      </div>

      <!-- 4. 4-in-1 Docked Cell Editor (Bottom or Right) -->
      <CellEditorDock
        v-if="cellDockOpen"
        :selection="activeCellEditorSelection"
        :placement="cellDockPlacement"
        :data-api="props.dataApi"
        :target="props.target"
        :database="props.database"
        :schema="props.schema"
        :table="props.table"
        :transaction-id="activeTx?.transactionId ?? null"
        :read-only="props.readOnly"
        @update:placement="cellDockPlacement = $event"
        @apply-value="applyCellValueByKey($event.rowKey, $event.columnName, $event.value)"
        @close="cellDockOpen = false"
        @notify="(m, k) => emit('notify', m, k)"
      />

      <!-- 5. Independent Right Slide-Over Drawer: Columns, Rich Header & Direct Column Sort -->
      <aside
        v-if="columnsDrawerOpen"
        class="dw-drawer"
        :aria-label="dt('列与排序')"
        data-testid="columns-sort-drawer"
        @click.stop
      >
        <div class="dw-drawer-header">
          <div class="dw-toolbar-group">
            <Columns3 :size="16" />
            <h3 class="dw-drawer-title">{{ dt("列与排序") }}</h3>
            <span class="db-count-pill">
              {{ visibleColumns.length }}/{{ columnsMeta.length }}
            </span>
          </div>

          <button
            type="button"
            class="db-icon-btn"
            :aria-label="dt('关闭列与排序抽屉')"
            @click="columnsDrawerOpen = false"
          >
            <X :size="14" />
          </button>
        </div>

        <div class="dw-drawer-scroll">
          <!-- 3-Line Rich Header Independent Toggles -->
          <div class="dw-col-config-section">
            <span class="dw-section-caption">{{ dt("表头信息行显示") }}</span>
            <label class="dw-check-line">
              <input
                v-model="headerDisplay.showFieldName"
                type="checkbox"
                class="square-switch-input"
                @change="handleHeaderDisplayToggle"
              />
              <span>{{ dt("字段名（含主键/外键标识）") }}</span>
            </label>
            <label class="dw-check-line">
              <input
                v-model="headerDisplay.showDataType"
                type="checkbox"
                class="square-switch-input"
                @change="handleHeaderDisplayToggle"
              />
              <span>{{ dt("字段类型（含语义类型图标）") }}</span>
            </label>
            <label class="dw-check-line">
              <input
                v-model="headerDisplay.showComment"
                type="checkbox"
                class="square-switch-input"
                @change="handleHeaderDisplayToggle"
              />
              <span>{{ dt("字段说明 / 注释") }}</span>
            </label>
          </div>

          <!-- Visibility, Drag Reorder & Direct ASC/DESC Sort Toggles -->
          <div class="dw-col-config-section" style="flex: 1; min-height: 0">
            <div class="dw-filter-group-head">
              <span class="dw-section-caption">{{ dt("字段显隐与拖拽排序") }}</span>
              <div class="table-row-actions">
                <button
                  v-if="activeSortCount > 0"
                  type="button"
                  class="table-row-action"
                  @click="handleClearAllSorts"
                >
                  {{ dt("清除排序") }}
                </button>
                <button type="button" class="table-row-action" @click="showAllColumns">
                  {{ dt("全选显示") }}
                </button>
                <button type="button" class="table-row-action" @click="resetDefaultColumnOrder">
                  {{ dt("恢复默认列序") }}
                </button>
              </div>
            </div>

            <div class="dw-col-order-list is-drawer-list">
              <div
                v-for="col in orderedAllColumns"
                :key="col.name"
                class="dw-col-order-row"
                :class="{ 'is-drag-over': dragOverColName === col.name }"
                draggable="true"
                :title="dt('拖拽调整列顺序（自动持久化至本地表配置）')"
                data-testid="drawer-column-row"
                @dragstart="handleColDragStart(col.name)"
                @dragover.prevent="handleColDragOver(col.name)"
                @drop.prevent="handleColDrop(col.name)"
                @dragend="handleColDragEnd"
              >
                <label class="dw-check-line" style="min-width: 0; flex: 1">
                  <GripVertical :size="14" class="db-muted-icon" />
                  <input
                    type="checkbox"
                    class="square-switch-input"
                    :checked="isColumnVisible(col.name)"
                    @change="
                      toggleColumnVisibility(col.name, ($event.target as HTMLInputElement).checked)
                    "
                  />
                  <span class="dw-th-col-text dw-mono" :title="col.comment || col.name">
                    {{ col.name }}
                  </span>
                </label>

                <div class="dw-drawer-col-right">
                  <span class="dw-type-symbol" :title="col.dataType">
                    {{ resolveSemanticTypeBadge(col.dataType).symbol }}
                  </span>

                  <span
                    v-if="
                      getColSort(col.name).priority !== null && getColSort(col.name).totalActive > 1
                    "
                    class="dw-sort-priority-badge dw-tabular"
                  >
                    {{ getColSort(col.name).priority }}
                  </span>

                  <button
                    type="button"
                    class="dw-drawer-sort-btn"
                    :class="{ 'is-active': getColSort(col.name).direction === 'asc' }"
                    :aria-label="dt('升序排列')"
                    :title="dt('升序排列')"
                    data-testid="btn-drawer-sort-asc"
                    @click.stop="handleDrawerSortToggle(col.name, 'asc')"
                  >
                    <ArrowUp :size="14" />
                  </button>

                  <button
                    type="button"
                    class="dw-drawer-sort-btn"
                    :class="{ 'is-active': getColSort(col.name).direction === 'desc' }"
                    :aria-label="dt('降序排列')"
                    :title="dt('降序排列')"
                    data-testid="btn-drawer-sort-desc"
                    @click.stop="handleDrawerSortToggle(col.name, 'desc')"
                  >
                    <ArrowDown :size="14" />
                  </button>
                </div>
              </div>
            </div>
          </div>

          <!-- MySQL Physical Column Order Save Button -->
          <button
            v-if="props.engine === 'mysql'"
            type="button"
            class="button db-toolbar-btn primary"
            :disabled="props.readOnly || mysqlReorderBusy"
            data-testid="btn-mysql-physical-reorder"
            @click="openMysqlPhysicalReorderPreview"
          >
            <Database :size="14" />
            <span>{{ dt("将字段顺序保存至数据库表结构") }}</span>
          </button>
        </div>
      </aside>

      <!-- 6. Data Analysis Slide-Over Drawer -->
      <DataAnalysisDrawer
        :open="analysisDrawerOpen"
        :data-api="props.dataApi"
        :target="props.target"
        :database="props.database"
        :schema="props.schema"
        :table="props.table"
        :transaction-id="activeTx?.transactionId ?? null"
        :filter-tree="serializedAppliedFilter"
        @close="analysisDrawerOpen = false"
        @filter-by-value="quickFilterByCellValue($event.column, $event.value, false)"
        @notify="(m, k) => emit('notify', m, k)"
      />
    </div>

    <!-- 7. Bottom Navicat 18 CRUD Bar, Pagination, Estimated/Exact Count & Grid/Form Switcher -->
    <footer class="dw-bottom-bar dw-tabular">
      <div class="dw-bottom-left">
        <button
          type="button"
          class="dw-crud-btn"
          :disabled="props.readOnly || columnsMeta.length === 0"
          :aria-label="dt('新增行')"
          :title="dt('新增行')"
          data-testid="btn-crud-add-row"
          @click="handleInsertNewRow"
        >
          <Plus :size="14" />
        </button>

        <button
          type="button"
          class="dw-crud-btn"
          :disabled="props.readOnly || !selectedRowState"
          :aria-label="dt('标记删除选中行')"
          :title="dt('标记删除选中行')"
          data-testid="btn-crud-delete-row"
          @click="handleToggleDeleteSelectedRow"
        >
          <Minus :size="14" />
        </button>

        <button
          type="button"
          class="dw-crud-btn is-apply"
          :disabled="props.readOnly || !changeset.hasChanges || mutateBusy"
          :aria-label="dt('应用修改')"
          :title="dt('应用修改')"
          data-testid="btn-crud-apply"
          @click="handleApplyMutations"
        >
          <Check :size="14" />
        </button>

        <button
          v-if="changeset.hasChanges"
          type="button"
          class="dw-crud-btn"
          :disabled="mutateBusy"
          data-testid="btn-crud-preview-sql"
          @click="handleOpenMutateSqlPreview"
        >
          <FileCode2 :size="14" />
          <span>{{ dt("预览变更SQL") }}</span>
        </button>

        <button
          type="button"
          class="dw-crud-btn"
          :disabled="!changeset.hasChanges || mutateBusy"
          :aria-label="dt('放弃暂存修改')"
          :title="dt('放弃暂存修改')"
          data-testid="btn-crud-discard"
          @click="handleDiscardChanges"
        >
          <X :size="14" />
        </button>

        <button
          type="button"
          class="dw-crud-btn"
          :disabled="mutateBusy"
          :aria-label="dt('刷新数据')"
          :title="dt('刷新数据')"
          data-testid="btn-crud-refresh"
          @click="fetchTableRows('refresh')"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loadingRows }" />
        </button>

        <span v-if="changeset.hasChanges" class="db-pill" data-tone="warning">
          +{{ changeset.insertedCount }} / ~{{ changeset.updatedCount }} / -{{
            changeset.deletedCount
          }}
        </span>
      </div>

      <div class="dw-bottom-right">
        <!-- Pagination Navigation (Cancels in-flight request immediately on click!) -->
        <template v-if="limitConfig.limitEnabled">
          <button
            type="button"
            class="db-icon-btn"
            :disabled="currentPage <= 1"
            :aria-label="dt('第一页')"
            @click="goToPage(1)"
          >
            <ChevronFirst :size="14" />
          </button>
          <button
            type="button"
            class="db-icon-btn"
            :disabled="currentPage <= 1"
            :aria-label="dt('上一页')"
            @click="goToPage(currentPage - 1)"
          >
            <ChevronLeft :size="14" />
          </button>

          <span class="db-inline-control">
            <span>{{ dt("第") }}</span>
            <input
              type="number"
              class="dw-page-input dw-tabular"
              :min="1"
              :max="totalPages"
              :value="currentPage"
              :aria-label="dt('第')"
              @change="goToPage(Number(($event.target as HTMLInputElement).value))"
            />
            <span
              >{{ dt("页") }} / {{ totalPages }}{{ !totalIsExact && hasMoreRows ? "+" : "" }}</span
            >
          </span>

          <button
            type="button"
            class="db-icon-btn"
            :disabled="currentPage >= totalPages && !hasMoreRows"
            :aria-label="dt('下一页')"
            @click="goToPage(currentPage + 1)"
          >
            <ChevronRight :size="14" />
          </button>
          <button
            type="button"
            class="db-icon-btn"
            :disabled="currentPage >= totalPages"
            :aria-label="dt('最后一页')"
            @click="goToPage(totalPages)"
          >
            <ChevronLast :size="14" />
          </button>
        </template>

        <!-- Estimated (`约 N 行`) / Exact Total Row Count + On-Demand Spinning `精确计数` Button -->
        <span class="db-stat-chip" data-testid="table-row-count-chip">
          {{ totalIsExact ? dt("共") : dt("约") }} {{ totalRows }} {{ dt("行") }} ·
          {{ durationMs }} ms
        </span>

        <button
          v-if="!totalIsExact"
          type="button"
          class="button db-toolbar-btn"
          :disabled="countingExact"
          :title="dt('计算精确总行数')"
          data-testid="btn-count-exact-total"
          @click="handleCountExactTotal"
        >
          <Loader2 v-if="countingExact" :size="14" class="db-spin" />
          <span>{{ countingExact ? dt("统计中…") : dt("精确计数") }}</span>
        </button>

        <!-- Row Limit / Max Data Cap Configuration Popover -->
        <div class="dw-popover-anchor">
          <button
            type="button"
            class="button db-toolbar-btn dw-toggle-btn"
            :class="{ 'is-active': limitPopoverOpen }"
            :title="dt('限制记录 / 最多数据量')"
            data-testid="btn-limit-settings"
            @click.stop="
              moreMenuOpen = false;
              limitPopoverOpen = !limitPopoverOpen;
            "
          >
            <Settings :size="14" />
            <span>
              {{
                limitConfig.limitEnabled
                  ? `${effectivePageSize} / ${limitConfig.maxRows}`
                  : dt("无限制")
              }}
            </span>
          </button>

          <div v-if="limitPopoverOpen" class="dw-popover is-right is-up" @click.stop>
            <div class="dw-popover-head">
              <span class="dw-popover-title">{{ dt("限制记录 / 最多数据量") }}</span>
              <button
                type="button"
                class="db-mini-icon-btn"
                :aria-label="dt('关闭配置文件面板')"
                @click="limitPopoverOpen = false"
              >
                <X :size="14" />
              </button>
            </div>

            <label class="dw-check-line">
              <input
                v-model="limitConfig.limitEnabled"
                type="checkbox"
                class="square-switch-input"
              />
              <span>{{ dt("限制记录") }}</span>
            </label>

            <div class="dw-col-config-section">
              <span class="dw-section-caption">{{ dt("每页显示行数") }}</span>
              <div class="dw-preset-chips">
                <button
                  v-for="preset in ROW_LIMIT_PRESETS"
                  :key="preset"
                  type="button"
                  class="dw-preset-chip dw-tabular"
                  :class="{
                    'is-active': limitConfig.limitEnabled && limitConfig.pageSize === preset,
                  }"
                  @click="selectLimitPreset(preset)"
                >
                  {{ preset }}
                </button>
              </div>
              <input
                v-model.number="limitConfig.pageSize"
                type="number"
                min="1"
                :max="MAX_ROW_LIMIT_CAP"
                class="db-compact-input dw-tabular"
                :disabled="!limitConfig.limitEnabled"
                :aria-label="dt('每页显示行数')"
              />
            </div>

            <label class="db-field">
              <span>{{ dt("单次最多数据量（上限 50,000）") }}</span>
              <input
                v-model.number="limitConfig.maxRows"
                type="number"
                min="1"
                :max="MAX_ROW_LIMIT_CAP"
                class="dw-tabular"
              />
            </label>

            <label class="dw-check-line">
              <input
                v-model="limitConfig.includeTotalCount"
                type="checkbox"
                class="square-switch-input"
              />
              <span>{{ dt("自动统计精确总行数") }}</span>
            </label>
            <small class="db-muted-text">
              {{ dt("大表建议关闭自动 COUNT(*)，按需点击“计算精确总行数”以避免慢查询。") }}
            </small>

            <button
              type="button"
              class="button db-toolbar-btn primary"
              data-testid="btn-apply-limit"
              @click="applyLimitSettings"
            >
              <span>{{ dt("应用行数设置") }}</span>
            </button>
          </div>
        </div>

        <!-- Grid View <-> Form View One-Click Switcher -->
        <div
          class="db-segmented"
          role="group"
          :aria-label="dt('视图模式切换')"
          data-testid="view-mode-switcher"
        >
          <button
            type="button"
            class="db-segment-btn"
            :class="{ 'is-active': viewMode === 'grid' }"
            :title="dt('网格视图')"
            @click="viewMode = 'grid'"
          >
            <LayoutGrid :size="14" />
            <span>{{ dt("网格视图") }}</span>
          </button>

          <button
            type="button"
            class="db-segment-btn"
            :class="{ 'is-active': viewMode === 'form' }"
            :title="dt('表单视图')"
            @click="viewMode = 'form'"
          >
            <LayoutList :size="14" />
            <span>{{ dt("表单视图") }}</span>
          </button>
        </div>
      </div>
    </footer>

    <!-- Cell & Row Context Menu -->
    <div
      v-if="contextMenu.open"
      class="dw-context-menu"
      :style="{ left: `${contextMenu.x}px`, top: `${contextMenu.y}px` }"
      role="menu"
      :aria-label="dt('单元格与行快捷操作')"
      @click.stop
    >
      <button
        type="button"
        class="dw-menu-item"
        @click="
          quickFilterByCellValue(
            contextMenu.columnName,
            contextMenuRow?.currentValues[contextMenu.columnName] ?? null,
            false,
          )
        "
      >
        <span>{{ dt("按此值筛选") }}</span>
      </button>

      <button
        type="button"
        class="dw-menu-item"
        @click="
          quickFilterByCellValue(
            contextMenu.columnName,
            contextMenuRow?.currentValues[contextMenu.columnName] ?? null,
            true,
          )
        "
      >
        <span>{{ dt("排除此值") }}</span>
      </button>

      <button
        type="button"
        class="dw-menu-item"
        @click="
          closeContextMenu();
          cellDockOpen = true;
        "
      >
        <span>{{ dt("在单元格编辑器中打开") }}</span>
      </button>

      <template v-if="!props.readOnly">
        <div class="dw-context-sep" />
        <button
          type="button"
          class="dw-menu-item"
          @click="
            closeContextMenu();
            applyCellValueByKey(contextMenu.rowKey, contextMenu.columnName, null);
          "
        >
          <span>{{ dt("设为NULL") }}</span>
        </button>
        <button
          type="button"
          class="dw-menu-item"
          @click="
            closeContextMenu();
            applyCellValueByKey(contextMenu.rowKey, contextMenu.columnName, '');
          "
        >
          <span>{{ dt("设为空字符串") }}</span>
        </button>
      </template>

      <div class="dw-context-sep" />
      <button type="button" class="dw-menu-item" @click="copyContextRowAs('cell')">
        <span>{{ dt("复制单元格值") }}</span>
      </button>
      <button type="button" class="dw-menu-item" @click="copyContextRowAs('insert')">
        <span>{{ dt("复制为 INSERT 语句") }}</span>
      </button>
      <button type="button" class="dw-menu-item" @click="copyContextRowAs('update')">
        <span>{{ dt("复制为 UPDATE 语句") }}</span>
      </button>
      <button type="button" class="dw-menu-item" @click="copyContextRowAs('json')">
        <span>{{ dt("复制为 JSON") }}</span>
      </button>
      <button type="button" class="dw-menu-item" @click="copyContextRowAs('csv')">
        <span>{{ dt("复制为 CSV") }}</span>
      </button>
    </div>

    <!-- Modal 1: Parameterized CRUD SQL Preview & Confirm -->
    <FormModal
      :open="mutatePreviewOpen"
      :busy="mutateBusy"
      :maximizable="false"
      :show-reset="false"
      :title="dt('审阅并应用行内变更SQL')"
      :confirm-text="dt('确认提交变更')"
      :busy-text="dt('正在提交变更…')"
      @cancel="mutatePreviewOpen = false"
      @confirm="handleApplyMutations"
    >
      <div class="db-compact-modal-stack">
        <p class="db-confirm-text">{{ dt("以下为本次暂存变更的参数化 SQL 预览：") }}</p>
        <pre class="db-confirm-preview dw-mono">{{ mutatePreviewSqlList.join("\n") }}</pre>
      </div>
    </FormModal>

    <!-- Modal 2: MySQL Physical Column Order Reorder Preview -->
    <FormModal
      :open="mysqlReorderModalOpen"
      :busy="mysqlReorderBusy"
      :maximizable="false"
      :show-reset="false"
      :title="dt('确认物理调整 MySQL 字段顺序')"
      :confirm-text="dt('确认物理入库')"
      :busy-text="dt('执行中…')"
      @cancel="mysqlReorderModalOpen = false"
      @confirm="confirmMysqlPhysicalReorder"
    >
      <div class="db-compact-modal-stack">
        <p class="db-confirm-text">
          {{
            dt(
              "即将对 MySQL 表执行以下 ALTER TABLE ... MODIFY COLUMN 语句物理持久化列顺序（完整保留类型、非空、默认值与注释）：",
            )
          }}
        </p>
        <pre class="db-confirm-preview dw-mono">{{ mysqlReorderSqlList.join("\n") }}</pre>
      </div>
    </FormModal>

    <!-- Modal 3: Fallback HTTP 428 Write Confirmation -->
    <FormModal
      :open="fallbackConfirmOpen"
      :maximizable="false"
      :show-reset="false"
      initial-focus="cancel"
      :title="fallbackConfirmInfo?.title || dt('高风险写入 / DDL 二次确认')"
      :confirm-text="dt('确认执行写入')"
      @cancel="resolveFallbackConfirm(false)"
      @confirm="resolveFallbackConfirm(true)"
    >
      <div v-if="fallbackConfirmInfo" class="db-compact-modal-stack">
        <p class="db-confirm-text">
          <strong>{{ fallbackConfirmInfo.serverMessage }}</strong>
        </p>
        <pre class="db-confirm-preview dw-mono">{{ fallbackConfirmInfo.previewText }}</pre>
      </div>
    </FormModal>

    <!-- Modal 4: Uncommitted Transaction / Staged Edits Tab Close Guard -->
    <FormModal
      :open="closeGuardOpen"
      :maximizable="false"
      :show-reset="false"
      initial-focus="cancel"
      :title="dt('检测到未提交的事务或修改')"
      :confirm-text="dt('回滚并关闭')"
      @cancel="handleKeepOpen"
      @confirm="handleRollbackAndClose"
    >
      <p class="db-confirm-text">
        {{ dt("当前标签存在未提交的数据库事务或行内修改，关闭前请选择处理方式：") }}
      </p>
    </FormModal>
  </section>
</template>
