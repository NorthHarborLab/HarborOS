import type {
  DesktopDbCellValue,
  DesktopDbEngine,
  DesktopDbResultSet,
  DesktopDbSortOrder,
  DesktopDbStatementClassification,
  DesktopDbTarget,
} from "../../definitions/types";

export type {
  DesktopDbCellValue,
  DesktopDbEngine,
  DesktopDbResultSet,
  DesktopDbSortOrder,
  DesktopDbStatementClassification,
  DesktopDbTarget,
};

/**
 * Complete 22 operator codes covering all 20 Navicat 18 filter operator categories,
 * aligned 1-to-1 with backend-data FilterTreeCompiler.cs (#8).
 */
export type FilterOperatorCode =
  | "eq"
  | "neq"
  | "lt"
  | "lte"
  | "gt"
  | "gte"
  | "contains"
  | "icontains"
  | "notContains"
  | "notIcontains"
  | "startsWith"
  | "notStartsWith"
  | "endsWith"
  | "notEndsWith"
  | "isNull"
  | "isNotNull"
  | "isEmpty"
  | "isNotEmpty"
  | "between"
  | "notBetween"
  | "inList"
  | "notInList";

export type FilterOperatorInputMode = "single" | "range" | "list" | "none";

export type FilterLogicOperator = "AND" | "OR";

export interface FilterOperatorMeta {
  code: FilterOperatorCode;
  inputMode: FilterOperatorInputMode;
  zhLabel: string;
  enLabel: string;
  symbol: string;
}

export interface FilterConditionNode {
  id: string;
  kind: "condition";
  enabled: boolean;
  column: string;
  operator: FilterOperatorCode;
  value: string;
  secondValue: string;
  values: string[];
}

export interface FilterGroupNode {
  id: string;
  kind: "group";
  enabled: boolean;
  logic: FilterLogicOperator;
  children: FilterTreeNode[];
}

export type FilterTreeNode = FilterConditionNode | FilterGroupNode;

export interface SerializedFilterConditionPayload {
  id: string;
  kind: "condition";
  enabled: boolean;
  column: string;
  operator: FilterOperatorCode;
  value: string | null;
  secondValue: string | null;
  values: string[];
}

export interface SerializedFilterGroupPayload {
  id: string;
  kind: "group";
  enabled: boolean;
  logic: FilterLogicOperator;
  conditions: SerializedFilterConditionPayload[];
  groups: SerializedFilterGroupPayload[];
  children: (SerializedFilterConditionPayload | SerializedFilterGroupPayload)[];
}

export interface SortRuleItem {
  id: string;
  enabled: boolean;
  column: string;
  direction: DesktopDbSortOrder;
}

/**
 * Aligned with backend-data SortSpecItem: `{ column, direction: "ASC" | "DESC", enabled }`.
 */
export interface SerializedSortRulePayload {
  enabled: boolean;
  column: string;
  direction: "ASC" | "DESC";
}

export type TransactionIsolationLevel =
  | "default"
  | "readUncommitted"
  | "readCommitted"
  | "repeatableRead"
  | "serializable";

export interface TransactionSessionInfo {
  transactionId: string;
  connectionId?: string | null;
  database?: string | null;
  schema?: string | null;
  engine?: DesktopDbEngine | string | null;
  isolationLevel?: string | null;
  startedAt: string;
  lastActiveAt?: string | null;
  expiresAt?: string | null;
  statementCount?: number;
  idleTimeoutSeconds?: number;
  status?: string;
}

export interface BeginTransactionInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  isolationLevel?: TransactionIsolationLevel;
  confirmWrite?: boolean;
}

export interface TransactionActionInput {
  transactionId: string;
  confirmWrite?: boolean;
}

export interface TransactionActionResult {
  transactionId: string;
  committed?: boolean;
  rolledBack?: boolean;
  status: string;
  completedAt?: string | null;
  message?: string | null;
}

export interface RichTableColumnMeta {
  name: string;
  dataType: string;
  comment?: string | null;
  isPrimaryKey?: boolean;
  primaryKeyOrder?: number | null;
  isForeignKey?: boolean;
  fkTargetSchema?: string | null;
  fkTargetTable?: string | null;
  fkTargetColumn?: string | null;
  nullable?: boolean;
  defaultValue?: string | null;
  isAutoIncrement?: boolean;
}

