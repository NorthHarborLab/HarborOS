<script setup lang="ts">
import { t, locale } from "./locale";
import {
  createDesktopClient,
  useAppFeedback,
  useAppLayout,
  useAppLoading,
  type AppNavItem,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import AppLoadingOverlay from "@mistyberry/desktop-sdk/ui/AppLoadingOverlay.vue";
import AppPageTransition from "@mistyberry/desktop-sdk/ui/AppPageTransition.vue";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { Plus, Radio, X } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { createApiClientModuleApi } from "./api";
import ApiSidebar from "./components/ApiSidebar.vue";
import ApiTopToolbar from "./components/ApiTopToolbar.vue";
import CollectionFormModal from "./components/CollectionFormModal.vue";
import ConfirmActionModal from "./components/ConfirmActionModal.vue";
import EnvironmentManageModal from "./components/EnvironmentManageModal.vue";
import ExportHttpModal from "./components/ExportHttpModal.vue";
import HttpWorkspacePane from "./components/HttpWorkspacePane.vue";
import ImportHttpModal from "./components/ImportHttpModal.vue";
import SaveRequestModal from "./components/SaveRequestModal.vue";
import StreamWorkspacePane from "./components/StreamWorkspacePane.vue";
import { MAX_STREAM_FRAMES } from "./definitions/constants";
import type {
  DesktopApiCollection,
  DesktopApiEnvironment,
  DesktopApiEnvironmentVariable,
  DesktopApiExportHttpResult,
  DesktopApiHistorySummary,
  DesktopApiImportHttpInput,
  DesktopApiRequest,
  DesktopApiStreamMode,
  HttpWorkspaceTab,
  SidebarTabKind,
  StreamTimelineItem,
  StreamWorkspaceTab,
  WorkspaceTab,
} from "./definitions/types";
import {
  buildPlaceholderOptions,
  buildRequestCreateInputFromTab,
  buildRequestUpdateInputFromTab,
  buildSendInputFromTab,
  buildStreamTicketInputFromTab,
  buildWsClientCloseMessage,
  buildWsClientSendMessage,
  classifyHttpMethodTone,
  createBlankHttpTab,
  createBlankStreamTab,
  createClientStreamTimelineItem,
  createHttpTabFromEndpoint,
  createHttpTabFromHistoryDetail,
  createHttpTabFromSavedRequest,
  errorMessage,
  formatStreamServerFrame,
  isConflictError,
  parseStreamServerFrame,
  resolveHtmlPreviewDocument,
  resolveImageDataUri,
  resolveIncomingApiClientIntent,
} from "./helpers";

const ACTIVE_ENV_STORAGE_KEY = "mistyberry:apiman:active-env:v1";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const feedback = useAppFeedback(client);
const loading = useAppLoading({ delayMs: 100 });
const api = createApiClientModuleApi(client);

const appRootRef = ref<HTMLElement>();
const ready = ref(false);
const widget = ref(false);
const pickedKeys = ref<string[]>([]);
const subscriptions: Array<() => void> = [];
const widgetState = ref<"loading" | "ready" | "error">("loading");
let disposed = false;

function notify(message: string, kind: "success" | "error" = "success"): void {
  if (kind === "error") {
    void feedback.tip.error(message);
  } else {
    void feedback.tip.success(message);
  }
}

function notifyFailure(error: unknown, fallback: string): void {
  if (isConflictError(error)) {
    void feedback.tip.error(errorMessage(error, fallback));
    return;
  }
  void feedback.notifyError(error, fallback);
}

async function pickSecret(): Promise<string | undefined> {
  try {
    const picked = await client.dialogs.pickSecret?.({ allowCreate: true });
    if (!picked) return;
    if (!pickedKeys.value.includes(picked.secretKey)) pickedKeys.value.push(picked.secretKey);
    return picked.secretKey;
  } catch (error) {
    notifyFailure(error, t("选择密钥失败"));
  }
}

const sidebarTab = ref<SidebarTabKind>("collections");

const collections = ref<DesktopApiCollection[]>([]);
const environments = ref<DesktopApiEnvironment[]>([]);
const history = ref<DesktopApiHistorySummary[]>([]);
const secretReferences = ref<string[]>([]);
const activeEnvironmentId = ref<string | null>(null);
const activeHistoryId = ref<string | null>(null);
const historyLoadingId = ref<string | null>(null);

const sidebarNavItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "collections",
    label: t("集合"),
    icon: "lucide:folder-kanban",
    badge: collections.value.length,
    title: t("请求集合 ({0})", collections.value.length),
  },
  {
    id: "history",
    label: t("历史"),
    icon: "lucide:history",
    badge: history.value.length,
    title: t("请求历史 ({0})", history.value.length),
  },
]);

const sidebarLayout = useAppLayout({
  items: sidebarNavItems,
  activeId: sidebarTab,
  persistenceKey: "mistyberry-apiman:sidebar",
  autoCollapseWidth: 640,
  onSelect: (id) => {
    if (id === "collections" || id === "history") {
      sidebarTab.value = id;
    }
  },
});

const sidebarCollapsed = sidebarLayout.isCollapsed;

function toggleSidebar(): void {
  sidebarLayout.toggleCollapsed();
}

