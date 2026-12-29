<script setup lang="ts">
import {
  createDesktopClient,
  useAppFeedback,
  useAppLoading,
  type DesktopDbConnectionInput,
  type DesktopDbTarget,
  type DesktopOpenParams,
} from "@harbor/desktop-sdk";
import AppLoadingOverlay from "@harbor/desktop-sdk/ui/AppLoadingOverlay.vue";
import AppPageTransition from "@harbor/desktop-sdk/ui/AppPageTransition.vue";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { computed, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { createDbStudioApi } from "./api";
import AdhocSqliteModal from "./components/AdhocSqliteModal.vue";
import ConnectionFormModal from "./components/ConnectionFormModal.vue";
import DbCollapsedRail from "./components/DbCollapsedRail.vue";
import DbExplorerSidebar from "./components/DbExplorerSidebar.vue";
import DbTopToolbar from "./components/DbTopToolbar.vue";
import DeleteConnectionModal from "./components/DeleteConnectionModal.vue";
import RedisWorkspace from "./components/RedisWorkspace.vue";
import RelationalWorkspace from "./components/RelationalWorkspace.vue";
import WriteConfirmModal from "./components/WriteConfirmModal.vue";
import {
  AUTO_COLLAPSE_WIDTH,
  DEFAULT_SIDEBAR_WIDTH,
  ENGINE_META,
  MAX_SIDEBAR_WIDTH,
  MIN_SIDEBAR_WIDTH,
  SIDEBAR_COLLAPSED_STORAGE_KEY,
  SIDEBAR_WIDTH_STORAGE_KEY,
} from "./definitions/constants";
import type {
  ActiveDbTarget,
  AdhocSqliteEntry,
  ConnectionFormDraft,
  DesktopDbConnection,
  DesktopDbConnectionTestResult,
  DesktopDbObjectItem,
  RedisWorkspaceTabMode,
  RelationalWorkspaceTab,
  SqlQueryTab,
  TargetObjectTreeState,
  WriteConfirmationRequest,
} from "./definitions/types";
import { createEmptyConnectionDraft, draftFromConnection } from "./helpers/connectionForm";
import { resolveOpenSqliteFileIntent } from "./helpers/intentAndPaths";
import { disposeSqlMonacoThemeObserver } from "./helpers/monacoSetup";
import {
  buildSelectSqlTemplate,
  quoteSqlIdentifier,
  resolveExecutableSqlText,
} from "./helpers/sqlGenerator";
import { executeWithWriteConfirmation } from "./helpers/writeConfirmation";
import { locale as currentLocale, t } from "./locale";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const feedback = useAppFeedback(client);
const loading = useAppLoading({ delayMs: 100 });
const api = createDbStudioApi(client);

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

const objectTrees = reactive<Record<string, TargetObjectTreeState>>({});
const testResults = reactive<Record<string, DesktopDbConnectionTestResult>>({});
const testingIds = reactive<Record<string, boolean>>({});

const tabs = ref<RelationalWorkspaceTab[]>([]);
const activeTabId = ref<string | null>(null);
let tabSeq = 0;

const redisTabMode = ref<RedisWorkspaceTabMode>("keys");
const redisWorkspaceRef = ref<{ reloadWorkspace: () => Promise<void> }>();
const sidebarRef = ref<{ setTargetExpanded: (key: string, value: boolean) => void }>();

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
});

const workspaceViewKey = computed<string>(() => {
  if (activeTarget.value?.kind === "connection" && activeTarget.value.engine === "redis") {
    return `redis:${activeTarget.value.connectionId}`;
  }
  return tabs.value.length > 0 ? "relational-tabs" : "relational-empty";
});

function toDbTarget(target: ActiveDbTarget): DesktopDbTarget {
  return target.kind === "connection"
    ? { connectionId: target.connectionId }
    : { sqliteFilePath: target.filePath };
}

