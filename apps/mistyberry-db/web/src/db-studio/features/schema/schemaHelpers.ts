import { createFallbackUuid, type DesktopDbEngine } from "@mistyberry/desktop-sdk";
import { st } from "./schemaLocale";
import type {
  DataExportResult,
  EngineFeatureCapabilities,
  ErDiagramData,
  ErDiagramLayout,
  ErDiagramTable,
  ErEdgePath,
  ErNodeBox,
  ExportFormat,
  PrivilegeScopeKind,
  RelationalDbEngine,
  RoutineDesignAst,
  RoutineKind,
  SchemaConnectionProfile,
  SchemaEnvColor,
  TableColumnAst,
  TableDesignAst,
  TableDesignerSubTab,
  TableSubfeatureKind,
  DatabaseUserDesignAst,
  ViewDesignAst,
} from "./schemaTypes";

export function createSchemaDraftId(prefix = "id"): string {
  return `${prefix}_${createFallbackUuid().replace(/-/g, "").slice(0, 12)}`;
}

export function toRelationalEngine(engine: DesktopDbEngine): RelationalDbEngine {
  if (engine === "postgres" || engine === "mysql" || engine === "sqlite") {
    return engine;
  }
  return "sqlite";
}

export function getEngineCapabilities(engine: DesktopDbEngine): EngineFeatureCapabilities {
  if (engine === "postgres") {
    return {
      databases: true,
      schemas: true,
      materializedViews: true,
      sequences: true,
      types: true,
      excludes: true,
      rules: true,
      roles: true,
      users: true,
      events: false,
      partitions: true,
      physicalColumnReorder: false,
      engines: false,
      charsets: false,
      pragma: false,
      tableRebuild: false,
      sessionsMonitor: true,
    };
  }
  if (engine === "mysql") {
    return {
      databases: true,
      schemas: false,
      materializedViews: false,
      sequences: false,
      types: false,
      excludes: false,
      rules: false,
      roles: true,
      users: true,
      events: true,
      partitions: true,
      physicalColumnReorder: true,
      engines: true,
      charsets: true,
      pragma: false,
      tableRebuild: false,
      sessionsMonitor: true,
    };
  }
  if (engine === "sqlite") {
    return {
      databases: false,
      schemas: false,
      materializedViews: false,
      sequences: false,
      types: false,
      excludes: false,
      rules: false,
      roles: false,
      users: false,
      events: false,
      partitions: false,
      physicalColumnReorder: false,
      engines: false,
      charsets: false,
      pragma: true,
      tableRebuild: true,
      sessionsMonitor: false,
    };
  }
  return {
    databases: false,
    schemas: false,
    materializedViews: false,
    sequences: false,
    types: false,
    excludes: false,
    rules: false,
    roles: false,
    users: false,
    events: false,
    partitions: false,
    physicalColumnReorder: false,
    engines: false,
    charsets: false,
    pragma: false,
    tableRebuild: false,
    sessionsMonitor: false,
  };
}

export type NavicatCategoryKey =
  | "tables"
  | "views"
  | "materializedViews"
  | "routines"
  | "events"
  | "queries"
  | "sequences"
  | "types"
  | "indexes"
  | "triggers"
  | "users";

export function getEngineCategoryKeys(engine: RelationalDbEngine): NavicatCategoryKey[] {
  if (engine === "postgres") {
    return [
      "tables",
      "views",
      "materializedViews",
      "routines",
      "queries",
      "sequences",
      "types",
      "users",
    ];
  }
  if (engine === "mysql") {
    return ["tables", "views", "routines", "events", "queries", "users"];
  }
  return ["tables", "views", "indexes", "triggers", "queries"];
}

export function getTableSubfeatureKinds(
  engine: RelationalDbEngine,
  hasPartitions = false,
): TableSubfeatureKind[] {
  if (engine === "postgres") {
    const list: TableSubfeatureKind[] = [
      "columns",
      "indexes",
      "foreignKeys",
      "uniqueKeys",
      "checks",
      "excludes",
      "rules",
      "triggers",
    ];
    if (hasPartitions) list.push("partitions");
    return list;
  }
  if (engine === "mysql") {
    const list: TableSubfeatureKind[] = [
      "columns",
      "indexes",
      "foreignKeys",
      "uniqueKeys",
      "checks",
      "triggers",
    ];
    if (hasPartitions) list.push("partitions");
    return list;
  }
  return ["columns", "indexes", "foreignKeys", "uniqueKeys", "checks", "triggers"];
}

export function getTableDesignerTabs(engine: RelationalDbEngine): TableDesignerSubTab[] {
  if (engine === "postgres") {
    return [
      "columns",
      "indexes",
      "foreignKeys",
      "uniqueKeys",
      "checks",
      "excludes",
      "rules",
      "triggers",
      "partitions",
      "options",
      "comment",
      "sqlPreview",
    ];
  }
  if (engine === "mysql") {
    return [
      "columns",
      "indexes",
      "foreignKeys",
      "uniqueKeys",
      "checks",
      "triggers",
      "partitions",
      "options",
      "comment",
      "sqlPreview",
    ];
  }
  return [
    "columns",
    "indexes",
    "foreignKeys",
    "uniqueKeys",
    "checks",
    "triggers",
    "options",
    "comment",
    "sqlPreview",
  ];
}

