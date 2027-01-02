import type {
  DesktopDbCellValue,
  DesktopDbConnection,
  DesktopDbEngine,
  DesktopDbResultSet,
} from "@mistyberry/desktop-sdk";

export type RelationalDbEngine = "postgres" | "mysql" | "sqlite";
export type SchemaEnvColor = "none" | "dev" | "staging" | "prod";

export interface SchemaConnectionProfile extends DesktopDbConnection {
  groupName?: string | null;
  envColor?: SchemaEnvColor | string | null;
}

export interface SchemaTargetRef {
  connectionId?: string | null;
  sqliteFilePath?: string | null;
  database?: string | null;
  schema?: string | null;
}

export type RunConfirmedWriteFn = <T>(options: {
  title: string;
  operationKindLabel: string;
  previewText: string;
  targetLabel?: string;
  engineLabel?: string;
  attempt: (confirmWrite?: boolean) => Promise<T>;
}) => Promise<{ confirmed: true; value: T } | { confirmed: false }>;

export interface EngineFeatureCapabilities {
  databases: boolean;
  schemas: boolean;
  materializedViews: boolean;
  sequences: boolean;
  types: boolean;
  excludes: boolean;
  rules: boolean;
  roles: boolean;
  users: boolean;
  events: boolean;
  partitions: boolean;
  physicalColumnReorder: boolean;
  engines: boolean;
  charsets: boolean;
  pragma: boolean;
  tableRebuild: boolean;
  sessionsMonitor: boolean;
}

export interface CatalogSchemaNode {
  name: string;
  owner?: string | null;
  isSystem?: boolean;
  comment?: string | null;
}

export interface CatalogDatabaseNode {
  name: string;
  owner?: string | null;
  charset?: string | null;
  collation?: string | null;
  encoding?: string | null;
  sizeBytes?: number | null;
  isCurrent?: boolean;
  schemas: CatalogSchemaNode[];
}

export interface CatalogHierarchyResult {
  engine: RelationalDbEngine;
  currentDatabase: string | null;
  currentSchema: string | null;
  capabilities: EngineFeatureCapabilities;
  databases: CatalogDatabaseNode[];
}

export type NamespaceManageAction =
  | "createDatabase"
  | "alterDatabase"
  | "dropDatabase"
  | "createSchema"
  | "renameSchema"
  | "alterSchemaOwner"
  | "dropSchema";

