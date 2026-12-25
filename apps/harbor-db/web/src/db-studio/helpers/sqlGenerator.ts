import type { DesktopDbEngine } from "../definitions/types";

export function quoteSqlIdentifier(identifier: string, engine: DesktopDbEngine): string {
  const clean = identifier.trim();
  if (engine === "mysql") {
    return `\`${clean.replace(/`/g, "``")}\``;
  }
  return `"${clean.replace(/"/g, '""')}"`;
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
