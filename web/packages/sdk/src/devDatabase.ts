import type {
  DesktopDbBrowseRowsInput,
  DesktopDbConnectionInput,
  DesktopDbConnectionUpdateInput,
  DesktopDbDescribeTableInput,
  DesktopDbEngine,
  DesktopDbExecuteInput,
  DesktopDbListObjectsInput,
  DesktopDbTarget,
  DesktopDevDatabase,
  DesktopDevDatabaseMethod,
  DesktopRedisCommandInput,
  DesktopRedisDeleteKeyInput,
  DesktopRedisEntry,
  DesktopRedisKeysQuery,
  DesktopRedisSaveKeyInput,
} from "@desktop/contracts";

const engines = new Set<DesktopDbEngine>(["sqlite", "postgres", "mysql", "redis"]);
const MAX_SQL_CHARS = 1_000_000;
const MAX_VALUE_CHARS = 2_000_000;
const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

function invalid(): Error {
  return Object.assign(new Error("数据库工作台请求参数无效"), {
    code: "INVALID_ARGUMENT",
    status: 400,
  });
}

function record(value: unknown): Record<string, unknown> {
  if (value === undefined) return {};
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}

function exact(source: Record<string, unknown>, allowed: readonly string[]): void {
  if (Object.keys(source).some((key) => !allowed.includes(key))) throw invalid();
}

function snowflake(value: unknown): string {
  if (typeof value !== "string" || !/^[1-9][0-9]{0,19}$/.test(value)) throw invalid();
  return value;
}

/** Non-empty single-line text. */
function line(value: unknown, max: number): string {
  if (typeof value !== "string" || !value.trim() || value.length > max || /[\0\r\n]/.test(value))
    throw invalid();
  return value;
}

/** Non-empty multi-line text without NUL characters. */
function text(value: unknown, max: number): string {
  if (typeof value !== "string" || !value.trim() || value.length > max || value.includes("\0"))
    throw invalid();
  return value;
}

function optionalLine(value: unknown, max: number): string | null | undefined {
  if (value === undefined || value === null) return value;
  if (value === "") return null;
  return line(value, max);
}

function integer(value: unknown, min: number, max: number): number {
  if (!Number.isSafeInteger(value) || (value as number) < min || (value as number) > max)
    throw invalid();
  return value as number;
}

function optionalInteger(value: unknown, min: number, max: number): number | null | undefined {
  if (value === undefined || value === null) return value;
  return integer(value, min, max);
}

function boolean(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalid();
  return value;
}

function optionalBoolean(value: unknown): boolean | undefined {
  return value === undefined ? undefined : boolean(value);
}

function version(value: unknown): number {
  return integer(value, 0, Number.MAX_SAFE_INTEGER);
}

const connectionFields = [
  "name",
  "engine",
  "host",
  "port",
  "database",
  "username",
  "passwordSecretReference",
  "sqliteFilePath",
  "redisDatabase",
  "sslMode",
  "readOnly",
] as const;

function parseConnectionInput(value: unknown, withVersion: true): DesktopDbConnectionUpdateInput;
function parseConnectionInput(value: unknown, withVersion: false): DesktopDbConnectionInput;
function parseConnectionInput(
  value: unknown,
  withVersion: boolean,
): DesktopDbConnectionInput | DesktopDbConnectionUpdateInput {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  const source = value as Record<string, unknown>;
  exact(source, withVersion ? [...connectionFields, "version"] : connectionFields);
  if (typeof source.engine !== "string" || !engines.has(source.engine as DesktopDbEngine))
    throw invalid();
  const result: DesktopDbConnectionInput = {
    name: line(source.name, 100).trim(),
    engine: source.engine as DesktopDbEngine,
  };
  const host = optionalLine(source.host, 255);
  if (host !== undefined) result.host = host;
  const port = optionalInteger(source.port, 1, 65_535);
  if (port !== undefined) result.port = port;
  const database = optionalLine(source.database, 255);
  if (database !== undefined) result.database = database;
  const username = optionalLine(source.username, 255);
  if (username !== undefined) result.username = username;
  const secret = optionalLine(source.passwordSecretReference, 512);
  if (secret !== undefined) result.passwordSecretReference = secret;
  const sqliteFilePath = optionalLine(source.sqliteFilePath, 4096);
  if (sqliteFilePath !== undefined) result.sqliteFilePath = sqliteFilePath;
  const redisDatabase = optionalInteger(source.redisDatabase, 0, 1024);
  if (redisDatabase !== undefined) result.redisDatabase = redisDatabase;
  const sslMode = optionalLine(source.sslMode, 32);
  if (sslMode !== undefined) result.sslMode = sslMode;
  const readOnly = optionalBoolean(source.readOnly);
  if (readOnly !== undefined) result.readOnly = readOnly;
  return withVersion ? { ...result, version: version(source.version) } : result;
}

