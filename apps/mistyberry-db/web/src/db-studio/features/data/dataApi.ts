import { copyTextToClipboard, type DesktopAppBackendRequest } from "@mistyberry/desktop-sdk";
import type { MistyBerryDesktopClient } from "../../api";
import { locale } from "../../locale";
import type {
  BeginTransactionInput,
  ColumnAnalysisProfile,
  ColumnTopValueItem,
  DesktopDbCellValue,
  DesktopDbResultSet,
  DesktopDbStatementClassification,
  EnhancedSqlExecuteInput,
  EnhancedSqlExecuteResult,
  ExplainPlanInput,
  ExplainPlanNode,
  ExplainPlanResult,
  QueryHistoryItem,
  RawCellInput,
  RawCellResult,
  ReorderPhysicalColumnsInput,
  ReorderPhysicalColumnsResult,
  RichTableColumnMeta,
  SavedQueryItem,
  SaveQueryInput,
  SqlStatementMessage,
  TableAnalysisResult,
  TableAnalyzeInput,
  TableConfigGetInput,
  TableConfigSaveInput,
  TableCountInput,
  TableCountResult,
  TableMutateInput,
  TableMutateResult,
  TableRowsV2Input,
  TableRowsV2Result,
  TableViewConfig,
  TableViewProfile,
  TransactionActionInput,
  TransactionActionResult,
  TransactionSessionInfo,
} from "./dataTypes";

type UnknownRecord = Record<string, unknown>;

function asRecord(val: unknown): UnknownRecord {
  return val && typeof val === "object" && !Array.isArray(val) ? (val as UnknownRecord) : {};
}

function asString(val: unknown, fallback = ""): string {
  return typeof val === "string" ? val : fallback;
}

function asNullableString(val: unknown): string | null {
  return typeof val === "string" ? val : null;
}

function asNumber(val: unknown, fallback = 0): number {
  if (typeof val === "number" && Number.isFinite(val)) return val;
  if (typeof val === "string" && val.trim().length > 0) {
    const parsed = Number(val);
    if (Number.isFinite(parsed)) return parsed;
  }
  return fallback;
}

function asNullableNumber(val: unknown): number | null {
  if (val === null || val === undefined) return null;
  if (typeof val === "number" && Number.isFinite(val)) return val;
  if (typeof val === "string" && val.trim().length > 0) {
    const parsed = Number(val);
    if (Number.isFinite(parsed)) return parsed;
  }
  return null;
}

function asBoolean(val: unknown, fallback = false): boolean {
  return typeof val === "boolean" ? val : fallback;
}

function throwIfAborted(signal?: AbortSignal): void {
  if (signal?.aborted) {
    const err = new Error("SQL execution aborted");
    err.name = "AbortError";
    throw err;
  }
}

function normalizeTransactionSession(raw: unknown): TransactionSessionInfo {
  const rec = asRecord(raw);
  return {
    transactionId: asString(rec.transactionId ?? rec.sessionId ?? rec.id),
    connectionId: asNullableString(rec.connectionId),
    database: asNullableString(rec.database ?? rec.dbName),
    schema: asNullableString(rec.schema ?? rec.schemaName),
    engine: asNullableString(rec.engine),
    isolationLevel: asNullableString(rec.isolationLevel),
    startedAt: asString(rec.startedAt ?? rec.createdAt, new Date().toISOString()),
    lastActiveAt: asNullableString(rec.lastActiveAt ?? rec.updatedAt),
    expiresAt: asNullableString(rec.expiresAt),
    statementCount: asNullableNumber(rec.statementCount) ?? 0,
    idleTimeoutSeconds: asNullableNumber(rec.idleTimeoutSeconds) ?? undefined,
    status: asString(rec.status, "active"),
  };
}