function expandSidebarToTab(tab: SidebarTabKind): void {
  sidebarTab.value = tab;
  sidebarLayout.setCollapsed(false);
}

const tabs = ref<WorkspaceTab[]>([]);
const activeTabId = ref<string>("");

const refreshBusy = ref(false);
const saveRequestBusy = ref(false);
const collectionModalOpen = ref(false);
const editingCollection = ref<DesktopApiCollection | null>(null);
const collectionModalBusy = ref(false);

const saveRequestModalOpen = ref(false);
const saveRequestAsNew = ref(false);
const saveRequestPreferredCollectionId = ref<string | null>(null);

const envModalOpen = ref(false);
const envModalBusy = ref(false);

const importModalOpen = ref(false);
const importModalBusy = ref(false);

const exportModalOpen = ref(false);
const exportModalBusy = ref(false);
const exportInitialCollectionId = ref<string | null>(null);
const lastExportResult = ref<DesktopApiExportHttpResult | null>(null);

interface PendingConfirmAction {
  title: string;
  description: string;
  detailCode?: string | null;
  confirmText: string;
  run: () => Promise<void>;
}

const confirmModalOpen = ref(false);
const confirmBusy = ref(false);
const pendingConfirm = ref<PendingConfirmAction | null>(null);

let tabSeq = 0;
let frameSeq = 0;

const streamSockets = new Map<string, WebSocket | EventSource>();
const connecting = new Map<string, symbol>();

function nextTabId(prefix: string): string {
  return `${prefix}-${++tabSeq}`;
}

function nextFrameId(): string {
  return `frame-${++frameSeq}`;
}

async function readPersistedEnvId(): Promise<string | null> {
  try {
    const entry = await client.storage.get<string>(ACTIVE_ENV_STORAGE_KEY);
    return typeof entry?.value === "string" && entry.value ? entry.value : null;
  } catch {
    return null;
  }
}

function persistActiveEnvId(id: string | null): void {
  activeEnvironmentId.value = id;
  void (
    id
      ? client.storage.set(ACTIVE_ENV_STORAGE_KEY, id, { ttlMs: null })
      : client.storage.remove(ACTIVE_ENV_STORAGE_KEY)
  ).catch(() => undefined);
}

const availableKeys = computed(() => [
  ...new Set([...secretReferences.value, ...pickedKeys.value]),
]);

const activeEnvironment = computed(
  () => environments.value.find((env) => env.id === activeEnvironmentId.value) ?? null,
);

const placeholderOptions = computed(() =>
  buildPlaceholderOptions(activeEnvironment.value, availableKeys.value),
);

const activeTab = computed(
  () => tabs.value.find((tab) => tab.id === activeTabId.value) ?? tabs.value[0] ?? null,
);

const activeSavedRequestId = computed(() => {
  const current = activeTab.value;
  return current?.kind === "http" ? current.savedRequestId : null;
});

function updateTabById(
  tabId: string,
  patch: Partial<HttpWorkspaceTab> | Partial<StreamWorkspaceTab>,
): void {
  tabs.value = tabs.value.map((item) => {
    if (item.id !== tabId) return item;
    return { ...item, ...patch } as WorkspaceTab;
  });
}

function appendStreamFrame(tabId: string, item: StreamTimelineItem): void {
  tabs.value = tabs.value.map((tab) => {
    if (tab.id !== tabId || tab.kind !== "stream") return tab;
    const combined = [...tab.frames, item];
    const bounded =
      combined.length > MAX_STREAM_FRAMES
        ? combined.slice(combined.length - MAX_STREAM_FRAMES)
        : combined;
    return {
      ...tab,
      frames: bounded,
    };
  });
}

function closeStreamSocketForTab(tabId: string, sendCloseFrame = true): void {
  connecting.delete(tabId);
  const ws = streamSockets.get(tabId);
  if (!ws) return;
  streamSockets.delete(tabId);
  ws.onopen = null;
  ws.onmessage = null;
  ws.onerror = null;
  if (ws instanceof EventSource) {
    ws.close();
    return;
  }
  ws.onclose = null;
  try {
    if (sendCloseFrame && ws.readyState === WebSocket.OPEN) {
      ws.send(buildWsClientCloseMessage());
    }
    if (ws.readyState === WebSocket.OPEN || ws.readyState === WebSocket.CONNECTING) {
      ws.close(1000, "ApiClientDisconnect");
    }
  } catch {
    // Ignore socket teardown errors
  }
}

function closeAllStreamSockets(): void {
  connecting.clear();
  for (const tabId of Array.from(streamSockets.keys())) {
    closeStreamSocketForTab(tabId, true);
  }
}

function openNewHttpTab(collectionId: string | null = null): void {
  const created = createBlankHttpTab(nextTabId("http"), {
    savedCollectionId: collectionId,
  });
  tabs.value = [...tabs.value, created];
  activeTabId.value = created.id;
}

function openNewStreamTab(mode: DesktopApiStreamMode = "sse"): void {
  const created = createBlankStreamTab(nextTabId("stream"), mode);
  tabs.value = [...tabs.value, created];
  activeTabId.value = created.id;
}

function openDebugEndpointIntentTab(baseUrl: string): void {
  const created = createHttpTabFromEndpoint(baseUrl, nextTabId("intent"));
  tabs.value = [...tabs.value, created];
  activeTabId.value = created.id;
}