export interface NamespaceManageInput extends SchemaTargetRef {
  action: NamespaceManageAction;
  name: string;
  newName?: string | null;
  owner?: string | null;
  charset?: string | null;
  collation?: string | null;
  cascade?: boolean;
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface NamespaceManageResult {
  sqlStatements: string[];
  executed: boolean;
  message?: string | null;
}

export type CatalogObjectKind =
  | "table"
  | "view"
  | "materializedView"
  | "function"
  | "procedure"
  | "event"
  | "sequence"
  | "type"
  | "index"
  | "trigger"
  | "savedQuery"
  | "user";

export interface CatalogObjectSummary {
  name: string;
  kind: CatalogObjectKind;
  database?: string | null;
  schema?: string | null;
  comment?: string | null;
  estimatedRows?: number | null;
  argumentSignature?: string | null;
  returnType?: string | null;
  owner?: string | null;
  engineName?: string | null;
  collation?: string | null;
  definition?: string | null;
}

export interface CatalogObjectListResult {
  database?: string | null;
  schema?: string | null;
  items: CatalogObjectSummary[];
}

export interface AutocompleteColumnItem {
  table: string;
  column: string;
  dataType: string;
  comment?: string | null;
  isPrimaryKey: boolean;
}

export interface AutocompleteColumnsResult {
  database: string | null;
  schema: string | null;
  columns: AutocompleteColumnItem[];
}

export interface CatalogHydratedEvent {
  targetKey: string;
  engine: RelationalDbEngine;
  activeDatabase: string | null;
  activeSchema: string | null;
  databases: string[];
  schemas: string[];
  items?: CatalogObjectSummary[];
}

export interface SavedQuerySummary {
  id: string;
  connectionId?: string | null;
  dbName?: string | null;
  schemaName?: string | null;
  name: string;
  folder?: string | null;
  sqlText: string;
  createdAt?: string | null;
  updatedAt?: string | null;
}

export type TableSubfeatureKind =
  | "columns"
  | "indexes"
  | "foreignKeys"
  | "uniqueKeys"
  | "checks"
  | "excludes"
  | "rules"
  | "triggers"
  | "partitions";

export type TableDesignerSubTab = TableSubfeatureKind | "options" | "comment" | "sqlPreview";

export interface TableColumnAst {
  id: string;
  originalName?: string | null;
  name: string;
  dataType: string;
  length?: string | number | null;
  scale?: number | null;
  notNull: boolean;
  primaryKeyOrder: number | null;
  defaultValue?: string | null;
  comment?: string | null;
  autoIncrement: boolean;
  identityMode?: "" | "ALWAYS" | "BY DEFAULT";
  generatedKind?: "" | "VIRTUAL" | "STORED";
  generatedExpression?: string | null;
  isUnsigned?: boolean;
  isZerofill?: boolean;
  onUpdateCurrentTimestamp?: boolean;
  charset?: string | null;
  collation?: string | null;
  arrayDimensions?: number;
}

export interface TableIndexColumnAst {
  columnName: string;
  sortOrder?: "ASC" | "DESC";
  length?: number | null;
  opClass?: string | null;
}

export interface TableIndexAst {
  id: string;
  originalName?: string | null;
  name: string;
  unique: boolean;
  method?: string | null;
  columns: TableIndexColumnAst[];
  whereClause?: string | null;
  comment?: string | null;
}

export interface TableForeignKeyAst {
  id: string;
  originalName?: string | null;
  name: string;
  columns: string[];
  referencedSchema?: string | null;
  referencedTable: string;
  referencedColumns: string[];
  onDelete: string;
  onUpdate: string;
  deferrable?: boolean;
}

export interface TableUniqueKeyAst {
  id: string;
  originalName?: string | null;
  name: string;
  columns: string[];
  comment?: string | null;
}

export interface TableCheckAst {
  id: string;
  originalName?: string | null;
  name: string;
  expression: string;
  noInherit?: boolean;
  notValid?: boolean;
  enforced?: boolean;
}

export interface TableExcludeElementAst {
  expression: string;
  operator: string;
}

export interface TableExcludeAst {
  id: string;
  originalName?: string | null;
  name: string;
  indexMethod: string;
  elements: TableExcludeElementAst[];
  whereClause?: string | null;
}

export interface TableRuleAst {
  id: string;
  originalName?: string | null;
  name: string;
  event: "SELECT" | "INSERT" | "UPDATE" | "DELETE";
  doInstead: boolean;
  whereClause?: string | null;
  commandsSql: string;
}

export type TriggerEventKind = "INSERT" | "UPDATE" | "DELETE" | "TRUNCATE";

export interface TableTriggerAst {
  id: string;
  originalName?: string | null;
  name: string;
  timing: "BEFORE" | "AFTER" | "INSTEAD OF";
  events: TriggerEventKind[];
  level: "ROW" | "STATEMENT";
  whenCondition?: string | null;
  bodySql: string;
  enabled?: boolean;
}

export interface TablePartitionItemAst {
  id: string;
  name: string;
  boundExpression: string;
  tablespace?: string | null;
}

export interface TablePartitionSpecAst {
  strategy?: "" | "RANGE" | "LIST" | "HASH";
  expression?: string | null;
  items: TablePartitionItemAst[];
}

export interface TableEngineOptionsAst {
  mysqlEngine?: string | null;
  charset?: string | null;
  collation?: string | null;
  autoIncrementStart?: number | null;
  rowFormat?: string | null;
  tablespace?: string | null;
  unlogged?: boolean;
  fillfactor?: number | null;
  withoutRowId?: boolean;
  strict?: boolean;
}

export interface TableDesignAst {
  database?: string | null;
  schema?: string | null;
  tableName: string;
  originalTableName?: string | null;
  comment?: string | null;
  columns: TableColumnAst[];
  indexes: TableIndexAst[];
  foreignKeys: TableForeignKeyAst[];
  uniqueKeys: TableUniqueKeyAst[];
  checks: TableCheckAst[];
  excludes: TableExcludeAst[];
  rules: TableRuleAst[];
  triggers: TableTriggerAst[];
  partitions: TablePartitionSpecAst;
  options: TableEngineOptionsAst;
  ddl?: string | null;
}

export interface TableSaveInput extends SchemaTargetRef {
  isNewTable: boolean;
  original?: TableDesignAst | null;
  draft: TableDesignAst;
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface TableSaveResult {
  sqlStatements: string[];
  requiresSqliteRebuild: boolean;
  warnings: string[];
  executed: boolean;
  table?: TableDesignAst | null;
}

export interface TableReorderColumnsInput extends SchemaTargetRef {
  table: string;
  orderedColumns: string[];
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface TableReorderColumnsResult {
  supportedPhysically: boolean;
  requiresSqliteRebuild: boolean;
  sqlStatements: string[];
  executed: boolean;
}

export type TableMaintainAction =
  | "truncate"
  | "drop"
  | "duplicateStructure"
  | "duplicateWithData"
  | "rename"
  | "vacuum"
  | "analyze"
  | "optimize"
  | "integrityCheck"
  | "refreshMaterializedView";

export interface TableMaintainInput extends SchemaTargetRef {
  table: string;
  action: TableMaintainAction;
  targetName?: string | null;
  cascade?: boolean;
  concurrently?: boolean;
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface TableMaintainResult {
  sqlStatements: string[];
  executed: boolean;
  messages: string[];
}

export interface ViewDesignAst {
  database?: string | null;
  schema?: string | null;
  viewName: string;
  originalViewName?: string | null;
  isMaterialized: boolean;
  selectSql: string;
  checkOption: "NONE" | "LOCAL" | "CASCADED";
  algorithm: "UNDEFINED" | "MERGE" | "TEMPTABLE";
  sqlSecurity: "DEFINER" | "INVOKER";
  definer?: string | null;
  withData: boolean;
  tablespace?: string | null;
  comment?: string | null;
  ddl?: string | null;
}

export interface ViewSaveInput extends SchemaTargetRef {
  isNewView: boolean;
  original?: ViewDesignAst | null;
  draft: ViewDesignAst;
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface ViewSaveResult {
  sqlStatements: string[];
  executed: boolean;
  view?: ViewDesignAst | null;
}

export type RoutineKind = "function" | "procedure" | "event";
export type RoutineParamMode = "IN" | "OUT" | "INOUT" | "VARIADIC";

export interface RoutineParameterAst {
  id: string;
  mode: RoutineParamMode;
  name: string;
  dataType: string;
  defaultValue?: string | null;
}

export interface RoutineDesignAst {
  database?: string | null;
  schema?: string | null;
  name: string;
  originalName?: string | null;
  kind: RoutineKind;
  parameters: RoutineParameterAst[];
  returnType: string;
  returnsSet: boolean;
  language: string;
  bodySql: string;
  volatility: "VOLATILE" | "STABLE" | "IMMUTABLE";
  securityDefiner: boolean;
  strictNulls: boolean;
  deterministic: boolean;
  sqlDataAccess: "CONTAINS SQL" | "NO SQL" | "READS SQL DATA" | "MODIFIES SQL DATA";
  scheduleKind: "EVERY" | "AT";
  intervalValue: string;
  intervalUnit: "SECOND" | "MINUTE" | "HOUR" | "DAY" | "WEEK" | "MONTH";
  executeAt?: string | null;
  startsAt?: string | null;
  endsAt?: string | null;
  onCompletionPreserve: boolean;
  eventEnabled: boolean;
  comment?: string | null;
  ddl?: string | null;
}

export interface RoutineSaveInput extends SchemaTargetRef {
  isNewRoutine: boolean;
  original?: RoutineDesignAst | null;
  draft: RoutineDesignAst;
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface RoutineSaveResult {
  sqlStatements: string[];
  executed: boolean;
  routine?: RoutineDesignAst | null;
}

export interface RoutineExecuteParamValue {
  name: string;
  mode: RoutineParamMode;
  dataType: string;
  value: string;
  isNull: boolean;
}

export interface RoutineExecuteInput extends SchemaTargetRef {
  name: string;
  kind: RoutineKind;
  parameters: RoutineExecuteParamValue[];
  confirmWrite?: boolean;
}

export interface RoutineExecuteResult {
  executedSql: string;
  durationMs: number;
  resultSets: DesktopDbResultSet[];
  outParameters: Record<string, DesktopDbCellValue>;
  messages: string[];
}

export interface DatabaseUserSummary {
  username: string;
  host?: string | null;
  displayKey: string;
  isRole: boolean;
  canLogin: boolean;
  isSuperuser: boolean;
  accountLocked: boolean;
  validUntil?: string | null;
  memberOf: string[];
}

export type PrivilegeScopeKind = "global" | "database" | "schema" | "table" | "routine";

export interface PrivilegeGrantEntry {
  id: string;
  scope: PrivilegeScopeKind;
  database?: string | null;
  schema?: string | null;
  objectName?: string | null;
  privileges: string[];
  withGrantOption: boolean;
}

export interface DatabaseUserDesignAst {
  engine: "postgres" | "mysql";
  username: string;
  originalUsername?: string | null;
  host: string;
  originalHost?: string | null;
  password?: string | null;
  isRole: boolean;
  canLogin: boolean;
  isSuperuser: boolean;
  createDb: boolean;
  createRole: boolean;
  inherit: boolean;
  replication: boolean;
  bypassRls: boolean;
  connectionLimit: number;
  validUntil?: string | null;
  accountLocked: boolean;
  maxQueriesPerHour: number;
  maxUpdatesPerHour: number;
  maxConnectionsPerHour: number;
  maxUserConnections: number;
  sslType: "NONE" | "ANY" | "X509" | "SPECIFIED";
  memberOfRoles: string[];
  grants: PrivilegeGrantEntry[];
  comment?: string | null;
  ddl?: string | null;
}

export interface DatabaseUserSaveInput extends SchemaTargetRef {
  isNewUser: boolean;
  original?: DatabaseUserDesignAst | null;
  draft: DatabaseUserDesignAst;
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface DatabaseUserSaveResult {
  sqlStatements: string[];
  executed: boolean;
  user?: DatabaseUserDesignAst | null;
}

export interface DatabaseUserDropInput extends SchemaTargetRef {
  username: string;
  host?: string | null;
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface ServerSessionItem {
  pid: string;
  user: string;
  host: string;
  database: string;
  state: string;
  command: string;
  durationSeconds: number;
  waitEvent: string;
  blockingPid: string;
  query: string;
  applicationName: string;
}

export interface ServerKillSessionInput extends SchemaTargetRef {
  pid: string | number;
  cancelOnly?: boolean;
  confirmWrite?: boolean;
}

export type StructureDiffStatus = "create" | "alter" | "drop" | "identical";

export interface StructureDiffItem {
  id: string;
  objectKind: string;
  schema: string;
  objectName: string;
  status: StructureDiffStatus;
  sourceDdl: string;
  targetDdl: string;
  migrationSql: string[];
  dependencyOrder: number;
  summary: string;
}

export interface StructureSyncCompareInput {
  source: SchemaTargetRef;
  target: SchemaTargetRef;
  includeTables?: boolean;
  includeViews?: boolean;
  includeRoutines?: boolean;
  includeTriggers?: boolean;
  includeDrops?: boolean;
}

export interface StructureSyncCompareResult {
  items: StructureDiffItem[];
  fullMigrationSql: string[];
  summary: {
    createCount: number;
    alterCount: number;
    dropCount: number;
    identicalCount: number;
  };
}

export interface StructureSyncDeployInput {
  source?: SchemaTargetRef;
  target: SchemaTargetRef;
  selectedItemIds?: string[];
  sqlStatements: string[];
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface StructureSyncDeployResult {
  sqlStatements: string[];
  executed: boolean;
  executedCount: number;
  messages: string[];
}

export interface DataSyncCellDiff {
  column: string;
  sourceValue: DesktopDbCellValue;
  targetValue: DesktopDbCellValue;
  changed: boolean;
}

export interface DataSyncSampleRowDiff {
  op: "insert" | "update" | "delete";
  primaryKeyText: string;
  cells: DataSyncCellDiff[];
}

export interface DataSyncTableSummary {
  tableName: string;
  sourceSchema?: string | null;
  targetSchema?: string | null;
  primaryKeys: string[];
  sameCount: number;
  insertCount: number;
  updateCount: number;
  deleteCount: number;
  hasPrimaryKey: boolean;
  warning?: string | null;
  sampleDiffs: DataSyncSampleRowDiff[];
}

export interface DataSyncCompareInput {
  source: SchemaTargetRef;
  target: SchemaTargetRef;
  tables?: string[];
  maxSampleDiffs?: number;
}

export interface DataSyncCompareResult {
  tables: DataSyncTableSummary[];
}

export interface DataSyncTableDeploySelection {
  tableName: string;
  sourceSchema?: string | null;
  targetSchema?: string | null;
  applyInserts: boolean;
  applyUpdates: boolean;
  applyDeletes: boolean;
}

export interface DataSyncDeployInput {
  source: SchemaTargetRef;
  target: SchemaTargetRef;
  selections: DataSyncTableDeploySelection[];
  previewOnly?: boolean;
  confirmWrite?: boolean;
}

export interface DataSyncDeployResult {
  previewOnly: boolean;
  sqlStatements: string[];
  insertedRows: number;
  updatedRows: number;
  deletedRows: number;
  messages: string[];
}

export type ExportFormat = "csv" | "tsv" | "json" | "ndjson" | "sql" | "markdown" | "xlsx";
export type SqlDumpMode = "both" | "structure" | "data";

export interface DataExportInput extends SchemaTargetRef {
  format: ExportFormat;
  table?: string | null;
  tables?: string[];
  sql?: string | null;
  sqlDumpMode?: SqlDumpMode;
  includeHeaders?: boolean;
  includeDropTable?: boolean;
  maxRows?: number;
}

export interface DataExportResult {
  fileName: string;
  mimeType: string;
  format: ExportFormat;
  rowCount: number;
  isBase64: boolean;
  content: string;
  byteLength: number;
}

export type ImportFormat = "csv" | "tsv" | "json" | "ndjson";
export type ImportMode = "insert" | "update" | "upsert" | "replace";

export interface ImportInferredColumn {
  sourceField: string;
  suggestedName: string;
  inferredType: string;
  nullable: boolean;
  sampleValue?: string | null;
}

export interface ImportFieldMapping {
  enabled: boolean;
  sourceField: string;
  targetColumn: string;
  targetType: string;
  isPrimaryKey: boolean;
  defaultValue?: string | null;
}

export interface ImportPreviewInput extends SchemaTargetRef {
  format: ImportFormat;
  grantToken?: string | null;
  rawContent?: string | null;
  delimiter?: string | null;
  hasHeader?: boolean;
}

export interface ImportPreviewResult {
  format: ImportFormat;
  totalPreviewRows: number;
  columns: ImportInferredColumn[];
  sampleRows: Record<string, DesktopDbCellValue>[];
}

export interface ImportExecuteInput extends SchemaTargetRef {
  format: ImportFormat;
  grantToken?: string | null;
  rawContent?: string | null;
  delimiter?: string | null;
  hasHeader?: boolean;
  targetTable: string;
  createTableIfMissing: boolean;
  mode: ImportMode;
  singleTransaction: boolean;
  continueOnError: boolean;
  mappings: ImportFieldMapping[];
  confirmWrite?: boolean;
}

export interface ImportExecuteResult {
  totalRows: number;
  insertedRows: number;
  updatedRows: number;
  skippedRows: number;
  failedRows: number;
  durationMs: number;
  errors: string[];
  createdTableSql?: string | null;
}

export interface SqlFileExecuteInput extends SchemaTargetRef {
  grantToken?: string | null;
  rawSql?: string | null;
  continueOnError?: boolean;
  singleTransaction?: boolean;
  confirmWrite?: boolean;
}

export interface SqlFileExecuteResult {
  totalStatements: number;
  succeededStatements: number;
  failedStatements: number;
  totalAffectedRows: number;
  durationMs: number;
  errors: string[];
  messages: string[];
}

export interface ErDiagramColumn {
  name: string;
  dataType: string;
  isPrimaryKey: boolean;
  isForeignKey: boolean;
  nullable: boolean;
  comment?: string | null;
}

export interface ErDiagramTable {
  schema?: string | null;
  name: string;
  comment?: string | null;
  estimatedRows?: number | null;
  columns: ErDiagramColumn[];
}

export interface ErDiagramRelation {
  id: string;
  constraintName: string;
  sourceSchema?: string | null;
  sourceTable: string;
  sourceColumns: string[];
  targetSchema?: string | null;
  targetTable: string;
  targetColumns: string[];
  onDelete?: string | null;
  onUpdate?: string | null;
}

export interface ErDiagramData {
  database?: string | null;
  schema?: string | null;
  tables: ErDiagramTable[];
  relations: ErDiagramRelation[];
}

export interface ErNodeBox {
  key: string;
  table: ErDiagramTable;
  x: number;
  y: number;
  width: number;
  height: number;
  layer: number;
  columnAnchorY: Record<string, number>;
}

export interface ErEdgePath {
  id: string;
  relation: ErDiagramRelation;
  sourceKey: string;
  targetKey: string;
  pathD: string;
  labelX: number;
  labelY: number;
  isSelfLoop: boolean;
}

export interface ErDiagramLayout {
  nodes: ErNodeBox[];
  edges: ErEdgePath[];
  width: number;
  height: number;
}

export type WizardInitialMode = "export" | "import" | "sqlFile";

export interface NavicatTreeActionEvent {
  action:
    | "openTable"
    | "designTable"
    | "newTable"
    | "openView"
    | "designView"
    | "newView"
    | "newMaterializedView"
    | "designRoutine"
    | "newFunction"
    | "newProcedure"
    | "newEvent"
    | "openSavedQuery"
    | "newQuery"
    | "designUser"
    | "newUser"
    | "openErDiagram"
    | "openMonitor"
    | "openStructureSync"
    | "openDataSync"
    | "exportTable"
    | "dumpSqlBoth"
    | "dumpSqlStructure"
    | "importTable"
    | "runSqlFile";
  engine: DesktopDbEngine;
  targetKey: string;
  targetLabel: string;
  target: SchemaTargetRef;
  readOnly: boolean;
  objectName?: string;
  objectKind?: CatalogObjectKind;
  initialSubTab?: TableDesignerSubTab;
  savedQuery?: SavedQuerySummary;
  userHost?: string | null;
}