function targetDisplayLabel(target: ActiveDbTarget): string {
  return target.kind === "connection" ? target.name : target.fileName;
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

async function hydrateSidebarState(): Promise<void> {
  try {
    const [widthEntry, collapsedEntry] = await Promise.all([
      client.storage.get<string | number>(SIDEBAR_WIDTH_STORAGE_KEY),
      client.storage.get<string>(SIDEBAR_COLLAPSED_STORAGE_KEY),
    ]);
    const val = Number(widthEntry?.value);
    if (Number.isFinite(val) && val >= MIN_SIDEBAR_WIDTH && val <= MAX_SIDEBAR_WIDTH) {
      sidebarWidth.value = Math.round(val);
    }
    if (collapsedEntry?.value === "1" || collapsedEntry?.value === "0") {
      manualCollapseOverride = collapsedEntry.value === "1";
      sidebarCollapsed.value = manualCollapseOverride;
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

async function loadConnections(): Promise<void> {
  const res = await api.listConnections();
  connections.value = res.items;

  if (!activeTargetKey.value && res.items.length > 0) {
    const first = res.items[0]!;
    selectConnection(first);
  }
}

async function loadObjectTree(target: ActiveDbTarget, force = false): Promise<void> {
  if (!ENGINE_META[target.engine].isRelational) return;
  const existing = objectTrees[target.key];
  if (existing?.loading) return;
  if (existing?.loaded && !force) return;

  objectTrees[target.key] = {
    loading: true,
    loaded: existing?.loaded ?? false,
    failed: false,
    schemas: existing?.schemas ?? [],
    items: existing?.items ?? [],
  };

  try {
    const res = await api.listObjects(toDbTarget(target));
    objectTrees[target.key] = {
      loading: false,
      loaded: true,
      failed: false,
      schemas: res.schemas,
      items: res.items,
    };
  } catch (error) {
    objectTrees[target.key] = {
      loading: false,
      loaded: false,
      failed: true,
      schemas: [],
      items: [],
    };
    await feedback.notifyError(error, t("加载数据库对象树失败"));
  }
}

function selectConnection(conn: DesktopDbConnection): void {
  const key = `conn:${conn.id}`;
  activeTargetKey.value = key;
  sidebarRef.value?.setTargetExpanded(key, true);
  openPendingScript();
  if (ENGINE_META[conn.engine].isRelational) {
    void loadObjectTree(
      {
        kind: "connection",
        key,
        connectionId: conn.id,
        name: conn.name,
        engine: conn.engine,
        readOnly: conn.readOnly,
        connection: conn,
      },
      false,
    );
  }
}

function selectAdhoc(entry: AdhocSqliteEntry): void {
  activeTargetKey.value = entry.key;
  sidebarRef.value?.setTargetExpanded(entry.key, true);
  openPendingScript();
  void loadObjectTree(
    {
      kind: "adhoc-sqlite",
      key: entry.key,
      filePath: entry.filePath,
      fileName: entry.fileName,
      sizeBytes: entry.sizeBytes,
      writableByProcess: entry.writableByProcess,
      existingConnectionId: entry.existingConnectionId,
      engine: "sqlite",
      readOnly: true,
    },
    false,
  );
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

  activeTargetKey.value = key;
  setSidebarCollapsed(false, false);
  sidebarRef.value?.setTargetExpanded(key, true);
  openPendingScript();

  objectTrees[key] = {
    loading: false,
    loaded: true,
    failed: false,
    schemas: ["main"],
    items: inspected.tables,
  };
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
  delete objectTrees[key];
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
      void loadObjectTree(
        {
          kind: "connection",
          key: `conn:${saved.id}`,
          connectionId: saved.id,
          name: saved.name,
          engine: saved.engine,
          readOnly: saved.readOnly,
          connection: saved,
        },
        true,
      );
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
    delete objectTrees[key];
    delete testResults[target.id];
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
          await loadObjectTree(current, true);
        }
      }
    }, t("正在刷新连接与对象…"));
  } catch (error) {
    await feedback.notifyError(error, t("刷新 Harbor DB 状态失败"));
  } finally {
    refreshBusy.value = false;
  }
}

