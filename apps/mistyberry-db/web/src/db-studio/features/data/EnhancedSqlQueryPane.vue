<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import {
  AlertCircle,
  Bookmark,
  Check,
  Download,
  FolderCode,
  GitBranch,
  History,
  Loader2,
  Play,
  RefreshCw,
  RotateCcw,
  Save,
  Search,
  Square,
  StepForward,
  Trash2,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { buildDynamicResultColumns } from "../../definitions/columns";
import { ENGINE_META, SQL_TIMEOUT_OPTIONS } from "../../definitions/constants";
import type {
  DesktopDbResultColumn,
  DesktopDbResultSet,
  GridFlatRow,
} from "../../definitions/types";
import {
  columnFieldKey,
  mapPositionalRowsToFlatRecords,
  sanitizeExportFileName,
  serializeRowsToCsv,
  serializeRowsToJson,
  triggerTextFileDownload,
} from "../../helpers/exportAndGrid";
import { executeWithWriteConfirmation, extractErrorMessage } from "../../helpers/writeConfirmation";
import type { DataWorkbenchApi } from "./dataApi";
import { dt } from "./dataLocale";
import type {
  DesktopDbEngine,
  DesktopDbTarget,
  EnhancedSqlExecuteResult,
  ExplainPlanResult,
  QueryHistoryItem,
  SavedQueryItem,
  TransactionIsolationLevel,
  TransactionSessionInfo,
} from "./dataTypes";
import DataWorkbenchSqlEditor from "./DataWorkbenchSqlEditor.vue";
import ExplainPlanView from "./ExplainPlanView.vue";
import type { SqlCatalogSchemaContext } from "./sqlIntelliSense";
import { findSqlStatementAtCursor } from "./sqlStatementSplitter";

const ENHANCED_MAX_ROWS_OPTIONS = [100, 500, 1000, 5000, 10000, 50000] as const;

const props = withDefaults(
  defineProps<{
    tabId: string;
    sql: string;
    engine: DesktopDbEngine;
    target: DesktopDbTarget;
    targetLabel: string;
    dataApi: DataWorkbenchApi;
    readOnly?: boolean;
    canQuery?: boolean;
    canWrite?: boolean;
    initialDatabase?: string | null;
    initialSchema?: string | null;
    availableDatabases?: readonly string[];
    availableSchemas?: readonly string[];
    schemaContext?: SqlCatalogSchemaContext;
    requestWriteConfirmation?: (info: {
      title: string;
      operationKindLabel: string;
      previewText: string;
      serverMessage: string;
    }) => Promise<boolean>;
  }>(),
  {
    readOnly: false,
    canQuery: true,
    canWrite: false,
    initialDatabase: null,
    initialSchema: null,
    availableDatabases: () => [],
    availableSchemas: () => [],
    schemaContext: undefined,
    requestWriteConfirmation: undefined,
  },
);

const emit = defineEmits<{
  "update:sql": [sql: string];
  "update:context": [payload: { database: string | null; schema: string | null }];
  "saved-queries-changed": [];
  "ddl-executed": [];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const editorRef = ref<{
  getSelectedText: () => string;
  getCursorOffset: () => number;
  focus: () => void;
}>();

const localSql = ref(props.sql);
watch(
  () => props.sql,
  (next) => {
    if (next !== localSql.value) {
      localSql.value = next;
    }
  },
);

function updateSqlText(next: string): void {
  localSql.value = next;
  emit("update:sql", next);
}

const activeDatabase = ref<string>(props.initialDatabase ?? "");
const activeSchema = ref<string>(props.initialSchema ?? "");
const maxRows = ref<number>(1000);
const timeoutSeconds = ref<number>(30);
const continueOnError = ref<boolean>(false);
const explainAnalyze = ref<boolean>(false);

const cursorState = reactive({
  lineNumber: 1,
  column: 1,
  offset: 0,
  hasSelection: false,
});

// SQL Execution State, Live Elapsed Timer & Request Seq / AbortController
const executing = ref(false);
const executingMode = ref<"sql" | "explain">("sql");
const execElapsedTenths = ref(0);
const lastExecutionError = ref<string | null>(null);
let lastAttemptedSql = "";
let lastAttemptedMode: "sql" | "explain" = "sql";
let execRequestSeq = 0;
let activeAbortController: AbortController | null = null;
let execTimerHandle: number | undefined;

watch(
  executing,
  (busy) => {
    emit("loading-change", busy);
  },
  { immediate: true },
);

const execElapsedFormatted = computed(
  () => `${(execElapsedTenths.value / 10).toFixed(1)} ${dt("秒")}`,
);

function startExecTimer(): void {
  stopExecTimer();
  execElapsedTenths.value = 0;
  execTimerHandle = window.setInterval(() => {
    execElapsedTenths.value += 1;
  }, 100);
}

function stopExecTimer(): void {
  if (execTimerHandle !== undefined) {
    window.clearInterval(execTimerHandle);
    execTimerHandle = undefined;
  }
}

// Interactive Transaction State
const activeTx = ref<TransactionSessionInfo | null>(null);
const txIsolation = ref<TransactionIsolationLevel>("default");
const txBusy = ref(false);
const txElapsedSeconds = ref(0);
let txTimerHandle: number | undefined;

// Output Tabs: "messages" | "summary" | `result_${idx}` | "explain"
const activeOutputTab = ref<string>("messages");
const executeResult = ref<EnhancedSqlExecuteResult | null>(null);
const explainResult = ref<ExplainPlanResult | null>(null);

// Resizable Editor Height
const editorHeightPx = ref(240);
let splitterPointerId: number | undefined;
let splitterStartY = 0;
let splitterStartHeight = 240;

// Saved Queries Popover & Save Query Modal
const savedPopoverOpen = ref(false);
const savedQueries = ref<SavedQueryItem[]>([]);
const saveModalOpen = ref(false);
const saveModalBusy = ref(false);
const saveForm = reactive({
  id: "" as string,
  name: "",
  folder: "",
});

// SQL Execution History Drawer
const historyDrawerOpen = ref(false);
const historyLoading = ref(false);
const historyItems = ref<QueryHistoryItem[]>([]);
const historySearch = ref("");

// Built-in fallback 428 confirmation modal when parent does not supply `requestWriteConfirmation`
const fallbackConfirmOpen = ref(false);
const fallbackConfirmInfo = ref<{
  title: string;
  serverMessage: string;
  previewText: string;
} | null>(null);
let fallbackConfirmResolver: ((ok: boolean) => void) | null = null;

// Tab close guard modal when transaction is uncommitted
const txCloseConfirmOpen = ref(false);
let txCloseResolver: ((allowClose: boolean) => void) | null = null;

const monacoLanguage = computed(() => ENGINE_META[props.engine].monacoLanguage);

const effectiveSchemaContext = computed<SqlCatalogSchemaContext>(() => {
  if (props.schemaContext) {
    return {
      ...props.schemaContext,
      activeDatabase: activeDatabase.value || props.schemaContext.activeDatabase || null,
      activeSchema: activeSchema.value || props.schemaContext.activeSchema || null,
    };
  }
  return {
    engine: props.engine,
    activeDatabase: activeDatabase.value || null,
    activeSchema: activeSchema.value || null,
    schemas: props.availableSchemas,
    tables: [],
  };
});

const currentStatementAtCursor = computed(() =>
  findSqlStatementAtCursor(localSql.value, cursorState.offset),
);

const txTimerFormatted = computed(() => {
  const mins = Math.floor(txElapsedSeconds.value / 60);
  const secs = txElapsedSeconds.value % 60;
  return `${String(mins).padStart(2, "0")}:${String(secs).padStart(2, "0")}`;
});

const activeResultSetIndex = computed<number>(() => {
  const match = /^result_(\d+)$/.exec(activeOutputTab.value);
  if (!match?.[1]) return -1;
  return Number(match[1]);
});

const activeResultSet = computed<DesktopDbResultSet | null>(() => {
  const idx = activeResultSetIndex.value;
  if (idx < 0) return null;
  return executeResult.value?.resultSets[idx] ?? null;
});

const activeResultColumnByFieldKey = computed<Map<string, DesktopDbResultColumn>>(() => {
  const m = new Map<string, DesktopDbResultColumn>();
  const rs = activeResultSet.value;
  if (!rs) return m;
  rs.columns.forEach((col, idx) => {
    m.set(columnFieldKey(idx), col);
  });
  return m;
});

const filteredHistory = computed(() => {
  const kw = historySearch.value.trim().toLowerCase();
  if (!kw) return historyItems.value;
  return historyItems.value.filter(
    (h) =>
      h.sqlText.toLowerCase().includes(kw) ||
      h.classification.toLowerCase().includes(kw) ||
      h.status.toLowerCase().includes(kw),
  );
});

const [ResultGrid, gridApi] = useVbenVxeGrid<GridFlatRow>({
  persistenceKey: `db-studio-v2-sql-result-${props.tabId}`,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: buildDynamicResultColumns([], false),
    height: "100%",
    columnConfig: { resizable: true },
    virtualYConfig: { enabled: true, gt: 80 },
    rowConfig: { keyField: "__rowKey", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: false,
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          const rs = activeResultSet.value;
          if (!rs || rs.columns.length === 0) {
            return { result: [], page: { total: 0 } };
          }
          const rows = mapPositionalRowsToFlatRecords(
            rs.columns,
            rs.rows,
            `rs${activeResultSetIndex.value}`,
          );
          return {
            result: rows,
            page: { total: rows.length },
          };
        },
      },
    },
  },
});

