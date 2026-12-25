export type DesktopDbEngine = "sqlite" | "postgres" | "mysql" | "redis";

export type DesktopDbStatementClassification = "read" | "write" | "ddl";

/** Driver-normalised cell value; large integers, decimals, dates, GUIDs and binary are strings. */
export type DesktopDbCellValue = string | number | boolean | null;

export type DesktopDbSortOrder = "asc" | "desc";

export interface DesktopDbConnection {
  id: string;
  name: string;
  engine: DesktopDbEngine;
  host: string | null;
  port: number | null;
  database: string | null;
  username: string | null;
  passwordSecretReference: string | null;
  sqliteFilePath: string | null;
  redisDatabase: number | null;
  sslMode: string | null;
  readOnly: boolean;
  version: number;
  createdAt: string;
  updatedAt: string;
}

export interface DesktopDbConnectionList {
  canQuery: boolean;
  canWrite: boolean;
  canManage: boolean;
  secretReferences: string[];
  items: DesktopDbConnection[];
  total: number;
}

export interface DesktopDbConnectionInput {
  name: string;
  engine: DesktopDbEngine;
  host?: string | null;
  port?: number | null;
  database?: string | null;
  username?: string | null;
  passwordSecretReference?: string | null;
  sqliteFilePath?: string | null;
  redisDatabase?: number | null;
  sslMode?: string | null;
  readOnly?: boolean;
}

export interface DesktopDbConnectionUpdateInput extends DesktopDbConnectionInput {
  version: number;
}

export interface DesktopDbDeleteResult {
  deleted: boolean;
}

export interface DesktopDbConnectionTestResult {
  reachable: boolean;
  engine: DesktopDbEngine;
  serverVersion: string | null;
  latencyMs: number | null;
  readOnly: boolean;
  message: string | null;
}

export interface DesktopDbObjectItem {
  name: string;
  schema: string | null;
  kind: string;
  estimatedRows: number | null;
}

export interface DesktopDbSqliteInspectResult {
  filePath: string;
  fileName: string;
  sizeBytes: number;
  writableByProcess: boolean;
  existingConnectionId: string | null;
  tables: DesktopDbObjectItem[];
}

/** Either a saved connection or an ad-hoc (always read-only) SQLite file. */
export interface DesktopDbTarget {
  connectionId?: string | null;
  sqliteFilePath?: string | null;
}

export interface DesktopDbListObjectsInput extends DesktopDbTarget {
  schema?: string | null;
}

export interface DesktopDbObjectList {
  engine: DesktopDbEngine;
  schemas: string[];
  items: DesktopDbObjectItem[];
}

export interface DesktopDbDescribeTableInput extends DesktopDbTarget {
  schema?: string | null;
  table: string;
}

export interface DesktopDbColumnInfo {
  name: string;
  dataType: string;
  nullable: boolean;
  isPrimaryKey: boolean;
  defaultValue: string | null;
}

export interface DesktopDbIndexInfo {
  name: string;
  unique: boolean;
  columns: string[];
}

export interface DesktopDbTableDescription {
  schema: string | null;
  table: string;
  ddl: string | null;
  columns: DesktopDbColumnInfo[];
  indexes: DesktopDbIndexInfo[];
}

export interface DesktopDbBrowseRowsInput extends DesktopDbTarget {
  schema?: string | null;
  table: string;
  page: number;
  pageSize: number;
  sortColumn?: string | null;
  sortOrder?: DesktopDbSortOrder | null;
  filterColumn?: string | null;
  filterOperator?: string | null;
  filterValue?: string | null;
}

export interface DesktopDbResultColumn {
  name: string;
  dataType: string | null;
}

export interface DesktopDbTableRows {
  columns: DesktopDbResultColumn[];
  /** Positional rows ordered exactly like {@link columns}. */
  rows: DesktopDbCellValue[][];
  total: number;
  page: number;
  pageSize: number;
  durationMs: number;
}

