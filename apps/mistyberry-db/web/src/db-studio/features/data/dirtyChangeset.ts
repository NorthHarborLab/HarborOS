import { createFallbackUuid } from "@mistyberry/desktop-sdk";
import { escapeCsvCell } from "../../helpers/exportAndGrid";
import { formatQualifiedTableName, quoteSqlIdentifier } from "../../helpers/sqlGenerator";
import type {
  DesktopDbCellValue,
  DesktopDbEngine,
  RichTableColumnMeta,
  TableDeleteMutationItem,
  TableUpdateMutationItem,
} from "./dataTypes";

export interface WorkbenchRowState {
  rowKey: string;
  rowLocator: string | null;
  isInserted: boolean;
  isDeleted: boolean;
  originalValues: Record<string, DesktopDbCellValue>;
  currentValues: Record<string, DesktopDbCellValue>;
}

export interface BuiltMutationChangeset {
  inserts: Record<string, DesktopDbCellValue>[];
  updates: TableUpdateMutationItem[];
  deletes: TableDeleteMutationItem[];
  hasChanges: boolean;
  insertedCount: number;
  updatedCount: number;
  deletedCount: number;
  totalDirtyCount: number;
}

export function isBooleanColumnType(dataType: string): boolean {
  return /\b(bool|boolean)\b|^bit(\(1\))?$/i.test(dataType.trim());
}

export function createWorkbenchRowsFromPositional(
  columns: readonly RichTableColumnMeta[],
  rows: readonly (readonly DesktopDbCellValue[])[],
  pagePrefix = "p1",
  rowLocators?: readonly (string | null)[],
): WorkbenchRowState[] {
  return rows.map((posRow, idx) => {
    const originalValues: Record<string, DesktopDbCellValue> = {};
    const currentValues: Record<string, DesktopDbCellValue> = {};
    for (let c = 0; c < columns.length; c += 1) {
      const colName = columns[c]!.name;
      const cell = posRow[c] === undefined ? null : posRow[c]!;
      originalValues[colName] = cell;
      currentValues[colName] = cell;
    }
    return {
      rowKey: `${pagePrefix}_row_${idx}`,
      rowLocator: rowLocators?.[idx] ?? null,
      isInserted: false,
      isDeleted: false,
      originalValues,
      currentValues,
    };
  });
}

export function createInsertedWorkbenchRow(
  columns: readonly RichTableColumnMeta[],
): WorkbenchRowState {
  const originalValues: Record<string, DesktopDbCellValue> = {};
  const currentValues: Record<string, DesktopDbCellValue> = {};
  for (const col of columns) {
    originalValues[col.name] = null;
    currentValues[col.name] = null;
  }
  return {
    rowKey: `ins_${createFallbackUuid()}`,
    rowLocator: null,
    isInserted: true,
    isDeleted: false,
    originalValues,
    currentValues,
  };
}

export function areCellValuesEqual(a: DesktopDbCellValue, b: DesktopDbCellValue): boolean {
  if (a === b) return true;
  if (a === null || b === null) return false;
  if (typeof a === "number" && typeof b === "string" && b.trim() !== "") {
    return String(a) === b.trim();
  }
  if (typeof a === "string" && typeof b === "number" && a.trim() !== "") {
    return a.trim() === String(b);
  }
  return false;
}

export function isWorkbenchCellDirty(row: WorkbenchRowState, columnName: string): boolean {
  if (row.isInserted) {
    return row.currentValues[columnName] !== null && row.currentValues[columnName] !== undefined;
  }
  return !areCellValuesEqual(
    row.originalValues[columnName] ?? null,
    row.currentValues[columnName] ?? null,
  );
}

export function isWorkbenchRowModified(
  row: WorkbenchRowState,
  columns: readonly RichTableColumnMeta[],
): boolean {
  if (row.isInserted || row.isDeleted) return false;
  return columns.some((col) => isWorkbenchCellDirty(row, col.name));
}