function openSqlQueryTab(
  target: ActiveDbTarget,
  initialSql = "",
  titlePrefix = t("SQL 查询"),
): void {
  if (!ENGINE_META[target.engine].isRelational) return;
  const seq = ++tabSeq;
  const tab: SqlQueryTab = {
    id: `tab_${seq}`,
    kind: "sql",
    title: `${titlePrefix} #${seq}`,
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: target.engine,
    target: toDbTarget(target),
    readOnlyTarget: target.readOnly,
    sql: initialSql || t("-- 输入 SQL 语句，按 Ctrl+Enter 执行\nSELECT 1 AS ok;"),
    maxRows: 500,
    timeoutSeconds: 30,
    executing: false,
    result: null,
    activeResultSetIndex: 0,
  };
  tabs.value.push(tab);
  activeTabId.value = tab.id;
  activeTargetKey.value = target.key;
}

function openBrowseTableTab(target: ActiveDbTarget, schema: string | null, table: string): void {
  const existing = tabs.value.find(
    (t) =>
      t.kind === "browse" &&
      t.targetKey === target.key &&
      (t.schema ?? "") === (schema ?? "") &&
      t.table === table,
  );
  activeTargetKey.value = target.key;
  if (existing) {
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
    schema,
    table,
  });
  activeTabId.value = id;
}

function openStructureTableTab(target: ActiveDbTarget, schema: string | null, table: string): void {
  const existing = tabs.value.find(
    (t) =>
      t.kind === "structure" &&
      t.targetKey === target.key &&
      (t.schema ?? "") === (schema ?? "") &&
      t.table === table,
  );
  activeTargetKey.value = target.key;
  if (existing) {
    activeTabId.value = existing.id;
    return;
  }
  const id = `tab_${++tabSeq}`;
  tabs.value.push({
    id,
    kind: "structure",
    title: t(`结构 ${table}`, `Structure ${table}`),
    targetKey: target.key,
    targetLabel: targetDisplayLabel(target),
    engine: target.engine,
    target: toDbTarget(target),
    schema,
    table,
  });
  activeTabId.value = id;
}