function closeTab(tabId: string): void {
  closeStreamSocketForTab(tabId, true);
  const idx = tabs.value.findIndex((item) => item.id === tabId);
  if (idx < 0) return;
  const remaining = tabs.value.filter((item) => item.id !== tabId);
  if (remaining.length === 0) {
    const fallback = createBlankHttpTab(nextTabId("http"));
    tabs.value = [fallback];
    activeTabId.value = fallback.id;
    return;
  }
  tabs.value = remaining;
  if (activeTabId.value === tabId) {
    const nextActive = remaining[Math.min(idx, remaining.length - 1)] ?? remaining[0];
    if (nextActive) {
      activeTabId.value = nextActive.id;
    }
  }
}

async function loadWorkspace(silent = false): Promise<void> {
  if (widget.value && (refreshBusy.value || disposed)) return;
  if (!silent || widget.value) refreshBusy.value = true;
  const run = async () => {
    const ws = await api.workspace();
    if (widget.value) {
      history.value = ws.history;
      widgetState.value = "ready";
      return;
    }
    secretReferences.value = ws.secretReferences;
    collections.value = ws.collections;
    environments.value = ws.environments;
    history.value = ws.history;

    if (
      activeEnvironmentId.value &&
      !ws.environments.some((env) => env.id === activeEnvironmentId.value)
    ) {
      persistActiveEnvId(ws.environments[0]?.id ?? null);
    } else if (!activeEnvironmentId.value && ws.environments.length > 0 && !silent) {
      const persisted = await readPersistedEnvId();
      if (persisted && ws.environments.some((env) => env.id === persisted)) {
        persistActiveEnvId(persisted);
      }
    }
  };
  try {
    if (silent || widget.value) {
      await run();
    } else {
      await loading.withLoading(run, t("正在加载工作区…"));
    }
  } catch (error) {
    if (widget.value) {
      const status = (error as { status?: number } | null)?.status;
      if (status === 401 || status === 403) history.value = [];
      widgetState.value = "error";
    } else if (!silent) {
      notifyFailure(error, t("加载 MistyBerry ApiMan 工作区失败"));
    }
  } finally {
    if (!silent || widget.value) refreshBusy.value = false;
  }
}

function openSavedRequestInTab(request: DesktopApiRequest): void {
  const existing = tabs.value.find(
    (tab): tab is HttpWorkspaceTab =>
      tab.kind === "http" && tab.savedRequestId === request.id && !tab.dirty,
  );
  if (existing) {
    const refreshed = createHttpTabFromSavedRequest(request, existing.id);
    tabs.value = tabs.value.map((item) =>
      item.id === existing.id ? { ...refreshed, response: existing.response } : item,
    );
    activeTabId.value = existing.id;
    return;
  }
  const created = createHttpTabFromSavedRequest(request, nextTabId("req"));
  tabs.value = [...tabs.value, created];
  activeTabId.value = created.id;
}

async function handleOpenHistoryItem(item: DesktopApiHistorySummary): Promise<void> {
  if (historyLoadingId.value) return;
  historyLoadingId.value = item.id;
  try {
    const detail = await api.historyDetail(item.id);
    activeHistoryId.value = detail.id;
    const restored = createHttpTabFromHistoryDetail(detail, nextTabId("hist"));
    tabs.value = [...tabs.value, restored];
    activeTabId.value = restored.id;
  } catch (error) {
    notifyFailure(error, t("读取历史请求与响应快照失败"));
  } finally {
    historyLoadingId.value = null;
  }
}

async function handleSendHttpTab(tab: HttpWorkspaceTab): Promise<void> {
  if (tab.sending || !tab.url.trim()) return;

  updateTabById(tab.id, { sending: true, lastError: null });
  try {
    const input = buildSendInputFromTab(tab, activeEnvironmentId.value);
    const response = await api.send(input);
    const hasImagePreview = resolveImageDataUri(response) !== null;
    const hasHtmlPreview = resolveHtmlPreviewDocument(response) !== null;
    const nextResponseViewTab = hasImagePreview
      ? "preview"
      : tab.responseViewTab === "preview" && !hasHtmlPreview
        ? "pretty"
        : tab.responseViewTab;
    updateTabById(tab.id, {
      sending: false,
      response,
      lastError: null,
      responseViewTab: nextResponseViewTab,
    });
    if (response.historyId) {
      activeHistoryId.value = response.historyId;
    }
    void loadWorkspace(true);
  } catch (error) {
    const msg = errorMessage(error, t("服务端代发 HTTP 请求失败"));
    updateTabById(tab.id, { sending: false, lastError: msg });
    notifyFailure(error, t("服务端代发 HTTP 请求失败"));
  }
}

function openCreateCollectionModal(): void {
  editingCollection.value = null;
  collectionModalOpen.value = true;
}

function openEditCollectionModal(collection: DesktopApiCollection): void {
  editingCollection.value = collection;
  collectionModalOpen.value = true;
}

