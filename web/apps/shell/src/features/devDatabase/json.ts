import type {
  DesktopDbCellValue,
  DesktopDbColumnInfo,
  DesktopDbConnection,
  DesktopDbConnectionList,
  DesktopDbConnectionTestResult,
  DesktopDbDeleteResult,
  DesktopDbEngine,
  DesktopDbExecuteResult,
  DesktopDbIndexInfo,
  DesktopDbObjectItem,
  DesktopDbObjectList,
  DesktopDbResultColumn,
  DesktopDbResultSet,
  DesktopDbSqliteInspectResult,
  DesktopDbStatementClassification,
  DesktopDbTableDescription,
  DesktopDbTableRows,
  DesktopRedisCommandResult,
  DesktopRedisDeleteKeyResult,
  DesktopRedisEntry,
  DesktopRedisKeyItem,
  DesktopRedisKeyList,
  DesktopRedisKeyValue,
  DesktopRedisSaveKeyResult,
} from "@desktop/contracts";

function asRecord(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) {
    throw new Error("MistyBerry DB 响应格式无效");
  }
  return value as Record<string, unknown>;
}

function asString(value: unknown): string {
  if (typeof value !== "string") throw new Error("MistyBerry DB 响应字符串字段无效");
  return value;
}

function asNullableString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asString(value);
}

function asIdString(value: unknown): string {
  if (typeof value === "string" && value.length > 0) return value;
  if (typeof value === "number" && Number.isSafeInteger(value)) return String(value);
  throw new Error("MistyBerry DB 响应标识字段无效");
}

function asNullableIdString(value: unknown): string | null {
  if (value === null || value === undefined) return null;
  return asIdString(value);
}

function asNumber(value: unknown): number {
  if (typeof value === "number" && Number.isFinite(value)) return value;
  if (typeof value === "string" && /^-?\d+(?:\.\d+)?$/.test(value)) return Number(value);
  throw new Error("MistyBerry DB 响应数值字段无效");
}

function asNullableNumber(value: unknown): number | null {
  if (value === null || value === undefined) return null;
  return asNumber(value);
}

function asBool(value: unknown): boolean {
  if (typeof value !== "boolean") throw new Error("MistyBerry DB 响应布尔字段无效");
  return value;
}

function parseEngine(value: unknown): DesktopDbEngine {
  const raw = asString(value).toLowerCase();
  if (raw === "sqlite" || raw === "postgres" || raw === "mysql" || raw === "redis") return raw;
  throw new Error(`不支持的数据库引擎: ${raw}`);
}

function parseClassification(value: unknown): DesktopDbStatementClassification {
  const raw = asString(value).toLowerCase();
  if (raw === "read" || raw === "write" || raw === "ddl") return raw;
  throw new Error(`未知的语句分类: ${raw}`);
}

export function parseDbConnection(value: unknown): DesktopDbConnection {
  const r = asRecord(value);
  return {
    id: asIdString(r.id),
    name: asString(r.name),
    engine: parseEngine(r.engine),
    host: asNullableString(r.host),
    port: asNullableNumber(r.port),
    database: asNullableString(r.database),
    username: asNullableString(r.username),
    passwordSecretReference: asNullableString(r.passwordSecretReference),
    sqliteFilePath: asNullableString(r.sqliteFilePath),
    redisDatabase: asNullableNumber(r.redisDatabase),
    sslMode: asNullableString(r.sslMode),
    readOnly: r.readOnly === undefined ? true : asBool(r.readOnly),
    version: r.version === undefined || r.version === null ? 1 : asNumber(r.version),
    createdAt: r.createdAt === undefined || r.createdAt === null ? "" : asString(r.createdAt),
    updatedAt: r.updatedAt === undefined || r.updatedAt === null ? "" : asString(r.updatedAt),
  };
}