export interface DesktopDbExecuteInput extends DesktopDbTarget {
  sql: string;
  maxRows?: number;
  timeoutSeconds?: number;
  /** Required for write/DDL statements; otherwise the server answers 428 db_write_confirmation_required. */
  confirmWrite?: boolean;
}

export interface DesktopDbResultSet {
  title: string | null;
  columns: DesktopDbResultColumn[];
  rows: DesktopDbCellValue[][];
  rowCount: number;
  truncated: boolean;
  affectedRows: number | null;
  message: string | null;
}

export interface DesktopDbExecuteResult {
  classification: DesktopDbStatementClassification;
  durationMs: number;
  totalAffectedRows: number;
  resultSets: DesktopDbResultSet[];
}

export interface DesktopRedisKeysQuery {
  cursor?: string;
  pattern?: string;
  count?: number;
}

export interface DesktopRedisKeyItem {
  key: string;
  keyType: string;
  ttlSeconds: number | null;
}

export interface DesktopRedisKeyList {
  /** "0" means the SCAN iteration has finished. */
  cursor: string;
  serverInfoSummary: string | null;
  dbSize: number | null;
  items: DesktopRedisKeyItem[];
}

export interface DesktopRedisEntry {
  field: string | null;
  value: string;
  score: number | null;
}

export interface DesktopRedisKeyValue {
  key: string;
  keyType: string;
  ttlSeconds: number | null;
  size: number | null;
  stringValue: string | null;
  entries: DesktopRedisEntry[];
}

export interface DesktopRedisSaveKeyInput {
  key: string;
  keyType: string;
  stringValue?: string | null;
  entries?: DesktopRedisEntry[] | null;
  ttlSeconds?: number | null;
  confirmWrite?: boolean;
}

export interface DesktopRedisSaveKeyResult {
  saved: boolean;
  key: string;
}

export interface DesktopRedisDeleteKeyInput {
  key: string;
  confirmWrite?: boolean;
}

export interface DesktopRedisDeleteKeyResult {
  deleted: boolean;
}

export interface DesktopRedisCommandInput {
  commandLine: string;
  confirmWrite?: boolean;
}

export interface DesktopRedisCommandResult {
  command: string;
  isWrite: boolean;
  durationMs: number;
  output: string;
}

export interface DesktopDevDatabase {
  connections(): Promise<DesktopDbConnectionList>;
  createConnection(input: DesktopDbConnectionInput): Promise<DesktopDbConnection>;
  updateConnection(id: string, input: DesktopDbConnectionUpdateInput): Promise<DesktopDbConnection>;
  deleteConnection(id: string, version?: number): Promise<DesktopDbDeleteResult>;
  testConnection(id: string): Promise<DesktopDbConnectionTestResult>;
  inspectSqlite(filePath: string): Promise<DesktopDbSqliteInspectResult>;
  listObjects(input: DesktopDbListObjectsInput): Promise<DesktopDbObjectList>;
  describeTable(input: DesktopDbDescribeTableInput): Promise<DesktopDbTableDescription>;
  browseTableRows(input: DesktopDbBrowseRowsInput): Promise<DesktopDbTableRows>;
  execute(input: DesktopDbExecuteInput): Promise<DesktopDbExecuteResult>;
  redisKeys(id: string, query?: DesktopRedisKeysQuery): Promise<DesktopRedisKeyList>;
  redisGetKey(id: string, key: string): Promise<DesktopRedisKeyValue>;
  redisSaveKey(id: string, input: DesktopRedisSaveKeyInput): Promise<DesktopRedisSaveKeyResult>;
  redisDeleteKey(
    id: string,
    input: DesktopRedisDeleteKeyInput,
  ): Promise<DesktopRedisDeleteKeyResult>;
  redisCommand(id: string, input: DesktopRedisCommandInput): Promise<DesktopRedisCommandResult>;
}

export type DesktopDevDatabaseMethod = `devDatabase.${keyof DesktopDevDatabase}`;