export interface TableRowsV2Input extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  table: string;
  transactionId?: string | null;
  page?: number;
  pageSize?: number;
  limitEnabled?: boolean;
  maxRows?: number;
  includeTotalCount?: boolean;
  filterTree?: SerializedFilterGroupPayload | null;
  sorts?: SerializedSortRulePayload[];
  timeoutSeconds?: number;
}

export interface TableRowsV2Result {
  columns: RichTableColumnMeta[];
  rows: DesktopDbCellValue[][];
  rowLocators: (string | null)[];
  total: number;
  estimatedTotal: number | null;
  totalIsExact: boolean;
  page: number;
  pageSize: number;
  limitEnabled: boolean;
  hasMore: boolean;
  compiledWhereSql: string | null;
  compiledOrderSql: string | null;
  durationMs: number;
}

export interface TableCountInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  table: string;
  transactionId?: string | null;
  filterTree?: SerializedFilterGroupPayload | null;
  timeoutSeconds?: number;
}

export interface TableCountResult {
  total: number;
  durationMs: number;
}

export interface RawCellInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  table: string;
  transactionId?: string | null;
  column: string;
  primaryKey: Record<string, DesktopDbCellValue>;
  rowLocator?: string | null;
  timeoutSeconds?: number;
}

export interface RawCellResult {
  column: string;
  dataType: string | null;
  isNull: boolean;
  textValue: string | null;
  base64Value: string | null;
  byteLength: number;
  mimeType: string | null;
  isBinary: boolean;
  truncated: boolean;
}

export interface TableUpdateMutationItem {
  keys?: Record<string, DesktopDbCellValue>;
  changes: Record<string, DesktopDbCellValue>;
  originalRow?: Record<string, DesktopDbCellValue>;
  rowLocator?: string | null;
}

export interface TableDeleteMutationItem {
  keys?: Record<string, DesktopDbCellValue>;
  originalRow?: Record<string, DesktopDbCellValue>;
  rowLocator?: string | null;
}

export interface TableMutateInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  table: string;
  transactionId?: string | null;
  inserts?: Record<string, DesktopDbCellValue>[];
  updates?: TableUpdateMutationItem[];
  deletes?: TableDeleteMutationItem[];
  previewOnly?: boolean;
  confirmWrite?: boolean;
  timeoutSeconds?: number;
}

export interface TableMutateResult {
  previewOnly: boolean;
  previewStatements: string[];
  insertedCount: number;
  updatedCount: number;
  deletedCount: number;
  totalAffectedRows: number;
  inTransaction: boolean;
  durationMs: number;
}

export interface TableHeaderDisplayConfig {
  showFieldName: boolean;
  showFieldType: boolean;
  showFieldComment: boolean;
}

export interface TableRowLimitConfig {
  limitEnabled: boolean;
  pageSize: number;
  maxRows: number;
  includeTotalCount: boolean;
}

export interface TableViewProfile {
  id: string;
  name: string;
  filterTree: FilterGroupNode | SerializedFilterGroupPayload | null;
  sorts: SortRuleItem[] | SerializedSortRulePayload[];
  columnOrder: string[];
  hiddenColumns: string[];
  updatedAt?: string;
}

export interface TableViewConfig {
  showFieldName: boolean;
  showDataType: boolean;
  showComment: boolean;
  columnOrder: string[];
  hiddenColumns: string[];
  limitEnabled: boolean;
  rowLimit: number;
  pageSize: number;
  includeTotalCount: boolean;
  activeProfileId: string | null;
  profiles: TableViewProfile[];
}

export interface TableConfigGetInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  table: string;
}

export interface TableConfigSaveInput extends TableConfigGetInput {
  showFieldName?: boolean;
  showDataType: boolean;
  showComment: boolean;
  columnOrder: string[];
  hiddenColumns: string[];
  limitEnabled: boolean;
  rowLimit: number;
  pageSize?: number;
  includeTotalCount?: boolean;
  activeProfileId?: string | null;
  profiles?: TableViewProfile[];
}

export interface ReorderPhysicalColumnsInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  table: string;
  columnOrder: string[];
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface ReorderPhysicalColumnsResult {
  supportedPhysically: boolean;
  requiresSqliteRebuild: boolean;
  statements: string[];
  executed: boolean;
  message?: string | null;
}