function normalizeRichColumn(raw: unknown): RichTableColumnMeta {
  const rec = asRecord(raw);
  return {
    name: asString(rec.name),
    dataType: asString(rec.dataType ?? rec.type, "text"),
    comment: asNullableString(rec.comment ?? rec.description),
    isPrimaryKey: asBoolean(rec.isPrimaryKey),
    primaryKeyOrder: asNullableNumber(rec.primaryKeyOrder),
    isForeignKey: asBoolean(rec.isForeignKey),
    fkTargetSchema: asNullableString(rec.fkTargetSchema ?? rec.referencedSchema),
    fkTargetTable: asNullableString(rec.fkTargetTable ?? rec.referencedTable),
    fkTargetColumn: asNullableString(rec.fkTargetColumn ?? rec.referencedColumn),
    nullable: rec.nullable === undefined ? true : asBoolean(rec.nullable, true),
    defaultValue: asNullableString(rec.defaultValue),
    isAutoIncrement: asBoolean(rec.isAutoIncrement),
  };
}

function normalizeExplainNode(raw: unknown, idxPath: string): ExplainPlanNode {
  const rec = asRecord(raw);
  const rawChildren = Array.isArray(rec.children)
    ? rec.children
    : Array.isArray(rec.plans)
      ? rec.plans
      : [];
  const operation = asString(rec.operation ?? rec.nodeType ?? rec.detail, "Plan Node");
  const accessType = asNullableString(rec.accessType);
  const isFullTableScan =
    asBoolean(rec.isFullTableScan ?? rec.isFullScan) ||
    /\b(seq scan|table scan|scan table)\b/i.test(operation) ||
    (accessType ?? "").toUpperCase() === "ALL";
  return {
    id: asString(rec.id, `plan_${idxPath}`),
    operation,
    objectName: asNullableString(rec.objectName ?? rec.relationName ?? rec.table),
    accessType,
    startupCost: asNullableNumber(rec.startupCost),
    totalCost: asNullableNumber(rec.totalCost ?? rec.cost),
    planRows: asNullableNumber(rec.planRows ?? rec.estimatedRows ?? rec.rows),
    actualRows: asNullableNumber(rec.actualRows),
    actualTimeMs: asNullableNumber(rec.actualTimeMs ?? rec.actualTotalTimeMs),
    filter: asNullableString(rec.filter ?? rec.condition),
    extra: asNullableString(rec.extra ?? rec.detail),
    isFullTableScan,
    warning: asNullableString(rec.warning),
    children: rawChildren.map((child, idx) => normalizeExplainNode(child, `${idxPath}_${idx}`)),
  };
}

function hasAnyFullScan(nodes: readonly ExplainPlanNode[]): boolean {
  for (const node of nodes) {
    if (node.isFullTableScan || hasAnyFullScan(node.children)) {
      return true;
    }
  }
  return false;
}

function normalizeTableViewConfig(raw: unknown): TableViewConfig {
  const outer = asRecord(raw);
  const rec =
    outer.content && typeof outer.content === "object"
      ? asRecord(outer.content)
      : typeof outer.content === "string" && outer.content.trim()
        ? (() => {
            try {
              return asRecord(JSON.parse(outer.content));
            } catch {
              return outer;
            }
          })()
        : outer;

  const columnOrder = Array.isArray(rec.columnOrder) ? rec.columnOrder.map((c) => String(c)) : [];
  const hiddenColumns = Array.isArray(rec.hiddenColumns)
    ? rec.hiddenColumns.map((c) => String(c))
    : [];
  const profiles = Array.isArray(rec.profiles) ? (rec.profiles as TableViewProfile[]) : [];
  const rowLimit = Math.max(1, Math.min(50_000, asNumber(rec.rowLimit, 1000)));
  const pageSize = Math.max(1, Math.min(50_000, asNumber(rec.pageSize, Math.min(100, rowLimit))));

  return {
    showFieldName: rec.showFieldName === undefined ? true : asBoolean(rec.showFieldName, true),
    showDataType: rec.showDataType === undefined ? true : asBoolean(rec.showDataType, true),
    showComment: rec.showComment === undefined ? true : asBoolean(rec.showComment, true),
    columnOrder,
    hiddenColumns,
    limitEnabled: rec.limitEnabled === undefined ? true : asBoolean(rec.limitEnabled, true),
    rowLimit,
    pageSize,
    includeTotalCount:
      rec.includeTotalCount === undefined ? false : asBoolean(rec.includeTotalCount, false),
    activeProfileId: asNullableString(rec.activeProfileId),
    profiles,
  };
}