async function handleCollectionModalSubmit(payload: {
  id: string | null;
  version: number | null;
  name: string;
  description: string | null;
  sortOrder: number;
}): Promise<void> {
  if (collectionModalBusy.value) return;
  collectionModalBusy.value = true;
  try {
    if (payload.id && payload.version !== null) {
      await api.updateCollection(payload.id, {
        name: payload.name,
        description: payload.description,
        sortOrder: payload.sortOrder,
        version: payload.version,
      });
      notify(t("已更新请求集合“{0}”", payload.name));
    } else {
      await api.createCollection({
        name: payload.name,
        description: payload.description,
        sortOrder: payload.sortOrder,
      });
      notify(t("已创建请求集合“{0}”", payload.name));
    }
    collectionModalOpen.value = false;
    await loadWorkspace(true);
  } catch (error) {
    notifyFailure(error, t("保存请求集合失败"));
  } finally {
    collectionModalBusy.value = false;
  }
}

function askConfirm(action: PendingConfirmAction): void {
  pendingConfirm.value = action;
  confirmModalOpen.value = true;
}

async function executePendingConfirm(): Promise<void> {
  if (!pendingConfirm.value || confirmBusy.value) return;
  confirmBusy.value = true;
  try {
    await pendingConfirm.value.run();
    confirmModalOpen.value = false;
    pendingConfirm.value = null;
  } catch (error) {
    notifyFailure(error, t("执行确认操作失败"));
  } finally {
    confirmBusy.value = false;
  }
}

function requestDeleteCollection(collection: DesktopApiCollection): void {
  askConfirm({
    title: t("删除请求集合"),
    description: t(
      "确定要删除集合“{0}”及其包含的 {1} 个已保存请求模板吗？",
      collection.name,
      collection.requests.length,
    ),
    confirmText: t("删除集合"),
    run: async () => {
      await api.deleteCollection(collection.id, collection.version);
      tabs.value = tabs.value.map((tab) =>
        tab.kind === "http" && tab.savedCollectionId === collection.id
          ? { ...tab, savedRequestId: null, savedCollectionId: null, savedVersion: null }
          : tab,
      );
      notify(t("已删除集合“{0}”", collection.name));
      await loadWorkspace(true);
    },
  });
}

function requestDeleteSavedRequest(request: DesktopApiRequest): void {
  askConfirm({
    title: t("删除已保存请求"),
    description: t("确定要从集合中删除请求模板“{0}”吗？", request.name),
    detailCode: `${request.method} ${request.url}`,
    confirmText: t("删除请求"),
    run: async () => {
      await api.deleteRequest(request.id, request.version);
      tabs.value = tabs.value.map((tab) =>
        tab.kind === "http" && tab.savedRequestId === request.id
          ? { ...tab, savedRequestId: null, savedVersion: null }
          : tab,
      );
      notify(t("已删除请求“{0}”", request.name));
      await loadWorkspace(true);
    },
  });
}

function requestClearHistory(): void {
  askConfirm({
    title: t("清空 MistyBerry ApiMan 历史"),
    description: t("确定要清空当前账号最近 {0} 条服务端代发历史记录吗？", history.value.length),
    confirmText: t("清空历史"),
    run: async () => {
      await api.clearHistory();
      history.value = [];
      activeHistoryId.value = null;
      notify(t("已清空全部代发历史记录"));
    },
  });
}

function openSaveRequestModalForActiveTab(isSaveAs: boolean): void {
  const current = activeTab.value;
  if (!current || current.kind !== "http") return;
  saveRequestAsNew.value = isSaveAs;
  saveRequestPreferredCollectionId.value = current.savedCollectionId;
  saveRequestModalOpen.value = true;
}

async function handleQuickSaveHttpTab(tab: HttpWorkspaceTab): Promise<void> {
  if (!tab.savedRequestId || !tab.savedCollectionId || tab.savedVersion === null) {
    openSaveRequestModalForActiveTab(false);
    return;
  }
  if (saveRequestBusy.value) return;
  saveRequestBusy.value = true;
  try {
    const input = buildRequestUpdateInputFromTab(
      tab,
      tab.savedCollectionId,
      tab.title,
      tab.savedVersion,
      tab.savedSortOrder,
    );
    const updated = await api.updateRequest(tab.savedRequestId, input);
    updateTabById(tab.id, {
      title: updated.name,
      savedCollectionId: updated.collectionId,
      savedVersion: updated.version,
      savedSortOrder: updated.sortOrder,
      dirty: false,
    });
    notify(t("已保存请求“{0}”", updated.name));
    await loadWorkspace(true);
  } catch (error) {
    notifyFailure(error, t("更新已保存请求失败"));
  } finally {
    saveRequestBusy.value = false;
  }
}

async function handleSaveRequestModalSubmit(payload: {
  mode: "existing" | "new-collection";
  collectionId: string;
  newCollectionName: string;
  requestName: string;
  sortOrder: number;
}): Promise<void> {
  const current = activeTab.value;
  if (!current || current.kind !== "http" || saveRequestBusy.value) return;
  saveRequestBusy.value = true;
  try {
    let targetCollectionId = payload.collectionId;
    if (payload.mode === "new-collection") {
      const createdCol = await api.createCollection({
        name: payload.newCollectionName,
        sortOrder: collections.value.length,
      });
      targetCollectionId = createdCol.id;
    }

    const createdReq = await api.createRequest(
      buildRequestCreateInputFromTab(
        current,
        targetCollectionId,
        payload.requestName,
        payload.sortOrder,
      ),
    );
    updateTabById(current.id, {
      title: createdReq.name,
      savedRequestId: createdReq.id,
      savedCollectionId: createdReq.collectionId,
      savedSortOrder: createdReq.sortOrder,
      savedVersion: createdReq.version,
      dirty: false,
    });
    saveRequestModalOpen.value = false;
    sidebarTab.value = "collections";
    notify(t("已保存请求“{0}”至集合", createdReq.name));
    await loadWorkspace(true);
  } catch (error) {
    notifyFailure(error, t("保存请求至集合失败"));
  } finally {
    saveRequestBusy.value = false;
  }
}