async function syncResultGrid(): Promise<void> {
  const rs = activeResultSet.value;
  if (!gridApi.isMounted || !rs) return;
  gridApi.setGridOptions({
    columns: buildDynamicResultColumns(rs.columns, false),
  });
  await nextTick();
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
}

watch(
  () => [executeResult.value, activeOutputTab.value] as const,
  async () => {
    if (activeResultSetIndex.value >= 0) {
      await nextTick();
      await syncResultGrid();
    }
  },
  { flush: "post" },
);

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

async function handleBeginTransaction(): Promise<void> {
  if (txBusy.value || activeTx.value) return;
  if (props.readOnly) {
    emit("notify", dt("只读连接不支持开启写入事务"), "warning");
    return;
  }
  txBusy.value = true;
  try {
    const session = await props.dataApi.beginTransaction({
      ...props.target,
      database: activeDatabase.value || null,
      schema: activeSchema.value || null,
      isolationLevel: txIsolation.value,
    });
    activeTx.value = session;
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
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("回滚事务失败")), "error");
  } finally {
    txBusy.value = false;
  }
}

async function runSqlText(sqlToExecute: string): Promise<void> {
  const trimmed = sqlToExecute.trim();
  if (!trimmed) {
    emit("notify", dt("当前光标处没有可执行的SQL语句"), "warning");
    return;
  }

  const seq = ++execRequestSeq;
  activeAbortController?.abort();
  const controller = new AbortController();
  activeAbortController = controller;

  lastAttemptedSql = trimmed;
  lastAttemptedMode = "sql";
  executingMode.value = "sql";
  executing.value = true;
  lastExecutionError.value = null;
  startExecTimer();

  try {
    const outcome = await executeWithWriteConfirmation({
      attempt: (confirmWrite) =>
        props.dataApi.executeSqlV2(
          {
            ...props.target,
            database: activeDatabase.value || null,
            schema: activeSchema.value || null,
            transactionId: activeTx.value?.transactionId ?? null,
            sql: trimmed,
            maxRows: maxRows.value,
            timeoutSeconds: timeoutSeconds.value,
            continueOnError: continueOnError.value,
            ...(confirmWrite ? { confirmWrite: true } : {}),
          },
          controller.signal,
        ),
      requestConfirmation: (serverMessage) =>
        askWriteConfirmation({
          title: dt("确认执行 SQL 写入 / DDL 语句"),
          operationKindLabel: "SQL WRITE / DDL",
          previewText: trimmed,
          serverMessage,
        }),
    });

    if (seq !== execRequestSeq || controller.signal.aborted) return;
    if (!outcome.confirmed) return;

    executeResult.value = outcome.value;
    const firstTabularIdx = outcome.value.resultSets.findIndex((rs) => rs.columns.length > 0);
    if (firstTabularIdx >= 0 && outcome.value.errorCount === 0) {
      activeOutputTab.value = `result_${firstTabularIdx}`;
    } else {
      activeOutputTab.value = "messages";
    }

    if (outcome.value.classification === "ddl") {
      emit("ddl-executed");
    }
  } catch (err) {
    if (seq !== execRequestSeq) return;
    if ((err instanceof Error && err.name === "AbortError") || controller.signal.aborted) {
      emit("notify", dt("已取消SQL执行"), "info");
    } else {
      const errMsg = extractErrorMessage(err, dt("SQL 语句执行失败"));
      lastExecutionError.value = errMsg;
      emit("notify", errMsg, "error");
    }
  } finally {
    if (seq === execRequestSeq) {
      if (activeAbortController === controller) {
        activeAbortController = null;
      }
      stopExecTimer();
      executing.value = false;
    }
  }
}