function normalizeSavedQuery(raw: unknown): SavedQueryItem {
  const rec = asRecord(raw);
  return {
    id: asString(rec.id),
    connectionId: asNullableString(rec.connectionId),
    database: asNullableString(rec.database ?? rec.dbName),
    schema: asNullableString(rec.schema ?? rec.schemaName),
    name: asString(rec.name),
    folder: asNullableString(rec.folder),
    sqlText: asString(rec.sqlText ?? rec.sql),
    createdAt: asString(rec.createdAt),
    updatedAt: asString(rec.updatedAt ?? rec.createdAt),
  };
}

function normalizeHistoryItem(raw: unknown): QueryHistoryItem {
  const rec = asRecord(raw);
  return {
    id: asString(rec.id),
    connectionId: asNullableString(rec.connectionId),
    database: asNullableString(rec.database ?? rec.dbName),
    schema: asNullableString(rec.schema ?? rec.schemaName),
    sqlText: asString(rec.sqlText ?? rec.sql),
    classification: asString(rec.classification, "read"),
    durationMs: asNumber(rec.durationMs),
    affectedRows: asNullableNumber(rec.affectedRows),
    status: asString(rec.status, "success"),
    errorMessage: asNullableString(rec.errorMessage ?? rec.message),
    executedAt: asString(rec.executedAt ?? rec.createdAt),
  };
}

/**
 * Creates the MistyBerry DB 2.0 Data Workbench API client strictly bound to `client.appBackend.request`,
 * propagating `Accept-Language: locale.value` and preserving HTTP 428 write-confirmation errors.
 */