export interface DataTypeCategoryGroup {
  groupLabel: string;
  types: string[];
}

export function getEngineDataTypeCatalog(engine: RelationalDbEngine): DataTypeCategoryGroup[] {
  if (engine === "postgres") {
    return [
      {
        groupLabel: "整数 / 数值",
        types: [
          "bigint",
          "integer",
          "smallint",
          "bigserial",
          "serial",
          "numeric",
          "decimal",
          "real",
          "double precision",
          "money",
        ],
      },
      {
        groupLabel: "字符串 / 文本",
        types: ["varchar", "text", "char", "citext", "name"],
      },
      {
        groupLabel: "日期 / 时间",
        types: ["timestamptz", "timestamp", "date", "time", "timetz", "interval"],
      },
      {
        groupLabel: "布尔 / 二进制",
        types: ["boolean", "bytea", "bit", "varbit"],
      },
      {
        groupLabel: "JSON / 专用扩展",
        types: [
          "jsonb",
          "json",
          "uuid",
          "inet",
          "cidr",
          "macaddr",
          "xml",
          "tsvector",
          "int4range",
          "tstzrange",
        ],
      },
    ];
  }
  if (engine === "mysql") {
    return [
      {
        groupLabel: "整数 / 数值",
        types: ["bigint", "int", "mediumint", "smallint", "tinyint", "decimal", "double", "float"],
      },
      {
        groupLabel: "字符串 / 文本",
        types: ["varchar", "char", "text", "mediumtext", "longtext", "tinytext", "enum", "set"],
      },
      {
        groupLabel: "日期 / 时间",
        types: ["datetime", "timestamp", "date", "time", "year"],
      },
      {
        groupLabel: "布尔 / 二进制",
        types: ["tinyint(1)", "bit", "binary", "varbinary", "blob", "mediumblob", "longblob"],
      },
      {
        groupLabel: "JSON / 专用扩展",
        types: ["json", "geometry", "point"],
      },
    ];
  }
  return [
    {
      groupLabel: "整数 / 数值",
      types: ["INTEGER", "REAL", "NUMERIC"],
    },
    {
      groupLabel: "字符串 / 文本",
      types: ["TEXT", "VARCHAR"],
    },
    {
      groupLabel: "日期 / 时间",
      types: ["DATETIME", "DATE", "TIMESTAMP"],
    },
    {
      groupLabel: "布尔 / 二进制",
      types: ["BOOLEAN", "BLOB"],
    },
    {
      groupLabel: "JSON / 专用扩展",
      types: ["JSON", "ANY"],
    },
  ];
}

export const MYSQL_CHARSETS = ["utf8mb4", "utf8mb3", "latin1", "ascii", "gbk", "binary"] as const;
export const MYSQL_COLLATIONS_BY_CHARSET: Record<string, string[]> = {
  utf8mb4: ["utf8mb4_0900_ai_ci", "utf8mb4_unicode_ci", "utf8mb4_general_ci", "utf8mb4_bin"],
  utf8mb3: ["utf8mb3_general_ci", "utf8mb3_unicode_ci", "utf8mb3_bin"],
  latin1: ["latin1_swedish_ci", "latin1_bin"],
  ascii: ["ascii_general_ci", "ascii_bin"],
  gbk: ["gbk_chinese_ci", "gbk_bin"],
  binary: ["binary"],
};
export const MYSQL_STORAGE_ENGINES = ["InnoDB", "MyISAM", "MEMORY", "CSV", "ARCHIVE"] as const;
export const FK_ACTION_RULES = [
  "NO ACTION",
  "RESTRICT",
  "CASCADE",
  "SET NULL",
  "SET DEFAULT",
] as const;

export function getIndexMethodsForEngine(engine: RelationalDbEngine): string[] {
  if (engine === "postgres") {
    return ["BTREE", "HASH", "GIN", "GIST", "SPGIST", "BRIN"];
  }
  if (engine === "mysql") {
    return ["BTREE", "HASH", "FULLTEXT", "SPATIAL"];
  }
  return ["BTREE"];
}

