import type {
  DesktopDbCellValue,
  DesktopDbColumnInfo,
  DesktopDbConnection,
  DesktopDbConnectionInput,
  DesktopDbConnectionList,
  DesktopDbConnectionTestResult,
  DesktopDbConnectionUpdateInput,
  DesktopDbEngine,
  DesktopDbExecuteResult,
  DesktopDbIndexInfo,
  DesktopDbObjectItem,
  DesktopDbResultColumn,
  DesktopDbResultSet,
  DesktopDbSortOrder,
  DesktopDbSqliteInspectResult,
  DesktopDbStatementClassification,
  DesktopDbTableDescription,
  DesktopDbTarget,
  DesktopRedisCommandResult,
  DesktopRedisEntry,
  DesktopRedisKeyItem,
  DesktopRedisKeyValue,
} from "@harbor/desktop-sdk";

export type {
  DesktopDbCellValue,
  DesktopDbColumnInfo,
  DesktopDbConnection,
  DesktopDbConnectionInput,
  DesktopDbConnectionList,
  DesktopDbConnectionTestResult,
  DesktopDbConnectionUpdateInput,
  DesktopDbEngine,
  DesktopDbExecuteResult,
  DesktopDbIndexInfo,
  DesktopDbObjectItem,
  DesktopDbResultColumn,
  DesktopDbResultSet,
  DesktopDbSortOrder,
  DesktopDbSqliteInspectResult,
  DesktopDbStatementClassification,
  DesktopDbTableDescription,
  DesktopDbTarget,
  DesktopRedisCommandResult,
  DesktopRedisEntry,
  DesktopRedisKeyItem,
  DesktopRedisKeyValue,
};

export type ActiveDbTarget =
  | {
      kind: "connection";
      key: string;
      connectionId: string;
      name: string;
      engine: DesktopDbEngine;
      readOnly: boolean;
      connection: DesktopDbConnection;
    }
  | {
      kind: "adhoc-sqlite";
      key: string;
      filePath: string;
      fileName: string;
      sizeBytes: number;
      writableByProcess: boolean;
      existingConnectionId: string | null;
      engine: "sqlite";
      readOnly: true;
    };

export interface AdhocSqliteEntry {
  key: string;
  filePath: string;
  fileName: string;
  sizeBytes: number;
  writableByProcess: boolean;
  existingConnectionId: string | null;
  initialTables: DesktopDbObjectItem[];
}

export interface TargetObjectTreeState {
  loading: boolean;
  loaded: boolean;
  error: string | null;
  schemas: string[];
  items: DesktopDbObjectItem[];
}

export interface SqlQueryTab {
  id: string;
  kind: "sql";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: DesktopDbEngine;
  target: DesktopDbTarget;
  readOnlyTarget: boolean;
  sql: string;
  maxRows: number;
  timeoutSeconds: number;
  executing: boolean;
  lastError: string | null;
  result: DesktopDbExecuteResult | null;
  activeResultSetIndex: number;
}

export interface TableBrowseFilterDraft {
  filterColumn: string;
  filterOperator: string;
  filterValue: string;
}

export interface TableBrowseTab {
  id: string;
  kind: "browse";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: DesktopDbEngine;
  target: DesktopDbTarget;
  schema: string | null;
  table: string;
}

export interface TableStructureTab {
  id: string;
  kind: "structure";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: DesktopDbEngine;
  target: DesktopDbTarget;
  schema: string | null;
  table: string;
}

export type RelationalWorkspaceTab = SqlQueryTab | TableBrowseTab | TableStructureTab;

export type RedisWorkspaceTabMode = "keys" | "console";
export type RedisKeyDisplayMode = "tree" | "list";

export interface RedisTreeFolderNode {
  kind: "folder";
  id: string;
  name: string;
  prefix: string;
  keyCount: number;
  children: RedisTreeNode[];
}

export interface RedisTreeLeafNode {
  kind: "key";
  id: string;
  label: string;
  item: DesktopRedisKeyItem;
}

export type RedisTreeNode = RedisTreeFolderNode | RedisTreeLeafNode;

export interface RedisConsoleHistoryItem {
  id: number;
  commandLine: string;
  command: string;
  isWrite: boolean;
  durationMs: number;
  output: string;
  isError?: boolean;
  executedAt: string;
}

export interface WriteConfirmationRequest {
  title: string;
  targetLabel: string;
  engineLabel: string;
  operationKindLabel: string;
  serverMessage: string;
  previewText: string;
  onConfirm: () => Promise<void>;
}

export interface ConnectionFormDraft {
  id?: string;
  version?: number;
  name: string;
  engine: DesktopDbEngine;
  host: string;
  port: string;
  database: string;
  username: string;
  passwordSecretReference: string;
  sqliteFilePath: string;
  redisDatabase: string;
  sslMode: string;
  readOnly: boolean;
}

export type GridFlatRow = Record<string, DesktopDbCellValue> & {
  __rowKey: string;
};