function handleRunAll(): void {
  void runSqlText(localSql.value);
}

function handleRunSelection(): void {
  const selected = editorRef.value?.getSelectedText().trim() ?? "";
  if (selected) {
    void runSqlText(selected);
  }
}

function handleRunCurrentStatement(): void {
  const offset = editorRef.value?.getCursorOffset() ?? cursorState.offset;
  const seg = findSqlStatementAtCursor(localSql.value, offset);
  if (!seg) {
    emit("notify", dt("当前光标处没有可执行的SQL语句"), "warning");
    return;
  }
  void runSqlText(seg.sql);
}

function handleShortcutRun(selectedText: string, offset: number): void {
  if (selectedText.trim().length > 0) {
    void runSqlText(selectedText);
    return;
  }
  const seg = findSqlStatementAtCursor(localSql.value, offset);
  if (seg) {
    void runSqlText(seg.sql);
  } else {
    void runSqlText(localSql.value);
  }
}

async function handleRunExplain(explicitSql?: string): Promise<void> {
  const selected = editorRef.value?.getSelectedText().trim() ?? "";
  const targetSql =
    explicitSql?.trim() || selected || currentStatementAtCursor.value?.sql || localSql.value.trim();

  if (!targetSql) {
    emit("notify", dt("当前光标处没有可执行的SQL语句"), "warning");
    return;
  }

  const seq = ++execRequestSeq;
  activeAbortController?.abort();
  const controller = new AbortController();
  activeAbortController = controller;

  lastAttemptedSql = targetSql;
  lastAttemptedMode = "explain";
  executingMode.value = "explain";
  executing.value = true;
  lastExecutionError.value = null;
  startExecTimer();

  try {
    const outcome = await executeWithWriteConfirmation({
      attempt: (confirmWrite) =>
        props.dataApi.explainSql(
          {
            ...props.target,
            database: activeDatabase.value || null,
            schema: activeSchema.value || null,
            transactionId: activeTx.value?.transactionId ?? null,
            sql: targetSql,
            analyze: explainAnalyze.value,
            timeoutSeconds: timeoutSeconds.value,
            ...(confirmWrite ? { confirmWrite: true } : {}),
          },
          controller.signal,
        ),
      requestConfirmation: (serverMessage) =>
        askWriteConfirmation({
          title: dt("解释执行计划"),
          operationKindLabel: "EXPLAIN ANALYZE",
          previewText: targetSql,
          serverMessage,
        }),
    });

    if (seq !== execRequestSeq || controller.signal.aborted) return;
    if (!outcome.confirmed) return;
    explainResult.value = outcome.value;
    activeOutputTab.value = "explain";
  } catch (err) {
    if (seq !== execRequestSeq) return;
    if ((err instanceof Error && err.name === "AbortError") || controller.signal.aborted) {
      emit("notify", dt("已取消SQL执行"), "info");
    } else {
      const errMsg = extractErrorMessage(err, dt("获取执行计划失败"));
      lastExecutionError.value = errMsg;
      emit("notify", errMsg, "error");
    }
  } finally {
    if (seq === execRequestSeq) {
      if (activeAbortController === controller) {
        activeAbortController = null;
      }
      stopExecTimer();
      executing.value = false;
    }
  }
}

function retryLastSqlAction(): void {
  if (!lastAttemptedSql) return;
  if (lastAttemptedMode === "explain") {
    void handleRunExplain(lastAttemptedSql);
  } else {
    void runSqlText(lastAttemptedSql);
  }
}

function handleStopExecution(): void {
  activeAbortController?.abort();
}

function handleContextChange(): void {
  emit("update:context", {
    database: activeDatabase.value || null,
    schema: activeSchema.value || null,
  });
}

async function loadSavedQueriesList(): Promise<void> {
  try {
    savedQueries.value = await props.dataApi.listSavedQueries({
      connectionId: props.target.connectionId,
      database: activeDatabase.value || null,
      schema: activeSchema.value || null,
    });
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("读取保存查询列表失败")), "error");
  }
}

function openSaveQueryModal(): void {
  if (!localSql.value.trim()) {
    emit("notify", dt("SQL内容不能为空"), "warning");
    return;
  }
  saveModalOpen.value = true;
}

async function confirmSaveQuery(): Promise<void> {
  if (saveModalBusy.value) return;
  const cleanName = saveForm.name.trim();
  if (!cleanName) {
    emit("notify", dt("请输入查询名称"), "warning");
    return;
  }
  if (!localSql.value.trim()) {
    emit("notify", dt("SQL内容不能为空"), "warning");
    return;
  }

  saveModalBusy.value = true;
  try {
    const saved = await props.dataApi.saveQuery({
      ...(saveForm.id ? { id: saveForm.id } : {}),
      connectionId: props.target.connectionId ?? null,
      database: activeDatabase.value || null,
      schema: activeSchema.value || null,
      name: cleanName,
      folder: saveForm.folder.trim() || null,
      sqlText: localSql.value,
    });
    saveForm.id = saved.id;
    saveModalOpen.value = false;
    await loadSavedQueriesList();
    emit("saved-queries-changed");
    emit("notify", dt("已保存SQL查询"), "success");
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("操作执行失败")), "error");
  } finally {
    saveModalBusy.value = false;
  }
}