async function handleEnvironmentSave(payload: {
  id: string | null;
  version: number | null;
  name: string;
  variables: DesktopApiEnvironmentVariable[];
}): Promise<void> {
  if (envModalBusy.value) return;
  envModalBusy.value = true;
  try {
    let saved: DesktopApiEnvironment;
    if (payload.id && payload.version !== null) {
      saved = await api.updateEnvironment(payload.id, {
        name: payload.name,
        variables: payload.variables,
        version: payload.version,
      });
      notify(t("已更新环境“{0}”", saved.name));
    } else {
      saved = await api.createEnvironment({
        name: payload.name,
        variables: payload.variables,
      });
      notify(t("已创建新环境“{0}”", saved.name));
    }
    persistActiveEnvId(saved.id);
    envModalOpen.value = false;
    await loadWorkspace(true);
  } catch (error) {
    notifyFailure(error, t("保存环境变量配置失败"));
  } finally {
    envModalBusy.value = false;
  }
}

function requestDeleteEnvironment(environment: DesktopApiEnvironment): void {
  askConfirm({
    title: t("删除调试环境"),
    description: t(
      "确定要删除环境配置“{0}”（含 {1} 个变量定义）吗？",
      environment.name,
      environment.variables.length,
    ),
    confirmText: t("删除环境"),
    run: async () => {
      await api.deleteEnvironment(environment.id, environment.version);
      if (activeEnvironmentId.value === environment.id) {
        persistActiveEnvId(null);
      }
      notify(t("已删除环境“{0}”", environment.name));
      await loadWorkspace(true);
    },
  });
}

async function handleImportHttpSubmit(
  input: DesktopApiImportHttpInput & { grantToken?: string; chooseFile?: boolean },
): Promise<void> {
  if (importModalBusy.value) return;
  importModalBusy.value = true;
  try {
    let grantToken = input.grantToken;
    if (input.chooseFile) {
      const file = await client.dialogs.openFile({
        accept: [".http", ".rest"],
        initialPath: input.filePath?.replace(/\/[^/]+$/, ""),
      });
      if (!file) return;
      grantToken = file.grantToken;
    }
    const imported = await api.importHttp({
      content: input.content,
      collectionName: input.collectionName,
      grantToken,
    });
    importModalOpen.value = false;
    sidebarTab.value = "collections";
    await loadWorkspace(true);
    if (imported.requests[0]) {
      openSavedRequestInTab(imported.requests[0]);
    }
    notify(t("已导入集合“{0}”（共 {1} 个请求）", imported.name, imported.requests.length));
  } catch (error) {
    notifyFailure(error, t("导入 .http 脚本集合失败"));
  } finally {
    importModalBusy.value = false;
  }
}

function openExportModal(collectionId: string | null = null): void {
  exportInitialCollectionId.value =
    collectionId ??
    (activeTab.value?.kind === "http" ? activeTab.value.savedCollectionId : null) ??
    collections.value[0]?.id ??
    null;
  lastExportResult.value = null;
  exportModalOpen.value = true;
}

async function handleExportHttpSubmit(payload: {
  collectionId: string;
  writeToFile: boolean;
}): Promise<void> {
  if (exportModalBusy.value) return;
  exportModalBusy.value = true;
  try {
    const file = payload.writeToFile
      ? await client.dialogs.saveFile({
          suggestedName: "requests.http",
          accept: [".http", ".rest"],
        })
      : null;
    if (payload.writeToFile && !file) return;
    const result = await api.exportHttp({
      collectionId: payload.collectionId,
      grantToken: file?.grantToken,
    });
    lastExportResult.value = result;
    notify(
      result.savedFilePath
        ? t("已导出并写入文件 {0}", result.savedFilePath)
        : t("已生成标准 .http 脚本内容"),
    );
  } catch (error) {
    notifyFailure(error, t("导出 .http 脚本失败"));
  } finally {
    exportModalBusy.value = false;
  }
}