export interface ColumnTopValueItem {
  value: DesktopDbCellValue;
  displayText: string;
  count: number;
  ratio: number;
}

export interface ColumnAnalysisProfile {
  column: string;
  dataType: string;
  isNumeric: boolean;
  totalRows: number;
  nonNullCount: number;
  nullCount: number;
  nullRate: number;
  distinctCount: number;
  minValue: string | number | null;
  maxValue: string | number | null;
  avgValue: number | null;
  sumValue: number | null;
  topValues: ColumnTopValueItem[];
}

export interface TableAnalyzeInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  table: string;
  filterTree?: SerializedFilterGroupPayload | null;
  transactionId?: string | null;
  timeoutSeconds?: number;
}

export interface TableAnalysisResult {
  table: string;
  schema: string | null;
  totalRows: number;
  durationMs: number;
  columns: ColumnAnalysisProfile[];
}

export interface SavedQueryItem {
  id: string;
  connectionId: string | null;
  database: string | null;
  schema: string | null;
  name: string;
  folder: string | null;
  sqlText: string;
  createdAt: string;
  updatedAt: string;
}

export interface SaveQueryInput {
  id?: string;
  connectionId?: string | null;
  database?: string | null;
  schema?: string | null;
  name: string;
  folder?: string | null;
  sqlText: string;
}

export interface QueryHistoryItem {
  id: string;
  connectionId: string | null;
  database: string | null;
  schema: string | null;
  sqlText: string;
  classification: string;
  durationMs: number;
  affectedRows: number | null;
  status: string;
  errorMessage?: string | null;
  executedAt: string;
}

export interface SqlStatementMessage {
  statementIndex: number;
  sqlSnippet: string;
  keyword?: string | null;
  status: "success" | "error" | "notice" | "warning";
  durationMs: number;
  affectedRows: number | null;
  returnedRows: number | null;
  message: string;
  notices: string[];
}

export interface EnhancedSqlExecuteInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  transactionId?: string | null;
  sql: string;
  maxRows?: number;
  timeoutSeconds?: number;
  continueOnError?: boolean;
  confirmWrite?: boolean;
}

export interface EnhancedSqlExecuteResult {
  classification: DesktopDbStatementClassification;
  durationMs: number;
  totalAffectedRows: number;
  statementCount: number;
  successCount: number;
  errorCount: number;
  inTransaction: boolean;
  transactionId: string | null;
  resultSets: DesktopDbResultSet[];
  messages: SqlStatementMessage[];
}

export interface ExplainPlanInput extends DesktopDbTarget {
  database?: string | null;
  schema?: string | null;
  transactionId?: string | null;
  sql: string;
  analyze?: boolean;
  timeoutSeconds?: number;
  confirmWrite?: boolean;
}

export interface ExplainPlanNode {
  id: string;
  operation: string;
  objectName: string | null;
  accessType: string | null;
  startupCost: number | null;
  totalCost: number | null;
  planRows: number | null;
  actualRows: number | null;
  actualTimeMs: number | null;
  filter: string | null;
  extra: string | null;
  isFullTableScan: boolean;
  warning: string | null;
  children: ExplainPlanNode[];
}

export interface ExplainPlanResult {
  engine: DesktopDbEngine | string;
  durationMs: number;
  rawPlan: string | null;
  warnings: string[];
  totalCost: number | null;
  hasFullScanWarning: boolean;
  nodes: ExplainPlanNode[];
}

export interface ForeignKeyDrilldownEvent {
  sourceTable: string;
  sourceColumn: string;
  targetSchema: string | null;
  targetTable: string;
  targetColumn: string;
  value: DesktopDbCellValue;
}

export interface CellEditorSelection {
  rowKey: string;
  rowIndex: number;
  rowLocator: string | null;
  column: RichTableColumnMeta;
  value: DesktopDbCellValue;
  originalValue: DesktopDbCellValue;
  isInsertedRow: boolean;
  isDeletedRow: boolean;
  primaryKeyValues: Record<string, DesktopDbCellValue>;
  originalRowValues: Record<string, DesktopDbCellValue>;
}

export type CellEditorDockPlacement = "bottom" | "right";
export type CellEditorActiveTab = "text" | "hex" | "image" | "web";
export type WorkbenchViewMode = "grid" | "form";