export function coerceEditedTextToCellValue(
  rawInput: string,
  column: RichTableColumnMeta,
): DesktopDbCellValue {
  const typeLower = column.dataType.toLowerCase();
  if (/\b(bool|boolean)\b|^bit(\(1\))?$/.test(typeLower)) {
    const norm = rawInput.trim().toLowerCase();
    if (norm === "true" || norm === "1" || norm === "t") return true;
    if (norm === "false" || norm === "0" || norm === "f") return false;
  }
  if (
    /\b(int|int2|int4|integer|smallint|tinyint|mediumint|real|float|float4|float8|double)\b/.test(
      typeLower,
    )
  ) {
    const trimmed = rawInput.trim();
    if (trimmed !== "" && /^-?\d+(\.\d+)?$/.test(trimmed)) {
      const num = Number(trimmed);
      if (Number.isSafeInteger(num) || (!typeLower.includes("int") && Number.isFinite(num))) {
        return num;
      }
    }
  }
  return rawInput;
}

export function extractPrimaryKeyMap(
  columns: readonly RichTableColumnMeta[],
  sourceValues: Readonly<Record<string, DesktopDbCellValue>>,
): Record<string, DesktopDbCellValue> {
  const pkCols = columns.filter((col) => col.isPrimaryKey);
  const keys: Record<string, DesktopDbCellValue> = {};
  if (pkCols.length > 0) {
    for (const pk of pkCols) {
      keys[pk.name] = sourceValues[pk.name] ?? null;
    }
  } else {
    for (const col of columns) {
      keys[col.name] = sourceValues[col.name] ?? null;
    }
  }
  return keys;
}

/**
 * Builds the batch inline CRUD payload (`inserts`, `updates`, `deletes`) from current row states.
 * Automatically attaches `originalRow` full-column protection for keyless tables or safe optimistic matching.
 */
export function buildMutationChangeset(
  columns: readonly RichTableColumnMeta[],
  rows: readonly WorkbenchRowState[],
): BuiltMutationChangeset {
  const inserts: Record<string, DesktopDbCellValue>[] = [];
  const updates: TableUpdateMutationItem[] = [];
  const deletes: TableDeleteMutationItem[] = [];

  for (const row of rows) {
    if (row.isInserted) {
      if (row.isDeleted) {
        continue;
      }
      const insertObj: Record<string, DesktopDbCellValue> = {};
      for (const col of columns) {
        const val = row.currentValues[col.name];
        if (val !== null && val !== undefined) {
          insertObj[col.name] = val;
        } else if (col.defaultValue === null || col.defaultValue === undefined) {
          insertObj[col.name] = null;
        }
      }
      inserts.push(insertObj);
      continue;
    }

    const keys = extractPrimaryKeyMap(columns, row.originalValues);
    const originalRow: Record<string, DesktopDbCellValue> = { ...row.originalValues };

    if (row.isDeleted) {
      deletes.push({
        keys,
        originalRow,
        rowLocator: row.rowLocator,
      });
      continue;
    }

    const changes: Record<string, DesktopDbCellValue> = {};
    let changedCount = 0;
    for (const col of columns) {
      if (isWorkbenchCellDirty(row, col.name)) {
        changes[col.name] = row.currentValues[col.name] ?? null;
        changedCount += 1;
      }
    }

    if (changedCount > 0) {
      updates.push({
        keys,
        changes,
        originalRow,
        rowLocator: row.rowLocator,
      });
    }
  }

  const insertedCount = inserts.length;
  const updatedCount = updates.length;
  const deletedCount = deletes.length;
  const totalDirtyCount = insertedCount + updatedCount + deletedCount;

  return {
    inserts,
    updates,
    deletes,
    hasChanges: totalDirtyCount > 0,
    insertedCount,
    updatedCount,
    deletedCount,
    totalDirtyCount,
  };
}

export function formatSqlLiteralForPreview(value: DesktopDbCellValue): string {
  if (value === null || value === undefined) return "NULL";
  if (typeof value === "boolean") return value ? "TRUE" : "FALSE";
  if (typeof value === "number") return Number.isFinite(value) ? String(value) : "NULL";
  return `'${String(value).replace(/'/g, "''")}'`;
}

function buildWhereClauseFromKeys(
  engine: DesktopDbEngine,
  keys: Readonly<Record<string, DesktopDbCellValue>>,
): string {
  const entries = Object.entries(keys);
  if (entries.length === 0) return "1 = 0";
  return entries
    .map(([col, val]) => {
      const qCol = quoteSqlIdentifier(col, engine);
      return val === null || val === undefined
        ? `${qCol} IS NULL`
        : `${qCol} = ${formatSqlLiteralForPreview(val)}`;
    })
    .join(" AND ");
}