function closeRelationalTab(tabId: string): void {
  const idx = tabs.value.findIndex((t) => t.id === tabId);
  if (idx < 0) return;
  tabs.value.splice(idx, 1);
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

async function handleExecuteSqlInTab(payload: {
  tabId: string;
  selectedText: string;
}): Promise<void> {
  const tab = tabs.value.find((t): t is SqlQueryTab => t.id === payload.tabId && t.kind === "sql");
  if (!tab || tab.executing) return;

  const resolved = resolveExecutableSqlText(tab.sql, payload.selectedText);
  if (!resolved.sql) {
    await feedback.tip.warning(t("请输入需要执行的 SQL 语句"));
    return;
  }

  tab.executing = true;
  try {
    const outcome = await runConfirmedWriteForTarget({
      targetLabel: tab.targetLabel,
      engineLabel: ENGINE_META[tab.engine].label,
      title: t("确认执行 SQL 写入 / DDL 语句"),
      operationKindLabel: "SQL WRITE / DDL",
      previewText: resolved.sql,
      attempt: (confirmWrite) =>
        api.executeSql({
          ...tab.target,
          sql: resolved.sql,
          maxRows: tab.maxRows,
          timeoutSeconds: tab.timeoutSeconds,
          ...(confirmWrite ? { confirmWrite: true } : {}),
        }),
    });
    if (!outcome.confirmed) {
      return;
    }

    tab.result = outcome.value;
    tab.activeResultSetIndex = 0;

    if (outcome.value.classification === "ddl") {
      const target = activeTarget.value;
      if (target && target.key === tab.targetKey) {
        void loadObjectTree(target, true);
      }
    }
  } catch (error) {
    await feedback.notifyError(error, t("SQL 语句执行失败"));
  } finally {
    tab.executing = false;
  }
}

function resolveTargetFromRelationalTab(tab: RelationalWorkspaceTab): ActiveDbTarget | null {
  if (tab.targetKey.startsWith("conn:")) {
    const conn = connections.value.find((c) => `conn:${c.id}` === tab.targetKey);
    if (conn) {
      return {
        kind: "connection",
        key: tab.targetKey,
        connectionId: conn.id,
        name: conn.name,
        engine: conn.engine,
        readOnly: conn.readOnly,
        connection: conn,
      };
    }
  } else {
    const adhoc = adhocFiles.value.find((a) => a.key === tab.targetKey);
    if (adhoc) {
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
  }
  return activeTarget.value;
}

function handleGenerateSelectFromTree(payload: {
  target: ActiveDbTarget;
  item: DesktopDbObjectItem;
}): void {
  const sql = buildSelectSqlTemplate({
    engine: payload.target.engine,
    table: payload.item.name,
    schema: payload.item.schema,
    limit: 100,
  });
  openSqlQueryTab(payload.target, sql, `SELECT ${payload.item.name}`);
}

function handleOpenSelectFromTab(payload: {
  tab: RelationalWorkspaceTab;
  columnNames: string[];
}): void {
  if (payload.tab.kind === "sql") return;
  const target = resolveTargetFromRelationalTab(payload.tab);
  if (!target) return;
  const sql = buildSelectSqlTemplate({
    engine: payload.tab.engine,
    table: payload.tab.table,
    schema: payload.tab.schema,
    columnNames: payload.columnNames,
    limit: 100,
  });
  openSqlQueryTab(target, sql, `SELECT ${payload.tab.table}`);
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
  if (payload.tab.kind === "sql") return;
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
      pendingScript = (await api.readScript(grant)).text;
      openPendingScript();
      if (pendingScript) await feedback.tip.info(t("请选择关系型连接以打开脚本"));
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
        :sidebar-collapsed="sidebarCollapsed"
        :active-target="activeTarget"
        :can-query="true"
        :can-write="true"
        :can-manage="true"
        :refresh-busy="refreshBusy"
        :redis-tab-mode="redisTabMode"
        @toggle-sidebar="setSidebarCollapsed(!sidebarCollapsed)"
        @open-create-connection="openCreateConnectionModal"
        @open-adhoc-sqlite="adhocModalOpen = true"
        @save-adhoc-as-connection="
          activeTarget?.kind === 'adhoc-sqlite' &&
          openSaveAdhocModal({
            key: activeTarget.key,
            filePath: activeTarget.filePath,
            fileName: activeTarget.fileName,
            sizeBytes: activeTarget.sizeBytes,
            writableByProcess: activeTarget.writableByProcess,
            existingConnectionId: activeTarget.existingConnectionId,
            initialTables: [],
          })
        "
        @new-sql-tab="activeTarget && openSqlQueryTab(activeTarget)"
        @update:redis-tab-mode="redisTabMode = $event"
        @refresh="refreshAll"
      />

      <div class="db-main-body">
        <DbCollapsedRail
          v-if="sidebarCollapsed"
          :connections="connections"
          :adhoc-files="adhocFiles"
          :active-target-key="activeTargetKey"
          :can-manage="true"
          @expand-sidebar="setSidebarCollapsed(false)"
          @open-create-connection="openCreateConnectionModal"
          @open-adhoc-sqlite="adhocModalOpen = true"
          @select-connection="selectConnection"
          @select-adhoc="selectAdhoc"
        />

        <template v-else>
          <div class="db-sidebar-host" :style="{ width: `${sidebarWidth}px` }">
            <DbExplorerSidebar
              ref="sidebarRef"
              :connections="connections"
              :adhoc-files="adhocFiles"
              :active-target-key="activeTargetKey"
              :object-trees="objectTrees"
              :test-results="testResults"
              :testing-ids="testingIds"
              :can-manage="true"
              :can-query="true"
              @select-connection="selectConnection"
              @test-connection="handleTestConnection"
              @edit-connection="openEditConnectionModal"
              @delete-connection="openDeleteConnectionModal"
              @select-adhoc="selectAdhoc"
              @save-adhoc="openSaveAdhocModal"
              @remove-adhoc="removeAdhocFile"
              @reload-objects="loadObjectTree($event, true)"
              @browse-table="
                openBrowseTableTab($event.target, $event.item.schema, $event.item.name)
              "
              @describe-table="
                openStructureTableTab($event.target, $event.item.schema, $event.item.name)
              "
              @generate-select="handleGenerateSelectFromTree"
            />
          </div>

          <div
            class="db-splitter"
            role="separator"
            aria-orientation="vertical"
            :aria-label="t('调整连接树侧边栏宽度')"
            @pointerdown="beginSidebarResize"
            @pointermove="moveSidebarResize"
            @pointerup="endSidebarResize"
            @pointercancel="endSidebarResize"
          />
        </template>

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
                    targetLabel: activeTarget?.kind === 'connection' ? activeTarget.name : 'Redis',
                    engineLabel: 'Redis',
                    ...opts,
                  })
              "
              @update:tab-mode="redisTabMode = $event"
              @notify="notify"
            />

            <RelationalWorkspace
              v-else
              :tabs="tabs"
              :active-tab-id="activeTabId"
              :active-target="activeTarget"
              :api="api"
              :can-query="true"
              :can-write="true"
              :can-manage="true"
              @select-tab="activeTabId = $event"
              @close-tab="closeRelationalTab"
              @new-sql-tab="activeTarget && openSqlQueryTab(activeTarget)"
              @open-create-connection="openCreateConnectionModal"
              @open-adhoc-sqlite="adhocModalOpen = true"
              @update-sql="
                ({ tabId, sql }) => {
                  const found = tabs.find(
                    (t): t is SqlQueryTab => t.id === tabId && t.kind === 'sql',
                  );
                  if (found) found.sql = sql;
                }
              "
              @update-max-rows="
                ({ tabId, maxRows }) => {
                  const found = tabs.find(
                    (t): t is SqlQueryTab => t.id === tabId && t.kind === 'sql',
                  );
                  if (found) found.maxRows = maxRows;
                }
              "
              @update-timeout="
                ({ tabId, timeoutSeconds }) => {
                  const found = tabs.find(
                    (t): t is SqlQueryTab => t.id === tabId && t.kind === 'sql',
                  );
                  if (found) found.timeoutSeconds = timeoutSeconds;
                }
              "
              @update-result-set-index="
                ({ tabId, index }) => {
                  const found = tabs.find(
                    (t): t is SqlQueryTab => t.id === tabId && t.kind === 'sql',
                  );
                  if (found) found.activeResultSetIndex = index;
                }
              "
              @execute-sql="handleExecuteSqlInTab"
              @open-select-from-tab="handleOpenSelectFromTab"
              @open-ddl-from-tab="handleOpenDdlFromTab"
              @query-by-column-from-tab="handleQueryByColumnFromTab"
              @browse-from-structure-tab="handleBrowseFromStructureTab"
              @notify="notify"
            />
          </AppPageTransition>
        </div>
      </div>
    </template>

    <section v-else class="db-empty-gate" role="status">
      {{ t("正在连接 Harbor 桌面工作台…") }}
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

    <WriteConfirmModal
      :open="writeConfirmOpen"
      :busy="writeConfirmBusy"
      :request="writeConfirmRequest"
      @cancel="cancelWriteModalAction"
      @confirm="confirmWriteModalAction"
    />
  </main>
</template>