export function parseDbConnectionList(value: unknown): DesktopDbConnectionList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("数据库连接列表响应无效");
  const items = r.items.map(parseDbConnection);
  return {
    canQuery: r.canQuery === undefined ? false : asBool(r.canQuery),
    canWrite: r.canWrite === undefined ? false : asBool(r.canWrite),
    canManage: r.canManage === undefined ? false : asBool(r.canManage),
    secretReferences: Array.isArray(r.secretReferences) ? r.secretReferences.map(asString) : [],
    items,
    total: r.total === undefined ? items.length : asNumber(r.total),
  };
}

export function parseDbDeleteResult(value: unknown): DesktopDbDeleteResult {
  if (value === undefined || value === null) return { deleted: true };
  const r = asRecord(value);
  return { deleted: r.deleted === undefined ? true : asBool(r.deleted) };
}

export function parseDbConnectionTestResult(value: unknown): DesktopDbConnectionTestResult {
  const r = asRecord(value);
  return {
    reachable: asBool(r.reachable),
    engine: parseEngine(r.engine),
    serverVersion: asNullableString(r.serverVersion),
    latencyMs: asNullableNumber(r.latencyMs),
    readOnly: r.readOnly === undefined ? true : asBool(r.readOnly),
    message: asNullableString(r.message),
  };
}

function parseObjectItem(value: unknown): DesktopDbObjectItem {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    schema: asNullableString(r.schema),
    kind: asString(r.kind),
    estimatedRows: asNullableNumber(r.estimatedRows),
  };
}

export function parseDbSqliteInspectResult(value: unknown): DesktopDbSqliteInspectResult {
  const r = asRecord(value);
  return {
    filePath: asString(r.filePath),
    fileName: asString(r.fileName),
    sizeBytes: asNumber(r.sizeBytes),
    writableByProcess: r.writableByProcess === undefined ? false : asBool(r.writableByProcess),
    existingConnectionId: asNullableIdString(r.existingConnectionId),
    tables: Array.isArray(r.tables) ? r.tables.map(parseObjectItem) : [],
  };
}

export function parseDbObjectList(value: unknown): DesktopDbObjectList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("数据库对象列表响应无效");
  return {
    engine: parseEngine(r.engine),
    schemas: Array.isArray(r.schemas) ? r.schemas.map(asString) : [],
    items: r.items.map(parseObjectItem),
  };
}

function parseColumnInfo(value: unknown): DesktopDbColumnInfo {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    dataType: asString(r.dataType),
    nullable: r.nullable === undefined ? true : asBool(r.nullable),
    isPrimaryKey: r.isPrimaryKey === undefined ? false : asBool(r.isPrimaryKey),
    defaultValue: asNullableString(r.defaultValue),
  };
}

function parseIndexInfo(value: unknown): DesktopDbIndexInfo {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    unique: r.unique === undefined ? false : asBool(r.unique),
    columns: Array.isArray(r.columns) ? r.columns.map(asString) : [],
  };
}

export function parseDbTableDescription(value: unknown): DesktopDbTableDescription {
  const r = asRecord(value);
  return {
    schema: asNullableString(r.schema),
    table: asString(r.table),
    ddl: asNullableString(r.ddl),
    columns: Array.isArray(r.columns) ? r.columns.map(parseColumnInfo) : [],
    indexes: Array.isArray(r.indexes) ? r.indexes.map(parseIndexInfo) : [],
  };
}

function parseResultColumn(value: unknown): DesktopDbResultColumn {
  const r = asRecord(value);
  return {
    name: asString(r.name),
    dataType: asNullableString(r.dataType),
  };
}

function normalizeCell(value: unknown): DesktopDbCellValue {
  if (value === null || value === undefined) return null;
  if (typeof value === "string" || typeof value === "boolean") return value;
  if (typeof value === "number" && Number.isFinite(value)) return value;
  return JSON.stringify(value);
}

function parseRows(
  rawRows: unknown,
  columns: readonly DesktopDbResultColumn[],
): DesktopDbCellValue[][] {
  if (!Array.isArray(rawRows)) throw new Error("数据库查询结果行无效");
  return rawRows.map((row) => {
    if (Array.isArray(row)) return row.map(normalizeCell);
    const recordRow = asRecord(row);
    return columns.map((column) => normalizeCell(recordRow[column.name]));
  });
}

