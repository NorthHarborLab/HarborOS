<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import {
  Activity,
  BookmarkPlus,
  ChevronDown,
  ChevronRight,
  Clock,
  Code2,
  Copy,
  Database,
  Download,
  Eye,
  FileCode2,
  FileSpreadsheet,
  Folder,
  FolderOpen,
  GitCompareArrows,
  HardDrive,
  Hash,
  KeyRound,
  Layers,
  Loader2,
  MoreHorizontal,
  Network,
  PanelLeftClose,
  Pencil,
  Play,
  Plus,
  RefreshCw,
  Search,
  ShieldAlert,
  Sparkles,
  Table2,
  Trash2,
  Upload,
  Users,
  Wrench,
  X,
  Zap,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, reactive, ref } from "vue";
import { ENGINE_META } from "../../definitions/constants";
import type {
  ActiveDbTarget,
  AdhocSqliteEntry,
  DesktopDbConnectionTestResult,
  DesktopDbObjectItem,
  TargetObjectTreeState,
} from "../../definitions/types";
import { formatByteSize } from "../../helpers/intentAndPaths";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { t } from "../../locale";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import type { SchemaApi } from "./schemaApi";
import {
  envColorMeta,
  getEngineCategoryKeys,
  getTableSubfeatureKinds,
  groupConnectionsByFolder,
  MYSQL_CHARSETS,
  MYSQL_COLLATIONS_BY_CHARSET,
  normalizeEnvColor,
  toRelationalEngine,
  type NavicatCategoryKey,
} from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  CatalogHierarchyResult,
  CatalogHydratedEvent,
  CatalogObjectSummary,
  DatabaseUserSummary,
  NamespaceManageAction,
  NavicatTreeActionEvent,
  RelationalDbEngine,
  RunConfirmedWriteFn,
  SavedQuerySummary,
  SchemaConnectionProfile,
  SchemaTargetRef,
  TableDesignAst,
  TableMaintainAction,
  TableSubfeatureKind,
} from "./schemaTypes";
import { useSchemaWriteConfirm } from "./useSchemaWriteConfirm";

const props = withDefaults(
  defineProps<{
    connections: SchemaConnectionProfile[];
    adhocFiles: AdhocSqliteEntry[];
    activeTargetKey: string | null;
    schemaApi: SchemaApi;
    objectTrees?: Record<string, TargetObjectTreeState>;
    testResults?: Record<string, DesktopDbConnectionTestResult>;
    testingIds?: Record<string, boolean>;
    canManage?: boolean;
    canQuery?: boolean;
    canWrite?: boolean;
    runConfirmedWrite?: RunConfirmedWriteFn;
  }>(),
  {
    objectTrees: () => ({}),
    testResults: () => ({}),
    testingIds: () => ({}),
    canManage: true,
    canQuery: true,
    canWrite: true,
    runConfirmedWrite: undefined,
  },
);