function parseTarget(source: Record<string, unknown>): DesktopDbTarget {
  const result: DesktopDbTarget = {};
  if (source.connectionId !== undefined && source.connectionId !== null)
    result.connectionId = snowflake(source.connectionId);
  else if (source.connectionId === null) result.connectionId = null;
  const sqliteFilePath = optionalLine(source.sqliteFilePath, 4096);
  if (sqliteFilePath !== undefined) result.sqliteFilePath = sqliteFilePath;
  if (!result.connectionId && !result.sqliteFilePath) throw invalid();
  return result;
}

function parseListObjects(value: unknown): DesktopDbListObjectsInput {
  const source = record(value);
  exact(source, ["connectionId", "sqliteFilePath", "schema"]);
  const result: DesktopDbListObjectsInput = parseTarget(source);
  const schema = optionalLine(source.schema, 256);
  if (schema !== undefined) result.schema = schema;
  return result;
}

function parseDescribe(value: unknown): DesktopDbDescribeTableInput {
  const source = record(value);
  exact(source, ["connectionId", "sqliteFilePath", "schema", "table"]);
  const result: DesktopDbDescribeTableInput = {
    ...parseTarget(source),
    table: line(source.table, 256),
  };
  const schema = optionalLine(source.schema, 256);
  if (schema !== undefined) result.schema = schema;
  return result;
}

function parseBrowse(value: unknown): DesktopDbBrowseRowsInput {
  const source = record(value);
  exact(source, [
    "connectionId",
    "sqliteFilePath",
    "schema",
    "table",
    "page",
    "pageSize",
    "sortColumn",
    "sortOrder",
    "filterColumn",
    "filterOperator",
    "filterValue",
  ]);
  const result: DesktopDbBrowseRowsInput = {
    ...parseTarget(source),
    table: line(source.table, 256),
    page: integer(source.page, 1, 1_000_000),
    pageSize: integer(source.pageSize, 1, 10_000),
  };
  const schema = optionalLine(source.schema, 256);
  if (schema !== undefined) result.schema = schema;
  const sortColumn = optionalLine(source.sortColumn, 256);
  if (sortColumn !== undefined) result.sortColumn = sortColumn;
  if (source.sortOrder !== undefined) {
    if (source.sortOrder !== null && source.sortOrder !== "asc" && source.sortOrder !== "desc")
      throw invalid();
    result.sortOrder = source.sortOrder;
  }
  const filterColumn = optionalLine(source.filterColumn, 256);
  if (filterColumn !== undefined) result.filterColumn = filterColumn;
  if (source.filterOperator !== undefined) {
    if (
      source.filterOperator !== null &&
      (typeof source.filterOperator !== "string" ||
        !/^[A-Za-z][A-Za-z_-]{0,31}$/.test(source.filterOperator))
    )
      throw invalid();
    result.filterOperator = source.filterOperator;
  }
  if (source.filterValue !== undefined) {
    if (
      source.filterValue !== null &&
      (typeof source.filterValue !== "string" ||
        source.filterValue.length > 4096 ||
        source.filterValue.includes("\0"))
    )
      throw invalid();
    result.filterValue = source.filterValue;
  }
  return result;
}

function parseExecute(value: unknown): DesktopDbExecuteInput {
  const source = record(value);
  exact(source, [
    "connectionId",
    "sqliteFilePath",
    "sql",
    "maxRows",
    "timeoutSeconds",
    "confirmWrite",
  ]);
  const result: DesktopDbExecuteInput = {
    ...parseTarget(source),
    sql: text(source.sql, MAX_SQL_CHARS),
  };
  if (source.maxRows !== undefined) result.maxRows = integer(source.maxRows, 1, 10_000);
  if (source.timeoutSeconds !== undefined)
    result.timeoutSeconds = integer(source.timeoutSeconds, 1, 300);
  const confirmWrite = optionalBoolean(source.confirmWrite);
  if (confirmWrite !== undefined) result.confirmWrite = confirmWrite;
  return result;
}