export function getPrivilegeCatalog(
  engine: "postgres" | "mysql",
  scope: PrivilegeScopeKind,
): string[] {
  if (engine === "postgres") {
    switch (scope) {
      case "database":
        return ["CONNECT", "CREATE", "TEMPORARY"];
      case "schema":
        return ["USAGE", "CREATE"];
      case "table":
        return ["SELECT", "INSERT", "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER"];
      case "routine":
        return ["EXECUTE"];
      default:
        return ["CONNECT", "CREATE", "USAGE", "SELECT", "INSERT", "UPDATE", "DELETE", "EXECUTE"];
    }
  }
  switch (scope) {
    case "global":
      return [
        "SELECT",
        "INSERT",
        "UPDATE",
        "DELETE",
        "CREATE",
        "ALTER",
        "DROP",
        "INDEX",
        "CREATE VIEW",
        "SHOW VIEW",
        "CREATE ROUTINE",
        "ALTER ROUTINE",
        "EXECUTE",
        "EVENT",
        "TRIGGER",
        "PROCESS",
        "RELOAD",
        "SHOW DATABASES",
        "REPLICATION CLIENT",
        "REPLICATION SLAVE",
        "CREATE USER",
      ];
    case "database":
      return [
        "SELECT",
        "INSERT",
        "UPDATE",
        "DELETE",
        "CREATE",
        "ALTER",
        "DROP",
        "INDEX",
        "REFERENCES",
        "CREATE VIEW",
        "SHOW VIEW",
        "CREATE ROUTINE",
        "ALTER ROUTINE",
        "EXECUTE",
        "EVENT",
        "TRIGGER",
      ];
    case "table":
      return [
        "SELECT",
        "INSERT",
        "UPDATE",
        "DELETE",
        "CREATE",
        "ALTER",
        "DROP",
        "INDEX",
        "REFERENCES",
        "SHOW VIEW",
        "TRIGGER",
      ];
    case "routine":
      return ["EXECUTE", "ALTER ROUTINE"];
    default:
      return ["SELECT", "INSERT", "UPDATE", "DELETE"];
  }
}

export function createEmptyColumnDraft(
  engine: RelationalDbEngine,
  index = 1,
  isFirstPk = false,
): TableColumnAst {
  const defaultType = isFirstPk
    ? engine === "sqlite"
      ? "INTEGER"
      : "bigint"
    : engine === "sqlite"
      ? "TEXT"
      : "varchar";
  return {
    id: createSchemaDraftId("col"),
    originalName: null,
    name: isFirstPk ? "id" : `column_${index}`,
    dataType: defaultType,
    length: !isFirstPk && engine !== "sqlite" ? "255" : "",
    scale: null,
    notNull: isFirstPk,
    primaryKeyOrder: isFirstPk ? 1 : null,
    defaultValue: "",
    comment: "",
    autoIncrement: isFirstPk,
    identityMode: isFirstPk && engine === "postgres" ? "BY DEFAULT" : "",
    generatedKind: "",
    generatedExpression: "",
    isUnsigned: false,
    isZerofill: false,
    onUpdateCurrentTimestamp: false,
    charset: "",
    collation: "",
    arrayDimensions: 0,
  };
}

export function createEmptyTableDesignDraft(
  engine: RelationalDbEngine,
  schema?: string | null,
  database?: string | null,
): TableDesignAst {
  return {
    database: database ?? null,
    schema: schema ?? (engine === "postgres" ? "public" : engine === "sqlite" ? "main" : null),
    tableName: "new_table",
    originalTableName: null,
    comment: "",
    columns: [createEmptyColumnDraft(engine, 1, true)],
    indexes: [],
    foreignKeys: [],
    uniqueKeys: [],
    checks: [],
    excludes: [],
    rules: [],
    triggers: [],
    partitions: {
      strategy: "",
      expression: "",
      items: [],
    },
    options: {
      mysqlEngine: engine === "mysql" ? "InnoDB" : null,
      charset: engine === "mysql" ? "utf8mb4" : null,
      collation: engine === "mysql" ? "utf8mb4_0900_ai_ci" : null,
      autoIncrementStart: null,
      rowFormat: null,
      tablespace: null,
      unlogged: false,
      fillfactor: null,
      withoutRowId: false,
      strict: false,
    },
    ddl: "",
  };
}

export function cloneTableDesignAst(source: TableDesignAst): TableDesignAst {
  return {
    ...source,
    columns: source.columns.map((c) => ({ ...c })),
    indexes: source.indexes.map((i) => ({
      ...i,
      columns: i.columns.map((col) => ({ ...col })),
    })),
    foreignKeys: source.foreignKeys.map((fk) => ({
      ...fk,
      columns: [...fk.columns],
      referencedColumns: [...fk.referencedColumns],
    })),
    uniqueKeys: source.uniqueKeys.map((uk) => ({
      ...uk,
      columns: [...uk.columns],
    })),
    checks: source.checks.map((ck) => ({ ...ck })),
    excludes: source.excludes.map((ex) => ({
      ...ex,
      elements: ex.elements.map((el) => ({ ...el })),
    })),
    rules: source.rules.map((r) => ({ ...r })),
    triggers: source.triggers.map((tr) => ({
      ...tr,
      events: [...tr.events],
    })),
    partitions: {
      strategy: source.partitions?.strategy ?? "",
      expression: source.partitions?.expression ?? "",
      items: (source.partitions?.items ?? []).map((p) => ({ ...p })),
    },
    options: { ...source.options },
  };
}

