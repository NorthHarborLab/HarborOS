import type {
  DesktopAppBackendRequest,
  DesktopDbCellValue,
  DesktopDbExecuteResult,
  DesktopDbResultSet,
} from "@mistyberry/desktop-sdk";
import type { MistyBerryDesktopClient } from "../../api";
import { locale } from "../../locale";
import {
  createEmptyRoutineDesignDraft,
  createEmptyTableDesignDraft,
  createEmptyUserDesignDraft,
  createEmptyViewDesignDraft,
  createSchemaDraftId,
  EXPORT_FORMAT_META,
  getEngineCapabilities,
  toRelationalEngine,
} from "./schemaHelpers";
import type {
  AutocompleteColumnItem,
  AutocompleteColumnsResult,
  CatalogDatabaseNode,
  CatalogHierarchyResult,
  CatalogObjectKind,
  CatalogObjectListResult,
  CatalogObjectSummary,
  DataExportInput,
  DataExportResult,
  DataSyncCompareInput,
  DataSyncCompareResult,
  DataSyncDeployInput,
  DataSyncDeployResult,
  DatabaseUserDesignAst,
  DatabaseUserDropInput,
  DatabaseUserSaveInput,
  DatabaseUserSaveResult,
  DatabaseUserSummary,
  ErDiagramData,
  ExportFormat,
  ImportExecuteInput,
  ImportExecuteResult,
  ImportFormat,
  ImportPreviewInput,
  ImportPreviewResult,
  NamespaceManageInput,
  NamespaceManageResult,
  PrivilegeScopeKind,
  RelationalDbEngine,
  RoutineDesignAst,
  RoutineExecuteInput,
  RoutineExecuteResult,
  RoutineKind,
  RoutineParamMode,
  RoutineSaveInput,
  RoutineSaveResult,
  SavedQuerySummary,
  SchemaTargetRef,
  ServerKillSessionInput,
  ServerSessionItem,
  SqlFileExecuteInput,
  SqlFileExecuteResult,
  StructureDiffItem,
  StructureDiffStatus,
  StructureSyncCompareInput,
  StructureSyncCompareResult,
  StructureSyncDeployInput,
  StructureSyncDeployResult,
  TableDesignAst,
  TableMaintainInput,
  TableMaintainResult,
  TableReorderColumnsInput,
  TableReorderColumnsResult,
  TableSaveInput,
  TableSaveResult,
  TriggerEventKind,
  ViewDesignAst,
  ViewSaveInput,
  ViewSaveResult,
} from "./schemaTypes";

type UnknownRecord = Record<string, unknown>;

function isRecord(val: unknown): val is UnknownRecord {
  return typeof val === "object" && val !== null && !Array.isArray(val);
}

function asString(val: unknown, fallback = ""): string {
  if (typeof val === "string") return val;
  if (typeof val === "number" || typeof val === "boolean") return String(val);
  return fallback;
}

function asNullableString(val: unknown): string | null {
  if (val === null || val === undefined) return null;
  const s = asString(val, "");
  return s.length > 0 ? s : null;
}

function asNumber(val: unknown, fallback = 0): number {
  if (typeof val === "number" && Number.isFinite(val)) return val;
  if (typeof val === "string" && val.trim()) {
    const parsed = Number(val);
    if (Number.isFinite(parsed)) return parsed;
  }
  return fallback;
}

function asNullableNumber(val: unknown): number | null {
  if (val === null || val === undefined || val === "") return null;
  if (typeof val === "number" && Number.isFinite(val)) return val;
  if (typeof val === "string" && val.trim()) {
    const parsed = Number(val);
    if (Number.isFinite(parsed)) return parsed;
  }
  return null;
}

function asBoolean(val: unknown, fallback = false): boolean {
  if (typeof val === "boolean") return val;
  if (val === 1 || val === "1" || val === "true") return true;
  if (val === 0 || val === "0" || val === "false") return false;
  return fallback;
}

function asStringArray(val: unknown): string[] {
  if (Array.isArray(val)) {
    return val.map((item) => asString(item)).filter((item) => item.length > 0);
  }
  if (typeof val === "string" && val.trim()) {
    return [val.trim()];
  }
  return [];
}

function extractSqlStatements(raw: UnknownRecord): string[] {
  for (const key of [
    "sqlStatements",
    "previewStatements",
    "statements",
    "migrationSql",
    "previewSql",
    "ddls",
  ]) {
    const candidate = raw[key];
    if (Array.isArray(candidate)) {
      return candidate.map((s) => asString(s)).filter((s) => s.trim().length > 0);
    }
    if (typeof candidate === "string" && candidate.trim()) {
      return [candidate.trim()];
    }
  }
  if (typeof raw.sql === "string" && raw.sql.trim()) {
    return [raw.sql.trim()];
  }
  return [];
}