const emit = defineEmits<{
  "collapse-panel": [];
  "select-connection": [conn: SchemaConnectionProfile];
  "test-connection": [conn: SchemaConnectionProfile];
  "edit-connection": [conn: SchemaConnectionProfile];
  "delete-connection": [conn: SchemaConnectionProfile];
  "select-adhoc": [entry: AdhocSqliteEntry];
  "save-adhoc": [entry: AdhocSqliteEntry];
  "remove-adhoc": [key: string];
  "reload-objects": [target: ActiveDbTarget];
  "catalog-hydrated": [event: CatalogHydratedEvent];
  "browse-table": [
    payload: { target: ActiveDbTarget; item: DesktopDbObjectItem; database?: string | null },
  ];
  "describe-table": [
    payload: { target: ActiveDbTarget; item: DesktopDbObjectItem; database?: string | null },
  ];
  "generate-select": [
    payload: { target: ActiveDbTarget; item: DesktopDbObjectItem; database?: string | null },
  ];
  "schema-action": [event: NavicatTreeActionEvent];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const { promptState, approvePrompt, cancelPrompt, runConfirmed } = useSchemaWriteConfirm(
  () => props.runConfirmedWrite,
);

const filterText = ref("");
const expandedGroups = reactive<Record<string, boolean>>({});
const expandedTargets = reactive<Record<string, boolean>>({});
const expandedNodes = reactive<Record<string, boolean>>({});

interface HierarchyState {
  loading: boolean;
  loaded: boolean;
  failed: boolean;
  errorMessage: string | null;
  data: CatalogHierarchyResult | null;
}

interface NamespaceObjectsState {
  loading: boolean;
  loaded: boolean;
  failed: boolean;
  errorMessage: string | null;
  items: CatalogObjectSummary[];
  savedQueries: SavedQuerySummary[];
  users: DatabaseUserSummary[];
  usersLoading?: boolean;
  usersLoaded?: boolean;
  usersFailed?: boolean;
  usersError?: string | null;
}

interface TableSubfeatureState {
  loading: boolean;
  loaded: boolean;
  failed: boolean;
  errorMessage: string | null;
  ast: TableDesignAst | null;
}

const hierarchies = reactive<Record<string, HierarchyState>>({});
const namespaceObjects = reactive<Record<string, NamespaceObjectsState>>({});
const tableSubfeatures = reactive<Record<string, TableSubfeatureState>>({});
const loadingCategoryKeys = reactive<Record<string, boolean>>({});

const normalizedFilter = computed(() => filterText.value.trim().toLowerCase());

function toConnectionTarget(conn: SchemaConnectionProfile): ActiveDbTarget {
  return {
    kind: "connection",
    key: `conn:${conn.id}`,
    connectionId: conn.id,
    name: conn.name,
    engine: conn.engine,
    readOnly: conn.readOnly,
    connection: conn,
  };
}

function toAdhocTarget(entry: AdhocSqliteEntry): ActiveDbTarget {
  return {
    kind: "adhoc-sqlite",
    key: entry.key,
    filePath: entry.filePath,
    fileName: entry.fileName,
    sizeBytes: entry.sizeBytes,
    writableByProcess: entry.writableByProcess,
    existingConnectionId: entry.existingConnectionId,
    engine: "sqlite",
    readOnly: true,
  };
}

function toTargetRef(
  target: ActiveDbTarget,
  database?: string | null,
  schema?: string | null,
): SchemaTargetRef {
  if (target.kind === "connection") {
    return {
      connectionId: target.connectionId,
      database: database ?? null,
      schema: schema ?? null,
    };
  }
  return {
    sqliteFilePath: target.filePath,
    database: database ?? "main",
    schema: schema ?? "main",
  };
}

function targetDisplayLabel(target: ActiveDbTarget): string {
  return target.kind === "connection" ? target.name : target.fileName;
}

function isGroupExpanded(groupKey: string): boolean {
  return expandedGroups[groupKey] ?? true;
}

function toggleGroup(groupKey: string): void {
  expandedGroups[groupKey] = !isGroupExpanded(groupKey);
}

function isTargetExpanded(targetKey: string): boolean {
  if (expandedTargets[targetKey] !== undefined) {
    return Boolean(expandedTargets[targetKey]);
  }
  return props.activeTargetKey === targetKey;
}

function isNodeExpanded(nodeKey: string, defaultOpen = false): boolean {
  if (expandedNodes[nodeKey] !== undefined) {
    return Boolean(expandedNodes[nodeKey]);
  }
  return defaultOpen;
}

function namespaceKey(targetKey: string, dbName: string, schemaName: string): string {
  return `${targetKey}::ns::${dbName}::${schemaName}`;
}

function tableSubKey(
  targetKey: string,
  dbName: string,
  schemaName: string,
  tableName: string,
): string {
  return `${targetKey}::tbl::${dbName}::${schemaName}::${tableName}`;
}

async function ensureHierarchyLoaded(target: ActiveDbTarget, force = false): Promise<void> {
  if (!ENGINE_META[target.engine].isRelational) return;
  const existing = hierarchies[target.key];
  if (existing?.loading) return;
  if (existing?.loaded && !force) return;

  hierarchies[target.key] = {
    loading: true,
    loaded: existing?.loaded ?? false,
    failed: false,
    errorMessage: null,
    data: existing?.data ?? null,
  };

  const relEngine = toRelationalEngine(target.engine);
  try {
    const res = await props.schemaApi.fetchCatalogHierarchy(toTargetRef(target), relEngine);
    hierarchies[target.key] = {
      loading: false,
      loaded: true,
      failed: false,
      errorMessage: null,
      data: res,
    };

    const defaultDb =
      res.databases.find((d) => d.isCurrent || d.name === res.currentDatabase) ?? res.databases[0];
    const dbNames = res.databases.map((d) => d.name);
    const defaultSchemas =
      relEngine === "postgres"
        ? (defaultDb?.schemas.map((s) => s.name) ?? ["public"])
        : relEngine === "sqlite"
          ? ["main"]
          : dbNames;
    const activeDbName = defaultDb?.name ?? res.currentDatabase ?? null;
    const activeSchemaName =
      relEngine === "postgres"
        ? (defaultDb?.schemas.find((s) => s.name === (res.currentSchema || "public"))?.name ??
          defaultDb?.schemas[0]?.name ??
          "public")
        : relEngine === "sqlite"
          ? "main"
          : activeDbName;

    emit("catalog-hydrated", {
      targetKey: target.key,
      engine: relEngine,
      activeDatabase: activeDbName,
      activeSchema: activeSchemaName,
      databases: dbNames,
      schemas: defaultSchemas,
    });

    // Auto-expand current/first database & public/main schema
    if (defaultDb) {
      const dbNodeKey = `${target.key}::db::${defaultDb.name}`;
      expandedNodes[dbNodeKey] = true;
      if (relEngine === "postgres") {
        const defaultSchema =
          defaultDb.schemas.find((s) => s.name === (res.currentSchema || "public")) ??
          defaultDb.schemas[0];
        if (defaultSchema) {
          const schKey = `${dbNodeKey}::sch::${defaultSchema.name}`;
          expandedNodes[schKey] = true;
          void ensureNamespaceObjectsLoaded(target, defaultDb.name, defaultSchema.name, force);
        }
      } else {
        const schName = relEngine === "sqlite" ? "main" : defaultDb.name;
        void ensureNamespaceObjectsLoaded(target, defaultDb.name, schName, force);
      }
    }
  } catch (error) {
    const errMsg = extractErrorMessage(error, st("加载层级目录失败"));
    hierarchies[target.key] = {
      loading: false,
      loaded: false,
      failed: true,
      errorMessage: errMsg,
      data: null,
    };
    emit("notify", errMsg, "error");
  }
}

async function ensureNamespaceObjectsLoaded(
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  force = false,
): Promise<void> {
  const nsKey = namespaceKey(target.key, dbName, schemaName);
  const existing = namespaceObjects[nsKey];
  if (existing?.loading) return;
  if (existing?.loaded && !force) return;

  namespaceObjects[nsKey] = {
    loading: true,
    loaded: existing?.loaded ?? false,
    failed: false,
    errorMessage: null,
    items: existing?.items ?? [],
    savedQueries: existing?.savedQueries ?? [],
    users: existing?.users ?? [],
    usersLoading: existing?.usersLoading ?? false,
    usersLoaded: existing?.usersLoaded ?? false,
    usersFailed: existing?.usersFailed ?? false,
    usersError: existing?.usersError ?? null,
  };

  const relEngine = toRelationalEngine(target.engine);
  const effectiveSchema =
    relEngine === "postgres" ? schemaName : relEngine === "sqlite" ? "main" : dbName;
  const refTarget = toTargetRef(target, dbName, effectiveSchema);

  try {
    const [objRes, sqOutcome] = await Promise.all([
      props.schemaApi.listCatalogObjects(refTarget),
      props.schemaApi
        .listSavedQueries({
          connectionId: target.kind === "connection" ? target.connectionId : null,
          database: dbName,
          schema: relEngine === "postgres" ? schemaName : null,
        })
        .then((items) => ({ ok: true as const, items }))
        .catch((err: unknown) => ({ ok: false as const, err })),
    ]);

    namespaceObjects[nsKey] = {
      loading: false,
      loaded: true,
      failed: false,
      errorMessage: null,
      items: objRes.items,
      savedQueries: sqOutcome.ok ? sqOutcome.items : (existing?.savedQueries ?? []),
      users: existing?.users ?? [],
      usersLoading: existing?.usersLoading ?? false,
      usersLoaded: existing?.usersLoaded ?? false,
      usersFailed: existing?.usersFailed ?? false,
      usersError: existing?.usersError ?? null,
    };

    const tablesCatKey = `${nsKey}::cat::tables`;
    if (expandedNodes[tablesCatKey] === undefined) {
      expandedNodes[tablesCatKey] = true;
    }

    const hData = hierarchies[target.key]?.data;
    const dbNames = hData?.databases.map((d) => d.name) ?? [dbName];
    const dbNode = hData?.databases.find((d) => d.name === dbName);
    const schemaNames =
      relEngine === "postgres"
        ? (dbNode?.schemas.map((s) => s.name) ?? [schemaName])
        : relEngine === "sqlite"
          ? ["main"]
          : dbNames;

    emit("catalog-hydrated", {
      targetKey: target.key,
      engine: relEngine,
      activeDatabase: dbName,
      activeSchema: effectiveSchema,
      databases: dbNames,
      schemas: schemaNames,
      items: objRes.items,
    });

    if (expandedNodes[`${nsKey}::cat::users`] && relEngine !== "sqlite") {
      void ensureDatabaseUsersLoaded(target, dbName, schemaName, force);
    }
  } catch (error) {
    const errMsg = extractErrorMessage(error, st("加载对象列表失败"));
    namespaceObjects[nsKey] = {
      loading: false,
      loaded: false,
      failed: true,
      errorMessage: errMsg,
      items: [],
      savedQueries: [],
      users: [],
      usersLoading: false,
      usersLoaded: false,
      usersFailed: false,
      usersError: null,
    };
    emit("notify", errMsg, "error");
  }
}

async function ensureDatabaseUsersLoaded(
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  force = false,
): Promise<void> {
  const relEngine = toRelationalEngine(target.engine);
  if (relEngine === "sqlite") return;
  const nsKey = namespaceKey(target.key, dbName, schemaName);
  const state = namespaceObjects[nsKey];
  if (!state) return;
  if (state.usersLoading) return;
  if (state.usersLoaded && !force) return;

  state.usersLoading = true;
  state.usersFailed = false;
  state.usersError = null;

  const refTarget = toTargetRef(target, dbName, relEngine === "postgres" ? schemaName : dbName);
  try {
    state.users = await props.schemaApi.listDatabaseUsers(refTarget);
    state.usersLoaded = true;
    state.usersFailed = false;
    state.usersError = null;
  } catch (error) {
    const errMsg = extractErrorMessage(error, st("加载用户列表失败"));
    state.usersFailed = true;
    state.usersError = errMsg;
    emit("notify", errMsg, "error");
  } finally {
    state.usersLoading = false;
  }
}

async function ensureTableSubfeaturesLoaded(
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  tableName: string,
  force = false,
): Promise<void> {
  const key = tableSubKey(target.key, dbName, schemaName, tableName);
  const existing = tableSubfeatures[key];
  if (existing?.loading) return;
  if (existing?.loaded && !force) return;

  tableSubfeatures[key] = {
    loading: true,
    loaded: existing?.loaded ?? false,
    failed: false,
    errorMessage: null,
    ast: existing?.ast ?? null,
  };

  const relEngine = toRelationalEngine(target.engine);
  try {
    const ast = await props.schemaApi.inspectTableSubfeatures(
      {
        ...toTargetRef(
          target,
          dbName,
          relEngine === "postgres" ? schemaName : relEngine === "sqlite" ? "main" : dbName,
        ),
        table: tableName,
      },
      relEngine,
    );
    tableSubfeatures[key] = {
      loading: false,
      loaded: true,
      failed: false,
      errorMessage: null,
      ast,
    };
  } catch (error) {
    const errMsg = extractErrorMessage(error, st("加载表结构子特性失败"));
    tableSubfeatures[key] = {
      loading: false,
      loaded: false,
      failed: true,
      errorMessage: errMsg,
      ast: null,
    };
    emit("notify", errMsg, "error");
  }
}

function setTargetExpanded(key: string, value: boolean): void {
  expandedTargets[key] = value;
  if (value) {
    if (key.startsWith("conn:")) {
      const conn = props.connections.find((c) => `conn:${c.id}` === key);
      if (conn && ENGINE_META[conn.engine].isRelational) {
        void ensureHierarchyLoaded(toConnectionTarget(conn), false);
      }
    } else {
      const adhoc = props.adhocFiles.find((a) => a.key === key);
      if (adhoc) {
        void ensureHierarchyLoaded(toAdhocTarget(adhoc), false);
      }
    }
  }
}

async function reloadHierarchy(targetKey?: string): Promise<void> {
  const key = targetKey ?? props.activeTargetKey;
  if (!key) return;
  for (const nsKey of Object.keys(namespaceObjects)) {
    if (nsKey.startsWith(`${key}::`)) {
      delete namespaceObjects[nsKey];
    }
  }
  for (const tblKey of Object.keys(tableSubfeatures)) {
    if (tblKey.startsWith(`${key}::`)) {
      delete tableSubfeatures[tblKey];
    }
  }
  if (key.startsWith("conn:")) {
    const conn = props.connections.find((c) => `conn:${c.id}` === key);
    if (conn) await ensureHierarchyLoaded(toConnectionTarget(conn), true);
  } else {
    const adhoc = props.adhocFiles.find((a) => a.key === key);
    if (adhoc) await ensureHierarchyLoaded(toAdhocTarget(adhoc), true);
  }
}

defineExpose({ setTargetExpanded, reloadHierarchy });

function handleConnectionClick(conn: SchemaConnectionProfile): void {
  const key = `conn:${conn.id}`;
  const target = toConnectionTarget(conn);
  if (props.activeTargetKey === key && ENGINE_META[conn.engine].isRelational) {
    const next = !isTargetExpanded(key);
    expandedTargets[key] = next;
    if (next) void ensureHierarchyLoaded(target, false);
  } else {
    expandedTargets[key] = true;
    if (ENGINE_META[conn.engine].isRelational) {
      void ensureHierarchyLoaded(target, false);
    }
  }
  emit("select-connection", conn);
}

function handleAdhocClick(entry: AdhocSqliteEntry): void {
  const target = toAdhocTarget(entry);
  if (props.activeTargetKey === entry.key) {
    const next = !isTargetExpanded(entry.key);
    expandedTargets[entry.key] = next;
    if (next) void ensureHierarchyLoaded(target, false);
  } else {
    expandedTargets[entry.key] = true;
    void ensureHierarchyLoaded(target, false);
  }
  emit("select-adhoc", entry);
}

function toggleDatabaseNode(
  target: ActiveDbTarget,
  dbName: string,
  schemas: { name: string }[],
): void {
  const dbKey = `${target.key}::db::${dbName}`;
  const next = !isNodeExpanded(dbKey, false);
  expandedNodes[dbKey] = next;
  if (!next) return;
  const relEngine = toRelationalEngine(target.engine);
  if (relEngine === "postgres") {
    const firstSch = schemas.find((s) => s.name === "public") ?? schemas[0];
    if (firstSch) {
      const schKey = `${dbKey}::sch::${firstSch.name}`;
      expandedNodes[schKey] = true;
      void ensureNamespaceObjectsLoaded(target, dbName, firstSch.name, false);
    }
  } else {
    void ensureNamespaceObjectsLoaded(
      target,
      dbName,
      relEngine === "sqlite" ? "main" : dbName,
      false,
    );
  }
}

function toggleSchemaNode(target: ActiveDbTarget, dbName: string, schemaName: string): void {
  const schKey = `${target.key}::db::${dbName}::sch::${schemaName}`;
  const next = !isNodeExpanded(schKey, false);
  expandedNodes[schKey] = next;
  if (next) {
    void ensureNamespaceObjectsLoaded(target, dbName, schemaName, false);
  }
}

function toggleCategoryNode(
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  cat: NavicatCategoryKey,
): void {
  const nsKey = namespaceKey(target.key, dbName, schemaName);
  const catKey = `${nsKey}::cat::${cat}`;
  const next = !isNodeExpanded(catKey, false);
  expandedNodes[catKey] = next;
  if (next) {
    if (!namespaceObjects[nsKey]?.loaded || namespaceObjects[nsKey]?.failed) {
      loadingCategoryKeys[catKey] = true;
      void ensureNamespaceObjectsLoaded(target, dbName, schemaName, false).finally(() => {
        delete loadingCategoryKeys[catKey];
      });
    } else if (cat === "users") {
      void ensureDatabaseUsersLoaded(target, dbName, schemaName, false);
    }
  }
}

function isDatabaseNodeLoading(
  targetKey: string,
  engine: RelationalDbEngine,
  dbName: string,
  schemas: { name: string }[],
): boolean {
  if (engine === "postgres") {
    const defaultSch = schemas.find((s) => s.name === "public")?.name ?? schemas[0]?.name;
    if (!defaultSch) return false;
    const ns = namespaceObjects[namespaceKey(targetKey, dbName, defaultSch)];
    return Boolean(ns?.loading && !ns.loaded);
  }
  const schName = engine === "sqlite" ? "main" : dbName;
  return Boolean(namespaceObjects[namespaceKey(targetKey, dbName, schName)]?.loading);
}

function isCategoryNodeLoading(
  targetKey: string,
  dbName: string,
  schemaName: string,
  cat: NavicatCategoryKey,
  defaultOpen = false,
): boolean {
  const nsKey = namespaceKey(targetKey, dbName, schemaName);
  const catKey = `${nsKey}::cat::${cat}`;
  const ns = namespaceObjects[nsKey];
  if (cat === "users" && ns?.usersLoading) return true;
  if (loadingCategoryKeys[catKey]) return true;
  return Boolean(ns?.loading && isNodeExpanded(catKey, defaultOpen));
}

function schemaObjectTotal(targetKey: string, dbName: string, schemaName: string): number | null {
  const ns = namespaceObjects[namespaceKey(targetKey, dbName, schemaName)];
  if (!ns?.loaded) return null;
  return ns.items.length + ns.savedQueries.length;
}

function toggleTableExpand(
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  tableName: string,
): void {
  const key = tableSubKey(target.key, dbName, schemaName, tableName);
  const next = !isNodeExpanded(key, false);
  expandedNodes[key] = next;
  if (next) {
    void ensureTableSubfeaturesLoaded(target, dbName, schemaName, tableName, false);
  }
}

function categoryLabel(engine: RelationalDbEngine, cat: NavicatCategoryKey): string {
  switch (cat) {
    case "tables":
      return st("表");
    case "views":
      return st("视图");
    case "materializedViews":
      return st("物化视图");
    case "routines":
      return st("函数 / 过程");
    case "events":
      return st("事件");
    case "queries":
      return st("查询");
    case "sequences":
      return st("序列");
    case "types":
      return st("类型 / 枚举");
    case "indexes":
      return st("索引");
    case "triggers":
      return st("触发器");
    case "users":
      return engine === "postgres" ? st("用户 / 角色") : st("用户");
  }
}

function subfeatureLabel(kind: TableSubfeatureKind): string {
  switch (kind) {
    case "columns":
      return st("字段");
    case "indexes":
      return st("索引");
    case "foreignKeys":
      return st("外键");
    case "uniqueKeys":
      return st("唯一键");
    case "checks":
      return st("检查");
    case "excludes":
      return st("排除");
    case "rules":
      return st("规则");
    case "triggers":
      return st("触发器");
    case "partitions":
      return st("分区");
  }
}

function subfeatureItemsSummary(
  ast: TableDesignAst | null,
  kind: TableSubfeatureKind,
): { key: string; label: string; badge?: string }[] {
  if (!ast) return [];
  switch (kind) {
    case "columns":
      return ast.columns.map((c) => ({
        key: c.id,
        label: c.name,
        badge: c.primaryKeyOrder !== null ? `PK${c.primaryKeyOrder} · ${c.dataType}` : c.dataType,
      }));
    case "indexes":
      return ast.indexes.map((i) => ({
        key: i.id,
        label: i.name,
        badge: i.unique ? "UNIQUE" : (i.method ?? "BTREE"),
      }));
    case "foreignKeys":
      return ast.foreignKeys.map((fk) => ({
        key: fk.id,
        label: fk.name,
        badge: `→ ${fk.referencedTable}`,
      }));
    case "uniqueKeys":
      return ast.uniqueKeys.map((uk) => ({
        key: uk.id,
        label: uk.name,
        badge: uk.columns.join(","),
      }));
    case "checks":
      return ast.checks.map((ck) => ({
        key: ck.id,
        label: ck.name,
        badge: ck.expression,
      }));
    case "excludes":
      return ast.excludes.map((ex) => ({
        key: ex.id,
        label: ex.name,
        badge: ex.indexMethod,
      }));
    case "rules":
      return ast.rules.map((r) => ({
        key: r.id,
        label: r.name,
        badge: r.event,
      }));
    case "triggers":
      return ast.triggers.map((tr) => ({
        key: tr.id,
        label: tr.name,
        badge: `${tr.timing} ${tr.events.join("/")}`,
      }));
    case "partitions":
      return ast.partitions.items.map((p) => ({
        key: p.id,
        label: p.name,
        badge: p.boundExpression,
      }));
  }
}

function itemsForCategory(
  nsState: NamespaceObjectsState | undefined,
  cat: NavicatCategoryKey,
): CatalogObjectSummary[] {
  if (!nsState) return [];
  const kw = normalizedFilter.value;
  const match = (name: string, comment?: string | null) =>
    !kw || name.toLowerCase().includes(kw) || (comment?.toLowerCase().includes(kw) ?? false);

  switch (cat) {
    case "tables":
      return nsState.items.filter((i) => i.kind === "table" && match(i.name, i.comment));
    case "views":
      return nsState.items.filter((i) => i.kind === "view" && match(i.name, i.comment));
    case "materializedViews":
      return nsState.items.filter((i) => i.kind === "materializedView" && match(i.name, i.comment));
    case "routines":
      return nsState.items.filter(
        (i) => (i.kind === "function" || i.kind === "procedure") && match(i.name, i.comment),
      );
    case "events":
      return nsState.items.filter((i) => i.kind === "event" && match(i.name, i.comment));
    case "sequences":
      return nsState.items.filter((i) => i.kind === "sequence" && match(i.name, i.comment));
    case "types":
      return nsState.items.filter((i) => i.kind === "type" && match(i.name, i.comment));
    case "indexes":
      return nsState.items.filter((i) => i.kind === "index" && match(i.name, i.comment));
    case "triggers":
      return nsState.items.filter((i) => i.kind === "trigger" && match(i.name, i.comment));
    default:
      return [];
  }
}

function categoryCount(
  nsState: NamespaceObjectsState | undefined,
  cat: NavicatCategoryKey,
): number {
  if (!nsState) return 0;
  if (cat === "queries") {
    const kw = normalizedFilter.value;
    return nsState.savedQueries.filter((q) => !kw || q.name.toLowerCase().includes(kw)).length;
  }
  if (cat === "users") {
    const kw = normalizedFilter.value;
    return nsState.users.filter((u) => !kw || u.displayKey.toLowerCase().includes(kw)).length;
  }
  return itemsForCategory(nsState, cat).length;
}

const filteredConnections = computed(() => {
  const kw = normalizedFilter.value;
  if (!kw) return props.connections;
  return props.connections.filter((conn) => {
    const key = `conn:${conn.id}`;
    const hasMatchInNs = Object.entries(namespaceObjects).some(
      ([nsKey, stObj]) =>
        nsKey.startsWith(`${key}::`) &&
        (stObj.items.some((i) => i.name.toLowerCase().includes(kw)) ||
          stObj.savedQueries.some((q) => q.name.toLowerCase().includes(kw))),
    );
    return (
      conn.name.toLowerCase().includes(kw) ||
      conn.engine.toLowerCase().includes(kw) ||
      (conn.groupName?.toLowerCase().includes(kw) ?? false) ||
      (conn.host?.toLowerCase().includes(kw) ?? false) ||
      (conn.database?.toLowerCase().includes(kw) ?? false) ||
      hasMatchInNs
    );
  });
});

const connectionGroups = computed(() => groupConnectionsByFolder(filteredConnections.value));

const filteredAdhocFiles = computed(() => {
  const kw = normalizedFilter.value;
  if (!kw) return props.adhocFiles;
  return props.adhocFiles.filter((entry) => {
    const hasMatch =
      entry.fileName.toLowerCase().includes(kw) ||
      entry.initialTables.some((tbl) => tbl.name.toLowerCase().includes(kw));
    return hasMatch;
  });
});

function formatConnectionEndpoint(conn: SchemaConnectionProfile): string {
  if (conn.engine === "sqlite") return t("SQLite 文件");
  const hostPort = conn.port ? `${conn.host ?? "127.0.0.1"}:${conn.port}` : (conn.host ?? "");
  if (conn.engine === "redis") return `${hostPort} / db${conn.redisDatabase ?? 0}`;
  return conn.database ? `${hostPort} / ${conn.database}` : hostPort;
}

function emitSchemaAction(
  target: ActiveDbTarget,
  action: NavicatTreeActionEvent["action"],
  extra: Partial<NavicatTreeActionEvent> = {},
): void {
  emit("schema-action", {
    action,
    engine: target.engine,
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    target: extra.target ?? toTargetRef(target),
    readOnly: target.readOnly,
    ...extra,
  });
}

function handleObjectPrimaryClick(
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  item: CatalogObjectSummary,
): void {
  const relEngine = toRelationalEngine(target.engine);
  const effectiveSchema =
    relEngine === "postgres" ? schemaName : relEngine === "sqlite" ? "main" : dbName;
  const refTarget = toTargetRef(target, dbName, effectiveSchema);

  if (item.kind === "table" || item.kind === "view" || item.kind === "materializedView") {
    emit("browse-table", {
      target,
      database: dbName,
      item: {
        name: item.name,
        schema: effectiveSchema,
        kind: item.kind === "table" ? "table" : "view",
        estimatedRows: item.estimatedRows ?? null,
      },
    });
    emitSchemaAction(target, item.kind === "table" ? "openTable" : "openView", {
      target: refTarget,
      objectName: item.name,
      objectKind: item.kind,
    });
    return;
  }

  if (item.kind === "function" || item.kind === "procedure" || item.kind === "event") {
    emitSchemaAction(target, "designRoutine", {
      target: refTarget,
      objectName: item.name,
      objectKind: item.kind,
    });
    return;
  }

  emit("generate-select", {
    target,
    database: dbName,
    item: {
      name: item.name,
      schema: effectiveSchema,
      kind: item.kind,
      estimatedRows: null,
    },
  });
}

async function handleDeleteSavedQuery(
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  sq: SavedQuerySummary,
): Promise<void> {
  try {
    await props.schemaApi.deleteSavedQuery(sq.id);
    emit("notify", st("已删除保存的查询"), "success");
    await ensureNamespaceObjectsLoaded(target, dbName, schemaName, true);
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("删除保存的查询失败")), "error");
  }
}

