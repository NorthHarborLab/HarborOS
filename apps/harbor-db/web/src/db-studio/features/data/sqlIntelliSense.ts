import type * as Monaco from "monaco-editor/esm/vs/editor/editor.api";
import { quoteSqlIdentifierIfNeeded } from "../../helpers/sqlGenerator";
import type { DesktopDbEngine, RichTableColumnMeta } from "./dataTypes";

export interface SqlCatalogTableItem {
  name: string;
  schema?: string | null;
  kind: "table" | "view" | "materializedView";
  comment?: string | null;
  estimatedRows?: number | null;
  columns?: readonly RichTableColumnMeta[];
}

export interface SqlCatalogFunctionItem {
  name: string;
  schema?: string | null;
  signature?: string | null;
  returnType?: string | null;
  comment?: string | null;
}

export interface SqlCatalogSchemaContext {
  engine: DesktopDbEngine;
  activeDatabase?: string | null;
  activeSchema?: string | null;
  schemas: readonly string[];
  tables: readonly SqlCatalogTableItem[];
  columnsByTable?: Readonly<Record<string, readonly RichTableColumnMeta[]>>;
  functions?: readonly SqlCatalogFunctionItem[];
}

export interface SqlCompletionCandidate {
  label: string;
  insertText: string;
  kind: "keyword" | "schema" | "table" | "view" | "column" | "function";
  detail: string;
  documentation: string;
  sortText: string;
}

const SQL_KEYWORDS = [
  "SELECT",
  "FROM",
  "WHERE",
  "AND",
  "OR",
  "NOT",
  "IN",
  "IS NULL",
  "IS NOT NULL",
  "BETWEEN",
  "LIKE",
  "ILIKE",
  "ORDER BY",
  "GROUP BY",
  "HAVING",
  "LIMIT",
  "OFFSET",
  "JOIN",
  "LEFT JOIN",
  "INNER JOIN",
  "RIGHT JOIN",
  "ON",
  "AS",
  "DISTINCT",
  "COUNT(*)",
  "INSERT INTO",
  "VALUES",
  "UPDATE",
  "SET",
  "DELETE FROM",
  "BEGIN",
  "COMMIT",
  "ROLLBACK",
  "EXPLAIN",
  "EXPLAIN ANALYZE",
  "WITH",
  "UNION ALL",
  "CASE WHEN",
  "COALESCE",
] as const;

const RESERVED_ALIAS_STOPWORDS = new Set([
  "WHERE",
  "JOIN",
  "LEFT",
  "RIGHT",
  "INNER",
  "OUTER",
  "CROSS",
  "FULL",
  "ON",
  "GROUP",
  "ORDER",
  "HAVING",
  "LIMIT",
  "OFFSET",
  "UNION",
  "EXCEPT",
  "INTERSECT",
  "SET",
  "VALUES",
  "RETURNING",
]);