export function normalizePrimaryKeyOrders(columns: readonly TableColumnAst[]): TableColumnAst[] {
  const pkCols = columns
    .filter((c) => c.primaryKeyOrder !== null && c.primaryKeyOrder > 0)
    .sort((a, b) => (a.primaryKeyOrder ?? 0) - (b.primaryKeyOrder ?? 0));
  const orderMap = new Map<string, number>();
  pkCols.forEach((col, idx) => {
    orderMap.set(col.id, idx + 1);
  });
  return columns.map((col) => {
    const nextOrder = orderMap.get(col.id) ?? null;
    return {
      ...col,
      primaryKeyOrder: nextOrder,
      notNull: nextOrder !== null ? true : col.notNull,
    };
  });
}

export function toggleColumnPrimaryKey(
  columns: readonly TableColumnAst[],
  targetColumnId: string,
): TableColumnAst[] {
  const currentMax = columns.reduce(
    (max, col) =>
      col.primaryKeyOrder !== null && col.primaryKeyOrder > max ? col.primaryKeyOrder : max,
    0,
  );
  const toggled = columns.map((col) => {
    if (col.id !== targetColumnId) return { ...col };
    if (col.primaryKeyOrder !== null && col.primaryKeyOrder > 0) {
      return { ...col, primaryKeyOrder: null };
    }
    return {
      ...col,
      primaryKeyOrder: currentMax + 1,
      notNull: true,
    };
  });
  return normalizePrimaryKeyOrders(toggled);
}

export function moveDraftItem<T>(items: readonly T[], index: number, direction: -1 | 1): T[] {
  const nextIndex = index + direction;
  if (index < 0 || index >= items.length || nextIndex < 0 || nextIndex >= items.length) {
    return [...items];
  }
  const copy = [...items];
  const current = copy[index]!;
  copy[index] = copy[nextIndex]!;
  copy[nextIndex] = current;
  return copy;
}

export function validateTableDesignDraft(
  draft: TableDesignAst,
): { ok: true } | { ok: false; error: string } {
  if (!draft.tableName.trim()) {
    return { ok: false, error: st("表名不能为空") };
  }
  if (draft.columns.length === 0) {
    return { ok: false, error: st("请至少保留一个有效字段") };
  }
  const seen = new Set<string>();
  for (const col of draft.columns) {
    const trimmed = col.name.trim();
    if (!trimmed) {
      return { ok: false, error: st("存在空字段名") };
    }
    const lower = trimmed.toLowerCase();
    if (seen.has(lower)) {
      return { ok: false, error: `${st("存在重复字段名")}: ${trimmed}` };
    }
    seen.add(lower);
  }
  return { ok: true };
}

export function detectClientSqliteRebuildNeeded(
  original: TableDesignAst | null,
  draft: TableDesignAst,
): boolean {
  if (!original) return false;
  if (
    Boolean(original.options.withoutRowId) !== Boolean(draft.options.withoutRowId) ||
    Boolean(original.options.strict) !== Boolean(draft.options.strict)
  ) {
    return true;
  }
  if (
    JSON.stringify(original.foreignKeys) !== JSON.stringify(draft.foreignKeys) ||
    JSON.stringify(original.checks) !== JSON.stringify(draft.checks) ||
    JSON.stringify(original.uniqueKeys) !== JSON.stringify(draft.uniqueKeys)
  ) {
    return true;
  }
  const origByName = new Map(
    original.columns.map((c, idx) => [(c.originalName || c.name).toLowerCase(), { col: c, idx }]),
  );
  let matchedOriginalCount = 0;
  for (let i = 0; i < draft.columns.length; i += 1) {
    const col = draft.columns[i]!;
    if (!col.originalName) continue;
    const prev = origByName.get(col.originalName.toLowerCase());
    if (!prev) continue;
    matchedOriginalCount += 1;
    if (prev.idx !== i) return true;
    if (
      prev.col.dataType.toLowerCase() !== col.dataType.toLowerCase() ||
      prev.col.notNull !== col.notNull ||
      (prev.col.primaryKeyOrder ?? null) !== (col.primaryKeyOrder ?? null) ||
      (prev.col.defaultValue ?? "") !== (col.defaultValue ?? "") ||
      Boolean(prev.col.autoIncrement) !== Boolean(col.autoIncrement)
    ) {
      return true;
    }
  }
  if (matchedOriginalCount < original.columns.length) {
    return true;
  }
  return false;
}