function applySavedQuery(item: SavedQueryItem): void {
  saveForm.id = item.id;
  saveForm.name = item.name;
  saveForm.folder = item.folder ?? "";
  updateSqlText(item.sqlText);
  savedPopoverOpen.value = false;
}

async function removeSavedQuery(id: string): Promise<void> {
  try {
    await props.dataApi.deleteSavedQuery(id);
    if (saveForm.id === id) {
      saveForm.id = "";
    }
    await loadSavedQueriesList();
    emit("saved-queries-changed");
    emit("notify", dt("已删除保存的查询"), "success");
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("删除已保存查询失败")), "error");
  }
}

async function loadHistory(): Promise<void> {
  if (historyLoading.value) return;
  historyLoading.value = true;
  try {
    historyItems.value = await props.dataApi.listQueryHistory({
      connectionId: props.target.connectionId,
      limit: 200,
    });
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("读取执行历史失败")), "error");
  } finally {
    historyLoading.value = false;
  }
}

function toggleHistoryDrawer(): void {
  historyDrawerOpen.value = !historyDrawerOpen.value;
  if (historyDrawerOpen.value) {
    void loadHistory();
  }
}

function exportActiveResultSet(format: "csv" | "json"): void {
  const rs = activeResultSet.value;
  if (!rs || rs.columns.length === 0) return;
  const stem = `${props.targetLabel}_${rs.title ?? "result"}`;
  if (format === "csv") {
    const csv = serializeRowsToCsv(rs.columns, rs.rows, true);
    triggerTextFileDownload(csv, sanitizeExportFileName(stem, "csv"), "text/csv;charset=utf-8");
  } else {
    const json = serializeRowsToJson(rs.columns, rs.rows);
    triggerTextFileDownload(
      json,
      sanitizeExportFileName(stem, "json"),
      "application/json;charset=utf-8",
    );
  }
  emit("notify", dt("结果集导出完成"), "success");
}

function beginSplitterDrag(event: PointerEvent): void {
  if (event.button !== 0) return;
  splitterPointerId = event.pointerId;
  splitterStartY = event.clientY;
  splitterStartHeight = editorHeightPx.value;
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
}

function moveSplitterDrag(event: PointerEvent): void {
  if (splitterPointerId !== event.pointerId) return;
  const delta = event.clientY - splitterStartY;
  editorHeightPx.value = Math.max(140, Math.min(560, Math.round(splitterStartHeight + delta)));
}

function endSplitterDrag(event: PointerEvent): void {
  if (splitterPointerId !== event.pointerId) return;
  const el = event.currentTarget as HTMLElement;
  if (el.hasPointerCapture(event.pointerId)) {
    el.releasePointerCapture(event.pointerId);
  }
  splitterPointerId = undefined;
}

async function confirmBeforeClose(): Promise<boolean> {
  if (!activeTx.value) return true;
  return new Promise<boolean>((resolve) => {
    txCloseResolver = resolve;
    txCloseConfirmOpen.value = true;
  });
}

async function handleRollbackAndClose(): Promise<void> {
  txCloseConfirmOpen.value = false;
  if (activeTx.value) {
    await handleRollbackTransaction();
  }
  const r = txCloseResolver;
  txCloseResolver = null;
  r?.(true);
}

function handleKeepOpen(): void {
  txCloseConfirmOpen.value = false;
  const r = txCloseResolver;
  txCloseResolver = null;
  r?.(false);
}

defineExpose({
  hasUncommittedTransaction: () => Boolean(activeTx.value),
  confirmBeforeClose,
});

onMounted(() => {
  void loadSavedQueriesList();
});

