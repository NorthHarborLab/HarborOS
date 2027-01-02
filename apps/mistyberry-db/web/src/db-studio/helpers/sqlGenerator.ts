import type { DesktopDbEngine } from "../definitions/types";

const COMMON_SQL_RESERVED_WORDS = [
  "ALL",
  "ALTER",
  "ANALYZE",
  "AND",
  "ANY",
  "ARRAY",
  "AS",
  "ASC",
  "AUTHORIZATION",
  "BEGIN",
  "BETWEEN",
  "BINARY",
  "BOTH",
  "BY",
  "CASE",
  "CAST",
  "CHECK",
  "COLLATE",
  "COLUMN",
  "COMMIT",
  "CONCURRENTLY",
  "CONSTRAINT",
  "CREATE",
  "CROSS",
  "CURRENT_DATE",
  "CURRENT_ROLE",
  "CURRENT_TIME",
  "CURRENT_TIMESTAMP",
  "CURRENT_USER",
  "DATABASE",
  "DEFAULT",
  "DELETE",
  "DESC",
  "DISTINCT",
  "DO",
  "DROP",
  "ELSE",
  "END",
  "EXCEPT",
  "EXISTS",
  "EXPLAIN",
  "FALSE",
  "FETCH",
  "FOR",
  "FOREIGN",
  "FREEZE",
  "FROM",
  "FULL",
  "GRANT",
  "GROUP",
  "HAVING",
  "ILIKE",
  "IN",
  "INDEX",
  "INNER",
  "INSERT",
  "INTERSECT",
  "INTO",
  "IS",
  "ISNULL",
  "JOIN",
  "LATERAL",
  "LEADING",
  "LEFT",
  "LIKE",
  "LIMIT",
  "LOCALTIME",
  "LOCALTIMESTAMP",
  "NATURAL",
  "NOT",
  "NOTNULL",
  "NULL",
  "OFFSET",
  "ON",
  "ONLY",
  "OR",
  "ORDER",
  "OUTER",
  "OVER",
  "OVERLAPS",
  "PARTITION",
  "PLACING",
  "PRIMARY",
  "REFERENCES",
  "RETURNING",
  "REVOKE",
  "RIGHT",
  "ROLLBACK",
  "SCHEMA",
  "SELECT",
  "SESSION_USER",
  "SET",
  "SIMILAR",
  "SOME",
  "SYMMETRIC",
  "TABLE",
  "TABLESAMPLE",
  "THEN",
  "TO",
  "TRAILING",
  "TRIGGER",
  "TRUE",
  "UNION",
  "UNIQUE",
  "UPDATE",
  "USER",
  "USING",
  "VALUES",
  "VARIADIC",
  "VERBOSE",
  "VIEW",
  "WHEN",
  "WHERE",
  "WINDOW",
  "WITH",
] as const;

const PG_SQLITE_RESERVED_IDENTIFIERS = new Set<string>(COMMON_SQL_RESERVED_WORDS);

const MYSQL_RESERVED_IDENTIFIERS = new Set<string>([
  ...COMMON_SQL_RESERVED_WORDS,
  "CHANGE",
  "DESCRIBE",
  "DIV",
  "DUAL",
  "FORCE",
  "FUNCTION",
  "HIGH_PRIORITY",
  "IGNORE",
  "INTERVAL",
  "KEY",
  "KEYS",
  "KILL",
  "LOAD",
  "LOCK",
  "LOW_PRIORITY",
  "MATCH",
  "MOD",
  "MODIFY",
  "OPTIMIZE",
  "OUTFILE",
  "PROCEDURE",
  "PURGE",
  "RANGE",
  "RANK",
  "READ",
  "REGEXP",
  "RELEASE",
  "RENAME",
  "REPLACE",
  "REQUIRE",
  "RLIKE",
  "ROW",
  "ROWS",
  "SHOW",
  "SPATIAL",
  "SQL",
  "SSL",
  "STRAIGHT_JOIN",
  "SYSTEM",
  "UNLOCK",
  "UNSIGNED",
  "USE",
  "WRITE",
  "XOR",
  "ZEROFILL",
]);

export function quoteSqlIdentifier(identifier: string, engine: DesktopDbEngine): string {
  const clean = identifier.trim();
  if (engine === "mysql") {
    return `\`${clean.replace(/`/g, "``")}\``;
  }
  return `"${clean.replace(/"/g, '""')}"`;
}

/**
 * Quotes a SQL identifier only when required by the target SQL dialect:
 * - PostgreSQL / SQLite: wraps in double quotes `"..."` (escaping `"` as `""`) whenever
 *   the identifier contains any uppercase letter (`/[A-Z]/`, e.g. `Id`, `ParentId`, `CreatedTime`),
 *   non-`[a-z0-9_]` characters, leading digits, or is a SQL reserved keyword.
 *   Pure lowercase safe identifiers remain unquoted.
 * - MySQL: wraps in backticks `` `...` `` whenever the identifier contains special characters,
 *   leading digits, or is a MySQL reserved keyword.
 */
export function quoteSqlIdentifierIfNeeded(identifier: string, engine: DesktopDbEngine): string {
  const clean = identifier.trim();
  if (!clean) {
    return quoteSqlIdentifier(clean, engine);
  }
  if (engine === "mysql") {
    if (
      !/^[A-Za-z_][A-Za-z0-9_]*$/.test(clean) ||
      MYSQL_RESERVED_IDENTIFIERS.has(clean.toUpperCase())
    ) {
      return quoteSqlIdentifier(clean, "mysql");
    }
    return clean;
  }

  if (
    /[A-Z]/.test(clean) ||
    !/^[a-z_][a-z0-9_]*$/.test(clean) ||
    PG_SQLITE_RESERVED_IDENTIFIERS.has(clean.toUpperCase())
  ) {
    return quoteSqlIdentifier(clean, engine);
  }
  return clean;
}

export function formatQualifiedTableName(
  engine: DesktopDbEngine,
  table: string,
  schema?: string | null,
): string {
  const quotedTable = quoteSqlIdentifier(table, engine);
  const cleanSchema = schema?.trim();
  if (!cleanSchema) {
    return quotedTable;
  }
  if (engine === "sqlite" && cleanSchema.toLowerCase() === "main") {
    return quotedTable;
  }
  return `${quoteSqlIdentifier(cleanSchema, engine)}.${quotedTable}`;
}

export function buildSelectSqlTemplate(options: {
  engine: DesktopDbEngine;
  table: string;
  schema?: string | null;
  columnNames?: readonly string[];
  limit?: number;
}): string {
  const limit = options.limit ?? 100;
  const cols =
    options.columnNames && options.columnNames.length > 0
      ? options.columnNames.map((col) => quoteSqlIdentifier(col, options.engine)).join(",\n  ")
      : "*";
  const fromTarget = formatQualifiedTableName(options.engine, options.table, options.schema);
  return cols.includes("\n")
    ? `SELECT\n  ${cols}\nFROM ${fromTarget}\nLIMIT ${limit};`
    : `SELECT ${cols} FROM ${fromTarget} LIMIT ${limit};`;
}

/**
 * Resolves the SQL statement batch to execute on Ctrl+Enter or Run click:
 * prefers non-whitespace selected text when present, otherwise falls back to full editor text.
 */
export function resolveExecutableSqlText(
  fullText: string,
  selectedText?: string | null,
): { sql: string; fromSelection: boolean } {
  const trimmedSelection = selectedText?.trim() ?? "";
  if (trimmedSelection.length > 0) {
    return { sql: trimmedSelection, fromSelection: true };
  }
  return { sql: fullText.trim(), fromSelection: false };
}