export function createEmptyViewDesignDraft(
  engine: RelationalDbEngine,
  isMaterialized = false,
  schema?: string | null,
  database?: string | null,
): ViewDesignAst {
  return {
    database: database ?? null,
    schema: schema ?? (engine === "postgres" ? "public" : engine === "sqlite" ? "main" : null),
    viewName: isMaterialized ? "mv_summary" : "v_summary",
    originalViewName: null,
    isMaterialized: engine === "postgres" && isMaterialized,
    selectSql: "SELECT 1 AS id;",
    checkOption: "NONE",
    algorithm: "UNDEFINED",
    sqlSecurity: "DEFINER",
    definer: "",
    withData: true,
    tablespace: "",
    comment: "",
    ddl: "",
  };
}

export function createEmptyRoutineDesignDraft(
  engine: RelationalDbEngine,
  kind: RoutineKind = "function",
  schema?: string | null,
  database?: string | null,
): RoutineDesignAst {
  return {
    database: database ?? null,
    schema: schema ?? (engine === "postgres" ? "public" : null),
    name:
      kind === "event"
        ? "evt_hourly_cleanup"
        : kind === "procedure"
          ? "sp_process_item"
          : "fn_calc_value",
    originalName: null,
    kind,
    parameters:
      kind === "event"
        ? []
        : [
            {
              id: createSchemaDraftId("prm"),
              mode: "IN",
              name: "p_id",
              dataType: engine === "postgres" ? "bigint" : "BIGINT",
              defaultValue: "",
            },
          ],
    returnType: kind === "function" ? (engine === "postgres" ? "bigint" : "BIGINT") : "",
    returnsSet: false,
    language: engine === "postgres" ? "plpgsql" : "SQL",
    bodySql:
      kind === "event"
        ? "SELECT 1;"
        : engine === "postgres"
          ? "BEGIN\n  RETURN p_id;\nEND;"
          : "BEGIN\n  RETURN p_id;\nEND",
    volatility: "VOLATILE",
    securityDefiner: false,
    strictNulls: false,
    deterministic: false,
    sqlDataAccess: "CONTAINS SQL",
    scheduleKind: "EVERY",
    intervalValue: "1",
    intervalUnit: "HOUR",
    executeAt: "",
    startsAt: "",
    endsAt: "",
    onCompletionPreserve: true,
    eventEnabled: true,
    comment: "",
    ddl: "",
  };
}

export function createEmptyUserDesignDraft(engine: "postgres" | "mysql"): DatabaseUserDesignAst {
  return {
    engine,
    username: "app_reader",
    originalUsername: null,
    host: engine === "mysql" ? "%" : "",
    originalHost: null,
    password: "",
    isRole: false,
    canLogin: true,
    isSuperuser: false,
    createDb: false,
    createRole: false,
    inherit: true,
    replication: false,
    bypassRls: false,
    connectionLimit: -1,
    validUntil: "",
    accountLocked: false,
    maxQueriesPerHour: 0,
    maxUpdatesPerHour: 0,
    maxConnectionsPerHour: 0,
    maxUserConnections: 0,
    sslType: "NONE",
    memberOfRoles: [],
    grants: [],
    comment: "",
    ddl: "",
  };
}

export function normalizeEnvColor(raw?: string | null): SchemaEnvColor {
  const lower = (raw ?? "").trim().toLowerCase();
  if (lower === "prod" || lower === "production") return "prod";
  if (lower === "staging" || lower === "stage" || lower === "uat") return "staging";
  if (lower === "dev" || lower === "development") return "dev";
  return "none";
}

export function envColorMeta(color: SchemaEnvColor): {
  tone: "danger" | "warning" | "success" | "neutral";
  shortLabel: string;
  ariaLabel: string;
} | null {
  switch (color) {
    case "prod":
      return {
        tone: "danger",
        shortLabel: st("生产"),
        ariaLabel: st("生产环境连接"),
      };
    case "staging":
      return {
        tone: "warning",
        shortLabel: st("预发"),
        ariaLabel: st("预发环境连接"),
      };
    case "dev":
      return {
        tone: "success",
        shortLabel: st("开发"),
        ariaLabel: st("开发环境连接"),
      };
    default:
      return null;
  }
}

export interface GroupedConnectionFolder<T extends SchemaConnectionProfile> {
  groupKey: string;
  groupName: string;
  isUngrouped: boolean;
  items: T[];
}

export function groupConnectionsByFolder<T extends SchemaConnectionProfile>(
  connections: readonly T[],
  ungroupedLabel = st("默认分组"),
): GroupedConnectionFolder<T>[] {
  const namedMap = new Map<string, T[]>();
  const ungrouped: T[] = [];
  for (const conn of connections) {
    const folder = conn.groupName?.trim() ?? "";
    if (!folder) {
      ungrouped.push(conn);
    } else {
      const existing = namedMap.get(folder);
      if (existing) existing.push(conn);
      else namedMap.set(folder, [conn]);
    }
  }
  const groups: GroupedConnectionFolder<T>[] = Array.from(namedMap.entries())
    .sort(([a], [b]) => a.localeCompare(b))
    .map(([groupName, items]) => ({
      groupKey: `group:${groupName}`,
      groupName,
      isUngrouped: false,
      items,
    }));
  if (ungrouped.length > 0) {
    groups.push({
      groupKey: "group:__default__",
      groupName: ungroupedLabel,
      isUngrouped: true,
      items: ungrouped,
    });
  }
  return groups;
}