function parseKeysQuery(value: unknown): DesktopRedisKeysQuery | undefined {
  if (value === undefined) return undefined;
  const source = record(value);
  exact(source, ["cursor", "pattern", "count"]);
  const result: DesktopRedisKeysQuery = {};
  if (source.cursor !== undefined) {
    if (typeof source.cursor !== "string" || !/^[0-9]{1,20}$/.test(source.cursor)) throw invalid();
    result.cursor = source.cursor;
  }
  if (source.pattern !== undefined) result.pattern = line(source.pattern, 512);
  if (source.count !== undefined) result.count = integer(source.count, 1, 10_000);
  return result;
}

function redisKey(value: unknown): string {
  if (typeof value !== "string" || !value.length || value.length > 65_536) throw invalid();
  return value;
}

function parseEntry(value: unknown): DesktopRedisEntry {
  const source = record(value);
  exact(source, ["field", "value", "score"]);
  if (typeof source.value !== "string" || source.value.length > MAX_VALUE_CHARS) throw invalid();
  let field: string | null = null;
  if (source.field !== undefined && source.field !== null) {
    if (typeof source.field !== "string" || source.field.length > 65_536) throw invalid();
    field = source.field;
  }
  let score: number | null = null;
  if (source.score !== undefined && source.score !== null) {
    if (typeof source.score !== "number" || !Number.isFinite(source.score)) throw invalid();
    score = source.score;
  }
  return { field, value: source.value, score };
}

function parseSaveKey(value: unknown): DesktopRedisSaveKeyInput {
  const source = record(value);
  exact(source, ["key", "keyType", "stringValue", "entries", "ttlSeconds", "confirmWrite"]);
  if (typeof source.keyType !== "string" || !/^[a-z]{1,16}$/.test(source.keyType)) throw invalid();
  const result: DesktopRedisSaveKeyInput = { key: redisKey(source.key), keyType: source.keyType };
  if (source.stringValue !== undefined) {
    if (
      source.stringValue !== null &&
      (typeof source.stringValue !== "string" || source.stringValue.length > MAX_VALUE_CHARS)
    )
      throw invalid();
    result.stringValue = source.stringValue;
  }
  if (source.entries !== undefined) {
    if (source.entries === null) result.entries = null;
    else if (Array.isArray(source.entries) && source.entries.length <= 10_000)
      result.entries = source.entries.map(parseEntry);
    else throw invalid();
  }
  const ttlSeconds = optionalInteger(source.ttlSeconds, -1, 2_147_483_647);
  if (ttlSeconds !== undefined) result.ttlSeconds = ttlSeconds;
  const confirmWrite = optionalBoolean(source.confirmWrite);
  if (confirmWrite !== undefined) result.confirmWrite = confirmWrite;
  return result;
}

function parseDeleteKey(value: unknown): DesktopRedisDeleteKeyInput {
  const source = record(value);
  exact(source, ["key", "confirmWrite"]);
  const result: DesktopRedisDeleteKeyInput = { key: redisKey(source.key) };
  const confirmWrite = optionalBoolean(source.confirmWrite);
  if (confirmWrite !== undefined) result.confirmWrite = confirmWrite;
  return result;
}

function parseCommand(value: unknown): DesktopRedisCommandInput {
  const source = record(value);
  exact(source, ["commandLine", "confirmWrite"]);
  const result: DesktopRedisCommandInput = { commandLine: text(source.commandLine, 65_536) };
  const confirmWrite = optionalBoolean(source.confirmWrite);
  if (confirmWrite !== undefined) result.confirmWrite = confirmWrite;
  return result;
}