async function connectStreamTab(tab: StreamWorkspaceTab): Promise<void> {
  const built = buildStreamTicketInputFromTab(tab, activeEnvironmentId.value);
  if (!built.ok) {
    updateTabById(tab.id, { lastError: built.error });
    notify(built.error, "error");
    return;
  }

  closeStreamSocketForTab(tab.id, false);
  updateTabById(tab.id, {
    connectionState: "connecting",
    lastError: null,
  });

  const attempt = Symbol();
  connecting.set(tab.id, attempt);
  try {
    const { socket: ws, resolvedUrl } = await api.openStream(built.input);
    if (connecting.get(tab.id) !== attempt) {
      ws.close();
      return;
    }
    connecting.delete(tab.id);
    updateTabById(tab.id, { resolvedUrl });
    streamSockets.set(tab.id, ws);

    ws.onmessage = (event: MessageEvent) => {
      if (typeof event.data !== "string") return;
      const frame = parseStreamServerFrame(event.data);
      if (!frame) return;
      const timelineItem = formatStreamServerFrame(frame, nextFrameId());
      appendStreamFrame(tab.id, timelineItem);

      if (frame.type === "connected") {
        updateTabById(tab.id, { connectionState: "connected", lastError: null });
      } else if (frame.type === "error") {
        const msg = frame.data || t("流式中继返回错误");
        updateTabById(tab.id, {
          connectionState: "error",
          lastError: msg,
        });
        notify(msg, "error");
      } else if (frame.type === "closed") {
        updateTabById(tab.id, { connectionState: "disconnected" });
        closeStreamSocketForTab(tab.id, false);
      }
    };

    ws.onerror = () => {
      if (streamSockets.get(tab.id) !== ws) return;
      closeStreamSocketForTab(tab.id, false);
      const msg = t("宿主流式中继连接中断或握手失败");
      updateTabById(tab.id, {
        connectionState: "error",
        lastError: msg,
      });
      notify(msg, "error");
    };

    if (ws instanceof EventSource) return;
    ws.onclose = () => {
      if (!streamSockets.has(tab.id)) return;
      streamSockets.delete(tab.id);
      const latest = tabs.value.find((item) => item.id === tab.id);
      if (latest?.kind === "stream" && latest.connectionState !== "error") {
        updateTabById(tab.id, { connectionState: "disconnected" });
      }
    };
  } catch (error) {
    if (connecting.get(tab.id) !== attempt) return;
    connecting.delete(tab.id);
    const msg = errorMessage(error, t("连接流式调试服务失败"));
    updateTabById(tab.id, {
      connectionState: "error",
      lastError: msg,
    });
    notifyFailure(error, t("连接流式调试服务失败"));
  }
}

function disconnectStreamTab(tab: StreamWorkspaceTab): void {
  closeStreamSocketForTab(tab.id, true);
  updateTabById(tab.id, { connectionState: "disconnected" });
}

function handleSendWsMessage(tab: StreamWorkspaceTab): void {
  const ws = streamSockets.get(tab.id);
  if (!(ws instanceof WebSocket) || ws.readyState !== WebSocket.OPEN) {
    notify(t("当前 WebSocket 尚未建立活动连接"), "error");
    return;
  }
  const built = buildWsClientSendMessage(tab.messageDraft, tab.messageFormat);
  if (!built.ok) {
    notify(built.error, "error");
    return;
  }
  try {
    ws.send(built.wirePayload);
    appendStreamFrame(tab.id, createClientStreamTimelineItem(built.displayData, nextFrameId()));
    updateTabById(tab.id, { messageDraft: "" });
  } catch (error) {
    notifyFailure(error, t("发送 WebSocket 帧失败"));
  }
}

async function copyTextToClipboard(text: string, successLabel: string): Promise<void> {
  try {
    await client.clipboard.writeText(text);
    notify(successLabel);
  } catch {
    notify(t("复制到剪贴板失败，请手动选中复制"), "error");
  }
}

let lastIntent: { target: string; at: number } | undefined;

// The shell may deliver one intent both as window parameters and as a live event.
function duplicateIntent(target: string): boolean {
  const now = performance.now();
  if (lastIntent?.target === target && now - lastIntent.at < 1000) return true;
  lastIntent = { target, at: now };
  return false;
}

function handleIncomingParams(params?: DesktopOpenParams | null): boolean {
  const token = params?.grantToken ?? params?.fileGrantToken ?? params?.fileGrant;
  const path = typeof params?.filePath === "string" ? params.filePath : null;
  if (typeof token === "string" && (!path || /\.(http|rest)$/i.test(path))) {
    if (!duplicateIntent(token)) void handleImportHttpSubmit({ grantToken: token });
    return true;
  }
  if (params?.intent === "import-http" && path && /\.(http|rest)$/i.test(path)) {
    void handleImportHttpSubmit({ chooseFile: true, filePath: path });
    return false;
  }
  if (params?.commandId === "new-request" || params?.intent === "new-request") {
    openNewHttpTab();
    return true;
  }
  const intent = resolveIncomingApiClientIntent(params);
  if (!intent) return false;
  if (!duplicateIntent(intent.baseUrl)) openDebugEndpointIntentTab(intent.baseUrl);
  return true;
}