export function erTableKey(schema: string | null | undefined, tableName: string): string {
  const cleanSchema = (schema ?? "").trim();
  return cleanSchema ? `${cleanSchema}.${tableName}` : tableName;
}

const ER_NODE_WIDTH = 248;
const ER_HEADER_HEIGHT = 34;
const ER_ROW_HEIGHT = 24;
const ER_MAX_VISIBLE_COLS = 18;
const ER_COL_GAP_X = 96;
const ER_ROW_GAP_Y = 36;
const ER_CANVAS_PAD = 40;

export function computeErDiagramLayout(data: ErDiagramData): ErDiagramLayout {
  if (data.tables.length === 0) {
    return { nodes: [], edges: [], width: 640, height: 420 };
  }

  const tableByKey = new Map<string, ErDiagramTable>();
  const tableByBareName = new Map<string, string>();
  for (const tbl of data.tables) {
    const key = erTableKey(tbl.schema ?? data.schema, tbl.name);
    tableByKey.set(key, tbl);
    if (!tableByBareName.has(tbl.name.toLowerCase())) {
      tableByBareName.set(tbl.name.toLowerCase(), key);
    }
  }

  const resolveKey = (schema: string | null | undefined, name: string): string | null => {
    const exact = erTableKey(schema ?? data.schema, name);
    if (tableByKey.has(exact)) return exact;
    return tableByBareName.get(name.toLowerCase()) ?? null;
  };

  // Parent (referenced) -> Layer 0, Child (referencing) -> max(parentLayer + 1)
  const parentsOf = new Map<string, Set<string>>();
  const degreeCount = new Map<string, number>();
  for (const key of tableByKey.keys()) {
    parentsOf.set(key, new Set());
    degreeCount.set(key, 0);
  }

  for (const rel of data.relations) {
    const childKey = resolveKey(rel.sourceSchema, rel.sourceTable);
    const parentKey = resolveKey(rel.targetSchema, rel.targetTable);
    if (childKey && parentKey && childKey !== parentKey) {
      parentsOf.get(childKey)?.add(parentKey);
      degreeCount.set(childKey, (degreeCount.get(childKey) ?? 0) + 1);
      degreeCount.set(parentKey, (degreeCount.get(parentKey) ?? 0) + 1);
    }
  }

  const memoLayer = new Map<string, number>();
  const visiting = new Set<string>();
  const computeLayer = (key: string): number => {
    const cached = memoLayer.get(key);
    if (cached !== undefined) return cached;
    if (visiting.has(key)) return 0;
    visiting.add(key);
    let layer = 0;
    for (const parent of parentsOf.get(key) ?? []) {
      layer = Math.max(layer, Math.min(6, computeLayer(parent) + 1));
    }
    visiting.delete(key);
    memoLayer.set(key, layer);
    return layer;
  };

  const connectedKeys: string[] = [];
  const isolatedKeys: string[] = [];
  for (const key of Array.from(tableByKey.keys()).sort((a, b) => a.localeCompare(b))) {
    computeLayer(key);
    if ((degreeCount.get(key) ?? 0) > 0) connectedKeys.push(key);
    else isolatedKeys.push(key);
  }

  const layerBuckets = new Map<number, string[]>();
  if (connectedKeys.length === 0) {
    // Pure grid layout for schemas without explicit FK constraints
    const gridCols = Math.max(1, Math.min(4, Math.ceil(Math.sqrt(isolatedKeys.length))));
    isolatedKeys.forEach((key, idx) => {
      const col = idx % gridCols;
      const list = layerBuckets.get(col) ?? [];
      list.push(key);
      layerBuckets.set(col, list);
    });
  } else {
    for (const key of connectedKeys) {
      const l = memoLayer.get(key) ?? 0;
      const list = layerBuckets.get(l) ?? [];
      list.push(key);
      layerBuckets.set(l, list);
    }
    // Distribute isolated tables across balanced columns starting after or alongside connected columns
    const maxConnectedLayer = Math.max(0, ...Array.from(layerBuckets.keys()));
    const totalCols = Math.max(2, Math.min(5, maxConnectedLayer + 2));
    isolatedKeys.forEach((key, idx) => {
      const col = idx % totalCols;
      const list = layerBuckets.get(col) ?? [];
      list.push(key);
      layerBuckets.set(col, list);
    });
  }

  const sortedLayers = Array.from(layerBuckets.keys()).sort((a, b) => a - b);
  const nodes: ErNodeBox[] = [];
  const nodeByKey = new Map<string, ErNodeBox>();
  let maxCanvasWidth = 640;
  let maxCanvasHeight = 420;

  sortedLayers.forEach((layerIdx, colPosition) => {
    const keysInCol = layerBuckets.get(layerIdx) ?? [];
    const x = ER_CANVAS_PAD + colPosition * (ER_NODE_WIDTH + ER_COL_GAP_X);
    let cursorY = ER_CANVAS_PAD;

    for (const key of keysInCol) {
      const tbl = tableByKey.get(key);
      if (!tbl) continue;
      const visibleCount = Math.min(Math.max(1, tbl.columns.length), ER_MAX_VISIBLE_COLS);
      const hasMoreRow = tbl.columns.length > ER_MAX_VISIBLE_COLS ? 1 : 0;
      const height = ER_HEADER_HEIGHT + (visibleCount + hasMoreRow) * ER_ROW_HEIGHT + 8;

      const columnAnchorY: Record<string, number> = {};
      tbl.columns.slice(0, ER_MAX_VISIBLE_COLS).forEach((col, rowIdx) => {
        columnAnchorY[col.name.toLowerCase()] =
          cursorY + ER_HEADER_HEIGHT + rowIdx * ER_ROW_HEIGHT + ER_ROW_HEIGHT / 2;
      });

      const box: ErNodeBox = {
        key,
        table: tbl,
        x,
        y: cursorY,
        width: ER_NODE_WIDTH,
        height,
        layer: colPosition,
        columnAnchorY,
      };
      nodes.push(box);
      nodeByKey.set(key, box);

      cursorY += height + ER_ROW_GAP_Y;
      maxCanvasWidth = Math.max(maxCanvasWidth, x + ER_NODE_WIDTH + ER_CANVAS_PAD);
      maxCanvasHeight = Math.max(maxCanvasHeight, cursorY + ER_CANVAS_PAD);
    }
  });

  const edges: ErEdgePath[] = [];
  data.relations.forEach((rel, idx) => {
    const srcKey = resolveKey(rel.sourceSchema, rel.sourceTable);
    const dstKey = resolveKey(rel.targetSchema, rel.targetTable);
    if (!srcKey || !dstKey) return;
    const srcNode = nodeByKey.get(srcKey);
    const dstNode = nodeByKey.get(dstKey);
    if (!srcNode || !dstNode) return;

    const firstSrcCol = rel.sourceColumns[0]?.toLowerCase() ?? "";
    const firstDstCol = rel.targetColumns[0]?.toLowerCase() ?? "";
    const srcY =
      srcNode.columnAnchorY[firstSrcCol] ?? srcNode.y + ER_HEADER_HEIGHT + ER_ROW_HEIGHT / 2;
    const dstY =
      dstNode.columnAnchorY[firstDstCol] ?? dstNode.y + ER_HEADER_HEIGHT + ER_ROW_HEIGHT / 2;

    if (srcKey === dstKey) {
      const rightX = srcNode.x + srcNode.width;
      const loopOutX = rightX + 44;
      const y1 = srcY;
      const y2 = Math.min(srcNode.y + srcNode.height - 10, dstY + 18);
      const pathD = `M ${rightX} ${y1} C ${loopOutX} ${y1}, ${loopOutX} ${y2}, ${rightX} ${y2}`;
      edges.push({
        id: rel.id || `rel_${idx}`,
        relation: rel,
        sourceKey: srcKey,
        targetKey: dstKey,
        pathD,
        labelX: loopOutX + 4,
        labelY: (y1 + y2) / 2,
        isSelfLoop: true,
      });
      maxCanvasWidth = Math.max(maxCanvasWidth, loopOutX + 80);
      return;
    }

    const srcOnLeft = srcNode.x <= dstNode.x;
    const startX = srcOnLeft ? srcNode.x + srcNode.width : srcNode.x;
    const endX = srcOnLeft
      ? srcNode.x === dstNode.x
        ? dstNode.x + dstNode.width
        : dstNode.x
      : dstNode.x + dstNode.width;

    let pathD: string;
    let labelX: number;
    if (srcNode.x === dstNode.x) {
      const arcX = srcNode.x + srcNode.width + 46;
      pathD = `M ${srcNode.x + srcNode.width} ${srcY} C ${arcX} ${srcY}, ${arcX} ${dstY}, ${dstNode.x + dstNode.width} ${dstY}`;
      labelX = arcX;
      maxCanvasWidth = Math.max(maxCanvasWidth, arcX + 80);
    } else {
      const dx = Math.max(36, Math.abs(endX - startX) * 0.45);
      const c1x = srcOnLeft ? startX + dx : startX - dx;
      const c2x = srcOnLeft ? endX - dx : endX + dx;
      pathD = `M ${startX} ${srcY} C ${c1x} ${srcY}, ${c2x} ${dstY}, ${endX} ${dstY}`;
      labelX = (startX + endX) / 2;
    }

    edges.push({
      id: rel.id || `rel_${idx}`,
      relation: rel,
      sourceKey: srcKey,
      targetKey: dstKey,
      pathD,
      labelX,
      labelY: (srcY + dstY) / 2,
      isSelfLoop: false,
    });
  });

  return {
    nodes,
    edges,
    width: Math.ceil(maxCanvasWidth),
    height: Math.ceil(maxCanvasHeight),
  };
}