export function createDataWorkbenchApi(client: MistyBerryDesktopClient) {
  async function request<T>(
    path: string,
    body?: unknown,
    method: DesktopAppBackendRequest["method"] = "POST",
    query?: DesktopAppBackendRequest["query"],
    signal?: AbortSignal,
  ): Promise<T> {
    throwIfAborted(signal);

    let abortListener: (() => void) | undefined;
    const abortPromise = signal
      ? new Promise<never>((_, reject) => {
          abortListener = () => {
            const err = new Error("SQL execution aborted");
            err.name = "AbortError";
            reject(err);
          };
          signal.addEventListener("abort", abortListener, { once: true });
        })
      : null;

    try {
      const reqPromise = client.appBackend.request({
        method,
        path,
        body,
        query,
        headers: { "Accept-Language": locale.value },
      });

      const { status, bodyText } = abortPromise
        ? await Promise.race([reqPromise, abortPromise])
        : await reqPromise;

      throwIfAborted(signal);

      if (status < 200 || status >= 300) {
        let parsedError: { code?: string; message?: string } = {};
        try {
          parsedError = JSON.parse(bodyText) as { code?: string; message?: string };
        } catch {
          // Non-JSON gateway errors still preserve HTTP status (including 428).
        }
        throw Object.assign(new Error(parsedError?.message || `HTTP ${status}`), {
          status,
          code: parsedError?.code,
        });
      }

      if (!bodyText || !bodyText.trim()) {
        return {} as T;
      }
      return JSON.parse(bodyText) as T;
    } finally {
      if (signal && abortListener) {
        signal.removeEventListener("abort", abortListener);
      }
    }
  }

  return {
    async copyText(text: string): Promise<boolean> {
      try {
        const ok = await copyTextToClipboard(text);
        if (ok) return true;
      } catch {
        // Fallback to host clipboard bridge below.
      }
      try {
        await client.clipboard.writeText(text);
        return true;
      } catch {
        return false;
      }
    },

    // 1. Stateful Interactive Transactions
    async beginTransaction(input: BeginTransactionInput): Promise<TransactionSessionInfo> {
      const raw = await request<unknown>("/v2/transactions/begin", input, "POST");
      return normalizeTransactionSession(raw);
    },

    async commitTransaction(input: TransactionActionInput): Promise<TransactionActionResult> {
      const raw = await request<unknown>("/v2/transactions/commit", input, "POST");
      const rec = asRecord(raw);
      return {
        transactionId: asString(rec.transactionId, input.transactionId),
        committed: true,
        status: asString(rec.status, "committed"),
        completedAt: asNullableString(rec.completedAt),
        message: asNullableString(rec.message),
      };
    },

    async rollbackTransaction(input: TransactionActionInput): Promise<TransactionActionResult> {
      const raw = await request<unknown>("/v2/transactions/rollback", input, "POST");
      const rec = asRecord(raw);
      return {
        transactionId: asString(rec.transactionId, input.transactionId),
        rolledBack: true,
        status: asString(rec.status, "rolledBack"),
        completedAt: asNullableString(rec.completedAt),
        message: asNullableString(rec.message),
      };
    },

    async listTransactions(): Promise<{ items: TransactionSessionInfo[]; total: number }> {
      const raw = await request<unknown>("/v2/transactions", undefined, "GET");
      const list = Array.isArray(raw)
        ? raw
        : Array.isArray(asRecord(raw).items)
          ? (asRecord(raw).items as unknown[])
          : [];
      const items = list.map(normalizeTransactionSession);
      return {
        items,
        total: asNumber(asRecord(raw).total, items.length),
      };
    },

    // 2. Table Browse, Count, Raw Cell, Inline CRUD Mutate & Data Analysis
    async browseRowsV2(input: TableRowsV2Input, signal?: AbortSignal): Promise<TableRowsV2Result> {
      const raw = await request<unknown>("/v2/tables/rows", input, "POST", undefined, signal);
      const rec = asRecord(raw);
      const rawCols = Array.isArray(rec.columns) ? rec.columns : [];
      const rawRows = Array.isArray(rec.rows) ? (rec.rows as DesktopDbCellValue[][]) : [];
      const rawLocators = Array.isArray(rec.rowLocators)
        ? rec.rowLocators.map((loc) => (typeof loc === "string" ? loc : null))
        : rawRows.map(() => null);
      const estimatedTotal = asNullableNumber(rec.estimatedTotal);
      const rawTotal = asNullableNumber(rec.total);
      const totalIsExact =
        typeof rec.totalIsExact === "boolean"
          ? rec.totalIsExact
          : typeof rec.isExactTotal === "boolean"
            ? rec.isExactTotal
            : input.includeTotalCount !== false && rawTotal !== null;
      const total = rawTotal ?? estimatedTotal ?? rawRows.length;
      return {
        columns: rawCols.map(normalizeRichColumn),
        rows: rawRows,
        rowLocators: rawLocators,
        total,
        estimatedTotal,
        totalIsExact,
        page: asNumber(rec.page, input.page ?? 1),
        pageSize: asNumber(rec.pageSize, input.pageSize ?? 100),
        limitEnabled:
          rec.limitEnabled === undefined
            ? (input.limitEnabled ?? true)
            : asBoolean(rec.limitEnabled, true),
        hasMore: asBoolean(rec.hasMore),
        compiledWhereSql: asNullableString(rec.compiledWhereSql),
        compiledOrderSql: asNullableString(rec.compiledOrderSql),
        durationMs: asNumber(rec.durationMs),
      };
    },

    async countTableRows(input: TableCountInput, signal?: AbortSignal): Promise<TableCountResult> {
      const raw = await request<unknown>("/v2/tables/count", input, "POST", undefined, signal);
      const rec = asRecord(raw);
      return {
        total: asNumber(rec.total ?? rec.count),
        durationMs: asNumber(rec.durationMs),
      };
    },

    async readRawCell(input: RawCellInput): Promise<RawCellResult> {
      const raw = await request<unknown>("/v2/tables/cell", input, "POST");
      const rec = asRecord(raw);
      const textValue = asNullableString(rec.textValue ?? rec.text ?? rec.value);
      const base64Value = asNullableString(rec.base64Value ?? rec.base64);
      const isNull = asBoolean(rec.isNull, textValue === null && base64Value === null);
      return {
        column: asString(rec.column, input.column),
        dataType: asNullableString(rec.dataType),
        isNull,
        textValue,
        base64Value,
        byteLength: asNumber(rec.byteLength ?? rec.sizeBytes),
        mimeType: asNullableString(rec.mimeType),
        isBinary: asBoolean(rec.isBinary, base64Value !== null && textValue === null),
        truncated: asBoolean(rec.truncated),
      };
    },

    async mutateTableRows(
      input: TableMutateInput,
      signal?: AbortSignal,
    ): Promise<TableMutateResult> {
      const raw = await request<unknown>("/v2/tables/mutate", input, "POST", undefined, signal);
      const rec = asRecord(raw);
      const rawPreview = rec.previewStatements ?? rec.previewSql ?? rec.statements;
      const previewStatements = Array.isArray(rawPreview)
        ? rawPreview.map((s) => String(s))
        : typeof rawPreview === "string" && rawPreview.trim()
          ? [rawPreview]
          : [];
      return {
        previewOnly: asBoolean(rec.previewOnly, Boolean(input.previewOnly)),
        previewStatements,
        insertedCount: asNumber(rec.insertedCount, input.inserts?.length ?? 0),
        updatedCount: asNumber(rec.updatedCount, input.updates?.length ?? 0),
        deletedCount: asNumber(rec.deletedCount, input.deletes?.length ?? 0),
        totalAffectedRows: asNumber(rec.totalAffectedRows ?? rec.affectedRows),
        inTransaction: asBoolean(rec.inTransaction, Boolean(input.transactionId)),
        durationMs: asNumber(rec.durationMs),
      };
    },

    async analyzeTable(input: TableAnalyzeInput): Promise<TableAnalysisResult> {
      const raw = await request<unknown>("/v2/tables/analyze", input, "POST");
      const rec = asRecord(raw);
      const totalRows = asNumber(rec.totalRows ?? rec.total);
      const rawCols = Array.isArray(rec.columns) ? rec.columns : [];
      const columns: ColumnAnalysisProfile[] = rawCols.map((item) => {
        const col = asRecord(item);
        const colTotal = asNumber(col.totalRows, totalRows);
        const nonNullCount = asNumber(col.nonNullCount);
        const nullCount = asNumber(col.nullCount, Math.max(0, colTotal - nonNullCount));
        const computedNullRate = colTotal > 0 ? nullCount / colTotal : 0;
        const rawNullRate = asNullableNumber(col.nullRate);
        const nullRate =
          rawNullRate !== null
            ? rawNullRate > 1
              ? rawNullRate / 100
              : rawNullRate
            : computedNullRate;
        const rawTop = Array.isArray(col.topValues) ? col.topValues : [];
        const topValues: ColumnTopValueItem[] = rawTop.map((tv) => {
          const tvRec = asRecord(tv);
          const value = (tvRec.value ?? null) as DesktopDbCellValue;
          const count = asNumber(tvRec.count);
          const rawRatio = asNullableNumber(tvRec.ratio);
          const ratio =
            rawRatio !== null
              ? rawRatio > 1
                ? rawRatio / 100
                : rawRatio
              : colTotal > 0
                ? count / colTotal
                : 0;
          return {
            value,
            displayText: asString(
              tvRec.displayText,
              value === null ? "NULL" : value === "" ? "''" : String(value),
            ),
            count,
            ratio,
          };
        });
        return {
          column: asString(col.column ?? col.name),
          dataType: asString(col.dataType ?? col.type, "text"),
          isNumeric: asBoolean(
            col.isNumeric,
            col.minValue !== null && col.minValue !== undefined && col.avgValue !== null,
          ),
          totalRows: colTotal,
          nonNullCount,
          nullCount,
          nullRate,
          distinctCount: asNumber(col.distinctCount),
          minValue:
            col.minValue === undefined || col.minValue === null
              ? null
              : (col.minValue as string | number),
          maxValue:
            col.maxValue === undefined || col.maxValue === null
              ? null
              : (col.maxValue as string | number),
          avgValue: asNullableNumber(col.avgValue),
          sumValue: asNullableNumber(col.sumValue),
          topValues,
        };
      });

      return {
        table: asString(rec.table, input.table),
        schema: asNullableString(rec.schema ?? input.schema),
        totalRows,
        durationMs: asNumber(rec.durationMs),
        columns,
      };
    },

    // 3. Table View Configs & MySQL Physical Column Reorder
    async getTableConfig(
      input: TableConfigGetInput,
      signal?: AbortSignal,
    ): Promise<TableViewConfig | null> {
      const raw = await request<unknown>("/v2/table-configs/get", input, "POST", undefined, signal);
      if (!raw || typeof raw !== "object" || Object.keys(asRecord(raw)).length === 0) {
        return null;
      }
      return normalizeTableViewConfig(raw);
    },

    async saveTableConfig(input: TableConfigSaveInput): Promise<TableViewConfig> {
      const raw = await request<unknown>("/v2/table-configs/save", input, "POST");
      return normalizeTableViewConfig(raw);
    },

    async reorderPhysicalColumns(
      input: ReorderPhysicalColumnsInput,
    ): Promise<ReorderPhysicalColumnsResult> {
      const raw = await request<unknown>("/v2/designers/table/reorder-columns", input, "POST");
      const rec = asRecord(raw);
      const rawStmts = rec.statements ?? rec.sqlStatements ?? rec.previewStatements;
      const statements = Array.isArray(rawStmts)
        ? rawStmts.map((s) => String(s))
        : typeof rawStmts === "string" && rawStmts.trim()
          ? [rawStmts]
          : [];
      return {
        supportedPhysically:
          rec.supportedPhysically === undefined ? true : asBoolean(rec.supportedPhysically, true),
        requiresSqliteRebuild: asBoolean(rec.requiresSqliteRebuild),
        statements,
        executed: asBoolean(rec.executed, !input.previewOnly),
        message: asNullableString(rec.message),
      };
    },

    // 4. Saved SQL Queries & Execution History
    async listSavedQueries(params?: {
      connectionId?: string | null;
      database?: string | null;
      schema?: string | null;
    }): Promise<SavedQueryItem[]> {
      const raw = await request<unknown>("/v2/saved-queries", undefined, "GET", {
        ...(params?.connectionId ? { connectionId: params.connectionId } : {}),
        ...(params?.database ? { database: params.database } : {}),
        ...(params?.schema ? { schema: params.schema } : {}),
      });
      const list = Array.isArray(raw)
        ? raw
        : Array.isArray(asRecord(raw).items)
          ? (asRecord(raw).items as unknown[])
          : [];
      return list.map(normalizeSavedQuery);
    },

    async saveQuery(input: SaveQueryInput): Promise<SavedQueryItem> {
      const raw = await request<unknown>("/v2/saved-queries", input, "POST");
      return normalizeSavedQuery(raw);
    },

    async deleteSavedQuery(id: string): Promise<{ deleted: boolean }> {
      const raw = await request<unknown>(
        `/v2/saved-queries/${encodeURIComponent(id)}`,
        undefined,
        "DELETE",
      );
      const rec = asRecord(raw);
      return { deleted: rec.deleted === undefined ? true : asBoolean(rec.deleted, true) };
    },

    async listQueryHistory(params?: {
      connectionId?: string | null;
      limit?: number;
    }): Promise<QueryHistoryItem[]> {
      const raw = await request<unknown>("/v2/query-history", undefined, "GET", {
        ...(params?.connectionId ? { connectionId: params.connectionId } : {}),
        limit: params?.limit ?? 200,
      });
      const list = Array.isArray(raw)
        ? raw
        : Array.isArray(asRecord(raw).items)
          ? (asRecord(raw).items as unknown[])
          : [];
      return list.map(normalizeHistoryItem);
    },

    async clearQueryHistory(): Promise<{ deleted: boolean }> {
      const raw = await request<unknown>("/v2/query-history", undefined, "DELETE");
      const rec = asRecord(raw);
      return { deleted: rec.deleted === undefined ? true : asBoolean(rec.deleted, true) };
    },

    // 5. Enhanced SQL Execution & Visual EXPLAIN
    async executeSqlV2(
      input: EnhancedSqlExecuteInput,
      signal?: AbortSignal,
    ): Promise<EnhancedSqlExecuteResult> {
      const raw = await request<unknown>("/v2/sql/execute", input, "POST", undefined, signal);
      const rec = asRecord(raw);
      const resultSets = Array.isArray(rec.resultSets)
        ? (rec.resultSets as DesktopDbResultSet[])
        : [];
      const rawMessages = Array.isArray(rec.messages) ? rec.messages : [];
      const messages: SqlStatementMessage[] =
        rawMessages.length > 0
          ? rawMessages.map((msg, idx) => {
              const m = asRecord(msg);
              const rawStatus = asString(m.status, "success").toLowerCase();
              const status: SqlStatementMessage["status"] =
                rawStatus === "error" || rawStatus === "failed"
                  ? "error"
                  : rawStatus === "warning"
                    ? "warning"
                    : rawStatus === "notice"
                      ? "notice"
                      : "success";
              return {
                statementIndex: asNumber(m.statementIndex ?? m.index, idx + 1),
                sqlSnippet: asString(m.sqlSnippet ?? m.sql ?? m.statementText),
                keyword: asNullableString(m.keyword),
                status,
                durationMs: asNumber(m.durationMs),
                affectedRows: asNullableNumber(m.affectedRows),
                returnedRows: asNullableNumber(m.returnedRows ?? m.rowCount),
                message: asString(m.message),
                notices: Array.isArray(m.notices) ? m.notices.map((n) => String(n)) : [],
              };
            })
          : resultSets.map((rs, idx) => ({
              statementIndex: idx + 1,
              sqlSnippet: rs.title ?? `Statement #${idx + 1}`,
              keyword: null,
              status: "success",
              durationMs: 0,
              affectedRows: rs.affectedRows ?? null,
              returnedRows: rs.rowCount,
              message: rs.message ?? "",
              notices: [],
            }));

      const errorCount = asNumber(
        rec.errorCount,
        messages.filter((m) => m.status === "error").length,
      );
      const statementCount = asNumber(
        rec.statementCount,
        Math.max(messages.length, resultSets.length, 1),
      );
      const successCount = asNumber(rec.successCount, Math.max(0, statementCount - errorCount));
      const rawCls = asString(rec.classification, "read").toLowerCase();
      const classification: DesktopDbStatementClassification =
        rawCls === "ddl" ? "ddl" : rawCls === "write" ? "write" : "read";

      return {
        classification,
        durationMs: asNumber(rec.durationMs),
        totalAffectedRows: asNumber(rec.totalAffectedRows),
        statementCount,
        successCount,
        errorCount,
        inTransaction: asBoolean(rec.inTransaction, Boolean(input.transactionId)),
        transactionId: asNullableString(rec.transactionId ?? input.transactionId),
        resultSets,
        messages,
      };
    },

    async explainSql(input: ExplainPlanInput, signal?: AbortSignal): Promise<ExplainPlanResult> {
      const raw = await request<unknown>("/v2/sql/explain", input, "POST", undefined, signal);
      const rec = asRecord(raw);
      const rawNodes = Array.isArray(rec.nodes)
        ? rec.nodes
        : Array.isArray(rec.plan)
          ? rec.plan
          : [];
      const nodes = rawNodes.map((n, idx) => normalizeExplainNode(n, String(idx)));
      const warnings = Array.isArray(rec.warnings) ? rec.warnings.map((w) => String(w)) : [];
      const hasFullScanWarning =
        warnings.length > 0 ||
        (typeof rec.hasFullScanWarning === "boolean"
          ? rec.hasFullScanWarning
          : hasAnyFullScan(nodes));
      return {
        engine: asString(rec.engine, "postgres"),
        durationMs: asNumber(rec.durationMs),
        rawPlan: asNullableString(rec.rawPlan ?? rec.rawPlanText),
        warnings,
        totalCost: asNullableNumber(rec.totalCost),
        hasFullScanWarning,
        nodes,
      };
    },
  };
}

export type DataWorkbenchApi = ReturnType<typeof createDataWorkbenchApi>;