/**
 * Generates dialect-escaped local SQL preview statements (`INSERT` / `UPDATE` / `DELETE`),
 * used as fallback or instant local preview alongside `/v2/tables/mutate` (`previewOnly: true`).
 */
export function buildClientPreviewSql(options: {
  engine: DesktopDbEngine;
  schema?: string | null;
  table: string;
  changeset: BuiltMutationChangeset;
}): string[] {
  const qualified = formatQualifiedTableName(options.engine, options.table, options.schema);
  const statements: string[] = [];

  for (const ins of options.changeset.inserts) {
    const entries = Object.entries(ins);
    if (entries.length === 0) {
      statements.push(
        options.engine === "mysql"
          ? `INSERT INTO ${qualified} () VALUES ();`
          : `INSERT INTO ${qualified} DEFAULT VALUES;`,
      );
    } else {
      const cols = entries.map(([c]) => quoteSqlIdentifier(c, options.engine)).join(", ");
      const vals = entries.map(([, v]) => formatSqlLiteralForPreview(v)).join(", ");
      statements.push(`INSERT INTO ${qualified} (${cols}) VALUES (${vals});`);
    }
  }

  for (const upd of options.changeset.updates) {
    const setClauses = Object.entries(upd.changes)
      .map(
        ([c, v]) => `${quoteSqlIdentifier(c, options.engine)} = ${formatSqlLiteralForPreview(v)}`,
      )
      .join(", ");
    const whereClause = buildWhereClauseFromKeys(options.engine, upd.keys ?? upd.originalRow ?? {});
    statements.push(`UPDATE ${qualified} SET ${setClauses} WHERE ${whereClause};`);
  }

  for (const del of options.changeset.deletes) {
    const whereClause = buildWhereClauseFromKeys(options.engine, del.keys ?? del.originalRow ?? {});
    statements.push(`DELETE FROM ${qualified} WHERE ${whereClause};`);
  }

  return statements;
}

export function formatRowAsInsertSql(options: {
  engine: DesktopDbEngine;
  schema?: string | null;
  table: string;
  columns: readonly RichTableColumnMeta[];
  values: Readonly<Record<string, DesktopDbCellValue>>;
}): string {
  const qualified = formatQualifiedTableName(options.engine, options.table, options.schema);
  const cols = options.columns.map((c) => quoteSqlIdentifier(c.name, options.engine)).join(", ");
  const vals = options.columns
    .map((c) => formatSqlLiteralForPreview(options.values[c.name] ?? null))
    .join(", ");
  return `INSERT INTO ${qualified} (${cols}) VALUES (${vals});`;
}

export function formatRowAsUpdateSql(options: {
  engine: DesktopDbEngine;
  schema?: string | null;
  table: string;
  columns: readonly RichTableColumnMeta[];
  values: Readonly<Record<string, DesktopDbCellValue>>;
  originalValues?: Readonly<Record<string, DesktopDbCellValue>>;
}): string {
  const qualified = formatQualifiedTableName(options.engine, options.table, options.schema);
  const pkMap = extractPrimaryKeyMap(options.columns, options.originalValues ?? options.values);
  const nonPkCols = options.columns.filter((c) => !c.isPrimaryKey);
  const targetCols = nonPkCols.length > 0 ? nonPkCols : options.columns;
  const setSql = targetCols
    .map(
      (c) =>
        `${quoteSqlIdentifier(c.name, options.engine)} = ${formatSqlLiteralForPreview(options.values[c.name] ?? null)}`,
    )
    .join(", ");
  const whereSql = buildWhereClauseFromKeys(options.engine, pkMap);
  return `UPDATE ${qualified} SET ${setSql} WHERE ${whereSql};`;
}

export function formatRowAsJson(
  columns: readonly RichTableColumnMeta[],
  values: Readonly<Record<string, DesktopDbCellValue>>,
): string {
  const obj: Record<string, DesktopDbCellValue> = {};
  for (const col of columns) {
    obj[col.name] = values[col.name] ?? null;
  }
  return JSON.stringify(obj, null, 2);
}

export function formatRowAsCsv(
  columns: readonly RichTableColumnMeta[],
  values: Readonly<Record<string, DesktopDbCellValue>>,
): string {
  const header = columns.map((c) => escapeCsvCell(c.name)).join(",");
  const row = columns.map((c) => escapeCsvCell(values[c.name] ?? null)).join(",");
  return `${header}\r\n${row}`;
}