export const EXPORT_FORMAT_META: Record<
  ExportFormat,
  { extension: string; mimeType: string; label: string; binary: boolean }
> = {
  csv: {
    extension: "csv",
    mimeType: "text/csv;charset=utf-8",
    label: "CSV (UTF-8)",
    binary: false,
  },
  tsv: {
    extension: "tsv",
    mimeType: "text/tab-separated-values;charset=utf-8",
    label: "TSV (Tab-separated)",
    binary: false,
  },
  json: {
    extension: "json",
    mimeType: "application/json;charset=utf-8",
    label: "JSON Array",
    binary: false,
  },
  ndjson: {
    extension: "ndjson",
    mimeType: "application/x-ndjson;charset=utf-8",
    label: "NDJSON (JSON Lines)",
    binary: false,
  },
  sql: {
    extension: "sql",
    mimeType: "application/sql;charset=utf-8",
    label: "SQL Dump (.sql)",
    binary: false,
  },
  markdown: {
    extension: "md",
    mimeType: "text/markdown;charset=utf-8",
    label: "Markdown Table (.md)",
    binary: false,
  },
  xlsx: {
    extension: "xlsx",
    mimeType: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    label: "Excel Workbook (.xlsx)",
    binary: true,
  },
};

export function buildExportFileName(baseName: string, format: ExportFormat): string {
  const meta = EXPORT_FORMAT_META[format];
  const ext = meta.extension;
  const withoutExt = baseName.trim().replace(/\.(csv|tsv|json|ndjson|sql|md|markdown|xlsx)$/i, "");
  const cleaned = withoutExt.replace(/[^A-Za-z0-9._\u4e00-\u9fa5-]+/g, "_").replace(/^_+|_+$/g, "");
  const stem = cleaned || "mistyberry_export";
  return `${stem}.${ext}`;
}