export function createDevDatabaseClient(
  call: <T>(method: DesktopDevDatabaseMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopDevDatabase {
  return {
    connections: () => call("devDatabase.connections", {}),
    createConnection: (input) =>
      call("devDatabase.createConnection", { input: defined({ ...input }) }),
    updateConnection: (id, input) =>
      call("devDatabase.updateConnection", { id, input: defined({ ...input }) }),
    deleteConnection: (id, version) =>
      call("devDatabase.deleteConnection", defined({ id, version })),
    testConnection: (id) => call("devDatabase.testConnection", { id }, 60_000),
    inspectSqlite: (filePath) => call("devDatabase.inspectSqlite", { filePath }, 60_000),
    listObjects: (input) =>
      call("devDatabase.listObjects", { input: defined({ ...input }) }, 60_000),
    describeTable: (input) =>
      call("devDatabase.describeTable", { input: defined({ ...input }) }, 60_000),
    browseTableRows: (input) =>
      call("devDatabase.browseTableRows", { input: defined({ ...input }) }, 330_000),
    execute: (input) => call("devDatabase.execute", { input: defined({ ...input }) }, 330_000),
    redisKeys: (id, query) =>
      call(
        "devDatabase.redisKeys",
        query === undefined ? { id } : { id, query: defined({ ...query }) },
        60_000,
      ),
    redisGetKey: (id, key) => call("devDatabase.redisGetKey", { id, key }, 60_000),
    redisSaveKey: (id, input) =>
      call("devDatabase.redisSaveKey", { id, input: defined({ ...input }) }, 60_000),
    redisDeleteKey: (id, input) =>
      call("devDatabase.redisDeleteKey", { id, input: defined({ ...input }) }, 60_000),
    redisCommand: (id, input) =>
      call("devDatabase.redisCommand", { id, input: defined({ ...input }) }, 330_000),
  };
}

export async function dispatchDevDatabase(
  method: DesktopDevDatabaseMethod,
  raw: unknown,
  capability?: DesktopDevDatabase,
): Promise<unknown> {
  if (!capability)
    throw Object.assign(new Error("模块未声明数据库工作台能力"), {
      code: "FORBIDDEN",
      status: 403,
    });
  const params = record(raw);
  switch (method) {
    case "devDatabase.connections":
      exact(params, []);
      return capability.connections();
    case "devDatabase.createConnection":
      exact(params, ["input"]);
      return capability.createConnection(parseConnectionInput(params.input, false));
    case "devDatabase.updateConnection":
      exact(params, ["id", "input"]);
      return capability.updateConnection(
        snowflake(params.id),
        parseConnectionInput(params.input, true),
      );
    case "devDatabase.deleteConnection":
      exact(params, ["id", "version"]);
      return params.version === undefined
        ? capability.deleteConnection(snowflake(params.id))
        : capability.deleteConnection(snowflake(params.id), version(params.version));
    case "devDatabase.testConnection":
      exact(params, ["id"]);
      return capability.testConnection(snowflake(params.id));
    case "devDatabase.inspectSqlite":
      exact(params, ["filePath"]);
      return capability.inspectSqlite(line(params.filePath, 4096));
    case "devDatabase.listObjects":
      exact(params, ["input"]);
      return capability.listObjects(parseListObjects(params.input));
    case "devDatabase.describeTable":
      exact(params, ["input"]);
      return capability.describeTable(parseDescribe(params.input));
    case "devDatabase.browseTableRows":
      exact(params, ["input"]);
      return capability.browseTableRows(parseBrowse(params.input));
    case "devDatabase.execute":
      exact(params, ["input"]);
      return capability.execute(parseExecute(params.input));
    case "devDatabase.redisKeys": {
      exact(params, ["id", "query"]);
      const query = parseKeysQuery(params.query);
      return query === undefined
        ? capability.redisKeys(snowflake(params.id))
        : capability.redisKeys(snowflake(params.id), query);
    }
    case "devDatabase.redisGetKey":
      exact(params, ["id", "key"]);
      return capability.redisGetKey(snowflake(params.id), redisKey(params.key));
    case "devDatabase.redisSaveKey":
      exact(params, ["id", "input"]);
      return capability.redisSaveKey(snowflake(params.id), parseSaveKey(params.input));
    case "devDatabase.redisDeleteKey":
      exact(params, ["id", "input"]);
      return capability.redisDeleteKey(snowflake(params.id), parseDeleteKey(params.input));
    case "devDatabase.redisCommand":
      exact(params, ["id", "input"]);
      return capability.redisCommand(snowflake(params.id), parseCommand(params.input));
    default:
      throw invalid();
  }
}