export function parseDbTableRows(value: unknown): DesktopDbTableRows {
  const r = asRecord(value);
  const columns = Array.isArray(r.columns) ? r.columns.map(parseResultColumn) : [];
  const rows = parseRows(r.rows ?? [], columns);
  return {
    columns,
    rows,
    total: r.total === undefined ? rows.length : asNumber(r.total),
    page: r.page === undefined ? 1 : asNumber(r.page),
    pageSize: r.pageSize === undefined ? rows.length : asNumber(r.pageSize),
    durationMs: r.durationMs === undefined ? 0 : asNumber(r.durationMs),
  };
}

function parseResultSet(value: unknown): DesktopDbResultSet {
  const r = asRecord(value);
  const columns = Array.isArray(r.columns) ? r.columns.map(parseResultColumn) : [];
  const rows = parseRows(r.rows ?? [], columns);
  return {
    title: asNullableString(r.title),
    columns,
    rows,
    rowCount: r.rowCount === undefined ? rows.length : asNumber(r.rowCount),
    truncated: r.truncated === undefined ? false : asBool(r.truncated),
    affectedRows: asNullableNumber(r.affectedRows),
    message: asNullableString(r.message),
  };
}

export function parseDbExecuteResult(value: unknown): DesktopDbExecuteResult {
  const r = asRecord(value);
  return {
    classification: parseClassification(r.classification),
    durationMs: r.durationMs === undefined ? 0 : asNumber(r.durationMs),
    totalAffectedRows: r.totalAffectedRows === undefined ? 0 : asNumber(r.totalAffectedRows),
    resultSets: Array.isArray(r.resultSets) ? r.resultSets.map(parseResultSet) : [],
  };
}

function parseRedisKeyItem(value: unknown): DesktopRedisKeyItem {
  const r = asRecord(value);
  return {
    key: asString(r.key),
    keyType: asString(r.keyType),
    ttlSeconds: asNullableNumber(r.ttlSeconds),
  };
}

export function parseRedisKeyList(value: unknown): DesktopRedisKeyList {
  const r = asRecord(value);
  if (!Array.isArray(r.items)) throw new Error("Redis 键列表响应无效");
  return {
    cursor:
      typeof r.cursor === "number" && Number.isSafeInteger(r.cursor)
        ? String(r.cursor)
        : asString(r.cursor),
    serverInfoSummary: asNullableString(r.serverInfoSummary),
    dbSize: asNullableNumber(r.dbSize),
    items: r.items.map(parseRedisKeyItem),
  };
}

function parseRedisEntry(value: unknown): DesktopRedisEntry {
  const r = asRecord(value);
  return {
    field: asNullableString(r.field),
    value: asString(r.value),
    score: asNullableNumber(r.score),
  };
}

export function parseRedisKeyValue(value: unknown): DesktopRedisKeyValue {
  const r = asRecord(value);
  return {
    key: asString(r.key),
    keyType: asString(r.keyType),
    ttlSeconds: asNullableNumber(r.ttlSeconds),
    size: asNullableNumber(r.size),
    stringValue: asNullableString(r.stringValue),
    entries: Array.isArray(r.entries) ? r.entries.map(parseRedisEntry) : [],
  };
}

export function parseRedisSaveKeyResult(value: unknown): DesktopRedisSaveKeyResult {
  const r = asRecord(value);
  return {
    saved: r.saved === undefined ? true : asBool(r.saved),
    key: asString(r.key),
  };
}

export function parseRedisDeleteKeyResult(value: unknown): DesktopRedisDeleteKeyResult {
  const r = asRecord(value);
  return {
    deleted: asBool(r.deleted),
  };
}

export function parseRedisCommandResult(value: unknown): DesktopRedisCommandResult {
  const r = asRecord(value);
  return {
    command: asString(r.command),
    isWrite: r.isWrite === undefined ? false : asBool(r.isWrite),
    durationMs: r.durationMs === undefined ? 0 : asNumber(r.durationMs),
    output: r.output === undefined || r.output === null ? "" : asString(r.output),
  };
}