onMounted(async () => {
  window.addEventListener("beforeunload", closeAllStreamSockets);
  window.addEventListener("pagehide", closeAllStreamSockets);

  subscriptions.push(sidebarLayout.observeContainer(appRootRef.value));
  subscriptions.push(client.onWindowOpened(handleIncomingParams));
  subscriptions.push(
    client.intents.onReceive(({ intent, payload }) => {
      if (intent !== "debug-http-endpoint" && intent !== "import-http" && intent !== "file-grant")
        return;
      if (typeof payload === "string" && intent === "debug-http-endpoint") {
        handleIncomingParams({ intent, baseUrl: payload });
      } else if (payload && typeof payload === "object") {
        handleIncomingParams({ ...(payload as DesktopOpenParams), intent });
      }
    }),
  );
  subscriptions.push(
    client.commands.onExecute(({ id }) => {
      if (id === "new-request") openNewHttpTab();
    }),
  );
  try {
    await loading.withLoading(async () => {
      const context = await client.ready();
      if (disposed) return;
      theme.initialize(context);
      document.documentElement.lang = locale.value = context.locale ?? "zh-CN";
      subscriptions.push(
        client.locale.subscribe((language) => {
          document.documentElement.lang = locale.value = language;
        }),
      );
      widget.value = context.mode === "widget" || context.mode === "widget-popover";
      if (widget.value) {
        ready.value = true;
        subscriptions.push(
          client.on("data-invalidated", (rawEvent) => {
            const resource = Reflect.get(Object(rawEvent), "resource");
            if (typeof resource === "string" && resource.startsWith("app.mistyberry-apiman") && !document.hidden) {
              void loadWorkspace(true);
            }
          }),
          client.widgets.onVisibilityChange((visible) => {
            if (visible && !document.hidden) {
              void loadWorkspace(true);
            }
          }),
        );
        const onDocVisibility = () => {
          if (!document.hidden) {
            void loadWorkspace(true);
          }
        };
        document.addEventListener("visibilitychange", onDocVisibility);
        subscriptions.push(() => document.removeEventListener("visibilitychange", onDocVisibility));
        await loadWorkspace(true);
        return;
      }
      const openedFromStartupIntent = handleIncomingParams(context.params);
      if (!openedFromStartupIntent && tabs.value.length === 0) {
        openNewHttpTab();
      }

      ready.value = true;
      await loadWorkspace(false);
    }, t("正在加载工作区…"));
  } catch (error) {
    notifyFailure(error, t("连接桌面工作台宿主失败"));
  }
});