function normalizeTableAst(
  raw: unknown,
  fallbackEngine: RelationalDbEngine = "postgres",
): TableDesignAst {
  const base = createEmptyTableDesignDraft(fallbackEngine);
  const src = isRecord(raw)
    ? isRecord(raw.table)
      ? raw.table
      : isRecord(raw.ast)
        ? raw.ast
        : raw
    : {};

  const tableName = asString(src.tableName ?? src.name ?? src.table, base.tableName);
  const columnsRaw = Array.isArray(src.columns) ? src.columns : [];
  const columns = columnsRaw.map((item, idx) => {
    const c = isRecord(item) ? item : {};
    const name = asString(c.name ?? c.columnName, `column_${idx + 1}`);
    const pkOrderRaw = asNullableNumber(c.primaryKeyOrder ?? c.pkOrder);
    const isPkBool = asBoolean(c.isPrimaryKey ?? c.primaryKey, false);
    return {
      id: asString(c.id, "") || createSchemaDraftId("col"),
      originalName: asNullableString(c.originalName) ?? name,
      name,
      dataType: asString(c.dataType ?? c.baseType ?? c.type, "varchar"),
      length:
        c.length !== null && c.length !== undefined
          ? asString(c.length)
          : c.precision !== null && c.precision !== undefined
            ? asString(c.precision)
            : "",
      scale: asNullableNumber(c.scale ?? c.decimals),
      notNull:
        c.notNull !== undefined
          ? asBoolean(c.notNull)
          : c.nullable !== undefined
            ? !asBoolean(c.nullable)
            : false,
      primaryKeyOrder:
        pkOrderRaw !== null && pkOrderRaw > 0 ? pkOrderRaw : isPkBool ? idx + 1 : null,
      defaultValue: asString(c.defaultValue ?? c.defaultExpression, ""),
      comment: asString(c.comment ?? c.description, ""),
      autoIncrement: asBoolean(c.autoIncrement ?? c.isAutoIncrement ?? c.isIdentity, false),
      identityMode: ((): "" | "ALWAYS" | "BY DEFAULT" => {
        const mode = asString(c.identityMode, "").toUpperCase();
        return mode === "ALWAYS" || mode === "BY DEFAULT" ? mode : "";
      })(),
      generatedKind: asString(c.generatedKind ?? c.virtualKind, "").toUpperCase() as
        | ""
        | "VIRTUAL"
        | "STORED",
      generatedExpression: asString(c.generatedExpression ?? c.virtualExpression, ""),
      isUnsigned: asBoolean(c.isUnsigned ?? c.unsigned, false),
      isZerofill: asBoolean(c.isZerofill ?? c.zerofill, false),
      onUpdateCurrentTimestamp: asBoolean(c.onUpdateCurrentTimestamp, false),
      charset: asString(c.charset ?? c.characterSet, ""),
      collation: asString(c.collation, ""),
      arrayDimensions: asNumber(c.arrayDimensions, 0),
    };
  });

  const indexes = (Array.isArray(src.indexes) ? src.indexes : []).map((item, idx) => {
    const x = isRecord(item) ? item : {};
    const name = asString(x.name, `idx_${tableName}_${idx + 1}`);
    const colsRaw = Array.isArray(x.columns) ? x.columns : [];
    const idxCols = colsRaw.map((colEntry) => {
      if (typeof colEntry === "string") {
        return { columnName: colEntry, sortOrder: "ASC" as const, length: null };
      }
      const ce = isRecord(colEntry) ? colEntry : {};
      return {
        columnName: asString(ce.columnName ?? ce.name),
        sortOrder: (asString(ce.sortOrder ?? ce.direction, "ASC").toUpperCase() === "DESC"
          ? "DESC"
          : "ASC") as "ASC" | "DESC",
        length: asNullableNumber(ce.length ?? ce.subPart),
        opClass: asNullableString(ce.opClass),
      };
    });
    return {
      id: asString(x.id, "") || createSchemaDraftId("idx"),
      originalName: asNullableString(x.originalName) ?? name,
      name,
      unique: asBoolean(x.unique ?? x.isUnique, false),
      method: asString(x.method ?? x.indexMethod ?? x.indexType, "BTREE"),
      columns: idxCols,
      whereClause: asString(x.whereClause ?? x.filterExpression, ""),
      comment: asString(x.comment, ""),
    };
  });

  const foreignKeys = (Array.isArray(src.foreignKeys) ? src.foreignKeys : []).map((item, idx) => {
    const fk = isRecord(item) ? item : {};
    const name = asString(fk.name ?? fk.constraintName, `fk_${tableName}_${idx + 1}`);
    return {
      id: asString(fk.id, "") || createSchemaDraftId("fk"),
      originalName: asNullableString(fk.originalName) ?? name,
      name,
      columns: asStringArray(fk.columns ?? fk.sourceColumns),
      referencedSchema: asNullableString(fk.referencedSchema ?? fk.targetSchema),
      referencedTable: asString(fk.referencedTable ?? fk.targetTable),
      referencedColumns: asStringArray(fk.referencedColumns ?? fk.targetColumns),
      onDelete: asString(fk.onDelete ?? fk.deleteRule, "NO ACTION"),
      onUpdate: asString(fk.onUpdate ?? fk.updateRule, "NO ACTION"),
      deferrable: asBoolean(fk.deferrable ?? fk.isDeferrable, false),
    };
  });

  const uniqueKeys = (Array.isArray(src.uniqueKeys) ? src.uniqueKeys : []).map((item, idx) => {
    const uk = isRecord(item) ? item : {};
    const name = asString(uk.name ?? uk.constraintName, `uk_${tableName}_${idx + 1}`);
    return {
      id: asString(uk.id, "") || createSchemaDraftId("uk"),
      originalName: asNullableString(uk.originalName) ?? name,
      name,
      columns: asStringArray(uk.columns),
      comment: asString(uk.comment, ""),
    };
  });

  const checks = (Array.isArray(src.checks) ? src.checks : []).map((item, idx) => {
    const ck = isRecord(item) ? item : {};
    const name = asString(ck.name ?? ck.constraintName, `chk_${tableName}_${idx + 1}`);
    return {
      id: asString(ck.id, "") || createSchemaDraftId("chk"),
      originalName: asNullableString(ck.originalName) ?? name,
      name,
      expression: asString(ck.expression ?? ck.checkClause ?? ck.definition),
      noInherit: asBoolean(ck.noInherit, false),
      notValid: asBoolean(ck.notValid, false),
      enforced: ck.enforced !== undefined ? asBoolean(ck.enforced, true) : true,
    };
  });

  const excludes = (Array.isArray(src.excludes) ? src.excludes : []).map((item, idx) => {
    const ex = isRecord(item) ? item : {};
    const name = asString(ex.name ?? ex.constraintName, `excl_${tableName}_${idx + 1}`);
    const elementsRaw = Array.isArray(ex.elements) ? ex.elements : [];
    const elements =
      elementsRaw.length > 0
        ? elementsRaw.map((el) => {
            const e = isRecord(el) ? el : {};
            return {
              expression: asString(e.expression ?? e.column, ""),
              operator: asString(e.operator, "="),
            };
          })
        : typeof ex.definition === "string"
          ? [{ expression: ex.definition, operator: "=" }]
          : [];
    return {
      id: asString(ex.id, "") || createSchemaDraftId("excl"),
      originalName: asNullableString(ex.originalName) ?? name,
      name,
      indexMethod: asString(ex.indexMethod ?? ex.method, "GIST"),
      elements,
      whereClause: asString(ex.whereClause ?? ex.predicate, ""),
    };
  });

  const rules = (Array.isArray(src.rules) ? src.rules : []).map((item, idx) => {
    const r = isRecord(item) ? item : {};
    const name = asString(r.name ?? r.ruleName, `rule_${tableName}_${idx + 1}`);
    const evt = asString(r.event, "INSERT").toUpperCase();
    return {
      id: asString(r.id, "") || createSchemaDraftId("rule"),
      originalName: asNullableString(r.originalName) ?? name,
      name,
      event: (["SELECT", "INSERT", "UPDATE", "DELETE"].includes(evt) ? evt : "INSERT") as
        | "SELECT"
        | "INSERT"
        | "UPDATE"
        | "DELETE",
      doInstead: asBoolean(r.doInstead ?? r.isInstead, false),
      whereClause: asString(r.whereClause ?? r.condition, ""),
      commandsSql: asString(r.commandsSql ?? r.definition ?? r.command, "NOTHING"),
    };
  });

  const triggers = (Array.isArray(src.triggers) ? src.triggers : []).map((item, idx) => {
    const tr = isRecord(item) ? item : {};
    const name = asString(tr.name ?? tr.triggerName, `trg_${tableName}_${idx + 1}`);
    const rawTiming = asString(tr.timing ?? tr.actionTiming, "BEFORE").toUpperCase();
    const timing = (rawTiming === "AFTER" || rawTiming === "INSTEAD OF" ? rawTiming : "BEFORE") as
      | "BEFORE"
      | "AFTER"
      | "INSTEAD OF";
    const evtsRaw = Array.isArray(tr.events)
      ? asStringArray(tr.events)
      : asString(tr.event ?? tr.eventManipulation, "INSERT")
          .split(/[,\s/]+/)
          .filter(Boolean);
    const events = evtsRaw
      .map((e) => e.toUpperCase())
      .filter((e): e is TriggerEventKind => ["INSERT", "UPDATE", "DELETE", "TRUNCATE"].includes(e));
    return {
      id: asString(tr.id, "") || createSchemaDraftId("trg"),
      originalName: asNullableString(tr.originalName) ?? name,
      name,
      timing,
      events: events.length > 0 ? events : (["INSERT"] as TriggerEventKind[]),
      level: (asString(tr.level ?? tr.orientation, "ROW").toUpperCase() === "STATEMENT"
        ? "STATEMENT"
        : "ROW") as "ROW" | "STATEMENT",
      whenCondition: asString(tr.whenCondition ?? tr.condition, ""),
      bodySql: asString(tr.bodySql ?? tr.statement ?? tr.definition, ""),
      enabled: tr.enabled !== undefined ? asBoolean(tr.enabled, true) : true,
    };
  });

  const partRaw = src.partitions;
  let partitions = base.partitions;
  if (Array.isArray(partRaw)) {
    partitions = {
      strategy: partRaw.length > 0 ? "RANGE" : "",
      expression: "",
      items: partRaw.map((p, idx) => {
        const pr = isRecord(p) ? p : {};
        return {
          id: asString(pr.id, "") || createSchemaDraftId("part"),
          name: asString(pr.name ?? pr.partitionName, `p_${idx + 1}`),
          boundExpression: asString(pr.boundExpression ?? pr.expression ?? pr.description, ""),
          tablespace: asNullableString(pr.tablespace),
        };
      }),
    };
  } else if (isRecord(partRaw)) {
    const rawStrat = asString(partRaw.strategy ?? partRaw.method, "").toUpperCase();
    partitions = {
      strategy: (["RANGE", "LIST", "HASH"].includes(rawStrat) ? rawStrat : "") as
        | ""
        | "RANGE"
        | "LIST"
        | "HASH",
      expression: asString(partRaw.expression ?? partRaw.key, ""),
      items: (Array.isArray(partRaw.items) ? partRaw.items : []).map((p, idx) => {
        const pr = isRecord(p) ? p : {};
        return {
          id: asString(pr.id, "") || createSchemaDraftId("part"),
          name: asString(pr.name ?? pr.partitionName, `p_${idx + 1}`),
          boundExpression: asString(pr.boundExpression ?? pr.expression ?? pr.description, ""),
          tablespace: asNullableString(pr.tablespace),
        };
      }),
    };
  }

  const optSrc = isRecord(src.options) ? src.options : {};
  const options = {
    mysqlEngine: asNullableString(optSrc.mysqlEngine ?? optSrc.engine),
    charset: asNullableString(optSrc.charset ?? optSrc.characterSet),
    collation: asNullableString(optSrc.collation),
    autoIncrementStart: asNullableNumber(optSrc.autoIncrementStart ?? optSrc.autoIncrement),
    rowFormat: asNullableString(optSrc.rowFormat),
    tablespace: asNullableString(optSrc.tablespace),
    unlogged: asBoolean(optSrc.unlogged ?? optSrc.isUnlogged, false),
    fillfactor: asNullableNumber(optSrc.fillfactor),
    withoutRowId: asBoolean(optSrc.withoutRowId, false),
    strict: asBoolean(optSrc.strict, false),
  };

  return {
    database: asNullableString(src.database),
    schema: asNullableString(src.schema),
    tableName,
    originalTableName: asNullableString(src.originalTableName) ?? tableName,
    comment: asString(src.comment ?? src.tableComment, ""),
    columns,
    indexes,
    foreignKeys,
    uniqueKeys,
    checks,
    excludes,
    rules,
    triggers,
    partitions,
    options,
    ddl: asString(src.ddl, ""),
  };
}

