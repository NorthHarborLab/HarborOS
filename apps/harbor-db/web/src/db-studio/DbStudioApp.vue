<script setup lang="ts">
import {
  createDesktopClient,
  useAppFeedback,
  useAppLoading,
  type DesktopDbTarget,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import AppLoadingOverlay from "@mistyberry/desktop-sdk/ui/AppLoadingOverlay.vue";
import AppPageTransition from "@mistyberry/desktop-sdk/ui/AppPageTransition.vue";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { createDbStudioApi } from "./api";
import AdhocSqliteModal from "./components/AdhocSqliteModal.vue";
import ConnectionFormModal from "./components/ConnectionFormModal.vue";
import DbActivityRail from "./components/DbActivityRail.vue";
import DbOpenTabsSidebarPane from "./components/DbOpenTabsSidebarPane.vue";
import DbQueriesSidebarPane from "./components/DbQueriesSidebarPane.vue";
import DbToolsSidebarPane from "./components/DbToolsSidebarPane.vue";
import DbTopToolbar from "./components/DbTopToolbar.vue";
import DeleteConnectionModal from "./components/DeleteConnectionModal.vue";
import RedisWorkspace from "./components/RedisWorkspace.vue";
import RelationalWorkspace from "./components/RelationalWorkspace.vue";
import WriteConfirmModal from "./components/WriteConfirmModal.vue";
import {
  AUTO_COLLAPSE_WIDTH,
  DEFAULT_SIDEBAR_WIDTH,
  ENGINE_META,
  ENV_COLOR_OPTIONS,
  MAX_SIDEBAR_WIDTH,
  MIN_SIDEBAR_WIDTH,
  SIDEBAR_ACTIVITY_STORAGE_KEY,
  SIDEBAR_COLLAPSED_STORAGE_KEY,
  SIDEBAR_WIDTH_STORAGE_KEY,
} from "./definitions/constants";
import type {
  ActiveDbTarget,
  AdhocSqliteEntry,
  ConnectionFormDraft,
  DbSidebarActivityId,
  DesktopDbCellValue,
  DesktopDbConnection,
  DesktopDbConnectionInput,
  DesktopDbConnectionTestResult,
  DesktopDbObjectItem,
  ErDiagramTab,
  RedisWorkspaceTabMode,
  RelationalWorkspaceTab,
  SqlQueryTab,
  TableBrowseTab,
  TableDesignerTab,
  UserPrivilegeDesignerTab,
  WriteConfirmationRequest,
} from "./definitions/types";
import {
  createDataWorkbenchApi,
  type ForeignKeyDrilldownEvent,
  type QueryHistoryItem,
  type RichTableColumnMeta,
  type SavedQueryItem,
  type SqlCatalogSchemaContext,
  type SqlCatalogTableItem,
} from "./features/data";
import {
  createSchemaApi,
  ImportExportWizardModal,
  NavicatObjectTree,
  toRelationalEngine,
  type CatalogHydratedEvent,
  type ExportFormat,
  type NavicatTreeActionEvent,
  type RelationalDbEngine,
  type RoutineKind,
  type RunConfirmedWriteFn,
  type SchemaTargetRef,
  type SqlDumpMode,
  type TableDesignerSubTab,
  type WizardInitialMode,
} from "./features/schema";
import {
  createEmptyConnectionDraft,
  draftFromConnection,
  normalizeConnectionEnvColor,
} from "./helpers/connectionForm";
import { resolveOpenSqliteFileIntent } from "./helpers/intentAndPaths";
import { disposeSqlMonacoThemeObserver } from "./helpers/monacoSetup";
import { buildSelectSqlTemplate, quoteSqlIdentifier } from "./helpers/sqlGenerator";
import { executeWithWriteConfirmation } from "./helpers/writeConfirmation";
import { locale as currentLocale, t } from "./locale";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const feedback = useAppFeedback(client);
const loading = useAppLoading({ delayMs: 100 });
const api = createDbStudioApi(client);
const dataApi = createDataWorkbenchApi(client);
const schemaApi = createSchemaApi(client);

const rootRef = ref<HTMLElement>();
const ready = ref(false);
let stopCommands: (() => void) | undefined;
let stopIntents: (() => void) | undefined;
let stopLocale: (() => void) | undefined;
let stopWindowOpenedWatch: (() => void) | undefined;
let rootResizeObserver: ResizeObserver | undefined;
let pendingScript: string | undefined;

const connections = ref<DesktopDbConnection[]>([]);
const adhocFiles = ref<AdhocSqliteEntry[]>([]);
const activeTargetKey = ref<string | null>(null);

const testResults = reactive<Record<string, DesktopDbConnectionTestResult>>({});
const testingIds = reactive<Record<string, boolean>>({});
const availableDatabasesByTarget = reactive<Record<string, string[]>>({});
const availableSchemasByTarget = reactive<Record<string, string[]>>({});
const schemaContextByTarget = reactive<Record<string, SqlCatalogSchemaContext>>({});

const autocompleteColumnsCache = new Map<string, Record<string, RichTableColumnMeta[]>>();
const autocompleteInFlight = new Map<string, Promise<void>>();

const tabs = ref<RelationalWorkspaceTab[]>([]);
const activeTabId = ref<string | null>(null);
const busyTabIds = reactive<Record<string, boolean>>({});
const dirtyTabIds = reactive<Record<string, boolean>>({});
let tabSeq = 0;

const redisTabMode = ref<RedisWorkspaceTabMode>("keys");
const redisWorkspaceRef = ref<{ reloadWorkspace: () => Promise<void> }>();
const relationalWorkspaceRef = ref<{
  confirmBeforeCloseTab: (tabId: string) => Promise<boolean>;
}>();
const sidebarRef = ref<{
  setTargetExpanded: (key: string, value: boolean) => void;
  reloadHierarchy: (targetKey?: string) => Promise<void>;
}>();
const queriesSidebarRef = ref<{
  reload: () => Promise<void>;
}>();

const activeSidebarActivity = ref<DbSidebarActivityId>("explorer");
const sidebarCollapsed = ref(false);
let manualCollapseOverride: boolean | undefined;
const sidebarWidth = ref(DEFAULT_SIDEBAR_WIDTH);
let activeResizePointerId: number | undefined;
let resizeStartX = 0;
let resizeStartWidth = DEFAULT_SIDEBAR_WIDTH;

const refreshBusy = ref(false);

const connModalOpen = ref(false);
const connModalEditing = ref(false);
const connModalBusy = ref(false);
const connModalInitial = ref<ConnectionFormDraft>(createEmptyConnectionDraft());

const deleteModalOpen = ref(false);
const deleteModalBusy = ref(false);
const deleteTarget = ref<DesktopDbConnection | null>(null);

const adhocModalOpen = ref(false);
const adhocModalBusy = ref(false);

const writeConfirmOpen = ref(false);
const writeConfirmBusy = ref(false);
const writeConfirmRequest = ref<WriteConfirmationRequest | null>(null);
let pendingWriteResolver: ((approved: boolean) => void) | null = null;

const wizardState = reactive<{
  open: boolean;
  targetKey: string;
  engine: RelationalDbEngine;
  target: SchemaTargetRef;
  targetLabel: string;
  mode: WizardInitialMode;
  initialTable: string | null;
  initialSqlDumpMode: SqlDumpMode;
  initialFormat: ExportFormat;
  availableTables: string[];
  readOnly: boolean;
}>({
  open: false,
  targetKey: "",
  engine: "postgres",
  target: {},
  targetLabel: "",
  mode: "export",
  initialTable: null,
  initialSqlDumpMode: "both",
  initialFormat: "csv",
  availableTables: [],
  readOnly: true,
});

function notify(message: string, kind: "success" | "error" | "warning" | "info" = "success"): void {
  if (kind === "error") {
    void feedback.tip.error(message);
  } else if (kind === "warning") {
    void feedback.tip.warning(message);
  } else if (kind === "info") {
    void feedback.tip.info(message);
  } else {
    void feedback.tip.success(message);
  }
}

const activeTarget = computed<ActiveDbTarget | null>(() => {
  const key = activeTargetKey.value;
  if (!key) return null;
  return resolveTargetByKey(key);
});

const activeTab = computed<RelationalWorkspaceTab | null>(
  () => tabs.value.find((tab) => tab.id === activeTabId.value) ?? tabs.value[0] ?? null,
);

const dirtyTabsCount = computed<number>(
  () => Object.keys(dirtyTabIds).filter((id) => dirtyTabIds[id]).length,
);

const toolbarActiveDatabase = computed<string | null>(() => {
  const target = activeTarget.value;
  if (!target || target.engine === "redis") return null;
  const tab = activeTab.value;
  if (tab && tab.targetKey === target.key) {
    if (tab.kind === "sql" || tab.kind === "browse") {
      if (tab.database) return tab.database;
    } else if (
      tab.kind === "table-designer" ||
      tab.kind === "view-designer" ||
      tab.kind === "routine-designer" ||
      tab.kind === "user-designer" ||
      tab.kind === "er-diagram" ||
      tab.kind === "server-monitor"
    ) {
      if (tab.target.database) return tab.target.database;
    }
  }
  return (
    schemaContextByTarget[target.key]?.activeDatabase ??
    (target.kind === "connection" ? target.connection.database : "main") ??
    null
  );
});

const toolbarActiveSchema = computed<string | null>(() => {
  const target = activeTarget.value;
  if (!target || target.engine !== "postgres") return null;
  const tab = activeTab.value;
  if (tab && tab.targetKey === target.key) {
    if (tab.kind === "sql" || tab.kind === "browse" || tab.kind === "structure") {
      if (tab.schema) return tab.schema;
    } else if (
      tab.kind === "table-designer" ||
      tab.kind === "view-designer" ||
      tab.kind === "routine-designer" ||
      tab.kind === "user-designer" ||
      tab.kind === "er-diagram"
    ) {
      if (tab.target.schema) return tab.target.schema;
    }
  }
  return schemaContextByTarget[target.key]?.activeSchema ?? "public";
});

const hasRelationalTarget = computed<boolean>(
  () =>
    adhocFiles.value.length > 0 ||
    connections.value.some((conn) => ENGINE_META[conn.engine].isRelational),
);

const workspaceViewKey = computed<string>(() => {
  if (activeTarget.value?.kind === "connection" && activeTarget.value.engine === "redis") {
    return `redis:${activeTarget.value.connectionId}`;
  }
  return tabs.value.length > 0 ? "relational-tabs" : "relational-empty";
});

function resolveTargetByKey(key: string): ActiveDbTarget | null {
  if (key.startsWith("conn:")) {
    const id = key.slice(5);
    const conn = connections.value.find((c) => c.id === id);
    if (!conn) return null;
    return {
      kind: "connection",
      key,
      connectionId: conn.id,
      name: conn.name,
      engine: conn.engine,
      readOnly: conn.readOnly,
      connection: conn,
    };
  }
  const adhoc = adhocFiles.value.find((entry) => entry.key === key);
  if (!adhoc) return null;
  return {
    kind: "adhoc-sqlite",
    key: adhoc.key,
    filePath: adhoc.filePath,
    fileName: adhoc.fileName,
    sizeBytes: adhoc.sizeBytes,
    writableByProcess: adhoc.writableByProcess,
    existingConnectionId: adhoc.existingConnectionId,
    engine: "sqlite",
    readOnly: true,
  };
}

function resolveFirstRelationalTarget(): ActiveDbTarget | null {
  if (activeTarget.value && ENGINE_META[activeTarget.value.engine].isRelational) {
    return activeTarget.value;
  }
  const firstRelConn = connections.value.find((c) => ENGINE_META[c.engine].isRelational);
  if (firstRelConn) {
    return resolveTargetByKey(`conn:${firstRelConn.id}`);
  }
  const firstAdhoc = adhocFiles.value[0];
  if (firstAdhoc) {
    return resolveTargetByKey(firstAdhoc.key);
  }
  return null;
}

function toDbTarget(target: ActiveDbTarget): DesktopDbTarget {
  return target.kind === "connection"
    ? { connectionId: target.connectionId }
    : { sqliteFilePath: target.filePath };
}

function toSchemaTarget(
  target: ActiveDbTarget,
  database?: string | null,
  schema?: string | null,
): SchemaTargetRef {
  if (target.kind === "connection") {
    const defaultDb = database ?? target.connection.database ?? null;
    const defaultSchema =
      schema ?? (target.engine === "postgres" ? "public" : (defaultDb ?? undefined)) ?? null;
    return {
      connectionId: target.connectionId,
      database: defaultDb,
      schema: defaultSchema,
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

function targetDisplayLabelWithEnv(target: ActiveDbTarget | null, fallbackLabel: string): string {
  if (!target || target.kind !== "connection") return fallbackLabel;
  const envColor = normalizeConnectionEnvColor(target.connection.envColor);
  if (envColor === "none") return target.name;
  const badge = ENV_COLOR_OPTIONS.find((item) => item.value === envColor)?.badgeLabel;
  return badge ? `[${badge}] ${target.name}` : target.name;
}

function setSidebarCollapsed(next: boolean, manual = true): void {
  sidebarCollapsed.value = next;
  if (manual) {
    manualCollapseOverride = next;
    void client.storage
      .set(SIDEBAR_COLLAPSED_STORAGE_KEY, next ? "1" : "0", { ttlMs: null })
      .catch(() => undefined);
  }
}

function handleToggleActivity(activity: DbSidebarActivityId): void {
  if (!sidebarCollapsed.value && activeSidebarActivity.value === activity) {
    setSidebarCollapsed(true, true);
    return;
  }
  activeSidebarActivity.value = activity;
  setSidebarCollapsed(false, true);
  void client.storage
    .set(SIDEBAR_ACTIVITY_STORAGE_KEY, activity, { ttlMs: null })
    .catch(() => undefined);
  if (activity === "queries") {
    void nextTick(() => {
      void queriesSidebarRef.value?.reload();
    });
  }
}

async function hydrateSidebarState(): Promise<void> {
  try {
    const [widthEntry, collapsedEntry, activityEntry] = await Promise.all([
      client.storage.get<string | number>(SIDEBAR_WIDTH_STORAGE_KEY),
      client.storage.get<string>(SIDEBAR_COLLAPSED_STORAGE_KEY),
      client.storage.get<string>(SIDEBAR_ACTIVITY_STORAGE_KEY),
    ]);
    const val = Number(widthEntry?.value);
    if (Number.isFinite(val) && val >= MIN_SIDEBAR_WIDTH && val <= MAX_SIDEBAR_WIDTH) {
      sidebarWidth.value = Math.round(val);
    }
    if (collapsedEntry?.value === "1" || collapsedEntry?.value === "0") {
      manualCollapseOverride = collapsedEntry.value === "1";
      sidebarCollapsed.value = manualCollapseOverride;
    }
    const savedAct = activityEntry?.value;
    if (
      savedAct === "explorer" ||
      savedAct === "queries" ||
      savedAct === "tools" ||
      savedAct === "tabs"
    ) {
      activeSidebarActivity.value = savedAct;
    }
  } catch {
    // Keep defaults when host storage is unavailable.
  }
}

function setupResponsiveCollapseObserver(): void {
  if (typeof ResizeObserver === "undefined" || !rootRef.value) return;
  rootResizeObserver = new ResizeObserver((entries) => {
    const width = entries[0]?.contentRect.width;
    if (typeof width === "number" && width > 0 && manualCollapseOverride === undefined) {
      sidebarCollapsed.value = width < AUTO_COLLAPSE_WIDTH;
    }
  });
  rootResizeObserver.observe(rootRef.value);
}

function beginSidebarResize(event: PointerEvent): void {
  if (event.button !== 0 || sidebarCollapsed.value) return;
  activeResizePointerId = event.pointerId;
  resizeStartX = event.clientX;
  resizeStartWidth = sidebarWidth.value;
  document.body.classList.add("db-resizing");
  (event.currentTarget as HTMLElement).setPointerCapture(event.pointerId);
}

function moveSidebarResize(event: PointerEvent): void {
  if (activeResizePointerId !== event.pointerId) return;
  const delta = event.clientX - resizeStartX;
  sidebarWidth.value = Math.max(
    MIN_SIDEBAR_WIDTH,
    Math.min(MAX_SIDEBAR_WIDTH, Math.round(resizeStartWidth + delta)),
  );
}

function endSidebarResize(event: PointerEvent): void {
  if (activeResizePointerId !== event.pointerId) return;
  const handle = event.currentTarget as HTMLElement;
  if (handle.hasPointerCapture(event.pointerId)) {
    handle.releasePointerCapture(event.pointerId);
  }
  activeResizePointerId = undefined;
  document.body.classList.remove("db-resizing");
  void client.storage
    .set(SIDEBAR_WIDTH_STORAGE_KEY, String(sidebarWidth.value), { ttlMs: null })
    .catch(() => undefined);
}

function autocompleteCacheKey(
  targetKey: string,
  database?: string | null,
  schema?: string | null,
): string {
  return `${targetKey}::${database ?? ""}::${schema ?? ""}`;
}

function invalidateAutocompleteCache(targetKey: string): void {
  const prefix = `${targetKey}::`;
  for (const key of Array.from(autocompleteColumnsCache.keys())) {
    if (key.startsWith(prefix)) {
      autocompleteColumnsCache.delete(key);
    }
  }
}

function mergeColumnsIntoSchemaContext(
  targetKey: string,
  engine: RelationalDbEngine,
  activeDatabase: string | null,
  activeSchema: string | null,
  columnsByTable: Record<string, RichTableColumnMeta[]>,
): void {
  const existing = schemaContextByTarget[targetKey];
  const existingTables = existing?.tables ?? [];
  const tableMap = new Map<string, SqlCatalogTableItem>();

  for (const tbl of existingTables) {
    const tblSchema = tbl.schema ?? activeSchema;
    const cols =
      (tblSchema ? columnsByTable[`${tblSchema}.${tbl.name}`] : undefined) ??
      columnsByTable[tbl.name] ??
      tbl.columns;
    tableMap.set(tbl.name, {
      ...tbl,
      ...(cols ? { columns: cols } : {}),
    });
  }

  for (const [key, cols] of Object.entries(columnsByTable)) {
    if (key.includes(".")) continue;
    if (!tableMap.has(key)) {
      tableMap.set(key, {
        name: key,
        schema: activeSchema,
        kind: "table",
        columns: cols,
      });
    }
  }

  schemaContextByTarget[targetKey] = {
    engine,
    activeDatabase: activeDatabase ?? existing?.activeDatabase ?? null,
    activeSchema: activeSchema ?? existing?.activeSchema ?? null,
    schemas: existing?.schemas ?? availableSchemasByTarget[targetKey] ?? [],
    tables: Array.from(tableMap.values()),
    columnsByTable: {
      ...(existing?.columnsByTable ?? {}),
      ...columnsByTable,
    },
    functions: existing?.functions ?? [],
  };
}

function handleCatalogHydrated(ev: CatalogHydratedEvent): void {
  if (ev.databases.length > 0) {
    availableDatabasesByTarget[ev.targetKey] = ev.databases;
  }
  if (ev.schemas.length > 0) {
    availableSchemasByTarget[ev.targetKey] = ev.schemas;
  }

  const existing = schemaContextByTarget[ev.targetKey];
  const columnsByTable: Record<string, readonly RichTableColumnMeta[]> = {
    ...(existing?.columnsByTable ?? {}),
  };

  if (!ev.items) {
    schemaContextByTarget[ev.targetKey] = {
      engine: ev.engine,
      activeDatabase: ev.activeDatabase ?? existing?.activeDatabase ?? null,
      activeSchema: ev.activeSchema ?? existing?.activeSchema ?? null,
      schemas: ev.schemas.length > 0 ? ev.schemas : (existing?.schemas ?? []),
      tables: existing?.tables ?? [],
      columnsByTable,
      functions: existing?.functions ?? [],
    };
    return;
  }

  const tables: SqlCatalogTableItem[] = ev.items
    .filter(
      (item) => item.kind === "table" || item.kind === "view" || item.kind === "materializedView",
    )
    .map((item) => {
      const itemSchema = item.schema ?? ev.activeSchema;
      const itemCols =
        (itemSchema ? columnsByTable[`${itemSchema}.${item.name}`] : undefined) ??
        columnsByTable[item.name];
      return {
        name: item.name,
        schema: itemSchema,
        kind:
          item.kind === "materializedView"
            ? "materializedView"
            : item.kind === "view"
              ? "view"
              : "table",
        comment: item.comment,
        estimatedRows: item.estimatedRows,
        ...(itemCols ? { columns: itemCols } : {}),
      };
    });

  const functions = ev.items
    .filter((item) => item.kind === "function" || item.kind === "procedure")
    .map((item) => ({
      name: item.name,
      schema: item.schema ?? ev.activeSchema,
      signature: item.argumentSignature,
      returnType: item.returnType,
      comment: item.comment,
    }));

  schemaContextByTarget[ev.targetKey] = {
    engine: ev.engine,
    activeDatabase: ev.activeDatabase,
    activeSchema: ev.activeSchema,
    schemas: ev.schemas.length > 0 ? ev.schemas : (existing?.schemas ?? []),
    tables,
    columnsByTable,
    functions,
  };
}

/**
 * Lazily fetches lightweight column & comment metadata via `POST /v2/catalog/autocomplete-columns`
 * strictly when opening or switching context in a SQL query tab (with memory cache & deduplication).
 */
async function ensureAutocompleteColumnsLoaded(
  target: ActiveDbTarget,
  preferredDb?: string | null,
  preferredSchema?: string | null,
  force = false,
): Promise<void> {
  if (!ENGINE_META[target.engine].isRelational) return;
  const relEngine = toRelationalEngine(target.engine);
  const schemaRef = toSchemaTarget(target, preferredDb, preferredSchema);
  const cKey = autocompleteCacheKey(target.key, schemaRef.database, schemaRef.schema);

  if (!force) {
    const cached = autocompleteColumnsCache.get(cKey);
    if (cached) {
      mergeColumnsIntoSchemaContext(
        target.key,
        relEngine,
        schemaRef.database ?? null,
        schemaRef.schema ?? null,
        cached,
      );
      return;
    }
    const pending = autocompleteInFlight.get(cKey);
    if (pending) {
      await pending;
      return;
    }
  }

  const task = (async () => {
    try {
      const res = await schemaApi.fetchAutocompleteColumns(schemaRef);
      const effectiveSchema = res.schema ?? schemaRef.schema ?? null;
      const columnsByTable: Record<string, RichTableColumnMeta[]> = {};
      for (const col of res.columns) {
        const meta: RichTableColumnMeta = {
          name: col.column,
          dataType: col.dataType,
          comment: col.comment ?? null,
          isPrimaryKey: col.isPrimaryKey,
        };
        const list = columnsByTable[col.table];
        if (list) {
          list.push(meta);
        } else {
          columnsByTable[col.table] = [meta];
        }
        if (effectiveSchema) {
          const qualified = `${effectiveSchema}.${col.table}`;
          const qList = columnsByTable[qualified];
          if (qList) {
            qList.push(meta);
          } else {
            columnsByTable[qualified] = [meta];
          }
        }
      }
      autocompleteColumnsCache.set(cKey, columnsByTable);
      mergeColumnsIntoSchemaContext(
        target.key,
        relEngine,
        res.database ?? schemaRef.database ?? null,
        effectiveSchema,
        columnsByTable,
      );
    } catch {
      // Autocomplete enrichment is non-blocking for typing SQL.
    } finally {
      autocompleteInFlight.delete(cKey);
    }
  })();

  autocompleteInFlight.set(cKey, task);
  await task;
}

async function loadConnections(): Promise<void> {
  const res = await api.listConnections();
  connections.value = res.items;

  if (!activeTargetKey.value && res.items.length > 0) {
    const first = res.items[0]!;
    selectConnection(first);
  }
}

function selectConnection(conn: DesktopDbConnection): void {
  const key = `conn:${conn.id}`;
  activeTargetKey.value = key;
  void nextTick(() => {
    sidebarRef.value?.setTargetExpanded(key, true);
  });
  openPendingScript();
}

function selectAdhoc(entry: AdhocSqliteEntry): void {
  activeTargetKey.value = entry.key;
  void nextTick(() => {
    sidebarRef.value?.setTargetExpanded(entry.key, true);
  });
  openPendingScript();
}

async function inspectAndMountSqliteFile(filePath: string): Promise<void> {
  const inspected = await api.inspectSqlite(filePath);
  const key =
    adhocFiles.value.find((item) => item.filePath === filePath)?.key ?? "sqlite:" + ++tabSeq;
  const entry: AdhocSqliteEntry = {
    key,
    filePath: inspected.filePath,
    fileName: inspected.fileName,
    sizeBytes: inspected.sizeBytes,
    writableByProcess: inspected.writableByProcess,
    existingConnectionId: inspected.existingConnectionId,
    initialTables: inspected.tables,
  };
  const existingIdx = adhocFiles.value.findIndex((item) => item.key === key);
  if (existingIdx >= 0) {
    adhocFiles.value[existingIdx] = entry;
  } else {
    adhocFiles.value.unshift(entry);
  }

  availableDatabasesByTarget[key] = ["main"];
  availableSchemasByTarget[key] = ["main"];
  schemaContextByTarget[key] = {
    engine: "sqlite",
    activeDatabase: "main",
    activeSchema: "main",
    schemas: ["main"],
    tables: inspected.tables
      .filter((it) => it.kind === "table" || it.kind === "view")
      .map((it) => ({
        name: it.name,
        schema: "main",
        kind: it.kind === "view" ? "view" : "table",
        estimatedRows: it.estimatedRows,
      })),
  };

  activeTargetKey.value = key;
  activeSidebarActivity.value = "explorer";
  setSidebarCollapsed(false, false);
  await nextTick();
  sidebarRef.value?.setTargetExpanded(key, true);
  openPendingScript();
}

async function handleAdhocModalSubmit(token: string): Promise<void> {
  adhocModalOpen.value = false;
  if (adhocModalBusy.value) return;
  adhocModalBusy.value = true;
  try {
    await loading.withLoading(() => inspectAndMountSqliteFile(token), t("正在读取 SQLite 文件…"));
    await feedback.tip.success(t("已只读挂载 SQLite 文件"));
  } catch (error) {
    await feedback.notifyError(error, t("打开 SQLite 文件失败"));
  } finally {
    adhocModalBusy.value = false;
  }
}

function removeAdhocFile(key: string): void {
  adhocFiles.value = adhocFiles.value.filter((item) => item.key !== key);
  invalidateAutocompleteCache(key);
  delete availableDatabasesByTarget[key];
  delete availableSchemasByTarget[key];
  delete schemaContextByTarget[key];
  tabs.value = tabs.value.filter((tab) => tab.targetKey !== key);
  if (!tabs.value.some((tab) => tab.id === activeTabId.value)) {
    activeTabId.value = tabs.value[0]?.id ?? null;
  }
  if (activeTargetKey.value === key) {
    const firstAdhoc = adhocFiles.value[0];
    const firstConn = connections.value[0];
    if (firstAdhoc) selectAdhoc(firstAdhoc);
    else if (firstConn) selectConnection(firstConn);
    else activeTargetKey.value = null;
  }
}

function openCreateConnectionModal(): void {
  connModalEditing.value = false;
  connModalInitial.value = createEmptyConnectionDraft("postgres");
  connModalOpen.value = true;
}

function openSaveAdhocModal(entry: AdhocSqliteEntry): void {
  const cleanStem = entry.fileName.replace(/\.(sqlite3?|db)$/i, "").trim() || entry.fileName;
  connModalEditing.value = false;
  connModalInitial.value = {
    ...createEmptyConnectionDraft("sqlite"),
    name: cleanStem,
    engine: "sqlite",
    sqliteFilePath: entry.filePath,
    readOnly: true,
  };
  connModalOpen.value = true;
}

function openEditConnectionModal(conn: DesktopDbConnection): void {
  connModalEditing.value = true;
  connModalInitial.value = draftFromConnection(conn);
  connModalOpen.value = true;
}

async function handleConnectionFormSubmit(payload: {
  id?: string;
  version?: number;
  input: DesktopDbConnectionInput;
}): Promise<void> {
  if (connModalBusy.value) return;
  connModalBusy.value = true;
  try {
    let saved: DesktopDbConnection;
    if (connModalEditing.value && payload.id) {
      saved = await api.updateConnection(payload.id, {
        ...payload.input,
        version: payload.version ?? 1,
      });
      await feedback.tip.success(
        t(`已更新连接档案 ${saved.name}`, `Updated connection ${saved.name}`),
      );
    } else {
      saved = await api.createConnection(payload.input);
      await feedback.tip.success(
        t(`已创建连接档案 ${saved.name}`, `Created connection ${saved.name}`),
      );
    }
    connModalOpen.value = false;
    await loadConnections();

    if (saved.engine === "sqlite" && saved.sqliteFilePath) {
      for (const adhoc of adhocFiles.value) {
        if (adhoc.filePath === saved.sqliteFilePath) {
          adhoc.existingConnectionId = saved.id;
        }
      }
    }
    selectConnection(saved);
    if (ENGINE_META[saved.engine].isRelational) {
      await handleCatalogChanged(`conn:${saved.id}`);
    }
  } catch (error) {
    await feedback.notifyError(error, t("保存数据库连接档案失败"));
  } finally {
    connModalBusy.value = false;
  }
}

function openDeleteConnectionModal(conn: DesktopDbConnection): void {
  deleteTarget.value = conn;
  deleteModalOpen.value = true;
}

async function confirmDeleteConnection(): Promise<void> {
  const target = deleteTarget.value;
  if (!target || deleteModalBusy.value) return;
  deleteModalBusy.value = true;
  try {
    await api.deleteConnection(target.id, target.version);
    const key = `conn:${target.id}`;
    invalidateAutocompleteCache(key);
    delete testResults[target.id];
    delete availableDatabasesByTarget[key];
    delete availableSchemasByTarget[key];
    delete schemaContextByTarget[key];
    tabs.value = tabs.value.filter((tab) => tab.targetKey !== key);
    if (!tabs.value.some((tab) => tab.id === activeTabId.value)) {
      activeTabId.value = tabs.value[0]?.id ?? null;
    }
    deleteModalOpen.value = false;
    deleteTarget.value = null;
    await feedback.tip.success(
      t(`已删除连接档案 ${target.name}`, `Deleted connection ${target.name}`),
    );
    await loadConnections();
    if (activeTargetKey.value === key) {
      const next = connections.value[0];
      if (next) selectConnection(next);
      else activeTargetKey.value = null;
    }
  } catch (error) {
    await feedback.notifyError(error, t("删除连接档案失败"));
  } finally {
    deleteModalBusy.value = false;
  }
}

async function handleTestConnection(conn: DesktopDbConnection): Promise<void> {
  if (testingIds[conn.id]) return;
  testingIds[conn.id] = true;
  try {
    const result = await api.testConnection(conn.id);
    testResults[conn.id] = result;
    if (result.reachable) {
      await feedback.tip.success(
        t(
          `${conn.name} 连接成功 (${result.latencyMs ?? 1} ms${result.serverVersion ? ` · ${result.serverVersion}` : ""})`,
          `${conn.name} connected (${result.latencyMs ?? 1} ms${result.serverVersion ? ` · ${result.serverVersion}` : ""})`,
        ),
      );
    } else {
      await feedback.tip.error(
        t(
          `${conn.name} 连接不可达 ${result.message || "未知错误"}`,
          `${conn.name} unreachable ${result.message || "Unknown error"}`,
        ),
      );
    }
  } catch (error) {
    await feedback.notifyError(
      error,
      t(`测试连接 ${conn.name} 失败`, `Could not test connection ${conn.name}`),
    );
  } finally {
    testingIds[conn.id] = false;
  }
}

async function handleCatalogChanged(targetKey?: string): Promise<void> {
  const key = targetKey || activeTargetKey.value;
  if (!key) return;
  invalidateAutocompleteCache(key);
  await sidebarRef.value?.reloadHierarchy(key);
  if (activeSidebarActivity.value === "queries") {
    void queriesSidebarRef.value?.reload();
  }
  const resolved = resolveTargetByKey(key);
  if (resolved && ENGINE_META[resolved.engine].isRelational) {
    const openSqlTabs = tabs.value.filter(
      (tab): tab is SqlQueryTab => tab.kind === "sql" && tab.targetKey === key,
    );
    for (const sqlTab of openSqlTabs) {
      void ensureAutocompleteColumnsLoaded(resolved, sqlTab.database, sqlTab.schema, true);
    }
  }
}

async function refreshAll(): Promise<void> {
  if (refreshBusy.value) return;
  refreshBusy.value = true;
  try {
    await loading.withLoading(async () => {
      await loadConnections();
      const current = activeTarget.value;
      if (current) {
        if (current.engine === "redis") {
          await redisWorkspaceRef.value?.reloadWorkspace();
        } else {
          await handleCatalogChanged(current.key);
        }
      }
      if (activeSidebarActivity.value === "queries") {
        await queriesSidebarRef.value?.reload();
      }
    }, t("正在刷新连接与对象…"));
  } catch (error) {
    await feedback.notifyError(error, t("刷新 MistyBerry DB 状态失败"));
  } finally {
    refreshBusy.value = false;
  }
}

function openSqlQueryTab(
  target: ActiveDbTarget,
  initialSql = "",
  titlePrefix = t("SQL 查询"),
  context?: { database?: string | null; schema?: string | null; exactTitle?: string },
): void {
  if (!ENGINE_META[target.engine].isRelational) return;
  const seq = ++tabSeq;
  const activeCtx = schemaContextByTarget[target.key];
  const schemaRef = toSchemaTarget(
    target,
    context?.database ?? activeCtx?.activeDatabase,
    context?.schema ?? activeCtx?.activeSchema,
  );
  const tab: SqlQueryTab = {
    id: `tab_${seq}`,
    kind: "sql",
    title: context?.exactTitle || `${titlePrefix} #${seq}`,
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: target.engine,
    target: toDbTarget(target),
    readOnlyTarget: target.readOnly,
    database: schemaRef.database ?? null,
    schema: schemaRef.schema ?? null,
    sql: initialSql || t("-- 输入 SQL 语句，按 Ctrl+Enter 执行\nSELECT 1 AS ok;"),
    maxRows: 1000,
    timeoutSeconds: 30,
    executing: false,
    result: null,
    activeResultSetIndex: 0,
  };
  tabs.value.push(tab);
  activeTabId.value = tab.id;
  activeTargetKey.value = target.key;
  void ensureAutocompleteColumnsLoaded(target, tab.database, tab.schema);
}

function handleOpenSavedQueryFromSidebar(sq: SavedQueryItem): void {
  const target =
    (sq.connectionId ? resolveTargetByKey(`conn:${sq.connectionId}`) : null) ??
    resolveFirstRelationalTarget();
  if (!target) {
    notify(t("当前没有可用的关系型数据库连接"), "warning");
    return;
  }
  openSqlQueryTab(target, sq.sqlText, sq.name, {
    database: sq.database,
    schema: sq.schema,
    exactTitle: sq.name,
  });
}

function handleOpenHistoryFromSidebar(item: QueryHistoryItem): void {
  const target =
    (item.connectionId ? resolveTargetByKey(`conn:${item.connectionId}`) : null) ??
    resolveFirstRelationalTarget();
  if (!target) {
    notify(t("当前没有可用的关系型数据库连接"), "warning");
    return;
  }
  openSqlQueryTab(target, item.sqlText, t("SQL 查询"), {
    database: item.database,
    schema: item.schema,
  });
}

function handleSelectRelationalTab(tabId: string, switchTargetFromRedis = false): void {
  const found = tabs.value.find((tItem) => tItem.id === tabId);
  if (!found) {
    activeTabId.value = tabId;
    return;
  }
  activeTabId.value = found.id;
  if (switchTargetFromRedis && (!activeTarget.value || activeTarget.value.engine === "redis")) {
    activeTargetKey.value = found.targetKey;
  }
  if (found.kind === "sql") {
    const resolved = resolveTargetByKey(found.targetKey);
    if (resolved) {
      void ensureAutocompleteColumnsLoaded(resolved, found.database, found.schema);
    }
  }
}

function handleSelectTabFromSidebar(tabId: string): void {
  handleSelectRelationalTab(tabId, true);
}

async function handleCloseCleanTabs(): Promise<void> {
  const cleanIds = tabs.value.filter((tab) => !dirtyTabIds[tab.id]).map((tab) => tab.id);
  for (const id of cleanIds) {
    await closeRelationalTab(id);
  }
}

function openBrowseTableTab(
  target: ActiveDbTarget,
  schema: string | null,
  table: string,
  options?: {
    database?: string | null;
    initialFilterColumn?: string | null;
    initialFilterValue?: DesktopDbCellValue;
  },
): void {
  const schemaRef = toSchemaTarget(target, options?.database, schema);
  const existing = tabs.value.find(
    (tab): tab is TableBrowseTab =>
      tab.kind === "browse" &&
      tab.targetKey === target.key &&
      (tab.database ?? "") === (schemaRef.database ?? "") &&
      (tab.schema ?? "") === (schemaRef.schema ?? "") &&
      tab.table === table,
  );
  activeTargetKey.value = target.key;
  if (existing) {
    if (options?.initialFilterColumn) {
      existing.initialFilterColumn = options.initialFilterColumn;
      existing.initialFilterValue = options.initialFilterValue;
    }
    activeTabId.value = existing.id;
    return;
  }
  const id = `tab_${++tabSeq}`;
  tabs.value.push({
    id,
    kind: "browse",
    title: table,
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: target.engine,
    target: toDbTarget(target),
    readOnlyTarget: target.readOnly,
    database: schemaRef.database ?? null,
    schema: schemaRef.schema ?? null,
    table,
    initialFilterColumn: options?.initialFilterColumn ?? null,
    initialFilterValue: options?.initialFilterValue,
  });
  activeTabId.value = id;
}

function openTableDesignerTab(
  target: ActiveDbTarget,
  options: {
    database?: string | null;
    schema?: string | null;
    tableName?: string | null;
    isNew?: boolean;
    initialSubTab?: TableDesignerSubTab;
  } = {},
): void {
  if (!ENGINE_META[target.engine].isRelational) return;
  const relEngine = toRelationalEngine(target.engine);
  const activeCtx = schemaContextByTarget[target.key];
  const schemaRef = toSchemaTarget(
    target,
    options.database ?? activeCtx?.activeDatabase,
    options.schema ?? activeCtx?.activeSchema,
  );
  const isNew = Boolean(options.isNew || !options.tableName);
  const subTab = options.initialSubTab ?? "columns";

  if (!isNew && options.tableName) {
    const existing = tabs.value.find(
      (tab): tab is TableDesignerTab =>
        tab.kind === "table-designer" &&
        !tab.isNew &&
        tab.targetKey === target.key &&
        (tab.target.database ?? "") === (schemaRef.database ?? "") &&
        (tab.target.schema ?? "") === (schemaRef.schema ?? "") &&
        tab.tableName === options.tableName,
    );
    if (existing) {
      existing.initialSubTab = subTab;
      existing.subTabNonce += 1;
      activeTabId.value = existing.id;
      activeTargetKey.value = target.key;
      return;
    }
  }

  const seq = ++tabSeq;
  const title =
    !isNew && options.tableName
      ? `${t("表设计")} · ${options.tableName}`
      : `${t("新建表")} #${seq}`;
  const tab: TableDesignerTab = {
    id: `tab_${seq}`,
    kind: "table-designer",
    title,
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: relEngine,
    target: schemaRef,
    readOnlyTarget: target.readOnly,
    tableName: isNew ? null : (options.tableName ?? null),
    isNew,
    initialSubTab: subTab,
    subTabNonce: 1,
  };
  tabs.value.push(tab);
  activeTabId.value = tab.id;
  activeTargetKey.value = target.key;
}

function openViewDesignerTab(
  target: ActiveDbTarget,
  options: {
    database?: string | null;
    schema?: string | null;
    viewName?: string | null;
    isMaterialized?: boolean;
    isNew?: boolean;
  } = {},
): void {
  if (!ENGINE_META[target.engine].isRelational) return;
  const relEngine = toRelationalEngine(target.engine);
  const schemaRef = toSchemaTarget(target, options.database, options.schema);
  const isNew = Boolean(options.isNew || !options.viewName);
  const isMat = Boolean(options.isMaterialized);

  if (!isNew && options.viewName) {
    const existing = tabs.value.find(
      (tab) =>
        tab.kind === "view-designer" &&
        !tab.isNew &&
        tab.targetKey === target.key &&
        (tab.target.database ?? "") === (schemaRef.database ?? "") &&
        (tab.target.schema ?? "") === (schemaRef.schema ?? "") &&
        tab.viewName === options.viewName,
    );
    if (existing) {
      activeTabId.value = existing.id;
      activeTargetKey.value = target.key;
      return;
    }
  }

  const seq = ++tabSeq;
  const title =
    !isNew && options.viewName
      ? `${t("视图设计")} · ${options.viewName}`
      : `${isMat ? t("新建物化视图") : t("新建视图")} #${seq}`;
  tabs.value.push({
    id: `tab_${seq}`,
    kind: "view-designer",
    title,
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: relEngine,
    target: schemaRef,
    readOnlyTarget: target.readOnly,
    viewName: isNew ? null : (options.viewName ?? null),
    isMaterialized: isMat,
    isNew,
  });
  activeTabId.value = `tab_${seq}`;
  activeTargetKey.value = target.key;
}

function openRoutineDesignerTab(
  target: ActiveDbTarget,
  options: {
    database?: string | null;
    schema?: string | null;
    routineName?: string | null;
    routineKind?: RoutineKind;
    isNew?: boolean;
  } = {},
): void {
  if (!ENGINE_META[target.engine].isRelational) return;
  const relEngine = toRelationalEngine(target.engine);
  const schemaRef = toSchemaTarget(target, options.database, options.schema);
  const isNew = Boolean(options.isNew || !options.routineName);
  const kind: RoutineKind = options.routineKind ?? "function";

  if (!isNew && options.routineName) {
    const existing = tabs.value.find(
      (tab) =>
        tab.kind === "routine-designer" &&
        !tab.isNew &&
        tab.targetKey === target.key &&
        (tab.target.database ?? "") === (schemaRef.database ?? "") &&
        (tab.target.schema ?? "") === (schemaRef.schema ?? "") &&
        tab.routineKind === kind &&
        tab.routineName === options.routineName,
    );
    if (existing) {
      activeTabId.value = existing.id;
      activeTargetKey.value = target.key;
      return;
    }
  }

  const seq = ++tabSeq;
  const newLabel =
    kind === "procedure" ? t("新建过程") : kind === "event" ? t("新建事件") : t("新建函数");
  const title =
    !isNew && options.routineName
      ? `${t("例程设计")} · ${options.routineName}`
      : `${newLabel} #${seq}`;
  tabs.value.push({
    id: `tab_${seq}`,
    kind: "routine-designer",
    title,
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: relEngine,
    target: schemaRef,
    readOnlyTarget: target.readOnly,
    routineName: isNew ? null : (options.routineName ?? null),
    routineKind: kind,
    isNew,
  });
  activeTabId.value = `tab_${seq}`;
  activeTargetKey.value = target.key;
}

function openUserDesignerTab(
  target: ActiveDbTarget,
  options: {
    database?: string | null;
    schema?: string | null;
    username?: string | null;
    host?: string | null;
    isNew?: boolean;
  } = {},
): void {
  if (target.engine !== "postgres" && target.engine !== "mysql") {
    notify(t("仅 PostgreSQL 与 MySQL 连接支持数据库用户与权限管理"), "warning");
    return;
  }
  const schemaRef = toSchemaTarget(target, options.database, options.schema);
  const existing = tabs.value.find(
    (tab): tab is UserPrivilegeDesignerTab =>
      tab.kind === "user-designer" && tab.targetKey === target.key,
  );
  activeTargetKey.value = target.key;
  if (existing) {
    existing.initialUsername = options.username ?? null;
    existing.initialHost = options.host ?? null;
    existing.isNew = Boolean(options.isNew);
    existing.selectionNonce += 1;
    activeTabId.value = existing.id;
    return;
  }

  const seq = ++tabSeq;
  tabs.value.push({
    id: `tab_${seq}`,
    kind: "user-designer",
    title: options.isNew ? t("新建用户") : t("用户管理"),
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: target.engine,
    target: schemaRef,
    readOnlyTarget: target.readOnly,
    initialUsername: options.username ?? null,
    initialHost: options.host ?? null,
    isNew: Boolean(options.isNew),
    selectionNonce: 1,
  });
  activeTabId.value = `tab_${seq}`;
}

function openStructureSyncTab(sourceTarget?: ActiveDbTarget | null, sourceRef?: SchemaTargetRef) {
  const resolved =
    sourceTarget && ENGINE_META[sourceTarget.engine].isRelational
      ? sourceTarget
      : resolveFirstRelationalTarget();
  if (!resolved) {
    notify(t("当前没有可用的关系型数据库连接"), "warning");
    return;
  }
  const relEngine = toRelationalEngine(resolved.engine);
  const activeCtx = schemaContextByTarget[resolved.key];
  const seq = ++tabSeq;
  tabs.value.push({
    id: `tab_${seq}`,
    kind: "structure-sync",
    title: `${t("结构同步")} #${seq}`,
    targetKey: resolved.key,
    targetLabel: targetDisplayLabel(resolved),
    engine: relEngine,
    initialSource:
      sourceRef ?? toSchemaTarget(resolved, activeCtx?.activeDatabase, activeCtx?.activeSchema),
  });
  activeTabId.value = `tab_${seq}`;
  if (!activeTarget.value || activeTarget.value.engine === "redis") {
    activeTargetKey.value = resolved.key;
  }
}

function openDataSyncTab(sourceTarget?: ActiveDbTarget | null, sourceRef?: SchemaTargetRef) {
  const resolved =
    sourceTarget && ENGINE_META[sourceTarget.engine].isRelational
      ? sourceTarget
      : resolveFirstRelationalTarget();
  if (!resolved) {
    notify(t("当前没有可用的关系型数据库连接"), "warning");
    return;
  }
  const relEngine = toRelationalEngine(resolved.engine);
  const activeCtx = schemaContextByTarget[resolved.key];
  const seq = ++tabSeq;
  tabs.value.push({
    id: `tab_${seq}`,
    kind: "data-sync",
    title: `${t("数据同步")} #${seq}`,
    targetKey: resolved.key,
    targetLabel: targetDisplayLabel(resolved),
    engine: relEngine,
    initialSource:
      sourceRef ?? toSchemaTarget(resolved, activeCtx?.activeDatabase, activeCtx?.activeSchema),
  });
  activeTabId.value = `tab_${seq}`;
  if (!activeTarget.value || activeTarget.value.engine === "redis") {
    activeTargetKey.value = resolved.key;
  }
}

function openErDiagramTab(
  target: ActiveDbTarget,
  database?: string | null,
  schema?: string | null,
) {
  if (!ENGINE_META[target.engine].isRelational) return;
  const relEngine = toRelationalEngine(target.engine);
  const activeCtx = schemaContextByTarget[target.key];
  const schemaRef = toSchemaTarget(
    target,
    database ?? activeCtx?.activeDatabase,
    schema ?? activeCtx?.activeSchema,
  );
  const existing = tabs.value.find(
    (tab): tab is ErDiagramTab =>
      tab.kind === "er-diagram" &&
      tab.targetKey === target.key &&
      (tab.target.database ?? "") === (schemaRef.database ?? "") &&
      (tab.target.schema ?? "") === (schemaRef.schema ?? ""),
  );
  activeTargetKey.value = target.key;
  if (existing) {
    activeTabId.value = existing.id;
    return;
  }
  const seq = ++tabSeq;
  const scopeSuffix = schemaRef.schema || schemaRef.database || "";
  tabs.value.push({
    id: `tab_${seq}`,
    kind: "er-diagram",
    title: scopeSuffix ? `${t("逆向 ER 图")} · ${scopeSuffix}` : t("逆向 ER 图"),
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: relEngine,
    target: schemaRef,
  });
  activeTabId.value = `tab_${seq}`;
}

function openServerMonitorTab(target: ActiveDbTarget, database?: string | null): void {
  if (target.engine !== "postgres" && target.engine !== "mysql") {
    notify(t("仅 PostgreSQL 与 MySQL 连接支持服务器会话监控"), "warning");
    return;
  }
  const existing = tabs.value.find(
    (tab) => tab.kind === "server-monitor" && tab.targetKey === target.key,
  );
  activeTargetKey.value = target.key;
  if (existing) {
    activeTabId.value = existing.id;
    return;
  }
  const seq = ++tabSeq;
  const activeCtx = schemaContextByTarget[target.key];
  tabs.value.push({
    id: `tab_${seq}`,
    kind: "server-monitor",
    title: `${t("会话监控")} · ${targetDisplayLabel(target)}`,
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: toRelationalEngine(target.engine),
    target: toSchemaTarget(target, database ?? activeCtx?.activeDatabase),
    readOnlyTarget: target.readOnly,
  });
  activeTabId.value = `tab_${seq}`;
}

function openImportExportWizard(
  target: ActiveDbTarget,
  options: {
    mode?: WizardInitialMode;
    database?: string | null;
    schema?: string | null;
    table?: string | null;
    sqlDumpMode?: SqlDumpMode;
    format?: ExportFormat;
  } = {},
): void {
  if (!ENGINE_META[target.engine].isRelational) return;
  const relEngine = toRelationalEngine(target.engine);
  const activeCtx = schemaContextByTarget[target.key];
  const schemaRef = toSchemaTarget(
    target,
    options.database ?? activeCtx?.activeDatabase,
    options.schema ?? activeCtx?.activeSchema,
  );
  const ctxTables =
    activeCtx?.tables.filter((tbl) => tbl.kind === "table").map((tbl) => tbl.name) ?? [];
  const adhocEntry =
    target.kind === "adhoc-sqlite"
      ? adhocFiles.value.find((entry) => entry.key === target.key)
      : undefined;
  const adhocTables =
    adhocEntry?.initialTables.filter((it) => it.kind === "table").map((it) => it.name) ?? [];
  const tableSet = Array.from(new Set([...ctxTables, ...adhocTables]));

  wizardState.targetKey = target.key;
  wizardState.engine = relEngine;
  wizardState.target = schemaRef;
  wizardState.targetLabel = targetDisplayLabel(target);
  wizardState.mode = options.mode ?? "export";
  wizardState.initialTable = options.table ?? tableSet[0] ?? null;
  wizardState.initialSqlDumpMode = options.sqlDumpMode ?? "both";
  wizardState.initialFormat = options.format ?? "csv";
  wizardState.availableTables = tableSet;
  wizardState.readOnly = target.readOnly;
  wizardState.open = true;
}

function handleNavicatTreeAction(ev: NavicatTreeActionEvent): void {
  const target = resolveTargetByKey(ev.targetKey) ?? activeTarget.value;
  if (!target) return;

  switch (ev.action) {
    case "openTable":
    case "openView":
      if (ev.objectName) {
        openBrowseTableTab(target, ev.target.schema ?? null, ev.objectName, {
          database: ev.target.database ?? null,
        });
      }
      break;
    case "designTable":
      openTableDesignerTab(target, {
        database: ev.target.database,
        schema: ev.target.schema,
        tableName: ev.objectName ?? null,
        isNew: false,
        initialSubTab: ev.initialSubTab ?? "columns",
      });
      break;
    case "newTable":
      openTableDesignerTab(target, {
        database: ev.target.database,
        schema: ev.target.schema,
        isNew: true,
        initialSubTab: "columns",
      });
      break;
    case "designView":
      openViewDesignerTab(target, {
        database: ev.target.database,
        schema: ev.target.schema,
        viewName: ev.objectName ?? null,
        isMaterialized: ev.objectKind === "materializedView",
        isNew: false,
      });
      break;
    case "newView":
    case "newMaterializedView":
      openViewDesignerTab(target, {
        database: ev.target.database,
        schema: ev.target.schema,
        isMaterialized: ev.action === "newMaterializedView",
        isNew: true,
      });
      break;
    case "designRoutine":
      openRoutineDesignerTab(target, {
        database: ev.target.database,
        schema: ev.target.schema,
        routineName: ev.objectName ?? null,
        routineKind:
          ev.objectKind === "procedure"
            ? "procedure"
            : ev.objectKind === "event"
              ? "event"
              : "function",
        isNew: false,
      });
      break;
    case "newFunction":
    case "newProcedure":
    case "newEvent":
      openRoutineDesignerTab(target, {
        database: ev.target.database,
        schema: ev.target.schema,
        routineKind:
          ev.action === "newProcedure"
            ? "procedure"
            : ev.action === "newEvent"
              ? "event"
              : "function",
        isNew: true,
      });
      break;
    case "openSavedQuery":
      if (ev.savedQuery) {
        openSqlQueryTab(target, ev.savedQuery.sqlText, ev.savedQuery.name, {
          database: ev.savedQuery.dbName ?? ev.target.database,
          schema: ev.savedQuery.schemaName ?? ev.target.schema,
          exactTitle: ev.savedQuery.name,
        });
      }
      break;
    case "newQuery":
      openSqlQueryTab(target, "", t("SQL 查询"), {
        database: ev.target.database,
        schema: ev.target.schema,
      });
      break;
    case "designUser":
      openUserDesignerTab(target, {
        database: ev.target.database,
        schema: ev.target.schema,
        username: ev.objectName ?? null,
        host: ev.userHost ?? null,
        isNew: false,
      });
      break;
    case "newUser":
      openUserDesignerTab(target, {
        database: ev.target.database,
        schema: ev.target.schema,
        isNew: true,
      });
      break;
    case "openErDiagram":
      openErDiagramTab(target, ev.target.database, ev.target.schema);
      break;
    case "openMonitor":
      openServerMonitorTab(target, ev.target.database);
      break;
    case "openStructureSync":
      openStructureSyncTab(target, ev.target);
      break;
    case "openDataSync":
      openDataSyncTab(target, ev.target);
      break;
    case "exportTable":
      openImportExportWizard(target, {
        mode: "export",
        database: ev.target.database,
        schema: ev.target.schema,
        table: ev.objectName ?? null,
        format: "csv",
      });
      break;
    case "dumpSqlBoth":
      openImportExportWizard(target, {
        mode: "export",
        database: ev.target.database,
        schema: ev.target.schema,
        table: ev.objectName ?? null,
        format: "sql",
        sqlDumpMode: "both",
      });
      break;
    case "dumpSqlStructure":
      openImportExportWizard(target, {
        mode: "export",
        database: ev.target.database,
        schema: ev.target.schema,
        table: ev.objectName ?? null,
        format: "sql",
        sqlDumpMode: "structure",
      });
      break;
    case "importTable":
      openImportExportWizard(target, {
        mode: "import",
        database: ev.target.database,
        schema: ev.target.schema,
        table: ev.objectName ?? null,
      });
      break;
    case "runSqlFile":
      openImportExportWizard(target, {
        mode: "sqlFile",
        database: ev.target.database,
        schema: ev.target.schema,
      });
      break;
  }
}

async function closeRelationalTab(tabId: string): Promise<void> {
  const canClose = (await relationalWorkspaceRef.value?.confirmBeforeCloseTab(tabId)) ?? true;
  if (!canClose) return;

  const idx = tabs.value.findIndex((tab) => tab.id === tabId);
  if (idx < 0) return;
  tabs.value.splice(idx, 1);
  delete busyTabIds[tabId];
  delete dirtyTabIds[tabId];
  if (activeTabId.value === tabId) {
    const fallback = tabs.value[idx] ?? tabs.value[idx - 1] ?? null;
    activeTabId.value = fallback?.id ?? null;
  }
}

function requestUserWriteConfirmation(
  req: Omit<WriteConfirmationRequest, "onConfirm">,
): Promise<boolean> {
  if (pendingWriteResolver) {
    pendingWriteResolver(false);
    pendingWriteResolver = null;
  }
  return new Promise<boolean>((resolve) => {
    pendingWriteResolver = resolve;
    writeConfirmRequest.value = {
      ...req,
      onConfirm: async () => {
        // Handled by confirmWriteModalAction
      },
    };
    writeConfirmOpen.value = true;
  });
}

function cancelWriteModalAction(): void {
  if (writeConfirmBusy.value) return;
  writeConfirmOpen.value = false;
  writeConfirmRequest.value = null;
  const resolver = pendingWriteResolver;
  pendingWriteResolver = null;
  resolver?.(false);
}

function confirmWriteModalAction(): void {
  if (writeConfirmBusy.value) return;
  writeConfirmOpen.value = false;
  writeConfirmRequest.value = null;
  const resolver = pendingWriteResolver;
  pendingWriteResolver = null;
  resolver?.(true);
}

async function runConfirmedWriteForTarget<T>(options: {
  targetLabel: string;
  engineLabel: string;
  title: string;
  operationKindLabel: string;
  previewText: string;
  attempt: (confirmWrite?: boolean) => Promise<T>;
}): Promise<{ confirmed: true; value: T } | { confirmed: false }> {
  return executeWithWriteConfirmation({
    attempt: options.attempt,
    requestConfirmation: (serverMessage) =>
      requestUserWriteConfirmation({
        title: options.title,
        targetLabel: options.targetLabel,
        engineLabel: options.engineLabel,
        operationKindLabel: options.operationKindLabel,
        serverMessage,
        previewText: options.previewText,
      }),
  });
}

const runConfirmedWriteAdapter: RunConfirmedWriteFn = <T>(options: {
  title: string;
  operationKindLabel: string;
  previewText: string;
  targetLabel?: string;
  engineLabel?: string;
  attempt: (confirmWrite?: boolean) => Promise<T>;
}) => {
  const current = activeTarget.value;
  const baseLabel =
    options.targetLabel || (current ? targetDisplayLabel(current) : t("未选择目标连接"));
  const decoratedLabel = targetDisplayLabelWithEnv(current, baseLabel);
  const engineLabel =
    options.engineLabel || (current ? ENGINE_META[current.engine].label : "Database");
  return runConfirmedWriteForTarget({
    targetLabel: decoratedLabel,
    engineLabel,
    title: options.title,
    operationKindLabel: options.operationKindLabel,
    previewText: options.previewText,
    attempt: options.attempt,
  });
};

function requestTabWriteConfirmation(
  tab: RelationalWorkspaceTab,
  info: {
    title: string;
    operationKindLabel: string;
    previewText: string;
    serverMessage: string;
  },
): Promise<boolean> {
  const resolved = resolveTargetFromRelationalTab(tab);
  return requestUserWriteConfirmation({
    title: info.title,
    targetLabel: targetDisplayLabelWithEnv(resolved, tab.targetLabel),
    engineLabel: ENGINE_META[tab.engine].label,
    operationKindLabel: info.operationKindLabel,
    serverMessage: info.serverMessage,
    previewText: info.previewText,
  });
}

function resolveTargetFromRelationalTab(tab: RelationalWorkspaceTab): ActiveDbTarget | null {
  return resolveTargetByKey(tab.targetKey) ?? activeTarget.value;
}

function handleGenerateSelectFromTree(payload: {
  target: ActiveDbTarget;
  item: DesktopDbObjectItem;
  database?: string | null;
}): void {
  const sql = buildSelectSqlTemplate({
    engine: payload.target.engine,
    table: payload.item.name,
    schema: payload.item.schema,
    limit: 100,
  });
  openSqlQueryTab(payload.target, sql, `SELECT ${payload.item.name}`, {
    database: payload.database,
    schema: payload.item.schema,
  });
}

function handleDescribeFromTree(payload: {
  target: ActiveDbTarget;
  item: DesktopDbObjectItem;
  database?: string | null;
}): void {
  if (payload.item.kind.toLowerCase() === "view") {
    openViewDesignerTab(payload.target, {
      database: payload.database,
      schema: payload.item.schema,
      viewName: payload.item.name,
      isNew: false,
    });
    return;
  }
  openTableDesignerTab(payload.target, {
    database: payload.database,
    schema: payload.item.schema,
    tableName: payload.item.name,
    isNew: false,
    initialSubTab: "columns",
  });
}

function handleOpenSelectFromTab(payload: {
  tab: RelationalWorkspaceTab;
  columnNames: string[];
}): void {
  if (payload.tab.kind !== "browse" && payload.tab.kind !== "structure") return;
  const target = resolveTargetFromRelationalTab(payload.tab);
  if (!target) return;
  const sql = buildSelectSqlTemplate({
    engine: payload.tab.engine,
    table: payload.tab.table,
    schema: payload.tab.schema,
    columnNames: payload.columnNames,
    limit: 100,
  });
  openSqlQueryTab(target, sql, `SELECT ${payload.tab.table}`, {
    database: payload.tab.kind === "browse" ? payload.tab.database : null,
    schema: payload.tab.schema,
  });
}

function handleOpenDdlFromTab(payload: { tab: RelationalWorkspaceTab; ddl: string }): void {
  const target = resolveTargetFromRelationalTab(payload.tab);
  if (!target) return;
  openSqlQueryTab(target, payload.ddl, "DDL");
}

function handleQueryByColumnFromTab(payload: {
  tab: RelationalWorkspaceTab;
  columnName: string;
}): void {
  if (payload.tab.kind !== "structure") return;
  const target = resolveTargetFromRelationalTab(payload.tab);
  if (!target) return;
  const baseSelect = buildSelectSqlTemplate({
    engine: payload.tab.engine,
    table: payload.tab.table,
    schema: payload.tab.schema,
    limit: 100,
  }).replace(/;\s*$/, "");
  const colQuoted = quoteSqlIdentifier(payload.columnName, payload.tab.engine);
  const sql = baseSelect.replace(/\n?LIMIT 100$/, `\nWHERE ${colQuoted} IS NOT NULL\nLIMIT 100;`);
  openSqlQueryTab(
    target,
    sql,
    t(
      `查询 ${payload.tab.table}.${payload.columnName}`,
      `Query ${payload.tab.table}.${payload.columnName}`,
    ),
  );
}

function handleBrowseFromStructureTab(tab: RelationalWorkspaceTab): void {
  if (tab.kind !== "structure") return;
  const target = resolveTargetFromRelationalTab(tab);
  if (!target) return;
  openBrowseTableTab(target, tab.schema, tab.table);
}

function handleNavigateForeignKey(payload: {
  tab: TableBrowseTab;
  event: ForeignKeyDrilldownEvent;
}): void {
  const target = resolveTargetFromRelationalTab(payload.tab);
  if (!target) return;
  openBrowseTableTab(
    target,
    payload.event.targetSchema ?? payload.tab.schema,
    payload.event.targetTable,
    {
      database: payload.tab.database,
      initialFilterColumn: payload.event.targetColumn,
      initialFilterValue: payload.event.value,
    },
  );
}

function handleDesignerSaved(payload: { tab: RelationalWorkspaceTab; objectName: string }): void {
  const tab = payload.tab;
  if (tab.kind === "table-designer" && payload.objectName) {
    tab.isNew = false;
    tab.tableName = payload.objectName;
    tab.title = `${t("表设计")} · ${payload.objectName}`;
  } else if (tab.kind === "view-designer" && payload.objectName) {
    tab.isNew = false;
    tab.viewName = payload.objectName;
    tab.title = `${t("视图设计")} · ${payload.objectName}`;
  } else if (tab.kind === "routine-designer" && payload.objectName) {
    tab.isNew = false;
    tab.routineName = payload.objectName;
    tab.title = `${t("例程设计")} · ${payload.objectName}`;
  } else if (tab.kind === "user-designer" && payload.objectName) {
    tab.isNew = false;
    tab.initialUsername = payload.objectName;
    tab.title = t("用户管理");
  }
  void handleCatalogChanged(tab.targetKey);
}

function handleBrowseFromDesigner(payload: { tab: TableDesignerTab; tableName: string }): void {
  const target = resolveTargetFromRelationalTab(payload.tab);
  if (!target) return;
  openBrowseTableTab(target, payload.tab.target.schema ?? null, payload.tableName, {
    database: payload.tab.target.database ?? null,
  });
}

function handleDesignTableFromEr(payload: {
  tab: ErDiagramTab;
  tableName: string;
  schema?: string | null;
}): void {
  const target = resolveTargetFromRelationalTab(payload.tab);
  if (!target) return;
  openTableDesignerTab(target, {
    database: payload.tab.target.database,
    schema: payload.schema ?? payload.tab.target.schema,
    tableName: payload.tableName,
    isNew: false,
    initialSubTab: "columns",
  });
}

function openPendingScript(): void {
  const target = activeTarget.value;
  if (!pendingScript || !target || !ENGINE_META[target.engine].isRelational) return;
  openSqlQueryTab(target, pendingScript, "SQL");
  pendingScript = undefined;
}

async function applyIncomingParams(params?: DesktopOpenParams | null): Promise<void> {
  if (!params) return;
  if (
    params.commandId === "new-connection" ||
    params.command === "new-connection" ||
    params.intent === "new-connection"
  ) {
    openCreateConnectionModal();
    return;
  }
  const intent = resolveOpenSqliteFileIntent(params);
  if (!intent && params.intent !== "open-sqlite-file") return;
  try {
    const path = intent?.filePath || String(params.name ?? params.path ?? "");
    const parentDir = path.includes("/") ? path.slice(0, path.lastIndexOf("/")) || "/" : undefined;
    const token = typeof params.grantToken === "string" ? params.grantToken : undefined;
    if (/\.sql$/i.test(path)) {
      const grant =
        token ||
        (await client.dialogs.openFile({ accept: [".sql"], initialPath: parentDir }))?.grantToken;
      if (!grant) return;
      try {
        pendingScript = (await api.readScript(grant)).text;
        openPendingScript();
        if (pendingScript) await feedback.tip.info(t("请选择关系型连接以打开脚本"));
      } catch {
        const relTarget = resolveFirstRelationalTarget();
        if (relTarget) {
          openImportExportWizard(relTarget, { mode: "sqlFile" });
        } else {
          await feedback.tip.info(t("请选择关系型连接以打开脚本"));
        }
      }
      return;
    }
    const grant =
      token ||
      (
        await client.dialogs.openFile({
          accept: [".db", ".sqlite", ".sqlite3"],
          initialPath: parentDir,
        })
      )?.grantToken;
    if (grant) await handleAdhocModalSubmit(grant);
  } catch (error) {
    await feedback.notifyError(error, t("打开授权文件失败"));
  }
}

function setLanguage(locale?: string): void {
  currentLocale.value = locale || "zh-CN";
  document.documentElement.lang = currentLocale.value;
}

onMounted(async () => {
  setupResponsiveCollapseObserver();
  stopCommands = client.commands.onExecute(({ id }) => {
    if (id === "new-connection") openCreateConnectionModal();
  });
  stopIntents = client.intents.onReceive(({ intent, payload }) => {
    const params =
      typeof payload === "string" ? { filePath: payload } : (payload as DesktopOpenParams);
    void applyIncomingParams({ ...params, intent });
  });
  stopLocale = client.locale.subscribe(setLanguage);
  stopWindowOpenedWatch = client.onWindowOpened((params) => {
    void applyIncomingParams(params);
  });

  try {
    await loading.withLoading(async () => {
      const context = await client.ready();
      theme.initialize(context);
      await hydrateSidebarState();
      setLanguage(context.locale);
      ready.value = true;
      await loadConnections();
      await applyIncomingParams(context.params);
    }, t("正在加载数据库连接…"));
  } catch (error) {
    await feedback.notifyError(error, t("连接桌面工作台宿主失败"));
  }
});

onBeforeUnmount(() => {
  if (pendingWriteResolver) {
    pendingWriteResolver(false);
    pendingWriteResolver = null;
  }
  autocompleteColumnsCache.clear();
  autocompleteInFlight.clear();
  rootResizeObserver?.disconnect();
  rootResizeObserver = undefined;
  stopCommands?.();
  stopIntents?.();
  stopLocale?.();
  stopWindowOpenedWatch?.();
  disposeSqlMonacoThemeObserver();
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main ref="rootRef" class="db-studio-root" data-testid="db-studio-app">
    <template v-if="ready">
      <DbTopToolbar
        :active-target="activeTarget"
        :connections="connections"
        :adhoc-files="adhocFiles"
        :active-database="toolbarActiveDatabase"
        :active-schema="toolbarActiveSchema"
        :can-query="true"
        :can-write="true"
        :can-manage="true"
        :refresh-busy="refreshBusy"
        :redis-tab-mode="redisTabMode"
        @select-connection="selectConnection"
        @select-adhoc="selectAdhoc"
        @open-create-connection="openCreateConnectionModal"
        @open-adhoc-sqlite="adhocModalOpen = true"
        @new-sql-tab="activeTarget && openSqlQueryTab(activeTarget)"
        @update:redis-tab-mode="redisTabMode = $event"
        @refresh="refreshAll"
      />

      <div class="db-main-body">
        <DbActivityRail
          :active-activity="activeSidebarActivity"
          :sidebar-collapsed="sidebarCollapsed"
          :open-tabs-count="tabs.length"
          :dirty-tabs-count="dirtyTabsCount"
          @toggle="handleToggleActivity"
        />

        <div
          v-show="!sidebarCollapsed"
          class="db-sidebar-host"
          :style="{ width: `${sidebarWidth}px` }"
        >
          <NavicatObjectTree
            v-show="activeSidebarActivity === 'explorer'"
            ref="sidebarRef"
            :connections="connections"
            :adhoc-files="adhocFiles"
            :active-target-key="activeTargetKey"
            :schema-api="schemaApi"
            :test-results="testResults"
            :testing-ids="testingIds"
            :can-manage="true"
            :can-query="true"
            :can-write="true"
            :run-confirmed-write="runConfirmedWriteAdapter"
            @collapse-panel="setSidebarCollapsed(true)"
            @select-connection="selectConnection"
            @test-connection="handleTestConnection"
            @edit-connection="openEditConnectionModal"
            @delete-connection="openDeleteConnectionModal"
            @select-adhoc="selectAdhoc"
            @save-adhoc="openSaveAdhocModal"
            @remove-adhoc="removeAdhocFile"
            @reload-objects="handleCatalogChanged($event.key)"
            @catalog-hydrated="handleCatalogHydrated"
            @browse-table="
              openBrowseTableTab($event.target, $event.item.schema, $event.item.name, {
                database: $event.database,
              })
            "
            @describe-table="handleDescribeFromTree"
            @generate-select="handleGenerateSelectFromTree"
            @schema-action="handleNavicatTreeAction"
            @notify="notify"
          />

          <DbQueriesSidebarPane
            v-show="activeSidebarActivity === 'queries'"
            ref="queriesSidebarRef"
            :active-target="activeTarget"
            :data-api="dataApi"
            :can-query="true"
            @collapse-panel="setSidebarCollapsed(true)"
            @new-sql-tab="activeTarget && openSqlQueryTab(activeTarget)"
            @open-saved-query="handleOpenSavedQueryFromSidebar"
            @open-history-sql="handleOpenHistoryFromSidebar"
            @saved-queries-changed="handleCatalogChanged()"
            @notify="notify"
          />

          <DbToolsSidebarPane
            v-if="activeSidebarActivity === 'tools'"
            :active-target="activeTarget"
            :has-relational-target="hasRelationalTarget"
            :can-write="true"
            @collapse-panel="setSidebarCollapsed(true)"
            @open-structure-sync="openStructureSyncTab(activeTarget)"
            @open-data-sync="openDataSyncTab(activeTarget)"
            @open-import-wizard="
              activeTarget && openImportExportWizard(activeTarget, { mode: 'import' })
            "
            @open-export-wizard="
              activeTarget && openImportExportWizard(activeTarget, { mode: 'export' })
            "
            @open-run-sql-file="
              activeTarget && openImportExportWizard(activeTarget, { mode: 'sqlFile' })
            "
            @new-table-tab="activeTarget && openTableDesignerTab(activeTarget, { isNew: true })"
            @open-er-diagram="activeTarget && openErDiagramTab(activeTarget)"
            @open-user-manager="activeTarget && openUserDesignerTab(activeTarget)"
            @open-server-monitor="activeTarget && openServerMonitorTab(activeTarget)"
          />

          <DbOpenTabsSidebarPane
            v-if="activeSidebarActivity === 'tabs'"
            :tabs="tabs"
            :active-tab-id="activeTabId"
            :busy-tab-ids="busyTabIds"
            :dirty-tab-ids="dirtyTabIds"
            :can-open-new-sql="
              Boolean(activeTarget && ENGINE_META[activeTarget.engine].isRelational)
            "
            @collapse-panel="setSidebarCollapsed(true)"
            @select-tab="handleSelectTabFromSidebar"
            @close-tab="closeRelationalTab"
            @close-clean-tabs="handleCloseCleanTabs"
            @new-sql-tab="activeTarget && openSqlQueryTab(activeTarget)"
          />
        </div>

        <div
          v-show="!sidebarCollapsed"
          class="db-splitter"
          role="separator"
          aria-orientation="vertical"
          :aria-label="t('调整连接树侧边栏宽度')"
          @pointerdown="beginSidebarResize"
          @pointermove="moveSidebarResize"
          @pointerup="endSidebarResize"
          @pointercancel="endSidebarResize"
        />

        <div class="db-workspace-host">
          <AppPageTransition :page-key="workspaceViewKey" direction="fade">
            <RedisWorkspace
              v-if="activeTarget?.kind === 'connection' && activeTarget.engine === 'redis'"
              ref="redisWorkspaceRef"
              :connection="activeTarget.connection"
              :api="api"
              :tab-mode="redisTabMode"
              :can-query="true"
              :can-write="true"
              :run-confirmed-write="
                (opts) =>
                  runConfirmedWriteForTarget({
                    targetLabel: targetDisplayLabelWithEnv(
                      activeTarget,
                      activeTarget?.kind === 'connection' ? activeTarget.name : 'Redis',
                    ),
                    engineLabel: 'Redis',
                    ...opts,
                  })
              "
              @update:tab-mode="redisTabMode = $event"
              @notify="notify"
            />

            <RelationalWorkspace
              v-else
              ref="relationalWorkspaceRef"
              :tabs="tabs"
              :active-tab-id="activeTabId"
              :active-target="activeTarget"
              :connections="connections"
              :adhoc-files="adhocFiles"
              :api="api"
              :data-api="dataApi"
              :schema-api="schemaApi"
              :can-query="true"
              :can-write="true"
              :can-manage="true"
              :has-relational-target="hasRelationalTarget"
              :available-databases-by-target="availableDatabasesByTarget"
              :available-schemas-by-target="availableSchemasByTarget"
              :schema-context-by-target="schemaContextByTarget"
              :run-confirmed-write="runConfirmedWriteAdapter"
              :request-tab-write-confirmation="requestTabWriteConfirmation"
              @select-tab="handleSelectRelationalTab"
              @close-tab="closeRelationalTab"
              @new-sql-tab="activeTarget && openSqlQueryTab(activeTarget)"
              @new-table-tab="activeTarget && openTableDesignerTab(activeTarget, { isNew: true })"
              @open-structure-sync="openStructureSyncTab(activeTarget)"
              @open-create-connection="openCreateConnectionModal"
              @open-adhoc-sqlite="adhocModalOpen = true"
              @tab-busy-change="
                ({ tabId, busy }) => {
                  if (busy) busyTabIds[tabId] = true;
                  else delete busyTabIds[tabId];
                }
              "
              @tab-dirty-change="
                ({ tabId, dirty }) => {
                  if (dirty) dirtyTabIds[tabId] = true;
                  else delete dirtyTabIds[tabId];
                }
              "
              @update-sql="
                ({ tabId, sql }) => {
                  const found = tabs.find(
                    (tab): tab is SqlQueryTab => tab.id === tabId && tab.kind === 'sql',
                  );
                  if (found) found.sql = sql;
                }
              "
              @update-sql-context="
                ({ tabId, database, schema }) => {
                  const found = tabs.find(
                    (tab): tab is SqlQueryTab => tab.id === tabId && tab.kind === 'sql',
                  );
                  if (found) {
                    found.database = database;
                    found.schema = schema;
                    const resolved = resolveTargetByKey(found.targetKey);
                    if (resolved) void ensureAutocompleteColumnsLoaded(resolved, database, schema);
                  }
                }
              "
              @open-select-from-tab="handleOpenSelectFromTab"
              @open-ddl-from-tab="handleOpenDdlFromTab"
              @query-by-column-from-tab="handleQueryByColumnFromTab"
              @browse-from-structure-tab="handleBrowseFromStructureTab"
              @open-export-from-tab="
                ({ tab, database, schema, table }) => {
                  const resolved = resolveTargetFromRelationalTab(tab);
                  if (resolved) {
                    openImportExportWizard(resolved, { mode: 'export', database, schema, table });
                  }
                }
              "
              @open-import-from-tab="
                ({ tab, database, schema, table }) => {
                  const resolved = resolveTargetFromRelationalTab(tab);
                  if (resolved) {
                    openImportExportWizard(resolved, { mode: 'import', database, schema, table });
                  }
                }
              "
              @navigate-foreign-key="handleNavigateForeignKey"
              @designer-saved="handleDesignerSaved"
              @browse-from-designer="handleBrowseFromDesigner"
              @design-table-from-er="handleDesignTableFromEr"
              @catalog-changed="handleCatalogChanged"
              @notify="notify"
            />
          </AppPageTransition>
        </div>
      </div>
    </template>

    <section v-else class="db-empty-gate" role="status">
      {{ t("正在连接 MistyBerry 桌面工作台…") }}
    </section>

    <AppLoadingOverlay :visible="loading.visible.value" :text="loading.text.value" />

    <ConnectionFormModal
      :api="api"
      :open="connModalOpen"
      :busy="connModalBusy"
      :editing="connModalEditing"
      :initial="connModalInitial"
      @cancel="connModalOpen = false"
      @error="notify($event, 'warning')"
      @submit="handleConnectionFormSubmit"
    />

    <AdhocSqliteModal
      :api="api"
      :open="adhocModalOpen"
      @cancel="adhocModalOpen = false"
      @error="notify($event, 'error')"
      @submit="handleAdhocModalSubmit"
    />

    <DeleteConnectionModal
      :open="deleteModalOpen"
      :busy="deleteModalBusy"
      :target="deleteTarget"
      @cancel="deleteModalOpen = false"
      @confirm="confirmDeleteConnection"
    />

    <ImportExportWizardModal
      :open="wizardState.open"
      :engine="wizardState.engine"
      :target="wizardState.target"
      :target-label="wizardState.targetLabel"
      :schema-api="schemaApi"
      :initial-mode="wizardState.mode"
      :initial-table="wizardState.initialTable"
      :initial-sql-dump-mode="wizardState.initialSqlDumpMode"
      :initial-format="wizardState.initialFormat"
      :available-tables="wizardState.availableTables"
      :read-only="wizardState.readOnly"
      :run-confirmed-write="runConfirmedWriteAdapter"
      @close="wizardState.open = false"
      @completed="handleCatalogChanged(wizardState.targetKey)"
      @notify="notify"
    />

    <WriteConfirmModal
      :open="writeConfirmOpen"
      :busy="writeConfirmBusy"
      :request="writeConfirmRequest"
      @cancel="cancelWriteModalAction"
      @confirm="confirmWriteModalAction"
    />
  </main>
</template>