onBeforeUnmount(() => {
  disposed = true;
  closeAllStreamSockets();
  window.removeEventListener("beforeunload", closeAllStreamSockets);
  window.removeEventListener("pagehide", closeAllStreamSockets);
  subscriptions.forEach((stop) => stop());
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main ref="appRootRef" class="api-client-app" data-testid="api-client-app">
    <section v-if="ready && widget" class="ac-recent">
      <strong>{{ t("最近请求") }}</strong>
      <p v-if="widgetState === 'loading'" role="status">{{ t("正在读取请求记录…") }}</p>
      <button
        v-else-if="widgetState === 'error'"
        type="button"
        class="button"
        :disabled="refreshBusy"
        @click="loadWorkspace(true)"
      >
        {{ history.length ? t("更新失败，显示上次结果 · 重试") : t("读取失败 · 重试") }}
      </button>
      <p v-else-if="!history.length">{{ t("暂无请求记录") }}</p>
      <div v-for="item in history.slice(0, 6)" :key="item.id">
        <b>{{ item.statusCode }}</b
        ><span>{{ item.method }} {{ item.resolvedUrl }}</span
        ><small>{{ item.durationMs }} ms</small>
      </div>
    </section>
    <template v-else-if="ready">
      <ApiTopToolbar
        :sidebar-collapsed="sidebarCollapsed"
        :environments="environments"
        :active-environment-id="activeEnvironmentId"
        :refresh-busy="refreshBusy"
        @toggle-sidebar="toggleSidebar"
        @new-http-tab="openNewHttpTab()"
        @new-stream-tab="openNewStreamTab('sse')"
        @update:active-environment-id="persistActiveEnvId"
        @open-env-modal="envModalOpen = true"
        @open-import-modal="importModalOpen = true"
        @open-export-modal="openExportModal()"
        @refresh="loadWorkspace(false)"
      />

      <div class="ac-main-stage">
        <ApiSidebar
          :collapsed="sidebarCollapsed"
          :active-tab="sidebarTab"
          :collections="collections"
          :history="history"
          :active-saved-request-id="activeSavedRequestId"
          :active-history-id="activeHistoryId"
          :history-loading-id="historyLoadingId"
          @update:active-tab="sidebarTab = $event"
          @toggle-collapse="toggleSidebar"
          @expand-to-tab="expandSidebarToTab"
          @open-env-modal="envModalOpen = true"
          @create-collection="openCreateCollectionModal"
          @edit-collection="openEditCollectionModal"
          @delete-collection="requestDeleteCollection"
          @export-collection="openExportModal($event.id)"
          @new-request-in-collection="openNewHttpTab($event.id)"
          @open-saved-request="openSavedRequestInTab"
          @delete-saved-request="requestDeleteSavedRequest"
          @open-history-item="handleOpenHistoryItem"
          @clear-history="requestClearHistory"
        />

        <!-- Multi-Tab Request Workspace -->
        <section class="ac-workspace-column" :aria-label="t('多请求调试标签工作区')">
          <div class="ac-tab-strip" role="tablist" :aria-label="t('打开的请求与流式调试标签页')">
            <div
              v-for="tab in tabs"
              :key="tab.id"
              class="ac-tab-item"
              :class="{ active: activeTab?.id === tab.id }"
              role="tab"
              :aria-selected="activeTab?.id === tab.id"
            >
              <button
                type="button"
                class="ac-tab-activate"
                :aria-description="tab.url"
                @click="activeTabId = tab.id"
              >
                <span
                  v-if="tab.kind === 'http'"
                  class="ac-method-badge ac-mono"
                  :data-tone="classifyHttpMethodTone(tab.method)"
                >
                  {{ tab.method }}
                </span>
                <span
                  v-else
                  class="ac-method-badge ac-mono"
                  :data-tone="tab.connectionState === 'connected' ? 'success' : 'accent'"
                >
                  {{ tab.streamMode === "websocket" ? "WS" : "SSE" }}
                </span>
                <span class="ac-tab-title">{{ tab.title }}</span>
                <span v-if="tab.kind === 'http' && tab.dirty" class="ac-dirty-dot"> * </span>
              </button>

              <button
                type="button"
                class="ac-tab-close"
                :aria-label="t('关闭标签页 {0}', tab.title)"
                @click="closeTab(tab.id)"
              >
                <X :size="14" />
              </button>
            </div>

            <div class="ac-tab-quick-actions">
              <button
                type="button"
                class="ac-tab-add"
                :aria-label="t('新建 HTTP 请求标签')"
                @click="openNewHttpTab()"
              >
                <Plus :size="14" />
              </button>
              <button
                type="button"
                class="ac-tab-add"
                :aria-label="t('新建流式调试标签')"
                @click="openNewStreamTab('sse')"
              >
                <Radio :size="14" />
              </button>
            </div>
          </div>

          <AppPageTransition
            v-if="activeTab"
            :page-key="activeTab.id"
            direction="horizontal"
            class="ac-page-transition"
          >
            <HttpWorkspacePane
              v-if="activeTab.kind === 'http'"
              :tab="activeTab"
              :placeholder-options="placeholderOptions"
              :secret-references="availableKeys"
              :pick-secret="pickSecret"
              :save-busy="saveRequestBusy"
              @update-tab="updateTabById(activeTab.id, $event)"
              @send="handleSendHttpTab(activeTab)"
              @quick-save="handleQuickSaveHttpTab(activeTab)"
              @open-save-modal="openSaveRequestModalForActiveTab"
              @copy-text="copyTextToClipboard"
              @notify="notify"
            />

            <StreamWorkspacePane
              v-else
              :tab="activeTab"
              :placeholder-options="placeholderOptions"
              @update-tab="updateTabById(activeTab.id, $event)"
              @connect="connectStreamTab(activeTab)"
              @disconnect="disconnectStreamTab(activeTab)"
              @send-ws-message="handleSendWsMessage(activeTab)"
              @clear-frames="updateTabById(activeTab.id, { frames: [] })"
              @copy-text="copyTextToClipboard"
              @notify="notify"
            />
          </AppPageTransition>
        </section>
      </div>
    </template>

    <AppLoadingOverlay
      :visible="!widget && loading.visible.value"
      :text="loading.text.value || t('正在加载工作区…')"
    />

    <!-- Modals -->
    <CollectionFormModal
      :open="collectionModalOpen"
      :editing="editingCollection"
      :busy="collectionModalBusy"
      @cancel="collectionModalOpen = false"
      @notify-error="notify($event, 'error')"
      @submit="handleCollectionModalSubmit"
    />

    <SaveRequestModal
      :open="saveRequestModalOpen"
      :collections="collections"
      :initial-name="activeTab?.kind === 'http' ? activeTab.title : ''"
      :initial-collection-id="saveRequestPreferredCollectionId"
      :initial-sort-order="activeTab?.kind === 'http' ? activeTab.savedSortOrder : 0"
      :is-save-as="saveRequestAsNew"
      :busy="saveRequestBusy"
      @cancel="saveRequestModalOpen = false"
      @notify-error="notify($event, 'error')"
      @submit="handleSaveRequestModalSubmit"
    />

    <EnvironmentManageModal
      :open="envModalOpen"
      :environments="environments"
      :secret-references="availableKeys"
      :pick-secret="pickSecret"
      :active-environment-id="activeEnvironmentId"
      :busy="envModalBusy"
      @cancel="envModalOpen = false"
      @notify-error="notify($event, 'error')"
      @save="handleEnvironmentSave"
      @request-delete="requestDeleteEnvironment"
    />

    <ImportHttpModal
      :open="importModalOpen"
      :busy="importModalBusy"
      @cancel="importModalOpen = false"
      @notify-error="notify($event, 'error')"
      @submit="handleImportHttpSubmit"
    />

    <ExportHttpModal
      :open="exportModalOpen"
      :collections="collections"
      :initial-collection-id="exportInitialCollectionId"
      :last-result="lastExportResult"
      :busy="exportModalBusy"
      @cancel="exportModalOpen = false"
      @notify-error="notify($event, 'error')"
      @submit="handleExportHttpSubmit"
      @copy="copyTextToClipboard($event, t('已复制导出的 .http 脚本内容'))"
    />

    <ConfirmActionModal
      :open="confirmModalOpen"
      :title="pendingConfirm?.title ?? t('确认操作')"
      :description="pendingConfirm?.description ?? ''"
      :detail-code="pendingConfirm?.detailCode ?? null"
      :confirm-text="pendingConfirm?.confirmText"
      :busy="confirmBusy"
      @cancel="confirmModalOpen = false"
      @confirm="executePendingConfirm"
    />
  </main>
</template>