/* ---------------- 键盘无障碍 Popover 上下文动作菜单 ---------------- */
interface ContextMenuEntry {
  id: string;
  label?: string;
  divider?: boolean;
  danger?: boolean;
  disabled?: boolean;
  icon?:
    | "open"
    | "design"
    | "plus"
    | "copy"
    | "rename"
    | "trash"
    | "wrench"
    | "download"
    | "upload"
    | "sql"
    | "er"
    | "monitor"
    | "sync"
    | "refresh";
  run?: () => void;
}

const contextMenu = reactive<{
  open: boolean;
  x: number;
  y: number;
  items: ContextMenuEntry[];
}>({
  open: false,
  x: 0,
  y: 0,
  items: [],
});

const menuElRef = ref<HTMLElement>();

function closeContextMenu(): void {
  contextMenu.open = false;
  contextMenu.items = [];
}

async function openContextMenuAt(x: number, y: number, items: ContextMenuEntry[]): Promise<void> {
  const clampedX = typeof window !== "undefined" ? Math.min(x, window.innerWidth - 244) : x;
  const clampedY = typeof window !== "undefined" ? Math.min(y, window.innerHeight - 360) : y;
  contextMenu.x = Math.max(8, clampedX);
  contextMenu.y = Math.max(8, clampedY);
  contextMenu.items = items;
  contextMenu.open = true;
  await nextTick();
  const firstBtn = menuElRef.value?.querySelector<HTMLButtonElement>(
    "button.ns-context-item:not(:disabled)",
  );
  firstBtn?.focus();
}

function handleMenuKeydown(event: KeyboardEvent): void {
  if (event.key === "Escape") {
    event.preventDefault();
    closeContextMenu();
    return;
  }
  if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;
  event.preventDefault();
  const buttons = Array.from(
    menuElRef.value?.querySelectorAll<HTMLButtonElement>("button.ns-context-item:not(:disabled)") ??
      [],
  );
  if (buttons.length === 0) return;
  const activeIdx = buttons.findIndex((b) => b === document.activeElement);
  const delta = event.key === "ArrowDown" ? 1 : -1;
  const nextIdx = activeIdx < 0 ? 0 : (activeIdx + delta + buttons.length) % buttons.length;
  buttons[nextIdx]?.focus();
}

onBeforeUnmount(() => {
  closeContextMenu();
});