onBeforeUnmount(() => {
  activeAbortController?.abort();
  stopExecTimer();
  stopTxTimer();
  if (executing.value) {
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
    :aria-label="dt('智能SQL查询工作台')"
    data-testid="enhanced-sql-pane"
    @click="savedPopoverOpen = false"
  >
    <!-- Top Execution, Context, Transaction, Save & History Toolbar -->
    <div class="dw-toolbar">
      <div class="dw-toolbar-group">
        <!-- Run All -->
        <button
          type="button"
          class="button db-toolbar-btn primary"
          :disabled="!props.canQuery && !props.canWrite"
          data-testid="btn-sql-run-all"
          @click="handleRunAll"
        >
          <Loader2 v-if="executing && executingMode === 'sql'" :size="14" class="db-spin" />
          <Play v-else :size="14" />
          <span>{{ dt("运行全文") }}</span>
        </button>

        <!-- Run Selection -->
        <button
          v-if="cursorState.hasSelection"
          type="button"
          class="button db-toolbar-btn"
          data-testid="btn-sql-run-selection"
          @click="handleRunSelection"
        >
          <Play :size="14" />
          <span>{{ dt("运行选中SQL") }}</span>
        </button>

        <!-- Run Current Statement at Cursor -->
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="!currentStatementAtCursor"
          :title="dt('运行光标所在当前语句 (Ctrl+Enter)')"
          data-testid="btn-sql-run-cursor"
          @click="handleRunCurrentStatement"
        >
          <StepForward :size="14" />
          <span>{{ dt("运行当前语句") }}</span>
        </button>

        <!-- Stop (AbortController) -->
        <button
          v-if="executing"
          type="button"
          class="button db-toolbar-btn db-danger-btn"
          data-testid="btn-sql-stop"
          @click="handleStopExecution"
        >
          <Square :size="14" />
          <span>{{ dt("停止") }}</span>
        </button>

        <!-- Explain Plan -->
        <button
          type="button"
          class="button db-toolbar-btn"
          data-testid="btn-sql-explain"
          @click="handleRunExplain()"
        >
          <Loader2 v-if="executing && executingMode === 'explain'" :size="14" class="db-spin" />
          <GitBranch v-else :size="14" />
          <span>{{ dt("解释 (EXPLAIN)") }}</span>
        </button>

        <label class="dw-check-line">
          <input v-model="explainAnalyze" type="checkbox" class="square-switch-input" />
          <span>{{ dt("真实执行分析") }}</span>
        </label>

        <span class="dw-divider" />

        <!-- Database & Schema Context Switcher -->
        <template v-if="props.engine !== 'sqlite'">
          <label class="db-inline-control">
            <span>{{ dt("数据库上下文") }}</span>
            <select
              v-if="props.availableDatabases.length > 0"
              v-model="activeDatabase"
              class="db-compact-select dw-mono"
              :aria-label="dt('数据库上下文')"
              @change="handleContextChange"
            >
              <option value="">{{ dt("默认库") }}</option>
              <option v-for="db in props.availableDatabases" :key="db" :value="db">
                {{ db }}
              </option>
            </select>
            <input
              v-else
              v-model="activeDatabase"
              type="text"
              class="db-compact-input dw-mono"
              style="width: 112px"
              :placeholder="dt('默认库')"
              :aria-label="dt('数据库上下文')"
              @change="handleContextChange"
            />
          </label>
        </template>

        <template v-if="props.engine === 'postgres'">
          <label class="db-inline-control">
            <span>{{ dt("模式上下文") }}</span>
            <select
              v-if="props.availableSchemas.length > 0"
              v-model="activeSchema"
              class="db-compact-select dw-mono"
              :aria-label="dt('模式上下文')"
              @change="handleContextChange"
            >
              <option value="">{{ dt("默认模式") }}</option>
              <option v-for="sc in props.availableSchemas" :key="sc" :value="sc">
                {{ sc }}
              </option>
            </select>
            <input
              v-else
              v-model="activeSchema"
              type="text"
              class="db-compact-input dw-mono"
              style="width: 104px"
              :placeholder="dt('默认模式')"
              :aria-label="dt('模式上下文')"
              @change="handleContextChange"
            />
          </label>
        </template>
      </div>

      <div class="dw-toolbar-group">
        <!-- Stateful Interactive Transaction Controls -->
        <template v-if="!activeTx">
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="txBusy || props.readOnly"
            data-testid="btn-sql-begin-tx"
            @click="handleBeginTransaction"
          >
            <span>{{ dt("开始事务") }}</span>
          </button>
        </template>
        <div v-else class="dw-tx-strip dw-tabular" data-testid="sql-tx-active-strip">
          <span class="dw-tx-badge">
            <span class="dw-tx-dot" />
            <span>{{ dt("事务中") }} {{ txTimerFormatted }}</span>
          </span>
          <button
            type="button"
            class="button db-toolbar-btn dw-btn-commit"
            :disabled="txBusy || executing"
            @click="handleCommitTransaction"
          >
            <Check :size="14" />
            <span>{{ dt("提交") }}</span>
          </button>
          <button
            type="button"
            class="button db-toolbar-btn dw-btn-rollback"
            :disabled="txBusy || executing"
            @click="handleRollbackTransaction"
          >
            <RotateCcw :size="14" />
            <span>{{ dt("回滚") }}</span>
          </button>
        </div>

        <span class="dw-divider" />

        <!-- Max Rows, Timeout & Continue on Error -->
        <label class="db-inline-control">
          <span>{{ dt("上限") }}</span>
          <select
            v-model.number="maxRows"
            class="db-compact-select dw-tabular"
            :aria-label="dt('单结果集最大返回行数')"
          >
            <option v-for="n in ENHANCED_MAX_ROWS_OPTIONS" :key="n" :value="n">
              {{ n }} {{ dt("行") }}
            </option>
          </select>
        </label>

        <label class="db-inline-control">
          <span>{{ dt("超时") }}</span>
          <select
            v-model.number="timeoutSeconds"
            class="db-compact-select dw-tabular"
            :aria-label="dt('语句执行超时秒数')"
          >
            <option v-for="sec in SQL_TIMEOUT_OPTIONS" :key="sec" :value="sec">
              {{ sec }} {{ dt("秒") }}
            </option>
          </select>
        </label>

        <label class="dw-check-line">
          <input v-model="continueOnError" type="checkbox" class="square-switch-input" />
          <span>{{ dt("遇错继续") }}</span>
        </label>

        <span class="dw-divider" />

        <!-- Save SQL Query (Ctrl+S) & Saved Queries List -->
        <button
          type="button"
          class="button db-toolbar-btn"
          :title="dt('保存查询 (Ctrl+S)')"
          data-testid="btn-sql-save"
          @click="openSaveQueryModal"
        >
          <Save :size="14" />
          <span>{{ dt("保存查询") }}</span>
        </button>

        <div class="dw-popover-anchor">
          <button
            type="button"
            class="button db-toolbar-btn dw-toggle-btn"
            :class="{ 'is-active': savedPopoverOpen }"
            @click.stop="
              savedPopoverOpen = !savedPopoverOpen;
              if (savedPopoverOpen) loadSavedQueriesList();
            "
          >
            <Bookmark :size="14" />
            <span>{{ dt("已保存查询") }}</span>
            <span v-if="savedQueries.length > 0" class="db-count-pill">
              {{ savedQueries.length }}
            </span>
          </button>

          <div v-if="savedPopoverOpen" class="dw-popover is-right" @click.stop>
            <div class="dw-popover-head">
              <span class="dw-popover-title">{{ dt("已保存查询") }}</span>
              <button
                type="button"
                class="db-mini-icon-btn"
                :aria-label="dt('关闭配置文件面板')"
                @click="savedPopoverOpen = false"
              >
                <X :size="14" />
              </button>
            </div>

            <div v-if="savedQueries.length > 0" class="dw-menu-list">
              <div v-for="sq in savedQueries" :key="sq.id" class="dw-menu-item">
                <button
                  type="button"
                  class="table-row-action dw-menu-item-left"
                  @click="applySavedQuery(sq)"
                >
                  <FolderCode :size="14" />
                  <span>{{ sq.folder ? `${sq.folder} / ` : "" }}{{ sq.name }}</span>
                </button>
                <button
                  type="button"
                  class="db-mini-icon-btn is-danger"
                  :aria-label="dt('删除')"
                  @click="removeSavedQuery(sq.id)"
                >
                  <Trash2 :size="14" />
                </button>
              </div>
            </div>
            <div v-else class="db-muted-text">
              {{ dt("暂无已保存的SQL查询") }}
            </div>
          </div>
        </div>

        <!-- SQL Execution History Drawer Toggle -->
        <button
          type="button"
          class="button db-toolbar-btn dw-toggle-btn"
          :class="{ 'is-active': historyDrawerOpen }"
          data-testid="btn-sql-history"
          @click="toggleHistoryDrawer"
        >
          <History :size="14" />
          <span>{{ dt("执行历史") }}</span>
        </button>
      </div>
    </div>

    <!-- Cursor Position & Current Statement Locator Strip -->
    <div class="dw-sql-statusstrip dw-tabular">
      <div class="dw-toolbar-group" style="min-width: 0; flex: 1">
        <span>
          {{ dt("行号") }} {{ cursorState.lineNumber }}, {{ dt("列号") }} {{ cursorState.column }}
        </span>
        <span v-if="currentStatementAtCursor" class="dw-sql-preview-inline dw-mono">
          · {{ dt("当前光标语句") }} (#{{ currentStatementAtCursor.index }}, L{{
            currentStatementAtCursor.startLine
          }}–L{{ currentStatementAtCursor.endLine }}):
          {{ currentStatementAtCursor.sql.replace(/\s+/g, " ").slice(0, 96) }}
        </span>
      </div>

      <div v-if="executeResult" class="dw-toolbar-group">
        <span class="db-pill" data-tone="info">
          {{ executeResult.classification.toUpperCase() }}
        </span>
        <span>{{ dt("耗时") }} {{ executeResult.durationMs }} ms</span>
        <span>· {{ dt("累计影响") }} {{ executeResult.totalAffectedRows }} {{ dt("行") }}</span>
      </div>
    </div>

    <!-- Monaco SQL Editor with PostgreSQL Case-Aware Schema/Column-Comment/Alias IntelliSense -->
    <div :style="{ height: `${editorHeightPx}px`, flex: 'none' }">
      <DataWorkbenchSqlEditor
        ref="editorRef"
        :model-value="localSql"
        :language="monacoLanguage"
        :schema-context="effectiveSchemaContext"
        @update:model-value="updateSqlText"
        @run-shortcut="handleShortcutRun"
        @run-all-shortcut="handleRunAll"
        @save-shortcut="openSaveQueryModal"
        @cursor-change="Object.assign(cursorState, $event)"
      />
    </div>

    <!-- Horizontal Drag Splitter -->
    <div
      class="dw-h-splitter"
      role="separator"
      @pointerdown="beginSplitterDrag"
      @pointermove="moveSplitterDrag"
      @pointerup="endSplitterDrag"
      @pointercancel="endSplitterDrag"
    />

    <!-- Navicat Multi-Dimensional Output Tabs: Messages | Summary | Result 1..N | Explain -->
    <div class="db-sql-results-box dw-results-host">
      <!-- Prominent Fluent Loading Overlay with Live Elapsed Timer & Stop Button -->
      <div
        v-if="executing"
        class="dw-loading-overlay"
        role="status"
        aria-busy="true"
        aria-live="polite"
        data-testid="sql-executing-overlay"
      >
        <div class="dw-loading-card dw-tabular">
          <Loader2 :size="20" class="db-spin dw-loading-spinner" />
          <div class="dw-loading-meta">
            <strong>
              {{ executingMode === "explain" ? dt("正在生成执行计划…") : dt("正在执行 SQL 查询…") }}
            </strong>
            <span class="db-muted-text">{{ dt("耗时") }} {{ execElapsedFormatted }}</span>
          </div>
          <button
            type="button"
            class="button db-toolbar-btn db-danger-btn"
            data-testid="btn-overlay-stop-sql"
            @click="handleStopExecution"
          >
            <Square :size="14" />
            <span>{{ dt("停止执行") }}</span>
          </button>
        </div>
      </div>

      <div class="db-resultset-bar">
        <div class="db-resultset-tabs" role="tablist" :aria-label="dt('智能SQL查询工作台')">
          <button
            type="button"
            role="tab"
            class="db-resultset-tab"
            :class="{ 'is-active': activeOutputTab === 'messages' }"
            :aria-selected="activeOutputTab === 'messages'"
            @click="activeOutputTab = 'messages'"
          >
            <span>{{ dt("消息") }}</span>
            <span v-if="executeResult" class="db-count-pill">
              {{ executeResult.messages.length }}
            </span>
          </button>

          <button
            type="button"
            role="tab"
            class="db-resultset-tab"
            :class="{ 'is-active': activeOutputTab === 'summary' }"
            :aria-selected="activeOutputTab === 'summary'"
            @click="activeOutputTab = 'summary'"
          >
            <span>{{ dt("摘要") }}</span>
          </button>

          <template v-if="executeResult">
            <button
              v-for="(rs, idx) in executeResult.resultSets"
              :key="`rs_tab_${idx}`"
              type="button"
              role="tab"
              class="db-resultset-tab dw-tabular"
              :class="{ 'is-active': activeOutputTab === `result_${idx}` }"
              :aria-selected="activeOutputTab === `result_${idx}`"
              @click="activeOutputTab = `result_${idx}`"
            >
              <span>{{ dt("结果") }} {{ idx + 1 }}</span>
              <span class="db-count-pill">
                {{ rs.columns.length > 0 ? rs.rowCount : (rs.affectedRows ?? 0) }}
              </span>
            </button>
          </template>

          <button
            type="button"
            role="tab"
            class="db-resultset-tab"
            :class="{ 'is-active': activeOutputTab === 'explain' }"
            :aria-selected="activeOutputTab === 'explain'"
            @click="activeOutputTab = 'explain'"
          >
            <span>{{ dt("解释 (EXPLAIN)") }}</span>
            <span v-if="explainResult?.hasFullScanWarning" class="db-pill" data-tone="warning">
              !
            </span>
          </button>
        </div>

        <div v-if="activeResultSet && activeResultSet.columns.length > 0" class="db-export-group">
          <button type="button" class="button db-toolbar-btn" @click="exportActiveResultSet('csv')">
            <Download :size="14" />
            <span>{{ dt("导出 CSV") }}</span>
          </button>
          <button
            type="button"
            class="button db-toolbar-btn"
            @click="exportActiveResultSet('json')"
          >
            <Download :size="14" />
            <span>{{ dt("导出 JSON") }}</span>
          </button>
        </div>
      </div>

      <!-- Pane A: Messages (or Prominent Error Card if Execution Failed) -->
      <div v-if="activeOutputTab === 'messages'" class="dw-messages-list dw-tabular">
        <div
          v-if="lastExecutionError && !executing"
          class="dw-error-card is-inline"
          role="alert"
          data-testid="sql-exec-error-card"
        >
          <AlertCircle :size="20" class="dw-error-icon" />
          <div class="dw-error-inline-body">
            <strong class="dw-error-title">{{ dt("SQL 语句执行失败") }}</strong>
            <p class="dw-error-desc">{{ lastExecutionError }}</p>
          </div>
          <button type="button" class="button db-toolbar-btn primary" @click="retryLastSqlAction">
            <RefreshCw :size="14" />
            <span>{{ dt("重新执行") }}</span>
          </button>
        </div>

        <template v-if="executeResult && executeResult.messages.length > 0">
          <div
            v-for="msg in executeResult.messages"
            :key="msg.statementIndex"
            class="dw-msg-card"
            :class="{
              'is-error': msg.status === 'error',
              'is-warning': msg.status === 'warning',
            }"
          >
            <div class="dw-msg-head">
              <div class="dw-toolbar-group">
                <span
                  class="db-pill"
                  :data-tone="
                    msg.status === 'error'
                      ? 'danger'
                      : msg.status === 'warning'
                        ? 'warning'
                        : 'success'
                  "
                >
                  {{ dt("语句序号") }}{{ msg.statementIndex }} · {{ msg.status.toUpperCase() }}
                </span>
                <span v-if="msg.affectedRows !== null" class="db-muted-text">
                  {{ dt("影响行数") }}: {{ msg.affectedRows }}
                </span>
                <span v-if="msg.returnedRows !== null" class="db-muted-text">
                  {{ dt("返回行数") }}: {{ msg.returnedRows }}
                </span>
              </div>
              <span class="db-muted-text">{{ msg.durationMs }} ms</span>
            </div>

            <pre v-if="msg.sqlSnippet" class="dw-msg-sql">{{ msg.sqlSnippet }}</pre>
            <div v-if="msg.message">{{ msg.message }}</div>
            <div v-for="(notice, nIdx) in msg.notices" :key="nIdx" class="dw-notice-line">
              [NOTICE] {{ notice }}
            </div>
          </div>
        </template>
        <div v-else-if="!lastExecutionError" class="db-pane-placeholder">
          {{ dt("暂无执行输出。支持运行全文、运行选中片段或运行光标所在语句。") }}
        </div>
      </div>

      <!-- Pane B: Summary -->
      <div v-else-if="activeOutputTab === 'summary'" class="dw-messages-list dw-tabular">
        <template v-if="executeResult">
          <div class="dw-analysis-summary">
            <div class="dw-metric-box">
              <span>{{ dt("共执行") }}</span>
              <strong>{{ executeResult.statementCount }} {{ dt("条语句") }}</strong>
            </div>
            <div class="dw-metric-box">
              <span>{{ dt("成功") }} / {{ dt("失败") }}</span>
              <strong>{{ executeResult.successCount }} / {{ executeResult.errorCount }}</strong>
            </div>
            <div class="dw-metric-box">
              <span>{{ dt("耗时") }} / {{ dt("累计影响") }}</span>
              <strong>
                {{ executeResult.durationMs }} ms · {{ executeResult.totalAffectedRows }}
                {{ dt("行") }}
              </strong>
            </div>
          </div>

          <table v-if="executeResult.resultSets.length > 0" class="dw-data-table">
            <thead>
              <tr>
                <th>{{ dt("结果集名称") }}</th>
                <th>{{ dt("列数") }}</th>
                <th>{{ dt("返回行数") }}</th>
                <th>{{ dt("影响行数") }}</th>
                <th>{{ dt("是否截断") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(rs, rIdx) in executeResult.resultSets" :key="rIdx">
                <td>
                  <button
                    type="button"
                    class="table-row-action"
                    @click="activeOutputTab = `result_${rIdx}`"
                  >
                    {{ rs.title || `${dt("结果")} ${rIdx + 1}` }}
                  </button>
                </td>
                <td>{{ rs.columns.length }}</td>
                <td>{{ rs.rowCount }}</td>
                <td>{{ rs.affectedRows ?? "—" }}</td>
                <td>{{ rs.truncated ? dt("是") : dt("否") }}</td>
              </tr>
            </tbody>
          </table>
        </template>
        <div v-else class="db-pane-placeholder">
          {{ dt("暂无执行输出。支持运行全文、运行选中片段或运行光标所在语句。") }}
        </div>
      </div>

      <!-- Pane C: Explain Plan -->
      <ExplainPlanView v-else-if="activeOutputTab === 'explain'" :plan="explainResult" />

      <!-- Pane D: Tabular Result Set 1..N with Verbatim Column Case Header Slot -->
      <div v-else class="db-result-grid-host">
        <div
          v-show="activeResultSet && activeResultSet.columns.length > 0"
          style="width: 100%; height: 100%"
        >
          <ResultGrid>
            <!-- Verbatim Backend Column Case (`col.name`) + Type Badge (Zero text-transform!) -->
            <template #colHeader="{ column }">
              <div
                v-if="activeResultColumnByFieldKey.get(column.field)"
                class="dw-result-col-header"
                data-testid="sql-result-col-header"
              >
                <span
                  class="dw-result-col-name"
                  :title="activeResultColumnByFieldKey.get(column.field)!.name"
                >
                  {{ activeResultColumnByFieldKey.get(column.field)!.name }}
                </span>
                <span
                  v-if="activeResultColumnByFieldKey.get(column.field)!.dataType"
                  class="dw-type-symbol"
                  :title="activeResultColumnByFieldKey.get(column.field)!.dataType ?? ''"
                >
                  {{ activeResultColumnByFieldKey.get(column.field)!.dataType }}
                </span>
              </div>
              <span v-else class="dw-result-col-name">{{ column.title }}</span>
            </template>

            <template #cell="{ row, column }">
              <span v-if="row[column.field] === null" class="db-null-badge dw-mono">NULL</span>
              <span
                v-else-if="
                  typeof row[column.field] === 'number' || typeof row[column.field] === 'boolean'
                "
                class="dw-mono dw-tabular"
              >
                {{ String(row[column.field]) }}
              </span>
              <span v-else class="db-cell-text">{{ row[column.field] }}</span>
            </template>
          </ResultGrid>
        </div>

        <div
          v-if="activeResultSet && activeResultSet.columns.length === 0"
          class="db-nonquery-summary dw-tabular"
        >
          <strong>{{ activeResultSet.message || dt("语句执行完成") }}</strong>
          <span v-if="activeResultSet.affectedRows !== null">
            {{ dt("影响行数") }}: {{ activeResultSet.affectedRows }}
          </span>
        </div>
      </div>
    </div>

    <!-- SQL Execution History Slide-Over Drawer -->
    <aside
      v-if="historyDrawerOpen"
      class="dw-drawer"
      :aria-label="dt('SQL执行历史记录')"
      data-testid="sql-history-drawer"
    >
      <div class="dw-drawer-header">
        <div class="dw-toolbar-group">
          <History :size="16" />
          <h3 class="dw-drawer-title">{{ dt("SQL执行历史记录") }}</h3>
        </div>
        <div class="dw-toolbar-group">
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="historyLoading"
            @click="loadHistory"
          >
            <RefreshCw :size="14" :class="{ 'db-spin': historyLoading }" />
            <span>{{ dt("刷新历史") }}</span>
          </button>
          <button
            type="button"
            class="db-icon-btn"
            :aria-label="dt('关闭历史抽屉')"
            @click="historyDrawerOpen = false"
          >
            <X :size="14" />
          </button>
        </div>
      </div>

      <div class="dw-drawer-scroll">
        <div class="db-composite-search">
          <Search :size="14" class="db-search-icon" />
          <input
            v-model="historySearch"
            type="text"
            class="db-composite-input"
            :placeholder="dt('搜索历史 SQL 语句…')"
            :aria-label="dt('搜索历史 SQL 语句…')"
          />
        </div>

        <template v-if="filteredHistory.length > 0">
          <article
            v-for="item in filteredHistory"
            :key="item.id"
            class="dw-profile-card dw-tabular"
          >
            <div class="dw-form-card-head">
              <div class="dw-toolbar-group">
                <span class="db-pill" :data-tone="item.status === 'error' ? 'danger' : 'info'">
                  {{ item.classification.toUpperCase() }}
                </span>
                <span class="db-muted-text">{{ item.durationMs }} ms</span>
              </div>
              <span class="db-muted-text">{{ item.executedAt }}</span>
            </div>

            <pre class="dw-msg-sql">{{ item.sqlText }}</pre>

            <div class="table-row-actions">
              <button
                type="button"
                class="table-row-action"
                @click="
                  updateSqlText(item.sqlText);
                  historyDrawerOpen = false;
                "
              >
                {{ dt("替换编辑器内容") }}
              </button>
              <button
                type="button"
                class="table-row-action"
                @click="
                  updateSqlText(`${localSql.trimEnd()}\n\n${item.sqlText}`);
                  historyDrawerOpen = false;
                "
              >
                {{ dt("插入到光标末尾") }}
              </button>
              <button
                type="button"
                class="table-row-action"
                @click="props.dataApi.copyText(item.sqlText)"
              >
                {{ dt("复制SQL") }}
              </button>
            </div>
          </article>
        </template>

        <div v-else class="db-pane-placeholder">
          {{ dt("暂无SQL执行历史记录") }}
        </div>
      </div>
    </aside>

    <!-- Save SQL Query Modal (Ctrl+S) -->
    <FormModal
      :open="saveModalOpen"
      :busy="saveModalBusy"
      :maximizable="false"
      :show-reset="false"
      :title="dt('保存SQL查询语句')"
      :confirm-text="dt('保存查询')"
      :busy-text="dt('保存中…')"
      @cancel="saveModalOpen = false"
      @confirm="confirmSaveQuery"
    >
      <div class="db-compact-modal-stack">
        <label class="db-field">
          <span>{{ dt("查询名称") }}</span>
          <input v-model="saveForm.name" type="text" :placeholder="dt('例如：月度订单对账汇总')" />
        </label>

        <label class="db-field">
          <span>{{ dt("分组目录") }}</span>
          <input v-model="saveForm.folder" type="text" :placeholder="dt('例如：财务报表')" />
        </label>

        <div class="db-field">
          <span>{{ dt("即将保存的SQL内容") }}</span>
          <pre class="db-confirm-preview dw-mono">{{ localSql }}</pre>
        </div>
      </div>
    </FormModal>

    <!-- Fallback HTTP 428 Write Confirmation Modal -->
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

    <!-- Uncommitted Transaction Tab Close Guard Modal -->
    <FormModal
      :open="txCloseConfirmOpen"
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