export function createSchemaApi(client: MistyBerryDesktopClient) {
  async function request<T>(
    path: string,
    body?: unknown,
    method: DesktopAppBackendRequest["method"] = "POST",
    query?: DesktopAppBackendRequest["query"],
  ): Promise<T> {
    const { status, bodyText } = await client.appBackend.request({
      method,
      path,
      body,
      query,
      headers: { "Accept-Language": locale.value },
    });
    if (status < 200 || status >= 300) {
      let error: { code?: string; message?: string } = {};
      try {
        error = JSON.parse(bodyText) as { code?: string; message?: string };
      } catch {
        // Preserve HTTP 428 / raw status errors when body is non-JSON.
      }
      throw Object.assign(new Error(error?.message || `HTTP ${status}`), {
        status,
        code: error?.code,
      });
    }
    if (!bodyText.trim()) {
      return {} as T;
    }
    return JSON.parse(bodyText) as T;
  }

  return {
    copyText: (text: string) => client.clipboard.writeText(text),
    pickDataFile: () =>
      client.dialogs.openFile({
        accept: [".csv", ".tsv", ".txt", ".json", ".ndjson", ".jsonl"],
      }),
    pickSqlFile: () =>
      client.dialogs.openFile({
        accept: [".sql"],
      }),

    async fetchCatalogHierarchy(
      input: SchemaTargetRef,
      fallbackEngine: RelationalDbEngine = "postgres",
    ): Promise<CatalogHierarchyResult> {
      const raw = await request<UnknownRecord>("/v2/catalog/hierarchy", input);
      const engine = toRelationalEngine(
        (asString(raw.engine, fallbackEngine) as RelationalDbEngine) || fallbackEngine,
      );
      const capSrc = isRecord(raw.capabilities) ? raw.capabilities : {};
      const defaults = getEngineCapabilities(engine);
      const capabilities = {
        databases: asBoolean(capSrc.databases, defaults.databases),
        schemas: asBoolean(capSrc.schemas, defaults.schemas),
        materializedViews: asBoolean(capSrc.materializedViews, defaults.materializedViews),
        sequences: asBoolean(capSrc.sequences, defaults.sequences),
        types: asBoolean(capSrc.types, defaults.types),
        excludes: asBoolean(capSrc.excludes, defaults.excludes),
        rules: asBoolean(capSrc.rules, defaults.rules),
        roles: asBoolean(capSrc.roles, defaults.roles),
        users: asBoolean(capSrc.users, defaults.users),
        events: asBoolean(capSrc.events, defaults.events),
        partitions: asBoolean(capSrc.partitions, defaults.partitions),
        physicalColumnReorder: asBoolean(
          capSrc.physicalColumnReorder,
          defaults.physicalColumnReorder,
        ),
        engines: asBoolean(capSrc.engines, defaults.engines),
        charsets: asBoolean(capSrc.charsets, defaults.charsets),
        pragma: asBoolean(capSrc.pragma, defaults.pragma),
        tableRebuild: asBoolean(capSrc.tableRebuild, defaults.tableRebuild),
        sessionsMonitor: asBoolean(capSrc.sessionsMonitor, defaults.sessionsMonitor),
      };

      const dbsRaw = Array.isArray(raw.databases)
        ? raw.databases
        : Array.isArray(raw.items)
          ? raw.items
          : [];
      const databases: CatalogDatabaseNode[] = dbsRaw.map((dbEntry) => {
        if (typeof dbEntry === "string") {
          return {
            name: dbEntry,
            schemas: engine === "postgres" ? [{ name: "public" }] : [],
          };
        }
        const d = isRecord(dbEntry) ? dbEntry : {};
        const schemasRaw = Array.isArray(d.schemas) ? d.schemas : [];
        const schemas = schemasRaw.map((s) => {
          if (typeof s === "string") return { name: s };
          const sr = isRecord(s) ? s : {};
          return {
            name: asString(sr.name, "public"),
            owner: asNullableString(sr.owner),
            isSystem: asBoolean(sr.isSystem, false),
            comment: asNullableString(sr.comment),
          };
        });
        return {
          name: asString(d.name, engine === "sqlite" ? "main" : "default"),
          owner: asNullableString(d.owner),
          charset: asNullableString(d.charset ?? d.characterSet),
          collation: asNullableString(d.collation),
          encoding: asNullableString(d.encoding),
          sizeBytes: asNullableNumber(d.sizeBytes),
          isCurrent: asBoolean(d.isCurrent, false),
          schemas,
        };
      });

      if (databases.length === 0 && engine === "sqlite") {
        databases.push({ name: "main", isCurrent: true, schemas: [{ name: "main" }] });
      }

      return {
        engine,
        currentDatabase: asNullableString(raw.currentDatabase) ?? databases[0]?.name ?? null,
        currentSchema:
          asNullableString(raw.currentSchema) ??
          (engine === "postgres" ? "public" : engine === "sqlite" ? "main" : null),
        capabilities,
        databases,
      };
    },

    async manageNamespace(input: NamespaceManageInput): Promise<NamespaceManageResult> {
      const raw = await request<UnknownRecord>("/v2/catalog/namespace/manage", input);
      return {
        sqlStatements: extractSqlStatements(raw),
        executed: asBoolean(raw.executed, !input.previewOnly),
        message: asNullableString(raw.message),
      };
    },

    async listCatalogObjects(input: SchemaTargetRef): Promise<CatalogObjectListResult> {
      const raw = await request<UnknownRecord>("/v2/catalog/objects", input);
      const itemsRaw = Array.isArray(raw.items)
        ? raw.items
        : Array.isArray(raw.objects)
          ? raw.objects
          : [];
      const items: CatalogObjectSummary[] = itemsRaw.map((entry) => {
        const o = isRecord(entry) ? entry : {};
        const rawKind = asString(o.kind ?? o.objectKind ?? o.type, "table");
        const lower = rawKind.toLowerCase();
        const kind: CatalogObjectKind =
          lower === "materializedview" || lower === "materialized_view" || lower === "matview"
            ? "materializedView"
            : lower === "procedure" || lower === "proc"
              ? "procedure"
              : lower === "function" || lower === "func"
                ? "function"
                : lower === "event"
                  ? "event"
                  : lower === "sequence" || lower === "seq"
                    ? "sequence"
                    : lower === "type" || lower === "enum"
                      ? "type"
                      : lower === "index"
                        ? "index"
                        : lower === "trigger"
                          ? "trigger"
                          : lower === "view"
                            ? "view"
                            : "table";
        return {
          name: asString(o.name),
          kind,
          database: asNullableString(o.database),
          schema: asNullableString(o.schema),
          comment: asNullableString(o.comment ?? o.description),
          estimatedRows: asNullableNumber(o.estimatedRows ?? o.rowCount),
          argumentSignature: asNullableString(o.argumentSignature ?? o.arguments ?? o.signature),
          returnType: asNullableString(o.returnType),
          owner: asNullableString(o.owner),
          engineName: asNullableString(o.engineName ?? o.storageEngine),
          collation: asNullableString(o.collation),
          definition: asNullableString(o.definition ?? o.ddl),
        };
      });
      return {
        database: asNullableString(raw.database) ?? input.database ?? null,
        schema: asNullableString(raw.schema) ?? input.schema ?? null,
        items,
      };
    },

    async inspectTableSubfeatures(
      input: SchemaTargetRef & { table: string },
      fallbackEngine: RelationalDbEngine = "postgres",
    ): Promise<TableDesignAst> {
      const raw = await request<UnknownRecord>("/v2/catalog/table-subfeatures", input);
      return normalizeTableAst(raw, fallbackEngine);
    },

    async fetchAutocompleteColumns(input: SchemaTargetRef): Promise<AutocompleteColumnsResult> {
      const raw = await request<UnknownRecord>("/v2/catalog/autocomplete-columns", input);
      const colsRaw = Array.isArray(raw.columns)
        ? raw.columns
        : Array.isArray(raw.items)
          ? raw.items
          : [];
      const columns: AutocompleteColumnItem[] = colsRaw
        .map((entry): AutocompleteColumnItem | null => {
          const c = isRecord(entry) ? entry : {};
          const table = asString(c.table ?? c.tableName);
          const column = asString(c.column ?? c.columnName ?? c.name);
          if (!table || !column) return null;
          return {
            table,
            column,
            dataType: asString(c.dataType ?? c.type, "text"),
            comment: asNullableString(c.comment ?? c.description),
            isPrimaryKey: asBoolean(c.isPrimaryKey ?? c.primaryKey, false),
          };
        })
        .filter((item): item is AutocompleteColumnItem => item !== null);
      return {
        database: asNullableString(raw.database) ?? input.database ?? null,
        schema: asNullableString(raw.schema) ?? input.schema ?? null,
        columns,
      };
    },

    async fetchErDiagram(input: SchemaTargetRef): Promise<ErDiagramData> {
      const raw = await request<UnknownRecord>("/v2/catalog/er-diagram", input);
      const tablesRaw = Array.isArray(raw.tables) ? raw.tables : [];
      const relationsRaw = Array.isArray(raw.relations)
        ? raw.relations
        : Array.isArray(raw.edges)
          ? raw.edges
          : Array.isArray(raw.foreignKeys)
            ? raw.foreignKeys
            : [];

      return {
        database: asNullableString(raw.database) ?? input.database ?? null,
        schema: asNullableString(raw.schema) ?? input.schema ?? null,
        tables: tablesRaw.map((tEntry) => {
          const t = isRecord(tEntry) ? tEntry : {};
          const cols = Array.isArray(t.columns) ? t.columns : [];
          return {
            schema: asNullableString(t.schema),
            name: asString(t.name ?? t.tableName),
            comment: asNullableString(t.comment),
            estimatedRows: asNullableNumber(t.estimatedRows),
            columns: cols.map((cEntry) => {
              const c = isRecord(cEntry) ? cEntry : {};
              return {
                name: asString(c.name),
                dataType: asString(c.dataType ?? c.type),
                isPrimaryKey:
                  asBoolean(c.isPrimaryKey, false) ||
                  (asNullableNumber(c.primaryKeyOrder) ?? 0) > 0,
                isForeignKey: asBoolean(c.isForeignKey, false),
                nullable:
                  c.nullable !== undefined
                    ? asBoolean(c.nullable, true)
                    : !asBoolean(c.notNull, false),
                comment: asNullableString(c.comment),
              };
            }),
          };
        }),
        relations: relationsRaw.map((rEntry, idx) => {
          const r = isRecord(rEntry) ? rEntry : {};
          return {
            id: asString(r.id, "") || `er_rel_${idx + 1}`,
            constraintName: asString(r.constraintName ?? r.name, `fk_${idx + 1}`),
            sourceSchema: asNullableString(r.sourceSchema ?? r.fromSchema ?? r.schema),
            sourceTable: asString(r.sourceTable ?? r.fromTable ?? r.table),
            sourceColumns: asStringArray(r.sourceColumns ?? r.fromColumns ?? r.sourceColumn),
            targetSchema: asNullableString(r.targetSchema ?? r.referencedSchema ?? r.toSchema),
            targetTable: asString(r.targetTable ?? r.referencedTable ?? r.toTable),
            targetColumns: asStringArray(
              r.targetColumns ?? r.referencedColumns ?? r.toColumns ?? r.targetColumn,
            ),
            onDelete: asNullableString(r.onDelete),
            onUpdate: asNullableString(r.onUpdate),
          };
        }),
      };
    },

    async listSavedQueries(query?: {
      connectionId?: string | null;
      database?: string | null;
      schema?: string | null;
    }): Promise<SavedQuerySummary[]> {
      const q: Record<string, string> = {};
      if (query?.connectionId) q.connectionId = query.connectionId;
      if (query?.database) q.database = query.database;
      if (query?.schema) q.schema = query.schema;
      const raw = await request<UnknownRecord | unknown[]>(
        "/v2/saved-queries",
        undefined,
        "GET",
        q,
      );
      const list = Array.isArray(raw)
        ? raw
        : isRecord(raw) && Array.isArray(raw.items)
          ? raw.items
          : [];
      return list.map((item, idx) => {
        const sq = isRecord(item) ? item : {};
        return {
          id: asString(sq.id, `sq_${idx}`),
          connectionId: asNullableString(sq.connectionId),
          dbName: asNullableString(sq.dbName ?? sq.database),
          schemaName: asNullableString(sq.schemaName ?? sq.schema),
          name: asString(sq.name, `Query ${idx + 1}`),
          folder: asNullableString(sq.folder),
          sqlText: asString(sq.sqlText ?? sq.sql),
          createdAt: asNullableString(sq.createdAt),
          updatedAt: asNullableString(sq.updatedAt),
        };
      });
    },

    async deleteSavedQuery(id: string): Promise<{ deleted: boolean }> {
      return request<{ deleted: boolean }>(
        `/v2/saved-queries/${encodeURIComponent(id)}`,
        undefined,
        "DELETE",
      );
    },

    async saveTableDesign(
      input: TableSaveInput,
      fallbackEngine: RelationalDbEngine = "postgres",
    ): Promise<TableSaveResult> {
      const raw = await request<UnknownRecord>("/v2/designers/table/save", input);
      return {
        sqlStatements: extractSqlStatements(raw),
        requiresSqliteRebuild: asBoolean(raw.requiresSqliteRebuild, false),
        warnings: asStringArray(raw.warnings),
        executed: asBoolean(raw.executed, !input.previewOnly),
        table: isRecord(raw.table) ? normalizeTableAst(raw.table, fallbackEngine) : null,
      };
    },

    async reorderTableColumns(input: TableReorderColumnsInput): Promise<TableReorderColumnsResult> {
      const raw = await request<UnknownRecord>("/v2/designers/table/reorder-columns", input);
      return {
        supportedPhysically: asBoolean(raw.supportedPhysically, true),
        requiresSqliteRebuild: asBoolean(raw.requiresSqliteRebuild, false),
        sqlStatements: extractSqlStatements(raw),
        executed: asBoolean(raw.executed, !input.previewOnly),
      };
    },

    async maintainTable(input: TableMaintainInput): Promise<TableMaintainResult> {
      const raw = await request<UnknownRecord>("/v2/designers/table/maintain", input);
      return {
        sqlStatements: extractSqlStatements(raw),
        executed: asBoolean(raw.executed, !input.previewOnly),
        messages: asStringArray(raw.messages ?? raw.message),
      };
    },

    async inspectViewDesign(
      input: SchemaTargetRef & { viewName: string; isMaterialized?: boolean },
      fallbackEngine: RelationalDbEngine = "postgres",
    ): Promise<ViewDesignAst> {
      const raw = await request<UnknownRecord>("/v2/designers/view/inspect", {
        ...input,
        name: input.viewName,
      });
      const src = isRecord(raw.view) ? raw.view : raw;
      const base = createEmptyViewDesignDraft(
        fallbackEngine,
        Boolean(input.isMaterialized),
        input.schema,
        input.database,
      );
      const viewName = asString(src.viewName ?? src.name, input.viewName);
      const chk = asString(src.checkOption, "NONE").toUpperCase();
      const alg = asString(src.algorithm, "UNDEFINED").toUpperCase();
      const sec = asString(src.sqlSecurity, "DEFINER").toUpperCase();
      return {
        ...base,
        database: asNullableString(src.database) ?? input.database ?? null,
        schema: asNullableString(src.schema) ?? input.schema ?? base.schema,
        viewName,
        originalViewName: asNullableString(src.originalViewName) ?? viewName,
        isMaterialized: asBoolean(src.isMaterialized, Boolean(input.isMaterialized)),
        selectSql: asString(src.selectSql ?? src.definition ?? src.query, base.selectSql),
        checkOption: (["NONE", "LOCAL", "CASCADED"].includes(chk) ? chk : "NONE") as
          | "NONE"
          | "LOCAL"
          | "CASCADED",
        algorithm: (["UNDEFINED", "MERGE", "TEMPTABLE"].includes(alg) ? alg : "UNDEFINED") as
          | "UNDEFINED"
          | "MERGE"
          | "TEMPTABLE",
        sqlSecurity: (sec === "INVOKER" ? "INVOKER" : "DEFINER") as "DEFINER" | "INVOKER",
        definer: asString(src.definer, ""),
        withData: src.withData !== undefined ? asBoolean(src.withData, true) : true,
        tablespace: asString(src.tablespace, ""),
        comment: asString(src.comment, ""),
        ddl: asString(src.ddl, ""),
      };
    },

    async saveViewDesign(input: ViewSaveInput): Promise<ViewSaveResult> {
      const raw = await request<UnknownRecord>("/v2/designers/view/save", input);
      return {
        sqlStatements: extractSqlStatements(raw),
        executed: asBoolean(raw.executed, !input.previewOnly),
        view: isRecord(raw.view) ? (raw.view as unknown as ViewDesignAst) : null,
      };
    },

    async previewSelectSql(
      input: SchemaTargetRef & { sql: string; maxRows?: number },
    ): Promise<DesktopDbExecuteResult> {
      return request<DesktopDbExecuteResult>("/v2/sql/execute", {
        ...input,
        maxRows: input.maxRows ?? 100,
        timeoutSeconds: 20,
        confirmWrite: false,
      });
    },

    async inspectRoutineDesign(
      input: SchemaTargetRef & { name: string; kind: RoutineKind },
      fallbackEngine: RelationalDbEngine = "postgres",
    ): Promise<RoutineDesignAst> {
      const raw = await request<UnknownRecord>("/v2/designers/routine/inspect", input);
      const src = isRecord(raw.routine) ? raw.routine : raw;
      const base = createEmptyRoutineDesignDraft(
        fallbackEngine,
        input.kind,
        input.schema,
        input.database,
      );
      const name = asString(src.name ?? src.routineName, input.name);
      const paramsRaw = Array.isArray(src.parameters) ? src.parameters : [];
      const parameters = paramsRaw.map((p, idx) => {
        const pr = isRecord(p) ? p : {};
        const rawMode = asString(pr.mode ?? pr.direction, "IN").toUpperCase();
        const mode: RoutineParamMode = (
          ["IN", "OUT", "INOUT", "VARIADIC"].includes(rawMode) ? rawMode : "IN"
        ) as RoutineParamMode;
        return {
          id: asString(pr.id, "") || createSchemaDraftId("prm"),
          mode,
          name: asString(pr.name, `p_${idx + 1}`),
          dataType: asString(pr.dataType ?? pr.type, "varchar"),
          defaultValue: asString(pr.defaultValue, ""),
        };
      });
      const vol = asString(src.volatility, "VOLATILE").toUpperCase();
      const access = asString(src.sqlDataAccess, "CONTAINS SQL").toUpperCase();
      const unit = asString(src.intervalUnit, "HOUR").toUpperCase();
      return {
        ...base,
        database: asNullableString(src.database) ?? input.database ?? null,
        schema: asNullableString(src.schema) ?? input.schema ?? base.schema,
        name,
        originalName: asNullableString(src.originalName) ?? name,
        kind: (asString(src.kind, input.kind).toLowerCase() as RoutineKind) || input.kind,
        parameters,
        returnType: asString(src.returnType, base.returnType),
        returnsSet: asBoolean(src.returnsSet, false),
        language: asString(src.language, base.language),
        bodySql: asString(src.bodySql ?? src.body ?? src.definition, base.bodySql),
        volatility: (["VOLATILE", "STABLE", "IMMUTABLE"].includes(vol) ? vol : "VOLATILE") as
          | "VOLATILE"
          | "STABLE"
          | "IMMUTABLE",
        securityDefiner: asBoolean(src.securityDefiner, false),
        strictNulls: asBoolean(src.strictNulls ?? src.isStrict, false),
        deterministic: asBoolean(src.deterministic ?? src.isDeterministic, false),
        sqlDataAccess: (["CONTAINS SQL", "NO SQL", "READS SQL DATA", "MODIFIES SQL DATA"].includes(
          access,
        )
          ? access
          : "CONTAINS SQL") as "CONTAINS SQL" | "NO SQL" | "READS SQL DATA" | "MODIFIES SQL DATA",
        scheduleKind: (asString(src.scheduleKind, "EVERY").toUpperCase() === "AT"
          ? "AT"
          : "EVERY") as "EVERY" | "AT",
        intervalValue: asString(src.intervalValue, "1"),
        intervalUnit: (["SECOND", "MINUTE", "HOUR", "DAY", "WEEK", "MONTH"].includes(unit)
          ? unit
          : "HOUR") as "SECOND" | "MINUTE" | "HOUR" | "DAY" | "WEEK" | "MONTH",
        executeAt: asString(src.executeAt, ""),
        startsAt: asString(src.startsAt, ""),
        endsAt: asString(src.endsAt, ""),
        onCompletionPreserve: asBoolean(src.onCompletionPreserve, true),
        eventEnabled: src.eventEnabled !== undefined ? asBoolean(src.eventEnabled, true) : true,
        comment: asString(src.comment, ""),
        ddl: asString(src.ddl, ""),
      };
    },

    async saveRoutineDesign(input: RoutineSaveInput): Promise<RoutineSaveResult> {
      const raw = await request<UnknownRecord>("/v2/designers/routine/save", input);
      return {
        sqlStatements: extractSqlStatements(raw),
        executed: asBoolean(raw.executed, !input.previewOnly),
        routine: isRecord(raw.routine) ? (raw.routine as unknown as RoutineDesignAst) : null,
      };
    },

    async executeRoutine(input: RoutineExecuteInput): Promise<RoutineExecuteResult> {
      const raw = await request<UnknownRecord>("/v2/designers/routine/execute", input);
      const outSrc = isRecord(raw.outParameters) ? raw.outParameters : {};
      const outParameters: Record<string, DesktopDbCellValue> = {};
      for (const [k, v] of Object.entries(outSrc)) {
        outParameters[k] =
          v === null || typeof v === "string" || typeof v === "number" || typeof v === "boolean"
            ? v
            : JSON.stringify(v);
      }
      return {
        executedSql: asString(raw.executedSql ?? raw.sql),
        durationMs: asNumber(raw.durationMs, 0),
        resultSets: Array.isArray(raw.resultSets) ? (raw.resultSets as DesktopDbResultSet[]) : [],
        outParameters,
        messages: asStringArray(raw.messages ?? raw.notices),
      };
    },

    async listDatabaseUsers(input: SchemaTargetRef): Promise<DatabaseUserSummary[]> {
      const raw = await request<UnknownRecord | unknown[]>("/v2/users/list", input);
      const items = Array.isArray(raw)
        ? raw
        : isRecord(raw) && Array.isArray(raw.users)
          ? raw.users
          : isRecord(raw) && Array.isArray(raw.items)
            ? raw.items
            : [];
      return items.map((entry) => {
        const u = isRecord(entry) ? entry : {};
        const username = asString(u.username ?? u.name);
        const host = asNullableString(u.host);
        return {
          username,
          host,
          displayKey: host ? `${username}@${host}` : username,
          isRole: asBoolean(u.isRole, false),
          canLogin: u.canLogin !== undefined ? asBoolean(u.canLogin, true) : true,
          isSuperuser: asBoolean(u.isSuperuser ?? u.superuser, false),
          accountLocked: asBoolean(u.accountLocked, false),
          validUntil: asNullableString(u.validUntil),
          memberOf: asStringArray(u.memberOf ?? u.roles),
        };
      });
    },

    async inspectDatabaseUser(
      input: SchemaTargetRef & { username: string; host?: string | null },
      engine: "postgres" | "mysql",
    ): Promise<DatabaseUserDesignAst> {
      const raw = await request<UnknownRecord>("/v2/users/inspect", input);
      const src = isRecord(raw.user) ? raw.user : raw;
      const base = createEmptyUserDesignDraft(engine);
      const username = asString(src.username ?? src.name, input.username);
      const host = asString(src.host, input.host ?? (engine === "mysql" ? "%" : ""));
      const grantsRaw = Array.isArray(src.grants)
        ? src.grants
        : Array.isArray(src.privileges)
          ? src.privileges
          : [];
      const grants = grantsRaw.map((g) => {
        const gr = isRecord(g) ? g : {};
        const rawScope = asString(
          gr.scope,
          engine === "mysql" ? "global" : "database",
        ).toLowerCase();
        const scope: PrivilegeScopeKind = (
          ["global", "database", "schema", "table", "routine"].includes(rawScope)
            ? rawScope
            : "database"
        ) as PrivilegeScopeKind;
        return {
          id: asString(gr.id, "") || createSchemaDraftId("grt"),
          scope,
          database: asNullableString(gr.database),
          schema: asNullableString(gr.schema),
          objectName: asNullableString(gr.objectName ?? gr.table ?? gr.object),
          privileges: asStringArray(gr.privileges),
          withGrantOption: asBoolean(gr.withGrantOption ?? gr.grantable, false),
        };
      });
      const sslRaw = asString(src.sslType, "NONE").toUpperCase();
      return {
        ...base,
        engine,
        username,
        originalUsername: asNullableString(src.originalUsername) ?? username,
        host,
        originalHost: asNullableString(src.originalHost) ?? (host || null),
        password: "",
        isRole: asBoolean(src.isRole, false),
        canLogin: src.canLogin !== undefined ? asBoolean(src.canLogin, true) : true,
        isSuperuser: asBoolean(src.isSuperuser ?? src.superuser, false),
        createDb: asBoolean(src.createDb, false),
        createRole: asBoolean(src.createRole, false),
        inherit: src.inherit !== undefined ? asBoolean(src.inherit, true) : true,
        replication: asBoolean(src.replication, false),
        bypassRls: asBoolean(src.bypassRls, false),
        connectionLimit: asNumber(src.connectionLimit, -1),
        validUntil: asString(src.validUntil, ""),
        accountLocked: asBoolean(src.accountLocked, false),
        maxQueriesPerHour: asNumber(src.maxQueriesPerHour, 0),
        maxUpdatesPerHour: asNumber(src.maxUpdatesPerHour, 0),
        maxConnectionsPerHour: asNumber(src.maxConnectionsPerHour, 0),
        maxUserConnections: asNumber(src.maxUserConnections, 0),
        sslType: (["NONE", "ANY", "X509", "SPECIFIED"].includes(sslRaw) ? sslRaw : "NONE") as
          | "NONE"
          | "ANY"
          | "X509"
          | "SPECIFIED",
        memberOfRoles: asStringArray(src.memberOfRoles ?? src.memberOf ?? src.roles),
        grants,
        comment: asString(src.comment, ""),
        ddl: asString(src.ddl, ""),
      };
    },

    async saveDatabaseUser(input: DatabaseUserSaveInput): Promise<DatabaseUserSaveResult> {
      const raw = await request<UnknownRecord>("/v2/users/save", input);
      return {
        sqlStatements: extractSqlStatements(raw),
        executed: asBoolean(raw.executed, !input.previewOnly),
      };
    },

    async dropDatabaseUser(input: DatabaseUserDropInput): Promise<DatabaseUserSaveResult> {
      const raw = await request<UnknownRecord>("/v2/users/drop", input);
      return {
        sqlStatements: extractSqlStatements(raw),
        executed: asBoolean(raw.executed, !input.previewOnly),
      };
    },

    async listServerSessions(input: SchemaTargetRef): Promise<ServerSessionItem[]> {
      const raw = await request<UnknownRecord | unknown[]>("/v2/monitor/sessions", input);
      const items = Array.isArray(raw)
        ? raw
        : isRecord(raw) && Array.isArray(raw.sessions)
          ? raw.sessions
          : isRecord(raw) && Array.isArray(raw.items)
            ? raw.items
            : [];
      return items.map((entry) => {
        const s = isRecord(entry) ? entry : {};
        return {
          pid: asString(s.pid ?? s.id ?? s.sessionId),
          user: asString(s.user ?? s.username),
          host: asString(s.host ?? s.clientAddr),
          database: asString(s.database ?? s.db),
          state: asString(s.state ?? s.status, "idle"),
          command: asString(s.command),
          durationSeconds: asNumber(s.durationSeconds ?? s.time ?? s.elapsedSeconds, 0),
          waitEvent: asString(s.waitEvent ?? s.waitEventType),
          blockingPid: asString(s.blockingPid ?? s.blockedBy),
          query: asString(s.query ?? s.info ?? s.sql),
          applicationName: asString(s.applicationName),
        };
      });
    },

    async killServerSession(
      input: ServerKillSessionInput,
    ): Promise<{ killed: boolean; message?: string }> {
      const raw = await request<UnknownRecord>("/v2/monitor/kill", input);
      return {
        killed: asBoolean(raw.killed ?? raw.terminated ?? raw.cancelled, true),
        message: asString(raw.message, ""),
      };
    },

    async compareStructureSync(
      input: StructureSyncCompareInput,
    ): Promise<StructureSyncCompareResult> {
      const raw = await request<UnknownRecord>("/v2/structure-sync/compare", input);
      const itemsRaw = Array.isArray(raw.items)
        ? raw.items
        : Array.isArray(raw.differences)
          ? raw.differences
          : [];
      const items: StructureDiffItem[] = itemsRaw.map((entry, idx) => {
        const d = isRecord(entry) ? entry : {};
        const rawStatus = asString(d.status ?? d.action ?? d.diffKind, "identical").toLowerCase();
        const status: StructureDiffStatus =
          rawStatus === "create" || rawStatus === "add" || rawStatus === "new"
            ? "create"
            : rawStatus === "alter" || rawStatus === "modify" || rawStatus === "update"
              ? "alter"
              : rawStatus === "drop" || rawStatus === "delete" || rawStatus === "remove"
                ? "drop"
                : "identical";
        return {
          id: asString(d.id, "") || `diff_${idx + 1}`,
          objectKind: asString(d.objectKind ?? d.kind, "table"),
          schema: asString(d.schema),
          objectName: asString(d.objectName ?? d.name),
          status,
          sourceDdl: asString(d.sourceDdl ?? d.leftDdl),
          targetDdl: asString(d.targetDdl ?? d.rightDdl),
          migrationSql: Array.isArray(d.migrationSql)
            ? asStringArray(d.migrationSql)
            : extractSqlStatements(d),
          dependencyOrder: asNumber(d.dependencyOrder ?? d.order, idx),
          summary: asString(d.summary ?? d.description),
        };
      });
      const fullMigrationSql = Array.isArray(raw.fullMigrationSql)
        ? asStringArray(raw.fullMigrationSql)
        : extractSqlStatements(raw);
      return {
        items,
        fullMigrationSql,
        summary: {
          createCount: items.filter((i) => i.status === "create").length,
          alterCount: items.filter((i) => i.status === "alter").length,
          dropCount: items.filter((i) => i.status === "drop").length,
          identicalCount: items.filter((i) => i.status === "identical").length,
        },
      };
    },

    async deployStructureSync(input: StructureSyncDeployInput): Promise<StructureSyncDeployResult> {
      const raw = await request<UnknownRecord>("/v2/structure-sync/deploy", input);
      const sqlStatements = extractSqlStatements(raw);
      return {
        sqlStatements: sqlStatements.length > 0 ? sqlStatements : input.sqlStatements,
        executed: asBoolean(raw.executed, !input.previewOnly),
        executedCount: asNumber(raw.executedCount, input.sqlStatements.length),
        messages: asStringArray(raw.messages),
      };
    },

    async compareDataSync(input: DataSyncCompareInput): Promise<DataSyncCompareResult> {
      const payload = {
        source: input.source,
        target: input.target,
        sourceConnectionId: input.source.connectionId ?? undefined,
        sourceSqliteFilePath: input.source.sqliteFilePath ?? undefined,
        sourceDatabase: input.source.database ?? undefined,
        sourceSchema: input.source.schema ?? undefined,
        targetConnectionId: input.target.connectionId ?? undefined,
        targetSqliteFilePath: input.target.sqliteFilePath ?? undefined,
        targetDatabase: input.target.database ?? undefined,
        targetSchema: input.target.schema ?? undefined,
        tables: input.tables,
        maxSamplesPerTable: input.maxSampleDiffs ?? 25,
      };
      const raw = await request<UnknownRecord>("/v2/data-sync/compare", payload);
      const tablesRaw = Array.isArray(raw.tables)
        ? raw.tables
        : Array.isArray(raw.items)
          ? raw.items
          : [];
      return {
        tables: tablesRaw.map((entry) => {
          const t = isRecord(entry) ? entry : {};
          const pks = asStringArray(t.primaryKeys ?? t.pkColumns);
          const skippedReason = asNullableString(t.skippedReason ?? t.warning);
          const diffsRaw = Array.isArray(t.sampleDiffs)
            ? t.sampleDiffs
            : Array.isArray(t.samples)
              ? t.samples
              : [];
          return {
            tableName: asString(t.tableName ?? t.sourceTable ?? t.targetTable ?? t.table ?? t.name),
            sourceSchema: asNullableString(t.sourceSchema ?? input.source.schema),
            targetSchema: asNullableString(t.targetSchema ?? input.target.schema),
            primaryKeys: pks,
            sameCount: asNumber(t.sameCount ?? t.identicalCount, 0),
            insertCount: asNumber(t.insertCount, 0),
            updateCount: asNumber(t.updateCount, 0),
            deleteCount: asNumber(t.deleteCount, 0),
            hasPrimaryKey:
              t.hasPrimaryKey !== undefined
                ? asBoolean(t.hasPrimaryKey)
                : pks.length > 0 && !skippedReason,
            warning: skippedReason,
            sampleDiffs: diffsRaw.map((sample) => {
              const s = isRecord(sample) ? sample : {};
              const opRaw = asString(
                s.diffKind ?? s.op ?? s.operation ?? s.kind,
                "update",
              ).toLowerCase();
              const op = (opRaw === "insert" || opRaw === "delete" ? opRaw : "update") as
                | "insert"
                | "update"
                | "delete";
              const changedSet = new Set(asStringArray(s.changedColumns));
              const cellsRaw = Array.isArray(s.cells) ? s.cells : [];
              const cells =
                cellsRaw.length > 0
                  ? cellsRaw.map((cell) => {
                      const c = isRecord(cell) ? cell : {};
                      const sv = (c.sourceValue ?? null) as DesktopDbCellValue;
                      const tv = (c.targetValue ?? null) as DesktopDbCellValue;
                      return {
                        column: asString(c.column ?? c.name),
                        sourceValue: sv,
                        targetValue: tv,
                        changed: c.changed !== undefined ? asBoolean(c.changed) : sv !== tv,
                      };
                    })
                  : isRecord(s.sourceRow) || isRecord(s.targetRow)
                    ? Array.from(
                        new Set([
                          ...Object.keys(isRecord(s.sourceRow) ? s.sourceRow : {}),
                          ...Object.keys(isRecord(s.targetRow) ? s.targetRow : {}),
                        ]),
                      ).map((col) => {
                        const rawSv = isRecord(s.sourceRow) ? s.sourceRow[col] : null;
                        const rawTv = isRecord(s.targetRow) ? s.targetRow[col] : null;
                        const sv: DesktopDbCellValue =
                          rawSv === null ||
                          rawSv === undefined ||
                          typeof rawSv === "string" ||
                          typeof rawSv === "number" ||
                          typeof rawSv === "boolean"
                            ? (rawSv ?? null)
                            : JSON.stringify(rawSv);
                        const tv: DesktopDbCellValue =
                          rawTv === null ||
                          rawTv === undefined ||
                          typeof rawTv === "string" ||
                          typeof rawTv === "number" ||
                          typeof rawTv === "boolean"
                            ? (rawTv ?? null)
                            : JSON.stringify(rawTv);
                        return {
                          column: col,
                          sourceValue: sv,
                          targetValue: tv,
                          changed: changedSet.size > 0 ? changedSet.has(col) : sv !== tv,
                        };
                      })
                    : [];
              const keyVal = s.primaryKeyText ?? s.key ?? s.pk;
              return {
                op,
                primaryKeyText:
                  typeof keyVal === "string"
                    ? keyVal
                    : keyVal !== null && keyVal !== undefined
                      ? JSON.stringify(keyVal)
                      : "",
                cells,
              };
            }),
          };
        }),
      };
    },

    async deployDataSync(input: DataSyncDeployInput): Promise<DataSyncDeployResult> {
      const activeSelections = input.selections.filter(
        (s) => s.applyInserts || s.applyUpdates || s.applyDeletes,
      );
      const groups = new Map<
        string,
        {
          applyInserts: boolean;
          applyUpdates: boolean;
          applyDeletes: boolean;
          tables: string[];
          selections: typeof activeSelections;
        }
      >();
      for (const sel of activeSelections) {
        const key = `${sel.applyInserts ? 1 : 0}:${sel.applyUpdates ? 1 : 0}:${sel.applyDeletes ? 1 : 0}`;
        const g = groups.get(key) ?? {
          applyInserts: sel.applyInserts,
          applyUpdates: sel.applyUpdates,
          applyDeletes: sel.applyDeletes,
          tables: [],
          selections: [],
        };
        g.tables.push(sel.tableName);
        g.selections.push(sel);
        groups.set(key, g);
      }

      if (groups.size === 0) {
        return {
          previewOnly: Boolean(input.previewOnly),
          sqlStatements: [],
          insertedRows: 0,
          updatedRows: 0,
          deletedRows: 0,
          messages: [],
        };
      }

      const allStatements: string[] = [];
      let insertedRows = 0;
      let updatedRows = 0;
      let deletedRows = 0;
      const allMessages: string[] = [];

      for (const group of groups.values()) {
        const singleTable = group.tables.length === 1 ? group.tables[0] : undefined;
        const raw = await request<UnknownRecord>("/v2/data-sync/deploy", {
          source: input.source,
          target: input.target,
          sourceConnectionId: input.source.connectionId ?? undefined,
          sourceSqliteFilePath: input.source.sqliteFilePath ?? undefined,
          sourceDatabase: input.source.database ?? undefined,
          sourceSchema: input.source.schema ?? undefined,
          sourceTable: singleTable,
          targetConnectionId: input.target.connectionId ?? undefined,
          targetSqliteFilePath: input.target.sqliteFilePath ?? undefined,
          targetDatabase: input.target.database ?? undefined,
          targetSchema: input.target.schema ?? undefined,
          targetTable: singleTable,
          tables: group.tables,
          selections: group.selections,
          applyInserts: group.applyInserts,
          applyUpdates: group.applyUpdates,
          applyDeletes: group.applyDeletes,
          previewOnly: input.previewOnly,
          confirmWrite: input.confirmWrite,
        });
        allStatements.push(...extractSqlStatements(raw));
        insertedRows += asNumber(raw.insertedRows ?? raw.insertedCount, 0);
        updatedRows += asNumber(raw.updatedRows ?? raw.updatedCount, 0);
        deletedRows += asNumber(raw.deletedRows ?? raw.deletedCount, 0);
        allMessages.push(...asStringArray(raw.messages));
      }

      return {
        previewOnly: Boolean(input.previewOnly),
        sqlStatements: allStatements,
        insertedRows,
        updatedRows,
        deletedRows,
        messages: allMessages,
      };
    },

    async exportData(input: DataExportInput): Promise<DataExportResult> {
      const raw = await request<UnknownRecord>("/v2/io/export", {
        ...input,
        customSql: input.sql ?? undefined,
      });
      const format = (asString(raw.format, input.format) as ExportFormat) || input.format;
      const meta = EXPORT_FORMAT_META[format] ?? EXPORT_FORMAT_META.csv;
      const base64Text = asString(raw.base64Content ?? raw.contentBase64, "");
      const isBase64 =
        raw.isBase64 !== undefined ? asBoolean(raw.isBase64) : base64Text.length > 0 || meta.binary;
      const content = base64Text || asString(raw.content ?? raw.textContent ?? raw.data, "");
      return {
        fileName: asString(raw.fileName, input.table || "mistyberry_export"),
        mimeType: asString(raw.mimeType, meta.mimeType),
        format,
        rowCount: asNumber(raw.rowCount ?? raw.exportedRows, 0),
        isBase64,
        content,
        byteLength: asNumber(raw.byteLength, content.length),
      };
    },

    async previewImport(input: ImportPreviewInput): Promise<ImportPreviewResult> {
      const raw = await request<UnknownRecord>("/v2/io/import/preview", input);
      const colsRaw = Array.isArray(raw.columns) ? raw.columns : [];
      const rowsRaw = Array.isArray(raw.sampleRows)
        ? raw.sampleRows
        : Array.isArray(raw.rows)
          ? raw.rows
          : [];
      const columns = colsRaw.map((cEntry, idx) => {
        const c = isRecord(cEntry) ? cEntry : {};
        const sourceField = asString(c.sourceColumn ?? c.sourceField ?? c.name, `col_${idx + 1}`);
        return {
          sourceField,
          suggestedName: asString(
            c.suggestedTargetColumn ?? c.suggestedName ?? c.targetName,
            sourceField,
          ),
          inferredType: asString(c.inferredType ?? c.dataType, "varchar(255)"),
          nullable: c.nullable !== undefined ? asBoolean(c.nullable, true) : true,
          sampleValue: asNullableString(c.sampleValue),
        };
      });
      return {
        format:
          (asString(raw.detectedFormat ?? raw.format, input.format) as ImportFormat) ||
          input.format,
        totalPreviewRows: asNumber(raw.totalPreviewRows ?? raw.totalRows, rowsRaw.length),
        columns,
        sampleRows: rowsRaw.map((rowEntry) => {
          if (Array.isArray(rowEntry)) {
            const rec: Record<string, DesktopDbCellValue> = {};
            columns.forEach((col, colIdx) => {
              const cell = rowEntry[colIdx];
              rec[col.sourceField] =
                cell === null ||
                cell === undefined ||
                typeof cell === "string" ||
                typeof cell === "number" ||
                typeof cell === "boolean"
                  ? (cell ?? null)
                  : JSON.stringify(cell);
            });
            return rec;
          }
          if (isRecord(rowEntry)) {
            const rec: Record<string, DesktopDbCellValue> = {};
            for (const [k, v] of Object.entries(rowEntry)) {
              rec[k] =
                v === null ||
                typeof v === "string" ||
                typeof v === "number" ||
                typeof v === "boolean"
                  ? v
                  : JSON.stringify(v);
            }
            return rec;
          }
          return {};
        }),
      };
    },

    async executeImport(input: ImportExecuteInput): Promise<ImportExecuteResult> {
      const raw = await request<UnknownRecord>("/v2/io/import/execute", {
        ...input,
        autoCreateTable: input.createTableIfMissing,
        mappings: input.mappings.map((m) => ({
          enabled: m.enabled,
          ignore: !m.enabled,
          sourceField: m.sourceField,
          sourceColumn: m.sourceField,
          targetColumn: m.targetColumn,
          targetType: m.targetType,
          isPrimaryKey: m.isPrimaryKey,
          isKey: m.isPrimaryKey,
          defaultValue: m.defaultValue ?? undefined,
        })),
      });
      const processedRows = asNumber(raw.totalRows ?? raw.processedRows, 0);
      const succeededRows = asNumber(raw.succeededRows, 0);
      const insertedRows =
        raw.insertedRows !== undefined
          ? asNumber(raw.insertedRows, 0)
          : input.mode === "update"
            ? 0
            : succeededRows;
      const updatedRows =
        raw.updatedRows !== undefined
          ? asNumber(raw.updatedRows, 0)
          : input.mode === "update"
            ? succeededRows
            : 0;
      return {
        totalRows: processedRows,
        insertedRows,
        updatedRows,
        skippedRows: asNumber(raw.skippedRows, 0),
        failedRows: asNumber(raw.failedRows, 0),
        durationMs: asNumber(raw.durationMs, 0),
        errors: asStringArray(raw.errors),
        createdTableSql:
          asNullableString(raw.createdTableSql) ??
          (asBoolean(raw.tableCreated, false) ? `CREATE TABLE ${input.targetTable} (...)` : null),
      };
    },

    async executeSqlFile(input: SqlFileExecuteInput): Promise<SqlFileExecuteResult> {
      const raw = await request<UnknownRecord>("/v2/io/sql-file/execute", input);
      return {
        totalStatements: asNumber(raw.totalStatements, 0),
        succeededStatements: asNumber(raw.succeededStatements, 0),
        failedStatements: asNumber(raw.failedStatements, 0),
        totalAffectedRows: asNumber(raw.totalAffectedRows, 0),
        durationMs: asNumber(raw.durationMs, 0),
        errors: asStringArray(raw.errors),
        messages: asStringArray(raw.messages),
      };
    },
  };
}

export type SchemaApi = ReturnType<typeof createSchemaApi>;