function openDatabaseMenu(
  ev: MouseEvent,
  target: ActiveDbTarget,
  dbName: string,
  charset?: string | null,
  collation?: string | null,
): void {
  const relEngine = toRelationalEngine(target.engine);
  const refTarget = toTargetRef(target, dbName, relEngine === "postgres" ? "public" : dbName);
  const items: ContextMenuEntry[] = [];

  if (relEngine === "postgres") {
    items.push({
      id: "new-schema",
      label: st("新建模式"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => openNamespaceModal(target, "createSchema", dbName, ""),
    });
    items.push({
      id: "new-db",
      label: st("新建数据库"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => openNamespaceModal(target, "createDatabase", "", ""),
    });
  } else if (relEngine === "mysql") {
    items.push({
      id: "new-db",
      label: st("新建数据库"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => openNamespaceModal(target, "createDatabase", "", ""),
    });
    items.push({
      id: "alter-db",
      label: st("修改数据库属性"),
      icon: "design",
      disabled: target.readOnly,
      run: () =>
        openNamespaceModal(
          target,
          "alterDatabase",
          dbName,
          "",
          charset ?? "utf8mb4",
          collation ?? "utf8mb4_0900_ai_ci",
        ),
    });
  }

  items.push(
    { id: "d1", divider: true },
    {
      id: "new-table",
      label: st("新建表"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newTable", { target: refTarget }),
    },
    {
      id: "new-query",
      label: st("新建查询"),
      icon: "sql",
      run: () => emitSchemaAction(target, "newQuery", { target: refTarget }),
    },
    {
      id: "er",
      label: st("打开逆向ER图"),
      icon: "er",
      run: () => emitSchemaAction(target, "openErDiagram", { target: refTarget }),
    },
    {
      id: "struct-sync",
      label: st("结构同步工作台"),
      icon: "sync",
      run: () => emitSchemaAction(target, "openStructureSync", { target: refTarget }),
    },
    {
      id: "data-sync",
      label: st("数据同步工作台"),
      icon: "sync",
      run: () => emitSchemaAction(target, "openDataSync", { target: refTarget }),
    },
    {
      id: "run-sql",
      label: st("运行 SQL 文件…"),
      icon: "sql",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "runSqlFile", { target: refTarget }),
    },
    {
      id: "dump-both",
      label: st("转储 SQL 文件（结构 + 数据）"),
      icon: "download",
      run: () => emitSchemaAction(target, "dumpSqlBoth", { target: refTarget }),
    },
    {
      id: "dump-struct",
      label: st("转储 SQL 文件（仅结构）"),
      icon: "download",
      run: () => emitSchemaAction(target, "dumpSqlStructure", { target: refTarget }),
    },
  );

  if (relEngine !== "sqlite") {
    items.push({
      id: "monitor",
      label: st("服务器会话监控"),
      icon: "monitor",
      run: () => emitSchemaAction(target, "openMonitor", { target: refTarget }),
    });
    items.push(
      { id: "d2", divider: true },
      {
        id: "drop-db",
        label: st("删除数据库"),
        icon: "trash",
        danger: true,
        disabled: target.readOnly,
        run: () => openNamespaceModal(target, "dropDatabase", dbName, ""),
      },
    );
  }

  void openContextMenuAt(ev.clientX, ev.clientY, items);
}

function openSchemaMenu(
  ev: MouseEvent,
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
): void {
  const refTarget = toTargetRef(target, dbName, schemaName);
  void openContextMenuAt(ev.clientX, ev.clientY, [
    {
      id: "new-table",
      label: st("新建表"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newTable", { target: refTarget }),
    },
    {
      id: "new-view",
      label: st("新建视图"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newView", { target: refTarget }),
    },
    {
      id: "new-matview",
      label: st("新建物化视图"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newMaterializedView", { target: refTarget }),
    },
    {
      id: "new-fn",
      label: st("新建函数"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newFunction", { target: refTarget }),
    },
    {
      id: "new-query",
      label: st("新建查询"),
      icon: "sql",
      run: () => emitSchemaAction(target, "newQuery", { target: refTarget }),
    },
    { id: "d1", divider: true },
    {
      id: "er",
      label: st("打开逆向ER图"),
      icon: "er",
      run: () => emitSchemaAction(target, "openErDiagram", { target: refTarget }),
    },
    {
      id: "import",
      label: st("导入向导…"),
      icon: "upload",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "importTable", { target: refTarget }),
    },
    {
      id: "export",
      label: st("导出向导…"),
      icon: "download",
      run: () => emitSchemaAction(target, "exportTable", { target: refTarget }),
    },
    {
      id: "run-sql",
      label: st("运行 SQL 文件…"),
      icon: "sql",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "runSqlFile", { target: refTarget }),
    },
    { id: "d2", divider: true },
    {
      id: "new-schema",
      label: st("新建模式"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => openNamespaceModal(target, "createSchema", dbName, ""),
    },
    {
      id: "rename-schema",
      label: st("重命名模式"),
      icon: "rename",
      disabled: target.readOnly,
      run: () => openNamespaceModal(target, "renameSchema", dbName, schemaName),
    },
    {
      id: "drop-schema",
      label: st("删除模式"),
      icon: "trash",
      danger: true,
      disabled: target.readOnly,
      run: () => openNamespaceModal(target, "dropSchema", dbName, schemaName),
    },
  ]);
}

function openCategoryMenu(
  ev: MouseEvent,
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  cat: NavicatCategoryKey,
): void {
  const relEngine = toRelationalEngine(target.engine);
  const effectiveSchema =
    relEngine === "postgres" ? schemaName : relEngine === "sqlite" ? "main" : dbName;
  const refTarget = toTargetRef(target, dbName, effectiveSchema);
  const items: ContextMenuEntry[] = [];

  if (cat === "tables") {
    items.push(
      {
        id: "new-table",
        label: st("新建表"),
        icon: "plus",
        disabled: target.readOnly,
        run: () => emitSchemaAction(target, "newTable", { target: refTarget }),
      },
      {
        id: "import-wiz",
        label: st("导入向导…"),
        icon: "upload",
        disabled: target.readOnly,
        run: () => emitSchemaAction(target, "importTable", { target: refTarget }),
      },
      {
        id: "er",
        label: st("打开逆向ER图"),
        icon: "er",
        run: () => emitSchemaAction(target, "openErDiagram", { target: refTarget }),
      },
    );
  } else if (cat === "views") {
    items.push({
      id: "new-view",
      label: st("新建视图"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newView", { target: refTarget }),
    });
  } else if (cat === "materializedViews") {
    items.push({
      id: "new-matview",
      label: st("新建物化视图"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newMaterializedView", { target: refTarget }),
    });
  } else if (cat === "routines") {
    items.push({
      id: "new-fn",
      label: st("新建函数"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newFunction", { target: refTarget }),
    });
    if (relEngine !== "sqlite") {
      items.push({
        id: "new-proc",
        label: st("新建存储过程"),
        icon: "plus",
        disabled: target.readOnly,
        run: () => emitSchemaAction(target, "newProcedure", { target: refTarget }),
      });
    }
  } else if (cat === "events") {
    items.push({
      id: "new-evt",
      label: st("新建事件"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newEvent", { target: refTarget }),
    });
  } else if (cat === "queries") {
    items.push({
      id: "new-query",
      label: st("新建查询"),
      icon: "plus",
      run: () => emitSchemaAction(target, "newQuery", { target: refTarget }),
    });
  } else if (cat === "users") {
    items.push({
      id: "new-user",
      label: relEngine === "postgres" ? st("新建用户 / 角色") : st("新建用户"),
      icon: "plus",
      disabled: target.readOnly,
      run: () => emitSchemaAction(target, "newUser", { target: refTarget }),
    });
  }

  items.push({
    id: "refresh",
    label: st("刷新目录"),
    icon: "refresh",
    run: () => void ensureNamespaceObjectsLoaded(target, dbName, schemaName, true),
  });

  void openContextMenuAt(ev.clientX, ev.clientY, items);
}

function openObjectMenu(
  ev: MouseEvent,
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  item: CatalogObjectSummary,
): void {
  const relEngine = toRelationalEngine(target.engine);
  const effectiveSchema =
    relEngine === "postgres" ? schemaName : relEngine === "sqlite" ? "main" : dbName;
  const refTarget = toTargetRef(target, dbName, effectiveSchema);
  const items: ContextMenuEntry[] = [];

  if (item.kind === "table") {
    items.push(
      {
        id: "open-tbl",
        label: st("打开表"),
        icon: "open",
        run: () => handleObjectPrimaryClick(target, dbName, schemaName, item),
      },
      {
        id: "design-tbl",
        label: st("设计表"),
        icon: "design",
        run: () =>
          emitSchemaAction(target, "designTable", {
            target: refTarget,
            objectName: item.name,
            objectKind: "table",
            initialSubTab: "columns",
          }),
      },
      {
        id: "new-tbl",
        label: st("新建表"),
        icon: "plus",
        disabled: target.readOnly,
        run: () => emitSchemaAction(target, "newTable", { target: refTarget }),
      },
      { id: "d1", divider: true },
      {
        id: "dup-struct",
        label: st("复制表（仅结构）"),
        icon: "copy",
        disabled: target.readOnly,
        run: () =>
          openTableMaintainModal(target, dbName, schemaName, item.name, "duplicateStructure"),
      },
      {
        id: "dup-data",
        label: st("复制表（结构 + 数据）"),
        icon: "copy",
        disabled: target.readOnly,
        run: () =>
          openTableMaintainModal(target, dbName, schemaName, item.name, "duplicateWithData"),
      },
      {
        id: "rename",
        label: st("重命名表"),
        icon: "rename",
        disabled: target.readOnly,
        run: () => openTableMaintainModal(target, dbName, schemaName, item.name, "rename"),
      },
      { id: "d2", divider: true },
      {
        id: "export",
        label: st("导出向导…"),
        icon: "download",
        run: () =>
          emitSchemaAction(target, "exportTable", {
            target: refTarget,
            objectName: item.name,
          }),
      },
      {
        id: "import",
        label: st("导入向导…"),
        icon: "upload",
        disabled: target.readOnly,
        run: () =>
          emitSchemaAction(target, "importTable", {
            target: refTarget,
            objectName: item.name,
          }),
      },
      {
        id: "dump-both",
        label: st("转储 SQL 文件（结构 + 数据）"),
        icon: "download",
        run: () =>
          emitSchemaAction(target, "dumpSqlBoth", {
            target: refTarget,
            objectName: item.name,
          }),
      },
      {
        id: "dump-struct",
        label: st("转储 SQL 文件（仅结构）"),
        icon: "download",
        run: () =>
          emitSchemaAction(target, "dumpSqlStructure", {
            target: refTarget,
            objectName: item.name,
          }),
      },
      { id: "d3", divider: true },
    );

    if (relEngine === "postgres" || relEngine === "sqlite") {
      items.push({
        id: "vacuum",
        label: st("表维护 (VACUUM)"),
        icon: "wrench",
        disabled: target.readOnly,
        run: () => openTableMaintainModal(target, dbName, schemaName, item.name, "vacuum"),
      });
    }
    if (relEngine === "postgres" || relEngine === "mysql") {
      items.push({
        id: "analyze",
        label: st("表统计分析 (ANALYZE)"),
        icon: "wrench",
        disabled: target.readOnly,
        run: () => openTableMaintainModal(target, dbName, schemaName, item.name, "analyze"),
      });
    }
    if (relEngine === "mysql") {
      items.push({
        id: "optimize",
        label: st("表碎片优化 (OPTIMIZE)"),
        icon: "wrench",
        disabled: target.readOnly,
        run: () => openTableMaintainModal(target, dbName, schemaName, item.name, "optimize"),
      });
    }
    if (relEngine === "sqlite") {
      items.push({
        id: "integrity",
        label: st("完整性检查 (PRAGMA)"),
        icon: "wrench",
        run: () => openTableMaintainModal(target, dbName, schemaName, item.name, "integrityCheck"),
      });
    }

    items.push(
      { id: "d4", divider: true },
      {
        id: "truncate",
        label: st("清空表"),
        icon: "trash",
        danger: true,
        disabled: target.readOnly,
        run: () => openTableMaintainModal(target, dbName, schemaName, item.name, "truncate"),
      },
      {
        id: "drop",
        label: st("删除表"),
        icon: "trash",
        danger: true,
        disabled: target.readOnly,
        run: () => openTableMaintainModal(target, dbName, schemaName, item.name, "drop"),
      },
    );
  } else if (item.kind === "view" || item.kind === "materializedView") {
    items.push(
      {
        id: "open-view",
        label: st("打开视图"),
        icon: "open",
        run: () => handleObjectPrimaryClick(target, dbName, schemaName, item),
      },
      {
        id: "design-view",
        label: item.kind === "materializedView" ? st("设计物化视图") : st("设计视图"),
        icon: "design",
        run: () =>
          emitSchemaAction(target, "designView", {
            target: refTarget,
            objectName: item.name,
            objectKind: item.kind,
          }),
      },
    );
    if (item.kind === "materializedView") {
      items.push({
        id: "refresh-mv",
        label: st("刷新物化视图"),
        icon: "refresh",
        disabled: target.readOnly,
        run: () =>
          openTableMaintainModal(target, dbName, schemaName, item.name, "refreshMaterializedView"),
      });
    }
    items.push({
      id: "export-view",
      label: st("导出向导…"),
      icon: "download",
      run: () =>
        emitSchemaAction(target, "exportTable", {
          target: refTarget,
          objectName: item.name,
        }),
    });
  } else if (item.kind === "function" || item.kind === "procedure" || item.kind === "event") {
    items.push({
      id: "design-routine",
      label:
        item.kind === "procedure"
          ? st("设计存储过程")
          : item.kind === "event"
            ? st("设计事件")
            : st("设计函数"),
      icon: "design",
      run: () =>
        emitSchemaAction(target, "designRoutine", {
          target: refTarget,
          objectName: item.name,
          objectKind: item.kind,
        }),
    });
  }

  void openContextMenuAt(ev.clientX, ev.clientY, items);
}

/* ---------------- 命名空间管理 FormModal（新建/修改/删除库与模式） ---------------- */
const nsModal = reactive<{
  open: boolean;
  busy: boolean;
  target: ActiveDbTarget | null;
  action: NamespaceManageAction;
  database: string;
  name: string;
  newName: string;
  owner: string;
  charset: string;
  collation: string;
  cascade: boolean;
  previewSql: string;
}>({
  open: false,
  busy: false,
  target: null,
  action: "createDatabase",
  database: "",
  name: "",
  newName: "",
  owner: "",
  charset: "utf8mb4",
  collation: "utf8mb4_0900_ai_ci",
  cascade: false,
  previewSql: "",
});

const availableCollations = computed(
  () => MYSQL_COLLATIONS_BY_CHARSET[nsModal.charset] ?? ["utf8mb4_0900_ai_ci"],
);

function openNamespaceModal(
  target: ActiveDbTarget,
  action: NamespaceManageAction,
  dbName: string,
  schemaName: string,
  charset = "utf8mb4",
  collation = "utf8mb4_0900_ai_ci",
): void {
  nsModal.target = target;
  nsModal.action = action;
  nsModal.database = dbName;
  nsModal.name =
    action === "createDatabase"
      ? "app_db"
      : action === "createSchema"
        ? "app_schema"
        : schemaName || dbName;
  nsModal.newName = schemaName ? `${schemaName}_renamed` : "";
  nsModal.owner = "";
  nsModal.charset = charset;
  nsModal.collation = collation;
  nsModal.cascade = false;
  nsModal.previewSql = "";
  nsModal.open = true;
}

const nsModalTitle = computed(() => {
  switch (nsModal.action) {
    case "createDatabase":
      return st("新建数据库");
    case "alterDatabase":
      return st("修改数据库属性");
    case "dropDatabase":
      return st("删除数据库");
    case "createSchema":
      return st("新建模式");
    case "renameSchema":
      return st("重命名模式");
    case "dropSchema":
      return st("删除模式");
    default:
      return st("命名空间操作已执行");
  }
});

async function refreshNamespacePreview(): Promise<void> {
  if (!nsModal.target || !nsModal.name.trim()) return;
  try {
    const res = await props.schemaApi.manageNamespace({
      ...toTargetRef(nsModal.target, nsModal.database || null, null),
      action: nsModal.action,
      name: nsModal.name.trim(),
      newName: nsModal.newName.trim() || null,
      owner: nsModal.owner.trim() || null,
      charset: nsModal.charset || null,
      collation: nsModal.collation || null,
      cascade: nsModal.cascade,
      previewOnly: true,
    });
    nsModal.previewSql = res.sqlStatements.join(";\n");
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("命名空间操作失败")), "error");
  }
}

async function submitNamespaceModal(): Promise<void> {
  const target = nsModal.target;
  if (!target || nsModal.busy) return;
  if (!nsModal.name.trim()) {
    emit("notify", st("请输入名称"), "warning");
    return;
  }
  nsModal.busy = true;
  try {
    if (!nsModal.previewSql) {
      await refreshNamespacePreview();
    }
    const outcome = await runConfirmed({
      title: st("确认执行库/模式变更"),
      targetLabel: targetDisplayLabel(target),
      engineLabel: ENGINE_META[target.engine].label,
      operationKindLabel: nsModal.action.toUpperCase(),
      previewText: nsModal.previewSql || `${nsModal.action} ${nsModal.name}`,
      attempt: (confirmWrite) =>
        props.schemaApi.manageNamespace({
          ...toTargetRef(target, nsModal.database || null, null),
          action: nsModal.action,
          name: nsModal.name.trim(),
          newName: nsModal.newName.trim() || null,
          owner: nsModal.owner.trim() || null,
          charset: nsModal.charset || null,
          collation: nsModal.collation || null,
          cascade: nsModal.cascade,
          previewOnly: false,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    nsModal.open = false;
    emit("notify", st("命名空间操作已执行"), "success");
    await reloadHierarchy(target.key);
    emit("reload-objects", target);
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("命名空间操作失败")), "error");
  } finally {
    nsModal.busy = false;
  }
}

/* ---------------- 表维护 FormModal（复制/重命名/清空/删除/Vacuum/Optimize/刷新物化视图） ---------------- */
const maintainModal = reactive<{
  open: boolean;
  busy: boolean;
  target: ActiveDbTarget | null;
  database: string;
  schema: string;
  table: string;
  action: TableMaintainAction;
  targetName: string;
  cascade: boolean;
  concurrently: boolean;
  previewSql: string;
}>({
  open: false,
  busy: false,
  target: null,
  database: "",
  schema: "",
  table: "",
  action: "vacuum",
  targetName: "",
  cascade: false,
  concurrently: false,
  previewSql: "",
});

function openTableMaintainModal(
  target: ActiveDbTarget,
  dbName: string,
  schemaName: string,
  tableName: string,
  action: TableMaintainAction,
): void {
  maintainModal.target = target;
  maintainModal.database = dbName;
  maintainModal.schema = schemaName;
  maintainModal.table = tableName;
  maintainModal.action = action;
  maintainModal.targetName =
    action === "duplicateStructure" || action === "duplicateWithData"
      ? `${tableName}_copy`
      : action === "rename"
        ? `${tableName}_new`
        : "";
  maintainModal.cascade = false;
  maintainModal.concurrently = false;
  maintainModal.previewSql = "";
  maintainModal.open = true;
  void refreshMaintainPreview();
}

const maintainModalTitle = computed(() => {
  switch (maintainModal.action) {
    case "duplicateStructure":
      return st("复制表（仅结构）");
    case "duplicateWithData":
      return st("复制表（结构 + 数据）");
    case "rename":
      return st("重命名表");
    case "truncate":
      return st("清空表");
    case "drop":
      return st("删除表");
    case "vacuum":
      return st("表维护 (VACUUM)");
    case "analyze":
      return st("表统计分析 (ANALYZE)");
    case "optimize":
      return st("表碎片优化 (OPTIMIZE)");
    case "integrityCheck":
      return st("完整性检查 (PRAGMA)");
    case "refreshMaterializedView":
      return st("刷新物化视图");
    default:
      return st("表维护操作已完成");
  }
});

const maintainNeedsTargetName = computed(
  () =>
    maintainModal.action === "duplicateStructure" ||
    maintainModal.action === "duplicateWithData" ||
    maintainModal.action === "rename",
);

async function refreshMaintainPreview(): Promise<void> {
  const target = maintainModal.target;
  if (!target) return;
  const relEngine = toRelationalEngine(target.engine);
  const effectiveSchema =
    relEngine === "postgres"
      ? maintainModal.schema
      : relEngine === "sqlite"
        ? "main"
        : maintainModal.database;
  try {
    const res = await props.schemaApi.maintainTable({
      ...toTargetRef(target, maintainModal.database, effectiveSchema),
      table: maintainModal.table,
      action: maintainModal.action,
      targetName: maintainModal.targetName.trim() || null,
      cascade: maintainModal.cascade,
      concurrently: maintainModal.concurrently,
      previewOnly: true,
    });
    maintainModal.previewSql = res.sqlStatements.join(";\n");
  } catch (error) {
    maintainModal.previewSql = `${maintainModal.action.toUpperCase()} ${maintainModal.table}`;
    emit("notify", extractErrorMessage(error, st("表维护操作失败")), "warning");
  }
}

async function submitMaintainModal(): Promise<void> {
  const target = maintainModal.target;
  if (!target || maintainModal.busy) return;
  if (maintainNeedsTargetName.value && !maintainModal.targetName.trim()) {
    emit("notify", st("请输入名称"), "warning");
    return;
  }
  const relEngine = toRelationalEngine(target.engine);
  const effectiveSchema =
    relEngine === "postgres"
      ? maintainModal.schema
      : relEngine === "sqlite"
        ? "main"
        : maintainModal.database;

  maintainModal.busy = true;
  try {
    const outcome = await runConfirmed({
      title: st("确认执行表维护操作"),
      targetLabel: `${targetDisplayLabel(target)} · ${maintainModal.table}`,
      engineLabel: ENGINE_META[target.engine].label,
      operationKindLabel: maintainModal.action.toUpperCase(),
      previewText: maintainModal.previewSql || `${maintainModal.action} ${maintainModal.table}`,
      attempt: (confirmWrite) =>
        props.schemaApi.maintainTable({
          ...toTargetRef(target, maintainModal.database, effectiveSchema),
          table: maintainModal.table,
          action: maintainModal.action,
          targetName: maintainModal.targetName.trim() || null,
          cascade: maintainModal.cascade,
          concurrently: maintainModal.concurrently,
          previewOnly: false,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    maintainModal.open = false;
    const msg = outcome.value.messages[0] || st("表维护操作已完成");
    emit("notify", msg, "success");
    await ensureNamespaceObjectsLoaded(target, maintainModal.database, maintainModal.schema, true);
    emit("reload-objects", target);
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("表维护操作失败")), "error");
  } finally {
    maintainModal.busy = false;
  }
}
</script>

<template>
  <aside class="db-sidebar" :aria-label="t('数据库连接与对象树')">
    <header class="db-sidebar-pane-head">
      <strong>{{ t("资源管理器") }}</strong>
      <div class="db-sidebar-pane-actions">
        <button
          type="button"
          class="db-mini-icon-btn"
          :aria-label="t('折叠侧栏面板')"
          :title="t('折叠侧栏面板')"
          @click="emit('collapse-panel')"
        >
          <PanelLeftClose :size="14" />
        </button>
      </div>
    </header>

    <div class="db-sidebar-search-wrap">
      <form role="search" class="db-composite-search" @submit.prevent>
        <Search :size="14" class="db-search-icon" />
        <input
          v-model="filterText"
          type="search"
          class="db-composite-input"
          :placeholder="t('搜索连接、Schema、表或视图…')"
          :aria-label="t('搜索连接或数据库对象')"
        />
        <button
          v-if="filterText"
          type="button"
          class="db-mini-icon-btn"
          :aria-label="t('清除过滤')"
          @click="filterText = ''"
        >
          <X :size="14" />
        </button>
      </form>
    </div>

    <div class="db-tree-scroll">
      <!-- 临时打开的 SQLite 文件区（main -> 分类目录文件夹 -> 表下钻子特性文件夹树） -->
      <section
        v-if="filteredAdhocFiles.length > 0"
        class="db-tree-section"
        :aria-label="t('临时打开的 SQLite 文件')"
      >
        <header class="db-tree-section-header">
          <span>{{ t("临时 SQLite 文件") }}</span>
          <span class="db-count-pill db-tabular">{{ filteredAdhocFiles.length }}</span>
        </header>

        <div
          v-for="entry in filteredAdhocFiles"
          :key="entry.key"
          class="db-conn-block"
          data-testid="adhoc-sqlite-node"
        >
          <div
            class="db-conn-row"
            :class="{ 'is-active': activeTargetKey === entry.key }"
            @click="handleAdhocClick(entry)"
          >
            <span class="db-chevron">
              <Loader2 v-if="hierarchies[entry.key]?.loading" :size="14" class="db-spin" />
              <ChevronDown v-else-if="isTargetExpanded(entry.key)" :size="14" />
              <ChevronRight v-else :size="14" />
            </span>
            <HardDrive :size="14" class="db-node-icon" />
            <div class="db-conn-meta">
              <div class="db-conn-title-line">
                <strong class="db-conn-title">{{ entry.fileName }}</strong>
                <span class="db-tag" data-tone="info">SQLite</span>
                <span class="db-tag" data-tone="warning">{{ t("只读") }}</span>
              </div>
              <small class="db-conn-sub db-mono db-tabular">
                {{ formatByteSize(entry.sizeBytes) }}
              </small>
            </div>
            <div class="db-node-actions" @click.stop>
              <button
                v-if="canManage && !entry.existingConnectionId"
                type="button"
                class="db-mini-icon-btn"
                :aria-label="t('保存为连接档案')"
                @click="emit('save-adhoc', entry)"
              >
                <BookmarkPlus :size="14" />
              </button>
              <button
                type="button"
                class="db-mini-icon-btn is-danger"
                :aria-label="t('从列表移除临时文件')"
                @click="emit('remove-adhoc', entry.key)"
              >
                <X :size="14" />
              </button>
            </div>
          </div>

          <!-- SQLite main 命名空间 -->
          <div v-if="isTargetExpanded(entry.key)" class="db-objects-container">
            <div v-if="hierarchies[entry.key]?.failed" class="db-tree-retry-row">
              <span>{{ hierarchies[entry.key]?.errorMessage || t("未能读取对象列表") }}</span>
              <button type="button" class="table-row-action" @click="reloadHierarchy(entry.key)">
                {{ t("重试") }}
              </button>
            </div>

            <div
              class="ns-tree-row ns-indent-1"
              @click="toggleDatabaseNode(toAdhocTarget(entry), 'main', [{ name: 'main' }])"
              @contextmenu.prevent="openDatabaseMenu($event, toAdhocTarget(entry), 'main')"
            >
              <span class="db-chevron">
                <Loader2
                  v-if="isDatabaseNodeLoading(entry.key, 'sqlite', 'main', [{ name: 'main' }])"
                  :size="14"
                  class="db-spin"
                />
                <ChevronDown
                  v-else-if="isNodeExpanded(`${entry.key}::db::main`, true)"
                  :size="14"
                />
                <ChevronRight v-else :size="14" />
              </span>
              <Database :size="14" class="db-node-icon" />
              <span class="ns-tree-label is-strong db-mono">main</span>
              <div class="ns-tree-actions" @click.stop>
                <button
                  type="button"
                  class="db-mini-icon-btn"
                  :aria-label="st('打开逆向ER图')"
                  @click="
                    emitSchemaAction(toAdhocTarget(entry), 'openErDiagram', {
                      target: toTargetRef(toAdhocTarget(entry), 'main', 'main'),
                    })
                  "
                >
                  <Network :size="14" />
                </button>
              </div>
            </div>

            <template v-if="isNodeExpanded(`${entry.key}::db::main`, true)">
              <div
                v-if="namespaceObjects[namespaceKey(entry.key, 'main', 'main')]?.failed"
                class="db-tree-retry-row"
              >
                <span>
                  {{
                    namespaceObjects[namespaceKey(entry.key, "main", "main")]?.errorMessage ||
                    st("加载对象列表失败")
                  }}
                </span>
                <button
                  type="button"
                  class="table-row-action"
                  @click="ensureNamespaceObjectsLoaded(toAdhocTarget(entry), 'main', 'main', true)"
                >
                  {{ t("重试") }}
                </button>
              </div>

              <template
                v-for="cat in getEngineCategoryKeys('sqlite')"
                :key="`${entry.key}::main::${cat}`"
              >
                <div
                  class="ns-tree-row ns-indent-2"
                  @click="toggleCategoryNode(toAdhocTarget(entry), 'main', 'main', cat)"
                  @contextmenu.prevent="
                    openCategoryMenu($event, toAdhocTarget(entry), 'main', 'main', cat)
                  "
                >
                  <span class="db-chevron">
                    <Loader2
                      v-if="isCategoryNodeLoading(entry.key, 'main', 'main', cat, cat === 'tables')"
                      :size="14"
                      class="db-spin"
                    />
                    <ChevronDown
                      v-else-if="
                        isNodeExpanded(
                          `${namespaceKey(entry.key, 'main', 'main')}::cat::${cat}`,
                          cat === 'tables',
                        )
                      "
                      :size="14"
                    />
                    <ChevronRight v-else :size="14" />
                  </span>
                  <FolderOpen
                    v-if="
                      isNodeExpanded(
                        `${namespaceKey(entry.key, 'main', 'main')}::cat::${cat}`,
                        cat === 'tables',
                      )
                    "
                    :size="14"
                    class="db-node-icon ns-folder-icon"
                  />
                  <Folder v-else :size="14" class="db-node-icon ns-folder-icon" />
                  <span class="ns-tree-label">{{ categoryLabel("sqlite", cat) }}</span>
                  <span class="db-count-pill db-tabular">
                    {{
                      namespaceObjects[namespaceKey(entry.key, "main", "main")]?.loaded
                        ? categoryCount(
                            namespaceObjects[namespaceKey(entry.key, "main", "main")],
                            cat,
                          )
                        : cat === "tables"
                          ? entry.initialTables.filter((i) => i.kind === "table").length
                          : cat === "views"
                            ? entry.initialTables.filter((i) => i.kind === "view").length
                            : 0
                    }}
                  </span>
                </div>

                <template
                  v-if="
                    isNodeExpanded(
                      `${namespaceKey(entry.key, 'main', 'main')}::cat::${cat}`,
                      cat === 'tables',
                    )
                  "
                >
                  <template v-if="cat === 'queries'">
                    <div
                      v-for="sq in namespaceObjects[namespaceKey(entry.key, 'main', 'main')]
                        ?.savedQueries ?? []"
                      :key="sq.id"
                      class="ns-tree-row ns-indent-3"
                      @click="
                        emitSchemaAction(toAdhocTarget(entry), 'openSavedQuery', {
                          target: toTargetRef(toAdhocTarget(entry), 'main', 'main'),
                          savedQuery: sq,
                          objectName: sq.name,
                        })
                      "
                    >
                      <FileCode2 :size="14" class="db-node-icon" />
                      <span class="ns-tree-label">{{ sq.name }}</span>
                    </div>
                  </template>

                  <template v-else>
                    <template
                      v-for="item in namespaceObjects[namespaceKey(entry.key, 'main', 'main')]
                        ?.loaded
                        ? itemsForCategory(
                            namespaceObjects[namespaceKey(entry.key, 'main', 'main')],
                            cat,
                          )
                        : entry.initialTables
                            .filter((it) =>
                              cat === 'tables'
                                ? it.kind === 'table'
                                : cat === 'views'
                                  ? it.kind === 'view'
                                  : false,
                            )
                            .map((it) => ({
                              name: it.name,
                              kind: (it.kind === 'view' ? 'view' : 'table') as 'table' | 'view',
                              estimatedRows: it.estimatedRows,
                            }))"
                      :key="`${cat}:${item.name}`"
                    >
                      <div
                        class="ns-tree-row ns-indent-3"
                        @click="
                          handleObjectPrimaryClick(toAdhocTarget(entry), 'main', 'main', item)
                        "
                        @contextmenu.prevent="
                          openObjectMenu($event, toAdhocTarget(entry), 'main', 'main', item)
                        "
                      >
                        <span
                          v-if="item.kind === 'table'"
                          class="db-chevron"
                          @click.stop="
                            toggleTableExpand(toAdhocTarget(entry), 'main', 'main', item.name)
                          "
                        >
                          <Loader2
                            v-if="
                              tableSubfeatures[tableSubKey(entry.key, 'main', 'main', item.name)]
                                ?.loading
                            "
                            :size="14"
                            class="db-spin"
                          />
                          <ChevronDown
                            v-else-if="
                              isNodeExpanded(
                                tableSubKey(entry.key, 'main', 'main', item.name),
                                false,
                              )
                            "
                            :size="14"
                          />
                          <ChevronRight v-else :size="14" />
                        </span>
                        <Table2 v-if="item.kind === 'table'" :size="14" class="db-node-icon" />
                        <Eye v-else-if="item.kind === 'view'" :size="14" class="db-node-icon" />
                        <KeyRound
                          v-else-if="item.kind === 'index'"
                          :size="14"
                          class="db-node-icon"
                        />
                        <Zap v-else :size="14" class="db-node-icon" />
                        <span class="ns-tree-label db-mono">{{ item.name }}</span>
                        <span
                          v-if="item.estimatedRows !== null && item.estimatedRows !== undefined"
                          class="ns-tree-meta"
                        >
                          {{ item.estimatedRows }}
                        </span>
                        <div class="ns-tree-actions" @click.stop>
                          <button
                            v-if="item.kind === 'table'"
                            type="button"
                            class="db-mini-icon-btn"
                            :aria-label="st('设计表')"
                            @click="
                              emitSchemaAction(toAdhocTarget(entry), 'designTable', {
                                target: toTargetRef(toAdhocTarget(entry), 'main', 'main'),
                                objectName: item.name,
                                objectKind: 'table',
                                initialSubTab: 'columns',
                              })
                            "
                          >
                            <Wrench :size="14" />
                          </button>
                          <button
                            type="button"
                            class="db-mini-icon-btn"
                            :aria-label="st('打开更多操作菜单')"
                            @click="
                              openObjectMenu($event, toAdhocTarget(entry), 'main', 'main', item)
                            "
                          >
                            <MoreHorizontal :size="14" />
                          </button>
                        </div>
                      </div>

                      <!-- SQLite 表节点展开子特性文件夹树 -->
                      <template
                        v-if="
                          item.kind === 'table' &&
                          isNodeExpanded(tableSubKey(entry.key, 'main', 'main', item.name), false)
                        "
                      >
                        <div
                          v-if="
                            tableSubfeatures[tableSubKey(entry.key, 'main', 'main', item.name)]
                              ?.failed
                          "
                          class="db-tree-retry-row"
                        >
                          <span>
                            {{
                              tableSubfeatures[tableSubKey(entry.key, "main", "main", item.name)]
                                ?.errorMessage || st("加载表结构子特性失败")
                            }}
                          </span>
                          <button
                            type="button"
                            class="table-row-action"
                            @click="
                              ensureTableSubfeaturesLoaded(
                                toAdhocTarget(entry),
                                'main',
                                'main',
                                item.name,
                                true,
                              )
                            "
                          >
                            {{ t("重试") }}
                          </button>
                        </div>
                        <template
                          v-else-if="
                            tableSubfeatures[tableSubKey(entry.key, 'main', 'main', item.name)]
                              ?.loaded
                          "
                        >
                          <template
                            v-for="subKind in getTableSubfeatureKinds('sqlite', false)"
                            :key="`${item.name}:${subKind}`"
                          >
                            <div
                              class="ns-tree-row ns-indent-4"
                              @click="
                                emitSchemaAction(toAdhocTarget(entry), 'designTable', {
                                  target: toTargetRef(toAdhocTarget(entry), 'main', 'main'),
                                  objectName: item.name,
                                  objectKind: 'table',
                                  initialSubTab: subKind,
                                })
                              "
                            >
                              <span
                                class="db-chevron"
                                @click.stop="
                                  expandedNodes[
                                    `${tableSubKey(entry.key, 'main', 'main', item.name)}::${subKind}`
                                  ] =
                                    !expandedNodes[
                                      `${tableSubKey(entry.key, 'main', 'main', item.name)}::${subKind}`
                                    ]
                                "
                              >
                                <ChevronDown
                                  v-if="
                                    expandedNodes[
                                      `${tableSubKey(entry.key, 'main', 'main', item.name)}::${subKind}`
                                    ]
                                  "
                                  :size="14"
                                />
                                <ChevronRight v-else :size="14" />
                              </span>
                              <FolderOpen
                                v-if="
                                  expandedNodes[
                                    `${tableSubKey(entry.key, 'main', 'main', item.name)}::${subKind}`
                                  ]
                                "
                                :size="14"
                                class="db-node-icon ns-folder-icon"
                              />
                              <Folder v-else :size="14" class="db-node-icon ns-folder-icon" />
                              <span class="ns-tree-label">{{ subfeatureLabel(subKind) }}</span>
                              <span class="db-count-pill db-tabular">
                                {{
                                  subfeatureItemsSummary(
                                    tableSubfeatures[
                                      tableSubKey(entry.key, "main", "main", item.name)
                                    ]?.ast ?? null,
                                    subKind,
                                  ).length
                                }}
                              </span>
                            </div>

                            <template
                              v-if="
                                expandedNodes[
                                  `${tableSubKey(entry.key, 'main', 'main', item.name)}::${subKind}`
                                ]
                              "
                            >
                              <div
                                v-for="subItem in subfeatureItemsSummary(
                                  tableSubfeatures[
                                    tableSubKey(entry.key, 'main', 'main', item.name)
                                  ]?.ast ?? null,
                                  subKind,
                                )"
                                :key="subItem.key"
                                class="ns-tree-row ns-indent-5"
                                @click="
                                  emitSchemaAction(toAdhocTarget(entry), 'designTable', {
                                    target: toTargetRef(toAdhocTarget(entry), 'main', 'main'),
                                    objectName: item.name,
                                    objectKind: 'table',
                                    initialSubTab: subKind,
                                  })
                                "
                              >
                                <span class="ns-tree-label db-mono">{{ subItem.label }}</span>
                                <span v-if="subItem.badge" class="ns-tree-meta db-mono">
                                  {{ subItem.badge }}
                                </span>
                              </div>
                            </template>
                          </template>
                        </template>
                      </template>
                    </template>
                  </template>
                </template>
              </template>
            </template>
          </div>
        </div>
      </section>

      <!-- 已保存连接档案区（支持连接分组目录折叠 + 生产红/预发橙/开发绿环境警示色） -->
      <section class="db-tree-section" :aria-label="t('已保存连接档案')">
        <header class="db-tree-section-header">
          <span>{{ t("已保存连接") }}</span>
          <span class="db-count-pill db-tabular">{{ filteredConnections.length }}</span>
        </header>

        <div v-if="filteredConnections.length === 0" class="db-sidebar-empty">
          <p v-if="connections.length === 0">
            {{ t("尚未配置数据库连接档案。可点击顶部“新建连接”或“打开 SQLite 文件”。") }}
          </p>
          <p v-else>{{ t("没有匹配搜索条件的连接或表对象。") }}</p>
        </div>

        <template v-for="group in connectionGroups" :key="group.groupKey">
          <div
            v-if="connectionGroups.length > 1 || !group.isUngrouped"
            class="ns-group-header"
            role="button"
            tabindex="0"
            @click="toggleGroup(group.groupKey)"
            @keydown.enter.prevent="toggleGroup(group.groupKey)"
          >
            <ChevronDown v-if="isGroupExpanded(group.groupKey)" :size="14" />
            <ChevronRight v-else :size="14" />
            <FolderOpen v-if="isGroupExpanded(group.groupKey)" :size="14" class="ns-folder-icon" />
            <Folder v-else :size="14" class="ns-folder-icon" />
            <span class="ns-group-title">{{ group.groupName }}</span>
            <span class="db-count-pill db-tabular">{{ group.items.length }}</span>
          </div>

          <template v-if="isGroupExpanded(group.groupKey)">
            <div
              v-for="conn in group.items"
              :key="conn.id"
              class="db-conn-block"
              data-testid="saved-connection-node"
            >
              <div
                class="db-conn-row ns-conn-row-env"
                :class="{ 'is-active': activeTargetKey === `conn:${conn.id}` }"
                :data-env="normalizeEnvColor(conn.envColor)"
                @click="handleConnectionClick(conn)"
              >
                <span class="db-chevron">
                  <Loader2
                    v-if="
                      Boolean(testingIds[conn.id]) ||
                      Boolean(hierarchies[`conn:${conn.id}`]?.loading)
                    "
                    :size="14"
                    class="db-spin"
                  />
                  <template v-else-if="ENGINE_META[conn.engine].isRelational">
                    <ChevronDown v-if="isTargetExpanded(`conn:${conn.id}`)" :size="14" />
                    <ChevronRight v-else :size="14" />
                  </template>
                </span>

                <Database :size="14" class="db-node-icon" />
                <div class="db-conn-meta">
                  <div class="db-conn-title-line">
                    <strong class="db-conn-title">{{ conn.name }}</strong>
                    <span
                      v-if="envColorMeta(normalizeEnvColor(conn.envColor))"
                      class="ns-env-badge"
                      :data-tone="envColorMeta(normalizeEnvColor(conn.envColor))?.tone"
                      :aria-label="envColorMeta(normalizeEnvColor(conn.envColor))?.ariaLabel"
                    >
                      {{ envColorMeta(normalizeEnvColor(conn.envColor))?.shortLabel }}
                    </span>
                    <span class="db-tag" data-tone="info">
                      {{ ENGINE_META[conn.engine].shortLabel }}
                    </span>
                    <span v-if="conn.readOnly" class="db-tag" data-tone="warning">
                      {{ t("只读") }}
                    </span>
                  </div>
                  <small class="db-conn-sub db-mono db-tabular">
                    {{ formatConnectionEndpoint(conn) }}
                  </small>
                  <small
                    v-if="testResults[conn.id]"
                    class="db-test-status db-tabular"
                    :data-ok="testResults[conn.id]?.reachable ? 'true' : 'false'"
                  >
                    {{
                      testResults[conn.id]?.reachable
                        ? t(
                            `连通 (${testResults[conn.id]?.latencyMs ?? 1} ms${testResults[conn.id]?.serverVersion ? ` · ${testResults[conn.id]?.serverVersion}` : ""})`,
                            `Connected (${testResults[conn.id]?.latencyMs ?? 1} ms${testResults[conn.id]?.serverVersion ? ` · ${testResults[conn.id]?.serverVersion}` : ""})`,
                          )
                        : t(
                            `不可达 ${testResults[conn.id]?.message || "连接失败"}`,
                            `Unreachable ${testResults[conn.id]?.message || "Connection failed"}`,
                          )
                    }}
                  </small>
                </div>

                <div class="db-node-actions" @click.stop>
                  <button
                    v-if="conn.engine === 'postgres' || conn.engine === 'mysql'"
                    type="button"
                    class="db-mini-icon-btn"
                    :aria-label="st('服务器会话监控')"
                    @click="
                      emitSchemaAction(toConnectionTarget(conn), 'openMonitor', {
                        target: toTargetRef(toConnectionTarget(conn), conn.database, null),
                      })
                    "
                  >
                    <ShieldAlert :size="14" />
                  </button>
                  <button
                    type="button"
                    class="db-mini-icon-btn"
                    :disabled="Boolean(testingIds[conn.id])"
                    :aria-label="t('测试连接连通性与延迟')"
                    @click="emit('test-connection', conn)"
                  >
                    <Loader2 v-if="testingIds[conn.id]" :size="14" class="db-spin" />
                    <Activity v-else :size="14" />
                  </button>
                  <button
                    v-if="canManage"
                    type="button"
                    class="db-mini-icon-btn"
                    :aria-label="t('编辑连接档案')"
                    @click="emit('edit-connection', conn)"
                  >
                    <Pencil :size="14" />
                  </button>
                  <button
                    v-if="canManage"
                    type="button"
                    class="db-mini-icon-btn is-danger"
                    :aria-label="t('删除连接档案')"
                    @click="emit('delete-connection', conn)"
                  >
                    <Trash2 :size="14" />
                  </button>
                </div>
              </div>

              <!-- 关系型多引擎差异化导航树 -->
              <div
                v-if="ENGINE_META[conn.engine].isRelational && isTargetExpanded(`conn:${conn.id}`)"
                class="db-objects-container"
              >
                <div v-if="hierarchies[`conn:${conn.id}`]?.failed" class="db-tree-retry-row">
                  <span>
                    {{ hierarchies[`conn:${conn.id}`]?.errorMessage || t("未能读取对象列表") }}
                  </span>
                  <button
                    type="button"
                    class="table-row-action"
                    @click="reloadHierarchy(`conn:${conn.id}`)"
                  >
                    {{ t("重试") }}
                  </button>
                </div>

                <template v-else-if="hierarchies[`conn:${conn.id}`]?.data">
                  <template
                    v-for="dbNode in hierarchies[`conn:${conn.id}`]?.data?.databases ?? []"
                    :key="`${conn.id}:db:${dbNode.name}`"
                  >
                    <!-- 数据库层（PG 多库 / MySQL 数据库 / SQLite main） -->
                    <div
                      class="ns-tree-row ns-indent-1"
                      @click="
                        toggleDatabaseNode(toConnectionTarget(conn), dbNode.name, dbNode.schemas)
                      "
                      @contextmenu.prevent="
                        openDatabaseMenu(
                          $event,
                          toConnectionTarget(conn),
                          dbNode.name,
                          dbNode.charset,
                          dbNode.collation,
                        )
                      "
                    >
                      <span class="db-chevron">
                        <Loader2
                          v-if="
                            isDatabaseNodeLoading(
                              `conn:${conn.id}`,
                              toRelationalEngine(conn.engine),
                              dbNode.name,
                              dbNode.schemas,
                            )
                          "
                          :size="14"
                          class="db-spin"
                        />
                        <ChevronDown
                          v-else-if="isNodeExpanded(`conn:${conn.id}::db::${dbNode.name}`, false)"
                          :size="14"
                        />
                        <ChevronRight v-else :size="14" />
                      </span>
                      <Database :size="14" class="db-node-icon" />
                      <span class="ns-tree-label is-strong db-mono">{{ dbNode.name }}</span>
                      <span
                        v-if="conn.engine === 'postgres' && dbNode.schemas.length > 0"
                        class="db-count-pill db-tabular"
                      >
                        {{ dbNode.schemas.length }}
                      </span>
                      <span v-else-if="dbNode.charset" class="ns-tree-meta db-mono">
                        {{ dbNode.charset }}
                      </span>
                      <div class="ns-tree-actions" @click.stop>
                        <button
                          v-if="conn.engine === 'postgres' && !conn.readOnly"
                          type="button"
                          class="db-mini-icon-btn"
                          :aria-label="st('新建模式')"
                          @click="
                            openNamespaceModal(
                              toConnectionTarget(conn),
                              'createSchema',
                              dbNode.name,
                              '',
                            )
                          "
                        >
                          <Plus :size="14" />
                        </button>
                        <button
                          v-else-if="conn.engine === 'mysql' && !conn.readOnly"
                          type="button"
                          class="db-mini-icon-btn"
                          :aria-label="st('新建数据库')"
                          @click="
                            openNamespaceModal(toConnectionTarget(conn), 'createDatabase', '', '')
                          "
                        >
                          <Plus :size="14" />
                        </button>
                        <button
                          type="button"
                          class="db-mini-icon-btn"
                          :aria-label="st('打开更多操作菜单')"
                          @click="
                            openDatabaseMenu(
                              $event,
                              toConnectionTarget(conn),
                              dbNode.name,
                              dbNode.charset,
                              dbNode.collation,
                            )
                          "
                        >
                          <MoreHorizontal :size="14" />
                        </button>
                      </div>
                    </div>

                    <template v-if="isNodeExpanded(`conn:${conn.id}::db::${dbNode.name}`, false)">
                      <!-- PostgreSQL 专属 Schema 文件夹层；MySQL/SQLite 直接进入分类目录 -->
                      <template
                        v-for="schNode in conn.engine === 'postgres'
                          ? dbNode.schemas.length > 0
                            ? dbNode.schemas
                            : [{ name: 'public' }]
                          : [{ name: conn.engine === 'sqlite' ? 'main' : dbNode.name }]"
                        :key="`${conn.id}:${dbNode.name}:sch:${schNode.name}`"
                      >
                        <div
                          v-if="conn.engine === 'postgres'"
                          class="ns-tree-row ns-indent-2"
                          @click="
                            toggleSchemaNode(toConnectionTarget(conn), dbNode.name, schNode.name)
                          "
                          @contextmenu.prevent="
                            openSchemaMenu(
                              $event,
                              toConnectionTarget(conn),
                              dbNode.name,
                              schNode.name,
                            )
                          "
                        >
                          <span class="db-chevron">
                            <Loader2
                              v-if="
                                namespaceObjects[
                                  namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                                ]?.loading
                              "
                              :size="14"
                              class="db-spin"
                            />
                            <ChevronDown
                              v-else-if="
                                isNodeExpanded(
                                  `conn:${conn.id}::db::${dbNode.name}::sch::${schNode.name}`,
                                  false,
                                )
                              "
                              :size="14"
                            />
                            <ChevronRight v-else :size="14" />
                          </span>
                          <FolderOpen
                            v-if="
                              isNodeExpanded(
                                `conn:${conn.id}::db::${dbNode.name}::sch::${schNode.name}`,
                                false,
                              )
                            "
                            :size="14"
                            class="db-node-icon ns-folder-icon"
                          />
                          <Folder v-else :size="14" class="db-node-icon ns-folder-icon" />
                          <span class="ns-tree-label is-strong db-mono">{{ schNode.name }}</span>
                          <span
                            v-if="
                              schemaObjectTotal(`conn:${conn.id}`, dbNode.name, schNode.name) !==
                              null
                            "
                            class="db-count-pill db-tabular"
                          >
                            {{ schemaObjectTotal(`conn:${conn.id}`, dbNode.name, schNode.name) }}
                          </span>
                          <div class="ns-tree-actions" @click.stop>
                            <button
                              type="button"
                              class="db-mini-icon-btn"
                              :aria-label="st('打开逆向ER图')"
                              @click="
                                emitSchemaAction(toConnectionTarget(conn), 'openErDiagram', {
                                  target: toTargetRef(
                                    toConnectionTarget(conn),
                                    dbNode.name,
                                    schNode.name,
                                  ),
                                })
                              "
                            >
                              <Network :size="14" />
                            </button>
                            <button
                              type="button"
                              class="db-mini-icon-btn"
                              :aria-label="st('打开更多操作菜单')"
                              @click="
                                openSchemaMenu(
                                  $event,
                                  toConnectionTarget(conn),
                                  dbNode.name,
                                  schNode.name,
                                )
                              "
                            >
                              <MoreHorizontal :size="14" />
                            </button>
                          </div>
                        </div>

                        <!-- 分类文件夹目录层 -->
                        <template
                          v-if="
                            conn.engine !== 'postgres' ||
                            isNodeExpanded(
                              `conn:${conn.id}::db::${dbNode.name}::sch::${schNode.name}`,
                              false,
                            )
                          "
                        >
                          <div
                            v-if="
                              namespaceObjects[
                                namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                              ]?.failed
                            "
                            class="db-tree-retry-row"
                          >
                            <span>
                              {{
                                namespaceObjects[
                                  namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                                ]?.errorMessage || st("加载对象列表失败")
                              }}
                            </span>
                            <button
                              type="button"
                              class="table-row-action"
                              @click="
                                ensureNamespaceObjectsLoaded(
                                  toConnectionTarget(conn),
                                  dbNode.name,
                                  schNode.name,
                                  true,
                                )
                              "
                            >
                              {{ t("重试") }}
                            </button>
                          </div>

                          <template
                            v-for="cat in getEngineCategoryKeys(toRelationalEngine(conn.engine))"
                            :key="`${conn.id}:${dbNode.name}:${schNode.name}:cat:${cat}`"
                          >
                            <div
                              class="ns-tree-row"
                              :class="conn.engine === 'postgres' ? 'ns-indent-3' : 'ns-indent-2'"
                              @click="
                                toggleCategoryNode(
                                  toConnectionTarget(conn),
                                  dbNode.name,
                                  schNode.name,
                                  cat,
                                )
                              "
                              @contextmenu.prevent="
                                openCategoryMenu(
                                  $event,
                                  toConnectionTarget(conn),
                                  dbNode.name,
                                  schNode.name,
                                  cat,
                                )
                              "
                            >
                              <span class="db-chevron">
                                <Loader2
                                  v-if="
                                    isCategoryNodeLoading(
                                      `conn:${conn.id}`,
                                      dbNode.name,
                                      schNode.name,
                                      cat,
                                      false,
                                    )
                                  "
                                  :size="14"
                                  class="db-spin"
                                />
                                <ChevronDown
                                  v-else-if="
                                    isNodeExpanded(
                                      `${namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)}::cat::${cat}`,
                                      false,
                                    )
                                  "
                                  :size="14"
                                />
                                <ChevronRight v-else :size="14" />
                              </span>
                              <FolderOpen
                                v-if="
                                  isNodeExpanded(
                                    `${namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)}::cat::${cat}`,
                                    false,
                                  )
                                "
                                :size="14"
                                class="db-node-icon ns-folder-icon"
                              />
                              <Folder v-else :size="14" class="db-node-icon ns-folder-icon" />

                              <span class="ns-tree-label">
                                {{ categoryLabel(toRelationalEngine(conn.engine), cat) }}
                              </span>
                              <span class="db-count-pill db-tabular">
                                {{
                                  categoryCount(
                                    namespaceObjects[
                                      namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                                    ],
                                    cat,
                                  )
                                }}
                              </span>
                              <div class="ns-tree-actions" @click.stop>
                                <button
                                  type="button"
                                  class="db-mini-icon-btn"
                                  :aria-label="st('打开更多操作菜单')"
                                  @click="
                                    openCategoryMenu(
                                      $event,
                                      toConnectionTarget(conn),
                                      dbNode.name,
                                      schNode.name,
                                      cat,
                                    )
                                  "
                                >
                                  <MoreHorizontal :size="14" />
                                </button>
                              </div>
                            </div>

                            <!-- 分类下的对象条目 -->
                            <template
                              v-if="
                                isNodeExpanded(
                                  `${namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)}::cat::${cat}`,
                                  false,
                                )
                              "
                            >
                              <!-- 已保存 SQL 查询节点 -->
                              <template v-if="cat === 'queries'">
                                <div
                                  v-for="sq in (
                                    namespaceObjects[
                                      namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                                    ]?.savedQueries ?? []
                                  ).filter(
                                    (q) =>
                                      !normalizedFilter ||
                                      q.name.toLowerCase().includes(normalizedFilter),
                                  )"
                                  :key="sq.id"
                                  class="ns-tree-row"
                                  :class="
                                    conn.engine === 'postgres' ? 'ns-indent-4' : 'ns-indent-3'
                                  "
                                  @click="
                                    emitSchemaAction(toConnectionTarget(conn), 'openSavedQuery', {
                                      target: toTargetRef(
                                        toConnectionTarget(conn),
                                        dbNode.name,
                                        conn.engine === 'postgres' ? schNode.name : dbNode.name,
                                      ),
                                      savedQuery: sq,
                                      objectName: sq.name,
                                    })
                                  "
                                >
                                  <FileCode2 :size="14" class="db-node-icon" />
                                  <span class="ns-tree-label">{{ sq.name }}</span>
                                  <div class="ns-tree-actions" @click.stop>
                                    <button
                                      type="button"
                                      class="db-mini-icon-btn is-danger"
                                      :aria-label="st('删除已保存查询')"
                                      @click="
                                        handleDeleteSavedQuery(
                                          toConnectionTarget(conn),
                                          dbNode.name,
                                          schNode.name,
                                          sq,
                                        )
                                      "
                                    >
                                      <Trash2 :size="14" />
                                    </button>
                                  </div>
                                </div>
                              </template>

                              <!-- 用户 / 角色节点 -->
                              <template v-else-if="cat === 'users'">
                                <div
                                  v-if="
                                    namespaceObjects[
                                      namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                                    ]?.usersFailed
                                  "
                                  class="db-tree-retry-row"
                                >
                                  <span>
                                    {{
                                      namespaceObjects[
                                        namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                                      ]?.usersError || st("加载用户列表失败")
                                    }}
                                  </span>
                                  <button
                                    type="button"
                                    class="table-row-action"
                                    @click="
                                      ensureDatabaseUsersLoaded(
                                        toConnectionTarget(conn),
                                        dbNode.name,
                                        schNode.name,
                                        true,
                                      )
                                    "
                                  >
                                    {{ t("重试") }}
                                  </button>
                                </div>

                                <div
                                  v-for="usr in (
                                    namespaceObjects[
                                      namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                                    ]?.users ?? []
                                  ).filter(
                                    (u) =>
                                      !normalizedFilter ||
                                      u.displayKey.toLowerCase().includes(normalizedFilter),
                                  )"
                                  :key="usr.displayKey"
                                  class="ns-tree-row"
                                  :class="
                                    conn.engine === 'postgres' ? 'ns-indent-4' : 'ns-indent-3'
                                  "
                                  @click="
                                    emitSchemaAction(toConnectionTarget(conn), 'designUser', {
                                      target: toTargetRef(
                                        toConnectionTarget(conn),
                                        dbNode.name,
                                        conn.engine === 'postgres' ? schNode.name : dbNode.name,
                                      ),
                                      objectName: usr.username,
                                      userHost: usr.host ?? null,
                                      objectKind: 'user',
                                    })
                                  "
                                >
                                  <Users :size="14" class="db-node-icon" />
                                  <span class="ns-tree-label db-mono">{{ usr.displayKey }}</span>
                                  <span v-if="usr.isSuperuser" class="ns-tree-meta">SUPER</span>
                                </div>
                              </template>

                              <!-- 表 / 视图 / 物化视图 / 函数 / 过程 / 事件 / 序列 / 类型 / 索引 / 触发器 -->
                              <template v-else>
                                <template
                                  v-for="obj in itemsForCategory(
                                    namespaceObjects[
                                      namespaceKey(`conn:${conn.id}`, dbNode.name, schNode.name)
                                    ],
                                    cat,
                                  )"
                                  :key="`${obj.kind}:${obj.name}:${obj.argumentSignature ?? ''}`"
                                >
                                  <div
                                    class="ns-tree-row"
                                    :class="
                                      conn.engine === 'postgres' ? 'ns-indent-4' : 'ns-indent-3'
                                    "
                                    :title="obj.comment || obj.name"
                                    @click="
                                      handleObjectPrimaryClick(
                                        toConnectionTarget(conn),
                                        dbNode.name,
                                        schNode.name,
                                        obj,
                                      )
                                    "
                                    @contextmenu.prevent="
                                      openObjectMenu(
                                        $event,
                                        toConnectionTarget(conn),
                                        dbNode.name,
                                        schNode.name,
                                        obj,
                                      )
                                    "
                                  >
                                    <span
                                      v-if="obj.kind === 'table'"
                                      class="db-chevron"
                                      @click.stop="
                                        toggleTableExpand(
                                          toConnectionTarget(conn),
                                          dbNode.name,
                                          schNode.name,
                                          obj.name,
                                        )
                                      "
                                    >
                                      <Loader2
                                        v-if="
                                          tableSubfeatures[
                                            tableSubKey(
                                              `conn:${conn.id}`,
                                              dbNode.name,
                                              schNode.name,
                                              obj.name,
                                            )
                                          ]?.loading
                                        "
                                        :size="14"
                                        class="db-spin"
                                      />
                                      <ChevronDown
                                        v-else-if="
                                          isNodeExpanded(
                                            tableSubKey(
                                              `conn:${conn.id}`,
                                              dbNode.name,
                                              schNode.name,
                                              obj.name,
                                            ),
                                            false,
                                          )
                                        "
                                        :size="14"
                                      />
                                      <ChevronRight v-else :size="14" />
                                    </span>

                                    <Table2
                                      v-if="obj.kind === 'table'"
                                      :size="14"
                                      class="db-node-icon"
                                    />
                                    <Eye
                                      v-else-if="obj.kind === 'view'"
                                      :size="14"
                                      class="db-node-icon"
                                    />
                                    <Layers
                                      v-else-if="obj.kind === 'materializedView'"
                                      :size="14"
                                      class="db-node-icon"
                                    />
                                    <Code2
                                      v-else-if="
                                        obj.kind === 'function' || obj.kind === 'procedure'
                                      "
                                      :size="14"
                                      class="db-node-icon"
                                    />
                                    <Clock
                                      v-else-if="obj.kind === 'event'"
                                      :size="14"
                                      class="db-node-icon"
                                    />
                                    <Hash
                                      v-else-if="obj.kind === 'sequence'"
                                      :size="14"
                                      class="db-node-icon"
                                    />
                                    <Sparkles
                                      v-else-if="obj.kind === 'type'"
                                      :size="14"
                                      class="db-node-icon"
                                    />
                                    <KeyRound
                                      v-else-if="obj.kind === 'index'"
                                      :size="14"
                                      class="db-node-icon"
                                    />
                                    <Zap v-else :size="14" class="db-node-icon" />

                                    <span class="ns-tree-label db-mono">
                                      {{ obj.name
                                      }}{{
                                        obj.argumentSignature ? `(${obj.argumentSignature})` : ""
                                      }}
                                    </span>
                                    <span
                                      v-if="
                                        obj.estimatedRows !== null &&
                                        obj.estimatedRows !== undefined
                                      "
                                      class="ns-tree-meta"
                                    >
                                      {{ obj.estimatedRows }}
                                    </span>

                                    <div class="ns-tree-actions" @click.stop>
                                      <button
                                        v-if="
                                          obj.kind === 'table' ||
                                          obj.kind === 'view' ||
                                          obj.kind === 'materializedView'
                                        "
                                        type="button"
                                        class="db-mini-icon-btn"
                                        :aria-label="t('浏览表数据')"
                                        @click="
                                          handleObjectPrimaryClick(
                                            toConnectionTarget(conn),
                                            dbNode.name,
                                            schNode.name,
                                            obj,
                                          )
                                        "
                                      >
                                        <FileSpreadsheet :size="14" />
                                      </button>
                                      <button
                                        v-if="obj.kind === 'table'"
                                        type="button"
                                        class="db-mini-icon-btn"
                                        :aria-label="st('设计表')"
                                        @click="
                                          emitSchemaAction(
                                            toConnectionTarget(conn),
                                            'designTable',
                                            {
                                              target: toTargetRef(
                                                toConnectionTarget(conn),
                                                dbNode.name,
                                                conn.engine === 'postgres'
                                                  ? schNode.name
                                                  : conn.engine === 'sqlite'
                                                    ? 'main'
                                                    : dbNode.name,
                                              ),
                                              objectName: obj.name,
                                              objectKind: 'table',
                                              initialSubTab: 'columns',
                                            },
                                          )
                                        "
                                      >
                                        <Wrench :size="14" />
                                      </button>
                                      <button
                                        v-else-if="
                                          obj.kind === 'view' || obj.kind === 'materializedView'
                                        "
                                        type="button"
                                        class="db-mini-icon-btn"
                                        :aria-label="st('设计视图')"
                                        @click="
                                          emitSchemaAction(toConnectionTarget(conn), 'designView', {
                                            target: toTargetRef(
                                              toConnectionTarget(conn),
                                              dbNode.name,
                                              conn.engine === 'postgres'
                                                ? schNode.name
                                                : conn.engine === 'sqlite'
                                                  ? 'main'
                                                  : dbNode.name,
                                            ),
                                            objectName: obj.name,
                                            objectKind: obj.kind,
                                          })
                                        "
                                      >
                                        <Wrench :size="14" />
                                      </button>
                                      <button
                                        type="button"
                                        class="db-mini-icon-btn"
                                        :aria-label="st('打开更多操作菜单')"
                                        @click="
                                          openObjectMenu(
                                            $event,
                                            toConnectionTarget(conn),
                                            dbNode.name,
                                            schNode.name,
                                            obj,
                                          )
                                        "
                                      >
                                        <MoreHorizontal :size="14" />
                                      </button>
                                    </div>
                                  </div>

                                  <!-- 表节点展开下钻子特性文件夹树 -->
                                  <template
                                    v-if="
                                      obj.kind === 'table' &&
                                      isNodeExpanded(
                                        tableSubKey(
                                          `conn:${conn.id}`,
                                          dbNode.name,
                                          schNode.name,
                                          obj.name,
                                        ),
                                        false,
                                      )
                                    "
                                  >
                                    <div
                                      v-if="
                                        tableSubfeatures[
                                          tableSubKey(
                                            `conn:${conn.id}`,
                                            dbNode.name,
                                            schNode.name,
                                            obj.name,
                                          )
                                        ]?.failed
                                      "
                                      class="db-tree-retry-row"
                                    >
                                      <span>
                                        {{
                                          tableSubfeatures[
                                            tableSubKey(
                                              `conn:${conn.id}`,
                                              dbNode.name,
                                              schNode.name,
                                              obj.name,
                                            )
                                          ]?.errorMessage || st("加载表结构子特性失败")
                                        }}
                                      </span>
                                      <button
                                        type="button"
                                        class="table-row-action"
                                        @click="
                                          ensureTableSubfeaturesLoaded(
                                            toConnectionTarget(conn),
                                            dbNode.name,
                                            schNode.name,
                                            obj.name,
                                            true,
                                          )
                                        "
                                      >
                                        {{ t("重试") }}
                                      </button>
                                    </div>
                                    <template
                                      v-else-if="
                                        tableSubfeatures[
                                          tableSubKey(
                                            `conn:${conn.id}`,
                                            dbNode.name,
                                            schNode.name,
                                            obj.name,
                                          )
                                        ]?.loaded
                                      "
                                    >
                                      <template
                                        v-for="subKind in getTableSubfeatureKinds(
                                          toRelationalEngine(conn.engine),
                                          Boolean(
                                            tableSubfeatures[
                                              tableSubKey(
                                                `conn:${conn.id}`,
                                                dbNode.name,
                                                schNode.name,
                                                obj.name,
                                              )
                                            ]?.ast?.partitions.strategy ||
                                            (tableSubfeatures[
                                              tableSubKey(
                                                `conn:${conn.id}`,
                                                dbNode.name,
                                                schNode.name,
                                                obj.name,
                                              )
                                            ]?.ast?.partitions.items.length ?? 0) > 0,
                                          ),
                                        )"
                                        :key="`${obj.name}:sub:${subKind}`"
                                      >
                                        <div
                                          class="ns-tree-row"
                                          :class="
                                            conn.engine === 'postgres'
                                              ? 'ns-indent-5'
                                              : 'ns-indent-4'
                                          "
                                          @click="
                                            emitSchemaAction(
                                              toConnectionTarget(conn),
                                              'designTable',
                                              {
                                                target: toTargetRef(
                                                  toConnectionTarget(conn),
                                                  dbNode.name,
                                                  conn.engine === 'postgres'
                                                    ? schNode.name
                                                    : conn.engine === 'sqlite'
                                                      ? 'main'
                                                      : dbNode.name,
                                                ),
                                                objectName: obj.name,
                                                objectKind: 'table',
                                                initialSubTab: subKind,
                                              },
                                            )
                                          "
                                        >
                                          <span
                                            class="db-chevron"
                                            @click.stop="
                                              expandedNodes[
                                                `${tableSubKey(`conn:${conn.id}`, dbNode.name, schNode.name, obj.name)}::${subKind}`
                                              ] =
                                                !expandedNodes[
                                                  `${tableSubKey(`conn:${conn.id}`, dbNode.name, schNode.name, obj.name)}::${subKind}`
                                                ]
                                            "
                                          >
                                            <ChevronDown
                                              v-if="
                                                expandedNodes[
                                                  `${tableSubKey(`conn:${conn.id}`, dbNode.name, schNode.name, obj.name)}::${subKind}`
                                                ]
                                              "
                                              :size="14"
                                            />
                                            <ChevronRight v-else :size="14" />
                                          </span>
                                          <FolderOpen
                                            v-if="
                                              expandedNodes[
                                                `${tableSubKey(`conn:${conn.id}`, dbNode.name, schNode.name, obj.name)}::${subKind}`
                                              ]
                                            "
                                            :size="14"
                                            class="db-node-icon ns-folder-icon"
                                          />
                                          <Folder
                                            v-else
                                            :size="14"
                                            class="db-node-icon ns-folder-icon"
                                          />

                                          <span class="ns-tree-label">
                                            {{ subfeatureLabel(subKind) }}
                                          </span>
                                          <span class="db-count-pill db-tabular">
                                            {{
                                              subfeatureItemsSummary(
                                                tableSubfeatures[
                                                  tableSubKey(
                                                    `conn:${conn.id}`,
                                                    dbNode.name,
                                                    schNode.name,
                                                    obj.name,
                                                  )
                                                ]?.ast ?? null,
                                                subKind,
                                              ).length
                                            }}
                                          </span>
                                        </div>

                                        <!-- 子特性具体条目展开列表 -->
                                        <template
                                          v-if="
                                            expandedNodes[
                                              `${tableSubKey(`conn:${conn.id}`, dbNode.name, schNode.name, obj.name)}::${subKind}`
                                            ]
                                          "
                                        >
                                          <div
                                            v-for="subItem in subfeatureItemsSummary(
                                              tableSubfeatures[
                                                tableSubKey(
                                                  `conn:${conn.id}`,
                                                  dbNode.name,
                                                  schNode.name,
                                                  obj.name,
                                                )
                                              ]?.ast ?? null,
                                              subKind,
                                            )"
                                            :key="subItem.key"
                                            class="ns-tree-row"
                                            :class="
                                              conn.engine === 'postgres'
                                                ? 'ns-indent-6'
                                                : 'ns-indent-5'
                                            "
                                            @click="
                                              emitSchemaAction(
                                                toConnectionTarget(conn),
                                                'designTable',
                                                {
                                                  target: toTargetRef(
                                                    toConnectionTarget(conn),
                                                    dbNode.name,
                                                    conn.engine === 'postgres'
                                                      ? schNode.name
                                                      : conn.engine === 'sqlite'
                                                        ? 'main'
                                                        : dbNode.name,
                                                  ),
                                                  objectName: obj.name,
                                                  objectKind: 'table',
                                                  initialSubTab: subKind,
                                                },
                                              )
                                            "
                                          >
                                            <span class="ns-tree-label db-mono">
                                              {{ subItem.label }}
                                            </span>
                                            <span v-if="subItem.badge" class="ns-tree-meta db-mono">
                                              {{ subItem.badge }}
                                            </span>
                                          </div>
                                        </template>
                                      </template>
                                    </template>
                                  </template>
                                </template>
                              </template>
                            </template>
                          </template>
                        </template>
                      </template>
                    </template>
                  </template>
                </template>
              </div>
            </div>
          </template>
        </template>
      </section>
    </div>

    <!-- 键盘可访问上下文动作浮层 -->
    <Teleport to="body">
      <div
        v-if="contextMenu.open"
        class="ns-context-backdrop"
        @click="closeContextMenu"
        @contextmenu.prevent="closeContextMenu"
      >
        <div
          ref="menuElRef"
          role="menu"
          class="ns-context-menu"
          :aria-label="st('对象操作菜单')"
          :style="{ left: `${contextMenu.x}px`, top: `${contextMenu.y}px` }"
          @click.stop
          @keydown="handleMenuKeydown"
        >
          <template v-for="entry in contextMenu.items" :key="entry.id">
            <div v-if="entry.divider" role="separator" class="ns-context-divider" />
            <button
              v-else
              type="button"
              role="menuitem"
              class="ns-context-item"
              :class="{ 'is-danger': entry.danger }"
              :disabled="entry.disabled"
              @click="
                () => {
                  const fn = entry.run;
                  closeContextMenu();
                  fn?.();
                }
              "
            >
              <Play v-if="entry.icon === 'open'" :size="14" />
              <Wrench v-else-if="entry.icon === 'design' || entry.icon === 'wrench'" :size="14" />
              <Plus v-else-if="entry.icon === 'plus'" :size="14" />
              <Copy v-else-if="entry.icon === 'copy'" :size="14" />
              <Pencil v-else-if="entry.icon === 'rename'" :size="14" />
              <Trash2 v-else-if="entry.icon === 'trash'" :size="14" />
              <Download v-else-if="entry.icon === 'download'" :size="14" />
              <Upload v-else-if="entry.icon === 'upload'" :size="14" />
              <FileCode2 v-else-if="entry.icon === 'sql'" :size="14" />
              <Network v-else-if="entry.icon === 'er'" :size="14" />
              <ShieldAlert v-else-if="entry.icon === 'monitor'" :size="14" />
              <GitCompareArrows v-else-if="entry.icon === 'sync'" :size="14" />
              <RefreshCw v-else :size="14" />
              <span>{{ entry.label }}</span>
            </button>
          </template>
        </div>
      </div>
    </Teleport>

    <!-- 库 / 模式管理 FormModal -->
    <FormModal
      :open="nsModal.open"
      :busy="nsModal.busy"
      :maximizable="false"
      :show-reset="false"
      :title="nsModalTitle"
      :confirm-text="st('执行操作')"
      @cancel="nsModal.open = false"
      @confirm="submitNamespaceModal"
    >
      <div class="db-compact-modal-stack">
        <label class="db-field">
          <span>
            {{ nsModal.action.includes("Schema") ? st("模式名称") : st("数据库名称") }}
          </span>
          <input
            v-model="nsModal.name"
            type="text"
            class="db-mono"
            :readonly="
              nsModal.action === 'dropDatabase' ||
              nsModal.action === 'dropSchema' ||
              nsModal.action === 'alterDatabase' ||
              nsModal.action === 'renameSchema'
            "
          />
        </label>

        <label v-if="nsModal.action === 'renameSchema'" class="db-field">
          <span>{{ st("新名称") }}</span>
          <input v-model="nsModal.newName" type="text" class="db-mono" />
        </label>

        <label
          v-if="
            nsModal.target?.engine === 'postgres' &&
            (nsModal.action === 'createDatabase' || nsModal.action === 'createSchema')
          "
          class="db-field"
        >
          <span>{{ st("所有者") }}</span>
          <input v-model="nsModal.owner" type="text" class="db-mono" />
        </label>

        <template
          v-if="
            nsModal.target?.engine === 'mysql' &&
            (nsModal.action === 'createDatabase' || nsModal.action === 'alterDatabase')
          "
        >
          <div class="db-two-col-inline">
            <label class="db-field">
              <span>{{ st("字符集") }}</span>
              <select
                v-model="nsModal.charset"
                @change="nsModal.collation = availableCollations[0] ?? ''"
              >
                <option v-for="cs in MYSQL_CHARSETS" :key="cs" :value="cs">{{ cs }}</option>
              </select>
            </label>
            <label class="db-field">
              <span>{{ st("排序规则") }}</span>
              <select v-model="nsModal.collation">
                <option v-for="col in availableCollations" :key="col" :value="col">
                  {{ col }}
                </option>
              </select>
            </label>
          </div>
        </template>

        <label
          v-if="nsModal.action === 'dropSchema' && nsModal.target?.engine === 'postgres'"
          class="square-switch-row"
        >
          <input v-model="nsModal.cascade" type="checkbox" class="square-switch-input" />
          <strong>{{ nsModal.cascade ? t("已开启") : t("已关闭") }}</strong>
          <span>{{ st("级联删除依赖对象 (CASCADE)") }}</span>
        </label>

        <div class="db-field">
          <div class="db-redis-keys-controls">
            <span>{{ st("SQL 预览") }}</span>
            <button type="button" class="button db-toolbar-btn" @click="refreshNamespacePreview">
              {{ st("预览SQL") }}
            </button>
          </div>
          <pre v-if="nsModal.previewSql" class="db-confirm-preview db-mono">{{
            nsModal.previewSql
          }}</pre>
        </div>
      </div>
    </FormModal>

    <!-- 表维护操作 FormModal -->
    <FormModal
      :open="maintainModal.open"
      :busy="maintainModal.busy"
      :maximizable="false"
      :show-reset="false"
      :title="maintainModalTitle"
      :confirm-text="st('执行操作')"
      @cancel="maintainModal.open = false"
      @confirm="submitMaintainModal"
    >
      <div class="db-compact-modal-stack">
        <label class="db-field">
          <span>{{ st("目标表名称") }}</span>
          <input :value="maintainModal.table" type="text" class="db-mono" readonly />
        </label>

        <label v-if="maintainNeedsTargetName" class="db-field">
          <span>
            {{ maintainModal.action === "rename" ? st("新名称") : st("副本表名称") }}
          </span>
          <input
            v-model="maintainModal.targetName"
            type="text"
            class="db-mono"
            @change="refreshMaintainPreview"
          />
        </label>

        <label
          v-if="
            (maintainModal.action === 'drop' || maintainModal.action === 'truncate') &&
            maintainModal.target?.engine === 'postgres'
          "
          class="square-switch-row"
        >
          <input
            v-model="maintainModal.cascade"
            type="checkbox"
            class="square-switch-input"
            @change="refreshMaintainPreview"
          />
          <strong>{{ maintainModal.cascade ? t("已开启") : t("已关闭") }}</strong>
          <span>{{ st("级联删除依赖对象 (CASCADE)") }}</span>
        </label>

        <label v-if="maintainModal.action === 'refreshMaterializedView'" class="square-switch-row">
          <input
            v-model="maintainModal.concurrently"
            type="checkbox"
            class="square-switch-input"
            @change="refreshMaintainPreview"
          />
          <strong>{{ maintainModal.concurrently ? t("已开启") : t("已关闭") }}</strong>
          <span>{{ st("并发刷新 (CONCURRENTLY)") }}</span>
        </label>

        <div class="db-field">
          <span>{{ st("SQL 预览") }}</span>
          <pre class="db-confirm-preview db-mono">{{ maintainModal.previewSql }}</pre>
        </div>
      </div>
    </FormModal>

    <SchemaLocalConfirmModal :state="promptState" @approve="approvePrompt" @cancel="cancelPrompt" />
  </aside>
</template>
