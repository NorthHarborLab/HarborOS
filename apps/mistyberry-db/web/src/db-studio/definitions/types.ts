import type {
  DesktopDbCellValue,
  DesktopDbColumnInfo,
  DesktopDbConnection as SdkDesktopDbConnection,
  DesktopDbConnectionInput as SdkDesktopDbConnectionInput,
  DesktopDbConnectionTestResult,
  DesktopDbConnectionUpdateInput as SdkDesktopDbConnectionUpdateInput,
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
} from "@mistyberry/desktop-sdk";
import type {
  RelationalDbEngine,
  RoutineKind,
  SchemaTargetRef,
  TableDesignerSubTab,
} from "../features/schema/schemaTypes";

export type DbEnvColor = "none" | "dev" | "staging" | "prod";

export type DbSidebarActivityId = "explorer" | "queries" | "tools" | "tabs";

export type ConnectionPasswordMode = "direct" | "secret";

export interface DesktopDbAvailableSecret {
  secretKey: string;
  name: string;
  category: string;
  description: string;
  updatedAtMs: number;
  scope: "personal" | "service";
}

export interface DesktopDbConnection extends SdkDesktopDbConnection {
  groupName?: string | null;
  envColor?: DbEnvColor | string | null;
}

export interface DesktopDbConnectionInput extends SdkDesktopDbConnectionInput {
  password?: string | null;
  groupName?: string | null;
  envColor?: DbEnvColor | null;
}

export interface DesktopDbConnectionUpdateInput extends SdkDesktopDbConnectionUpdateInput {
  password?: string | null;
  groupName?: string | null;
  envColor?: DbEnvColor | null;
}

export interface DesktopDbConnectionList {
  items: DesktopDbConnection[];
  total: number;
}

export type {
  DesktopDbCellValue,
  DesktopDbColumnInfo,
  DesktopDbConnectionTestResult,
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
  failed: boolean;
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
  database: string | null;
  schema: string | null;
  sql: string;
  maxRows: number;
  timeoutSeconds: number;
  executing: boolean;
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
  readOnlyTarget: boolean;
  database: string | null;
  schema: string | null;
  table: string;
  initialFilterColumn?: string | null;
  initialFilterValue?: DesktopDbCellValue;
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

export interface TableDesignerTab {
  id: string;
  kind: "table-designer";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: RelationalDbEngine;
  target: SchemaTargetRef;
  readOnlyTarget: boolean;
  tableName: string | null;
  isNew: boolean;
  initialSubTab: TableDesignerSubTab;
  subTabNonce: number;
}

export interface ViewDesignerTab {
  id: string;
  kind: "view-designer";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: RelationalDbEngine;
  target: SchemaTargetRef;
  readOnlyTarget: boolean;
  viewName: string | null;
  isMaterialized: boolean;
  isNew: boolean;
}

export interface RoutineDesignerTab {
  id: string;
  kind: "routine-designer";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: RelationalDbEngine;
  target: SchemaTargetRef;
  readOnlyTarget: boolean;
  routineName: string | null;
  routineKind: RoutineKind;
  isNew: boolean;
}

export interface UserPrivilegeDesignerTab {
  id: string;
  kind: "user-designer";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: "postgres" | "mysql";
  target: SchemaTargetRef;
  readOnlyTarget: boolean;
  initialUsername: string | null;
  initialHost: string | null;
  isNew: boolean;
  selectionNonce: number;
}

export interface StructureSyncTab {
  id: string;
  kind: "structure-sync";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: RelationalDbEngine;
  initialSource?: SchemaTargetRef;
}

export interface DataSyncTab {
  id: string;
  kind: "data-sync";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: RelationalDbEngine;
  initialSource?: SchemaTargetRef;
}

export interface ErDiagramTab {
  id: string;
  kind: "er-diagram";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: RelationalDbEngine;
  target: SchemaTargetRef;
}

export interface ServerMonitorTab {
  id: string;
  kind: "server-monitor";
  title: string;
  targetKey: string;
  targetLabel: string;
  engine: RelationalDbEngine;
  target: SchemaTargetRef;
  readOnlyTarget: boolean;
}

export type RelationalWorkspaceTab =
  | SqlQueryTab
  | TableBrowseTab
  | TableStructureTab
  | TableDesignerTab
  | ViewDesignerTab
  | RoutineDesignerTab
  | UserPrivilegeDesignerTab
  | StructureSyncTab
  | DataSyncTab
  | ErDiagramTab
  | ServerMonitorTab;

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
  groupName: string;
  envColor: DbEnvColor;
  host: string;
  port: string;
  database: string;
  username: string;
  passwordMode?: ConnectionPasswordMode;
  password?: string;
  passwordSecretReference: string;
  sqliteFilePath: string;
  redisDatabase: string;
  sslMode: string;
  readOnly: boolean;
}

export type GridFlatRow = Record<string, DesktopDbCellValue> & {
  __rowKey: string;
};