export function decodeBase64ToUint8Array(base64: string): Uint8Array {
  const normalized = base64
    .replace(/[\r\n\s]+/g, "")
    .replace(/-/g, "+")
    .replace(/_/g, "/");
  if (!normalized) return new Uint8Array(0);

  const padded =
    normalized.length % 4 === 0
      ? normalized
      : normalized.padEnd(normalized.length + (4 - (normalized.length % 4)), "=");

  if (typeof atob === "function") {
    const binaryStr = atob(padded);
    const bytes = new Uint8Array(binaryStr.length);
    for (let i = 0; i < binaryStr.length; i += 1) {
      bytes[i] = binaryStr.charCodeAt(i);
    }
    return bytes;
  }

  // Fallback pure decoder if atob is unavailable
  const alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
  const output: number[] = [];
  for (let i = 0; i < padded.length; i += 4) {
    const c0 = alphabet.indexOf(padded[i] ?? "A");
    const c1 = alphabet.indexOf(padded[i + 1] ?? "A");
    const ch2 = padded[i + 2] ?? "=";
    const ch3 = padded[i + 3] ?? "=";
    const c2 = ch2 === "=" ? 0 : alphabet.indexOf(ch2);
    const c3 = ch3 === "=" ? 0 : alphabet.indexOf(ch3);
    const triple =
      (Math.max(0, c0) << 18) | (Math.max(0, c1) << 12) | (Math.max(0, c2) << 6) | Math.max(0, c3);
    output.push((triple >> 16) & 0xff);
    if (ch2 !== "=") output.push((triple >> 8) & 0xff);
    if (ch3 !== "=") output.push(triple & 0xff);
  }
  return new Uint8Array(output);
}

export function triggerBlobDownload(blob: Blob, fileName: string): void {
  if (typeof document === "undefined" || typeof URL === "undefined") return;
  const objectUrl = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = objectUrl;
  anchor.download = fileName;
  anchor.style.display = "none";
  document.body.appendChild(anchor);
  try {
    anchor.click();
  } finally {
    anchor.remove();
    window.setTimeout(() => URL.revokeObjectURL(objectUrl), 1000);
  }
}

export function triggerExportResultDownload(result: DataExportResult): string {
  const meta = EXPORT_FORMAT_META[result.format] ?? EXPORT_FORMAT_META.csv;
  const fileName = buildExportFileName(result.fileName || "mistyberry_export", result.format);
  const mimeType = result.mimeType || meta.mimeType;

  if (result.isBase64 || meta.binary) {
    const bytes = decodeBase64ToUint8Array(result.content);
    const safeBuffer = new ArrayBuffer(bytes.byteLength);
    new Uint8Array(safeBuffer).set(bytes);
    triggerBlobDownload(new Blob([safeBuffer], { type: mimeType }), fileName);
  } else {
    triggerBlobDownload(new Blob([result.content], { type: mimeType }), fileName);
  }
  return fileName;
}