function stripIdentifierQuotes(raw: string): string {
  const trimmed = raw.trim();
  if (trimmed.startsWith('"') && trimmed.endsWith('"') && trimmed.length >= 2) {
    return trimmed.slice(1, -1).replace(/""/g, '"');
  }
  if (trimmed.startsWith("`") && trimmed.endsWith("`") && trimmed.length >= 2) {
    return trimmed.slice(1, -1).replace(/``/g, "`");
  }
  return trimmed.replace(/^[`"]+|[`"]+$/g, "");
}

/**
 * Extracts table/view alias bindings from `FROM` and `JOIN` clauses in a SQL query
 * (e.g. `FROM public."BasePermissions" bp JOIN orders AS o` -> `{ bp: "BasePermissions", o: "orders", ... }`).
 */
export function extractSqlTableAliases(
  sql: string,
): Map<string, { schema: string | null; table: string }> {
  const aliases = new Map<string, { schema: string | null; table: string }>();
  const cleanSql = sql.replace(/--[^\n]*/g, " ").replace(/\/\*[\s\S]*?\*\//g, " ");

  const ident = '(?:"(?:""|[^"])+"|`(?:``|[^`])+`|[A-Za-z_][\\w$]*)';
  const pattern = new RegExp(
    `\\b(?:FROM|JOIN|UPDATE|INTO)\\s+(?:(${ident})\\s*\\.\\s*)?(${ident})(?:\\s+(?:AS\\s+)?(${ident}))?`,
    "gi",
  );

  let match: RegExpExecArray | null;
  while ((match = pattern.exec(cleanSql)) !== null) {
    const rawSchema = match[1] ? stripIdentifierQuotes(match[1]) : null;
    const rawTable = stripIdentifierQuotes(match[2]!);
    const rawAlias = match[3] ? stripIdentifierQuotes(match[3]) : null;

    aliases.set(rawTable.toLowerCase(), { schema: rawSchema, table: rawTable });
    if (rawAlias && !RESERVED_ALIAS_STOPWORDS.has(rawAlias.toUpperCase())) {
      aliases.set(rawAlias.toLowerCase(), { schema: rawSchema, table: rawTable });
    }
  }

  return aliases;
}

function lookupColumnsForTable(
  context: SqlCatalogSchemaContext,
  tableName: string,
  schemaName?: string | null,
): readonly RichTableColumnMeta[] {
  const lowerTable = tableName.toLowerCase();
  const lowerSchema = schemaName?.toLowerCase() ?? null;

  const matchedObj = context.tables.find((item) => {
    if (item.name.toLowerCase() !== lowerTable) return false;
    if (lowerSchema && item.schema && item.schema.toLowerCase() !== lowerSchema) return false;
    return true;
  });

  if (matchedObj?.columns && matchedObj.columns.length > 0) {
    return matchedObj.columns;
  }

  if (context.columnsByTable) {
    if (schemaName) {
      const qualified = context.columnsByTable[`${schemaName}.${tableName}`];
      if (qualified) return qualified;
    }
    const direct = context.columnsByTable[tableName];
    if (direct) return direct;

    for (const [key, cols] of Object.entries(context.columnsByTable)) {
      const keyLower = key.toLowerCase();
      if (keyLower === lowerTable || keyLower.endsWith(`.${lowerTable}`)) {
        return cols;
      }
    }
  }

  return [];
}

function formatColumnDocumentation(tableName: string, col: RichTableColumnMeta): string {
  const flags: string[] = [];
  if (col.isPrimaryKey) flags.push("PK");
  if (col.isForeignKey && col.fkTargetTable) {
    flags.push(`FK -> ${col.fkTargetTable}${col.fkTargetColumn ? `.${col.fkTargetColumn}` : ""}`);
  }
  flags.push(col.nullable === false ? "NOT NULL" : "NULLABLE");
  if (col.defaultValue) flags.push(`DEFAULT ${col.defaultValue}`);

  const headerLine = `${tableName}.${col.name} (${col.dataType}) [${flags.join(" · ")}]`;
  return col.comment && col.comment.trim().length > 0
    ? `${col.comment.trim()}\n\n${headerLine}`
    : headerLine;
}

/**
 * Pure IntelliSense candidate builder used both by Monaco CompletionItemProvider and Vitest unit tests.
 * Automatically quotes mixed-case / reserved / special identifiers via `quoteSqlIdentifierIfNeeded`
 * (e.g. `ParentId` -> `"ParentId"` in PostgreSQL so `bp.` completes to `bp."ParentId"`).
 */
export function buildSqlCompletionCandidates(
  textBeforeCursor: string,
  fullSql: string,
  context: SqlCatalogSchemaContext,
): SqlCompletionCandidate[] {
  const candidates: SqlCompletionCandidate[] = [];
  const aliases = extractSqlTableAliases(fullSql);

  // Check if user just typed `<qualifier>.<partial>` (e.g. `bp.`, `bp."Par`, `public.`, `"BasePermissions".`)
  const dotMatch =
    /((?:"(?:""|[^"])+"|`(?:``|[^`])+`|[A-Za-z_][\w$]*))\s*\.\s*[`"]?([A-Za-z0-9_]*)$/.exec(
      textBeforeCursor,
    );
  if (dotMatch?.[1]) {
    const qualifier = stripIdentifierQuotes(dotMatch[1]);
    const qualifierLower = qualifier.toLowerCase();

    // 1. Qualifier matches a table alias or table name -> suggest columns of that table!
    const aliasTarget = aliases.get(qualifierLower);
    const targetTable = aliasTarget?.table ?? qualifier;
    const targetSchema = aliasTarget?.schema ?? null;
    const tableCols = lookupColumnsForTable(context, targetTable, targetSchema);

    if (tableCols.length > 0) {
      tableCols.forEach((col, idx) => {
        const commentSuffix = col.comment?.trim() ? ` — ${col.comment.trim()}` : "";
        candidates.push({
          label: col.name,
          insertText: quoteSqlIdentifierIfNeeded(col.name, context.engine),
          kind: "column",
          detail: `${col.dataType}${commentSuffix}`,
          documentation: formatColumnDocumentation(targetTable, col),
          sortText: `0_${String(idx).padStart(4, "0")}_${col.name}`,
        });
      });
    }

    // 2. Qualifier matches a schema name -> suggest tables & views inside that schema!
    const matchingSchema = context.schemas.find((s) => s.toLowerCase() === qualifierLower);
    if (matchingSchema) {
      for (const tbl of context.tables) {
        if ((tbl.schema ?? "").toLowerCase() === qualifierLower) {
          const commentSuffix = tbl.comment?.trim() ? ` — ${tbl.comment.trim()}` : "";
          candidates.push({
            label: tbl.name,
            insertText: quoteSqlIdentifierIfNeeded(tbl.name, context.engine),
            kind: tbl.kind === "table" ? "table" : "view",
            detail: `${tbl.kind}${commentSuffix}`,
            documentation:
              tbl.comment?.trim() ||
              `${matchingSchema}.${tbl.name}${tbl.estimatedRows != null ? ` (~${tbl.estimatedRows} rows)` : ""}`,
            sortText: `1_${tbl.name}`,
          });
        }
      }
    }

    if (candidates.length > 0) {
      return candidates;
    }
  }

  // Unqualified context: offer referenced table columns first, then tables/views, schemas, functions, and SQL keywords
  const seenColumns = new Set<string>();
  for (const { schema, table } of aliases.values()) {
    const cols = lookupColumnsForTable(context, table, schema);
    for (const col of cols) {
      const dedupKey = `${table.toLowerCase()}.${col.name.toLowerCase()}`;
      if (seenColumns.has(dedupKey)) continue;
      seenColumns.add(dedupKey);
      const commentSuffix = col.comment?.trim() ? ` — ${col.comment.trim()}` : "";
      candidates.push({
        label: col.name,
        insertText: quoteSqlIdentifierIfNeeded(col.name, context.engine),
        kind: "column",
        detail: `${col.dataType} (${table})${commentSuffix}`,
        documentation: formatColumnDocumentation(table, col),
        sortText: `0_${col.name}`,
      });
    }
  }

  // Also include columns from all known tables if no FROM clause was written yet
  if (seenColumns.size === 0) {
    for (const tbl of context.tables) {
      const cols = lookupColumnsForTable(context, tbl.name, tbl.schema);
      for (const col of cols) {
        const dedupKey = `${tbl.name.toLowerCase()}.${col.name.toLowerCase()}`;
        if (seenColumns.has(dedupKey)) continue;
        seenColumns.add(dedupKey);
        const commentSuffix = col.comment?.trim() ? ` — ${col.comment.trim()}` : "";
        candidates.push({
          label: col.name,
          insertText: quoteSqlIdentifierIfNeeded(col.name, context.engine),
          kind: "column",
          detail: `${col.dataType} (${tbl.name})${commentSuffix}`,
          documentation: formatColumnDocumentation(tbl.name, col),
          sortText: `2_${col.name}`,
        });
      }
    }
  }

  for (const schemaName of context.schemas) {
    candidates.push({
      label: schemaName,
      insertText: quoteSqlIdentifierIfNeeded(schemaName, context.engine),
      kind: "schema",
      detail: "Schema",
      documentation: `Schema ${schemaName}`,
      sortText: `1_schema_${schemaName}`,
    });
  }

  for (const tbl of context.tables) {
    const commentSuffix = tbl.comment?.trim() ? ` — ${tbl.comment.trim()}` : "";
    const schemaPrefix =
      tbl.schema && tbl.schema !== "main" && tbl.schema !== context.activeSchema
        ? `${quoteSqlIdentifierIfNeeded(tbl.schema, context.engine)}.`
        : "";
    candidates.push({
      label: tbl.name,
      insertText: `${schemaPrefix}${quoteSqlIdentifierIfNeeded(tbl.name, context.engine)}`,
      kind: tbl.kind === "table" ? "table" : "view",
      detail: `${tbl.schema ? `${tbl.schema} · ` : ""}${tbl.kind}${commentSuffix}`,
      documentation:
        tbl.comment?.trim() ||
        `${tbl.schema ? `${tbl.schema}.` : ""}${tbl.name}${tbl.estimatedRows != null ? ` (~${tbl.estimatedRows} rows)` : ""}`,
      sortText: `1_tbl_${tbl.name}`,
    });
  }

  for (const fn of context.functions ?? []) {
    candidates.push({
      label: fn.name,
      insertText: `${quoteSqlIdentifierIfNeeded(fn.name, context.engine)}()`,
      kind: "function",
      detail: fn.returnType ? `-> ${fn.returnType}` : "Function",
      documentation: fn.comment?.trim() || fn.signature || fn.name,
      sortText: `3_fn_${fn.name}`,
    });
  }

  for (const kw of SQL_KEYWORDS) {
    candidates.push({
      label: kw,
      insertText: kw,
      kind: "keyword",
      detail: "SQL",
      documentation: kw,
      sortText: `4_kw_${kw}`,
    });
  }

  return candidates;
}

function mapCandidateKind(
  monacoApi: typeof Monaco,
  kind: SqlCompletionCandidate["kind"],
): Monaco.languages.CompletionItemKind {
  switch (kind) {
    case "column":
      return monacoApi.languages.CompletionItemKind.Field;
    case "table":
      return monacoApi.languages.CompletionItemKind.Class;
    case "view":
      return monacoApi.languages.CompletionItemKind.Interface;
    case "schema":
      return monacoApi.languages.CompletionItemKind.Module;
    case "function":
      return monacoApi.languages.CompletionItemKind.Function;
    case "keyword":
      return monacoApi.languages.CompletionItemKind.Keyword;
  }
}

/**
 * Registers a schema-, table-, alias-, column-type-, and column-comment-aware
 * CompletionItemProvider with Monaco for the target SQL dialect and model URI.
 */
export function registerSqlIntelliSense(options: {
  monacoApi: typeof Monaco;
  language: "sql" | "pgsql" | "mysql";
  modelUri?: string;
  getContext: () => SqlCatalogSchemaContext;
}): Monaco.IDisposable {
  const { monacoApi, language, modelUri, getContext } = options;

  return monacoApi.languages.registerCompletionItemProvider(language, {
    triggerCharacters: [".", " ", '"', "`"],
    provideCompletionItems(model, position) {
      if (modelUri && model.uri.toString() !== modelUri) {
        return { suggestions: [] };
      }

      const word = model.getWordUntilPosition(position);
      const lineContent = model.getLineContent(position.lineNumber);
      const charBeforeWord = word.startColumn > 1 ? lineContent[word.startColumn - 2] : "";
      const charAfterWord =
        word.endColumn <= lineContent.length ? lineContent[word.endColumn - 1] : "";

      const baseRange: Monaco.IRange = {
        startLineNumber: position.lineNumber,
        endLineNumber: position.lineNumber,
        startColumn: word.startColumn,
        endColumn: word.endColumn,
      };

      const textBeforeCursor = model.getValueInRange({
        startLineNumber: Math.max(1, position.lineNumber - 20),
        startColumn: 1,
        endLineNumber: position.lineNumber,
        endColumn: position.column,
      });

      const candidates = buildSqlCompletionCandidates(
        textBeforeCursor,
        model.getValue(),
        getContext(),
      );

      const suggestions: Monaco.languages.CompletionItem[] = candidates.map((item) => {
        const startsWithQuote = item.insertText.startsWith('"') || item.insertText.startsWith("`");
        const quoteChar = startsWithQuote ? item.insertText[0] : "";
        const absorbLeadingQuote = Boolean(quoteChar && charBeforeWord === quoteChar);
        const absorbTrailingQuote = Boolean(
          quoteChar && absorbLeadingQuote && charAfterWord === quoteChar,
        );

        const range: Monaco.IRange =
          absorbLeadingQuote || absorbTrailingQuote
            ? {
                startLineNumber: position.lineNumber,
                endLineNumber: position.lineNumber,
                startColumn: absorbLeadingQuote ? word.startColumn - 1 : word.startColumn,
                endColumn: absorbTrailingQuote ? word.endColumn + 1 : word.endColumn,
              }
            : baseRange;

        return {
          label: item.label,
          filterText: absorbLeadingQuote ? `${quoteChar}${item.label}` : item.label,
          kind: mapCandidateKind(monacoApi, item.kind),
          detail: item.detail,
          documentation: { value: item.documentation },
          insertText: item.insertText,
          sortText: item.sortText,
          range,
        };
      });

      return { suggestions };
    },
  });
}
