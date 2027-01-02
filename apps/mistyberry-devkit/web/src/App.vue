<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from "vue";
import {
  AppIcon,
  AppSidebarLayout,
  CopyButton,
  EmptyState,
  SearchBox,
  createAppClient,
  createTranslator,
  useAppFeedback,
  useAppLoading,
  useDesktopFormatters,
  useMistyBerryDesktop,
  type AppNavItem,
  type DesktopOpenParams,
} from "@mistyberry/desktop-sdk";
import {
  canSaveSnippet,
  filterSnippets,
  parseImportedFileDraft,
  type SnippetItem,
  type SnippetKind,
} from "./snippet";

type DevKitTab = "snippets" | "runtime" | "workspace" | "ai";

interface RuntimeStatus {
  username: string;
  isAdmin: boolean;
  sudoActive: boolean;
  pid: number;
  uptimeSeconds: number;
  dataDir: string;
  isKernelHosted: boolean;
  grantedCapabilities: string[];
}

const t = createTranslator({
  navAriaLabel: { "zh-CN": "开发者工作箱导航", "en-US": "MistyBerry DevKit navigation" },
  tabSnippets: { "zh-CN": "代码片段", "en-US": "Snippets" },
  tabRuntime: { "zh-CN": "运行与能力", "en-US": "Runtime & SDK" },
  tabWorkspace: { "zh-CN": "工作区 SDK", "en-US": "Workspace SDK" },
  tabAi: { "zh-CN": "AI 联调", "en-US": "AI Playground" },
  widgetTitle: { "zh-CN": "DevKit 代码片段", "en-US": "DevKit Snippets" },
  openApp: { "zh-CN": "打开", "en-US": "Open" },
  loadingSnippets: { "zh-CN": "正在读取代码片段…", "en-US": "Loading snippets…" },
  retrySnippets: { "zh-CN": "读取失败 · 重试", "en-US": "Load failed · Retry" },
  staleSnippets: {
    "zh-CN": "更新失败，显示上次结果 · 重试",
    "en-US": "Showing previous snippets · Retry",
  },
  emptySnippets: { "zh-CN": "暂无保存的代码片段", "en-US": "No saved snippets yet" },
  emptySnippetsDesc: {
    "zh-CN": "在左侧表单创建代码或接口片段，自动持久化至应用私有目录",
    "en-US": "Create a code or API snippet on the left to persist it in the private app directory",
  },
  emptyFilteredDesc: {
    "zh-CN": "未找到匹配的片段，请尝试更换搜索关键词",
    "en-US": "No matching snippets found. Try a different search keyword.",
  },
  searchPlaceholder: { "zh-CN": "搜索片段标题或内容…", "en-US": "Filter snippets…" },
  snippetsSummary: { "zh-CN": "共 {count} 条片段", "en-US": "{count} snippets" },
  refresh: { "zh-CN": "刷新", "en-US": "Refresh" },
  loadingText: { "zh-CN": "正在同步应用数据…", "en-US": "Syncing DevKit data…" },
  newSnippetTitle: { "zh-CN": "新增代码 / API 片段", "en-US": "New Code / API Snippet" },
  savedSnippetsTitle: { "zh-CN": "已保存片段 ({count})", "en-US": "Saved Snippets ({count})" },
  fieldTitle: { "zh-CN": "标题", "en-US": "Title" },
  fieldTitlePlaceholder: { "zh-CN": "例如 Health check", "en-US": "e.g. Health check" },
  fieldKind: { "zh-CN": "类型", "en-US": "Kind" },
  kindCode: { "zh-CN": "代码片段", "en-US": "Code Snippet" },
  kindApi: { "zh-CN": "API 草稿", "en-US": "API Draft" },
  fieldContent: { "zh-CN": "内容", "en-US": "Content" },
  fieldContentPlaceholder: {
    "zh-CN": "输入代码或 HTTP 接口草稿…",
    "en-US": "Enter code or HTTP request draft…",
  },
  saveSnippet: { "zh-CN": "保存片段", "en-US": "Save Snippet" },
  deleteAction: { "zh-CN": "删除", "en-US": "Delete" },
  cancelAction: { "zh-CN": "取消", "en-US": "Cancel" },
  confirmDeleteTitle: { "zh-CN": "删除代码片段", "en-US": "Delete Snippet" },
  confirmDeleteContent: {
    "zh-CN": "确认从应用私有存储删除片段「{title}」吗？该操作不可恢复。",
    "en-US": 'Delete snippet "{title}" from private app storage? This cannot be undone.',
  },
  invalidDraftTip: {
    "zh-CN": "请填写有效的片段标题和正文内容",
    "en-US": "Please enter a valid snippet title and content",
  },
  savedTip: {
    "zh-CN": "代码片段已写入应用私有存储",
    "en-US": "Snippet saved to private app storage",
  },
  deletedTip: { "zh-CN": "代码片段已删除", "en-US": "Snippet deleted" },
  importedFileTip: {
    "zh-CN": "已从文件关联导入草稿：{path}",
    "en-US": "Imported draft from file association: {path}",
  },
  runtimeCardTitle: {
    "zh-CN": "Native AOT 后端进程状态",
    "en-US": "Native AOT Backend Process Status",
  },
  callerLabel: { "zh-CN": "调用账号", "en-US": "Caller Account" },
  roleAdmin: { "zh-CN": "管理员", "en-US": "Admin" },
  roleStandard: { "zh-CN": "普通用户", "en-US": "User" },
  sudoLabel: { "zh-CN": "Sudo 提权", "en-US": "Sudo Elevation" },
  sudoActiveText: { "zh-CN": "活跃", "en-US": "Active" },
  sudoInactiveText: { "zh-CN": "未提权", "en-US": "Inactive" },
  hostModeLabel: { "zh-CN": "托管模式", "en-US": "Hosting Mode" },
  hostModeKernel: { "zh-CN": "内核 UDS 托管", "en-US": "Kernel UDS Hosted" },
  hostModeDev: { "zh-CN": "本地回环开发", "en-US": "Loopback Dev" },
  pidLabel: { "zh-CN": "进程 PID", "en-US": "Process PID" },
  uptimeLabel: { "zh-CN": "运行时长", "en-US": "Uptime" },
  uptimeValue: { "zh-CN": "{seconds} 秒", "en-US": "{seconds} s" },
  dataDirLabel: { "zh-CN": "私有数据目录", "en-US": "Private Data Dir" },
  capabilitiesLabel: { "zh-CN": "获批能力", "en-US": "Granted Capabilities" },
  noCapabilities: { "zh-CN": "无", "en-US": "None" },
  sendNotificationBtn: {
    "zh-CN": "发送 SDK 系统通知测试",
    "en-US": "Send SDK System Notification",
  },
  notificationPayloadTitle: {
    "zh-CN": "MistyBerry DevKit 通知",
    "en-US": "MistyBerry DevKit Notification",
  },
  notificationPayloadBody: {
    "zh-CN": "来自独立全栈 .mbpkg 后端的 SDK 通知测试",
    "en-US": "Test notification delivered from the Native AOT .mbpkg backend via kernel-sdk.sock",
  },
  notificationSentTip: {
    "zh-CN": "已通过 kernel-sdk.sock 投递系统通知",
    "en-US": "System notification delivered via kernel-sdk.sock",
  },
  workspaceCardTitle: {
    "zh-CN": "kernel-sdk.sock 受控工作区列表",
    "en-US": "Controlled Workspace Entries (kernel-sdk.sock)",
  },
  workspaceEmpty: {
    "zh-CN": "点击右上角刷新按钮读取受控工作区快照",
    "en-US": "Click Refresh in the toolbar to inspect controlled workspace entries",
  },
  aiCardTitle: { "zh-CN": "AI SDK 联调", "en-US": "AI SDK Playground" },
  aiPromptPlaceholder: {
    "zh-CN": "输入测试提示词，经后端 IMistyBerryKernelSdkClient 调用系统 AI 路由…",
    "en-US": "Enter a test prompt to invoke system AI routing via IMistyBerryKernelSdkClient…",
  },
  aiSendBtn: { "zh-CN": "发送请求", "en-US": "Send Prompt" },
  aiEmptyPromptTip: { "zh-CN": "请输入测试提示词", "en-US": "Please enter a prompt first" },
  loadSnippetsFailed: { "zh-CN": "读取代码片段失败", "en-US": "Failed to load snippets" },
  loadStatusFailed: { "zh-CN": "读取运行状态失败", "en-US": "Failed to load runtime status" },
  saveFailed: { "zh-CN": "保存片段失败", "en-US": "Failed to save snippet" },
  deleteFailed: { "zh-CN": "删除片段失败", "en-US": "Failed to delete snippet" },
  notifyFailed: { "zh-CN": "通知发送失败", "en-US": "Failed to send notification" },
  workspaceFailed: { "zh-CN": "工作区读取失败", "en-US": "Failed to read workspace" },
  aiFailed: { "zh-CN": "AI 调用失败", "en-US": "AI invocation failed" },
  initFailed: { "zh-CN": "初始化应用失败", "en-US": "Failed to initialize DevKit" },
});

const appClient = createAppClient();
const feedback = useAppFeedback(appClient);
const loading = useAppLoading({ delayMs: 100, initialLoading: true });
const { formatDateTime } = useDesktopFormatters();

const activeTab = ref<DevKitTab>("snippets");
const sidebarCollapsed = ref(false);
const searchKeyword = ref("");

const snippets = ref<SnippetItem[]>([]);
const widgetState = ref<"loading" | "ready" | "error">("loading");
const widgetBusy = ref(false);
let widgetTimer: number | undefined;
let retryDelay = 5000;
let disposed = false;
let stopWidgetInvalidation: (() => void) | undefined;
let stopWidgetVisibility: (() => void) | undefined;
let onWidgetDocVisibility: (() => void) | undefined;

onBeforeUnmount(() => {
  disposed = true;
  window.clearTimeout(widgetTimer);
  stopWidgetInvalidation?.();
  stopWidgetVisibility?.();
  if (onWidgetDocVisibility) {
    document.removeEventListener("visibilitychange", onWidgetDocVisibility);
    onWidgetDocVisibility = undefined;
  }
});
const status = ref<RuntimeStatus | null>(null);
const workspaceText = ref("");
const aiPrompt = ref("");
const aiReply = ref("");
const busy = ref(false);

const draftTitle = ref("");
const draftKind = ref<SnippetKind>("code");
const draftContent = ref("");

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "snippets",
    label: t("tabSnippets"),
    icon: "lucide:code-xml",
    badge: snippets.value.length || undefined,
  },
  {
    id: "runtime",
    label: t("tabRuntime"),
    icon: "lucide:activity",
  },
  {
    id: "workspace",
    label: t("tabWorkspace"),
    icon: "lucide:folder-tree",
  },
  {
    id: "ai",
    label: t("tabAi"),
    icon: "lucide:sparkles",
  },
]);

const filteredSnippets = computed(() => filterSnippets(snippets.value, searchKeyword.value));

function handleOpenParams(params?: DesktopOpenParams) {
  const imported = parseImportedFileDraft(params as Record<string, unknown> | undefined);
  if (!imported) {
    return;
  }
  draftTitle.value = imported.title;
  draftContent.value = imported.content;
  activeTab.value = "snippets";
  void feedback.tip.info(t("importedFileTip", { path: imported.filePath }));
}

const { client, isWidget } = useMistyBerryDesktop({
  client: appClient,
  destroyOnDispose: true,
  onWindowOpened: (params) => {
    handleOpenParams(params);
  },
  onReady: async (ctx) => {
    try {
      if (isWidget.value) {
        stopWidgetInvalidation = client.on("data-invalidated", (rawEvent) => {
          const resource = Reflect.get(Object(rawEvent), "resource");
          if (typeof resource === "string" && resource.startsWith("app.mistyberry-devkit") && !document.hidden) {
            void refreshWidget();
          }
        });
        stopWidgetVisibility = client.widgets.onVisibilityChange((visible) => {
          if (visible && !document.hidden) {
            void refreshWidget();
          }
        });
        onWidgetDocVisibility = () => {
          if (!document.hidden) {
            void refreshWidget();
          }
        };
        document.addEventListener("visibilitychange", onWidgetDocVisibility);
        await refreshWidget();
        return;
      }
      handleOpenParams(ctx.params);
      await loading.withLoading(async () => {
        await loadSnippets(true);
        await loadStatus(true);
      }, t("loadingText"));
    } catch (err) {
      await feedback.notifyError(err, t("initFailed"));
    } finally {
      loading.reset();
    }
  },
});

async function refreshWidget() {
  if (disposed || widgetBusy.value) return;
  window.clearTimeout(widgetTimer);
  widgetBusy.value = true;
  try {
    await loadSnippets(true);
    widgetState.value = "ready";
    retryDelay = 5000;
  } catch (error) {
    widgetState.value = "error";
    const status = (error as { status?: number } | null)?.status;
    if (status === 401 || status === 403) {
      snippets.value = [];
      return;
    }
    const delay = retryDelay;
    retryDelay = Math.min(30000, retryDelay * 2);
    if (!disposed && !document.hidden) {
      widgetTimer = window.setTimeout(refreshWidget, delay);
    }
  } finally {
    widgetBusy.value = false;
  }
}

async function loadSnippets(rethrow = false): Promise<void> {
  try {
    snippets.value = await client.appBackend.getJson<SnippetItem[]>("/snippets");
  } catch (err) {
    if (rethrow) {
      throw err;
    }
    await feedback.notifyError(err, t("loadSnippetsFailed"));
  }
}

async function loadStatus(rethrow = false): Promise<void> {
  try {
    status.value = await client.appBackend.getJson<RuntimeStatus>("/status");
  } catch (err) {
    if (rethrow) {
      throw err;
    }
    await feedback.notifyError(err, t("loadStatusFailed"));
  }
}

async function loadWorkspace(): Promise<void> {
  await loading.withLoading(async () => {
    try {
      const res = await client.appBackend.getJson<unknown>("/workspace");
      workspaceText.value = JSON.stringify(res, null, 2);
    } catch (err) {
      await feedback.notifyError(err, t("workspaceFailed"));
    }
  }, t("loadingText"));
}

async function refreshActiveTab(): Promise<void> {
  if (activeTab.value === "snippets") {
    await loading.withLoading(() => loadSnippets(), t("loadingText"));
    return;
  }
  if (activeTab.value === "runtime") {
    await loading.withLoading(() => loadStatus(), t("loadingText"));
    return;
  }
  if (activeTab.value === "workspace") {
    await loadWorkspace();
  }
}

function handleSelectTab(item: AppNavItem): void {
  if (item.id === "runtime" && !status.value) {
    void loading.withLoading(() => loadStatus(), t("loadingText"));
  } else if (item.id === "workspace" && !workspaceText.value) {
    void loadWorkspace();
  }
}

async function saveSnippet(): Promise<void> {
  if (!canSaveSnippet(draftTitle.value, draftContent.value)) {
    await feedback.tip.warning(t("invalidDraftTip"));
    return;
  }
  busy.value = true;
  try {
    await client.appBackend.postJson<SnippetItem>("/snippets", {
      title: draftTitle.value.trim(),
      kind: draftKind.value,
      content: draftContent.value,
    });
    draftTitle.value = "";
    draftContent.value = "";
    await loadSnippets();
    await feedback.tip.success(t("savedTip"));
  } catch (err) {
    await feedback.notifyError(err, t("saveFailed"));
  } finally {
    busy.value = false;
  }
}

async function requestDeleteSnippet(item: SnippetItem): Promise<void> {
  const decision = await feedback.message.confirm({
    type: "warning",
    title: t("confirmDeleteTitle"),
    content: t("confirmDeleteContent", { title: item.title }),
    buttons: [
      { id: "cancel", label: t("cancelAction"), variant: "secondary" },
      { id: "delete", label: t("deleteAction"), variant: "danger" },
    ],
  });
  if (decision.buttonId !== "delete") {
    return;
  }
  busy.value = true;
  try {
    snippets.value = await client.appBackend.deleteJson<SnippetItem[]>(`/snippets/${item.id}`);
    await feedback.tip.success(t("deletedTip"));
  } catch (err) {
    await feedback.notifyError(err, t("deleteFailed"));
  } finally {
    busy.value = false;
  }
}

async function sendTestNotification(): Promise<void> {
  busy.value = true;
  try {
    await client.appBackend.postJson("/notify", {
      title: t("notificationPayloadTitle"),
      body: t("notificationPayloadBody"),
    });
    await feedback.tip.success(t("notificationSentTip"));
  } catch (err) {
    await feedback.notifyError(err, t("notifyFailed"));
  } finally {
    busy.value = false;
  }
}

async function askAi(): Promise<void> {
  const prompt = aiPrompt.value.trim();
  if (!prompt) {
    await feedback.tip.warning(t("aiEmptyPromptTip"));
    return;
  }
  busy.value = true;
  try {
    const res = await client.appBackend.postJson<unknown>("/ask-ai", { prompt });
    aiReply.value = JSON.stringify(res, null, 2);
  } catch (err) {
    await feedback.notifyError(err, t("aiFailed"));
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <main v-if="isWidget" class="widget-view">
    <header class="widget-header">
      <strong>{{ t("widgetTitle") }}</strong>
      <button type="button" class="button" @click="client.widgets.openApp()">
        {{ t("openApp") }}
      </button>
    </header>
    <p v-if="widgetState === 'loading'" class="muted" role="status">{{ t("loadingSnippets") }}</p>
    <button
      v-else-if="widgetState === 'error'"
      type="button"
      class="button"
      :disabled="widgetBusy"
      @click="refreshWidget"
    >
      {{ t(snippets.length ? "staleSnippets" : "retrySnippets") }}
    </button>
    <ul v-if="snippets.length" class="widget-list">
      <li v-for="item in snippets.slice(0, 4)" :key="item.id" class="widget-item">
        <strong class="widget-item-title">{{ item.title }}</strong>
        <span class="status-pill" :data-tone="item.kind === 'api' ? 'info' : 'neutral'">
          {{ item.kind === "api" ? "API" : "CODE" }}
        </span>
      </li>
    </ul>
    <p v-else-if="widgetState === 'ready'" class="muted">{{ t("emptySnippets") }}</p>
  </main>

  <AppSidebarLayout
    v-else
    v-model="activeTab"
    v-model:collapsed="sidebarCollapsed"
    :items="navItems"
    :aria-label="t('navAriaLabel')"
    :loading="loading.visible.value"
    :loading-text="loading.text.value"
    persistence-key="mistyberry-devkit:sidebar"
    @select="handleSelectTab"
  >
    <template #toolbar="{ activeItem }">
      <div class="toolbar-row">
        <div class="toolbar-meta">
          <strong class="toolbar-section-label">{{ activeItem?.label }}</strong>
          <span v-if="activeTab === 'snippets'" class="toolbar-count">
            {{ t("snippetsSummary", { count: snippets.length }) }}
          </span>
        </div>
        <div class="toolbar-actions">
          <SearchBox
            v-if="activeTab === 'snippets'"
            v-model="searchKeyword"
            :placeholder="t('searchPlaceholder')"
          />
          <button
            v-if="activeTab !== 'ai'"
            type="button"
            class="button"
            :disabled="loading.isLoading.value || busy"
            @click="refreshActiveTab"
          >
            <AppIcon name="lucide:refresh-cw" :size="14" />
            <span>{{ t("refresh") }}</span>
          </button>
        </div>
      </div>
    </template>

    <section v-if="activeTab === 'snippets'" class="split-grid">
      <div class="card">
        <h2 class="section-title">{{ t("newSnippetTitle") }}</h2>
        <label class="field">
          <span class="field-label">{{ t("fieldTitle") }}</span>
          <input v-model="draftTitle" type="text" :placeholder="t('fieldTitlePlaceholder')" />
        </label>
        <label class="field">
          <span class="field-label">{{ t("fieldKind") }}</span>
          <select v-model="draftKind">
            <option value="code">{{ t("kindCode") }}</option>
            <option value="api">{{ t("kindApi") }}</option>
          </select>
        </label>
        <label class="field">
          <span class="field-label">{{ t("fieldContent") }}</span>
          <textarea
            v-model="draftContent"
            rows="8"
            class="mono-input"
            :placeholder="t('fieldContentPlaceholder')"
          />
        </label>
        <div class="form-actions">
          <button type="button" class="button primary" :disabled="busy" @click="saveSnippet">
            <AppIcon name="lucide:save" :size="14" />
            <span>{{ t("saveSnippet") }}</span>
          </button>
        </div>
      </div>

      <div class="card">
        <h2 class="section-title">
          {{ t("savedSnippetsTitle", { count: filteredSnippets.length }) }}
        </h2>
        <EmptyState
          v-if="!filteredSnippets.length"
          icon="lucide:code-xml"
          :title="t('emptySnippets')"
          :description="snippets.length ? t('emptyFilteredDesc') : t('emptySnippetsDesc')"
        />
        <div v-else class="snippet-list">
          <article v-for="item in filteredSnippets" :key="item.id" class="snippet-card">
            <div class="snippet-head">
              <strong class="snippet-title">{{ item.title }}</strong>
              <span class="status-pill" :data-tone="item.kind === 'api' ? 'info' : 'neutral'">
                {{ item.kind === "api" ? t("kindApi") : t("kindCode") }}
              </span>
              <span class="snippet-time">{{ formatDateTime(item.createdAt) }}</span>
              <div class="table-row-actions snippet-actions">
                <CopyButton :value="item.content" size="compact" />
                <button
                  type="button"
                  class="table-row-action danger"
                  :disabled="busy"
                  @click="requestDeleteSnippet(item)"
                >
                  {{ t("deleteAction") }}
                </button>
              </div>
            </div>
            <pre class="code-out">{{ item.content }}</pre>
          </article>
        </div>
      </div>
    </section>

    <section v-else-if="activeTab === 'runtime'" class="single-pane">
      <div v-if="status" class="card">
        <h2 class="section-title">{{ t("runtimeCardTitle") }}</h2>
        <dl class="kv-grid">
          <dt>{{ t("callerLabel") }}</dt>
          <dd class="kv-inline">
            <strong>{{ status.username }}</strong>
            <span class="status-pill" :data-tone="status.isAdmin ? 'info' : 'neutral'">
              {{ status.isAdmin ? t("roleAdmin") : t("roleStandard") }}
            </span>
          </dd>

          <dt>{{ t("sudoLabel") }}</dt>
          <dd>
            <span class="status-pill" :data-tone="status.sudoActive ? 'warning' : 'neutral'">
              {{ status.sudoActive ? t("sudoActiveText") : t("sudoInactiveText") }}
            </span>
          </dd>

          <dt>{{ t("hostModeLabel") }}</dt>
          <dd>
            <span class="status-pill" :data-tone="status.isKernelHosted ? 'success' : 'info'">
              {{ status.isKernelHosted ? t("hostModeKernel") : t("hostModeDev") }}
            </span>
          </dd>

          <dt>{{ t("pidLabel") }}</dt>
          <dd class="mono tabular">{{ status.pid }}</dd>

          <dt>{{ t("uptimeLabel") }}</dt>
          <dd class="tabular">{{ t("uptimeValue", { seconds: status.uptimeSeconds }) }}</dd>

          <dt>{{ t("dataDirLabel") }}</dt>
          <dd class="mono">{{ status.dataDir }}</dd>

          <dt>{{ t("capabilitiesLabel") }}</dt>
          <dd>
            <div v-if="status.grantedCapabilities.length" class="cap-tags">
              <span
                v-for="cap in status.grantedCapabilities"
                :key="cap"
                class="status-pill mono"
                data-tone="neutral"
              >
                {{ cap }}
              </span>
            </div>
            <span v-else class="muted">{{ t("noCapabilities") }}</span>
          </dd>
        </dl>

        <div class="form-actions">
          <button
            type="button"
            class="button primary"
            :disabled="busy"
            @click="sendTestNotification"
          >
            <AppIcon name="lucide:bell-ring" :size="14" />
            <span>{{ t("sendNotificationBtn") }}</span>
          </button>
        </div>
      </div>
    </section>

    <section v-else-if="activeTab === 'workspace'" class="single-pane">
      <div class="card">
        <h2 class="section-title">{{ t("workspaceCardTitle") }}</h2>
        <pre v-if="workspaceText" class="code-out">{{ workspaceText }}</pre>
        <EmptyState
          v-else
          icon="lucide:folder-tree"
          :title="t('tabWorkspace')"
          :description="t('workspaceEmpty')"
        />
      </div>
    </section>

    <section v-else class="single-pane">
      <div class="card">
        <h2 class="section-title">{{ t("aiCardTitle") }}</h2>
        <label class="field">
          <textarea v-model="aiPrompt" rows="4" :placeholder="t('aiPromptPlaceholder')" />
        </label>
        <div class="form-actions">
          <button type="button" class="button primary" :disabled="busy" @click="askAi">
            <AppIcon name="lucide:send" :size="14" />
            <span>{{ t("aiSendBtn") }}</span>
          </button>
        </div>
        <pre v-if="aiReply" class="code-out">{{ aiReply }}</pre>
      </div>
    </section>
  </AppSidebarLayout>
</template>

<style scoped>
.toolbar-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  width: 100%;
}

.toolbar-meta {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.toolbar-section-label {
  font-size: 14px;
  font-weight: 600;
  color: var(--text-strong);
  white-space: nowrap;
}

.toolbar-count {
  font-size: 12px;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}

.toolbar-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.split-grid {
  display: grid;
  grid-template-columns: minmax(280px, 1fr) minmax(320px, 1.25fr);
  gap: 16px;
  align-items: start;
}

@media (max-width: 820px) {
  .split-grid {
    grid-template-columns: 1fr;
  }
}

.single-pane {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.card {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 16px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
}

.section-title {
  margin: 0;
  font-size: 16px;
  line-height: 24px;
  font-weight: 600;
  color: var(--text-strong);
}

.field {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.field-label {
  font-size: 13px;
  font-weight: 500;
  color: var(--text);
}

.field input,
.field select,
.field textarea {
  padding: 7px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font-family: var(--font-sans);
  font-size: 13px;
}

.field input:focus-visible,
.field select:focus-visible,
.field textarea:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.mono-input {
  font-family: var(--font-mono);
}

.form-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.snippet-list {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.snippet-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
  padding: 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-muted);
}

.snippet-head {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
}

.snippet-title {
  font-size: 13px;
  font-weight: 600;
  color: var(--text-strong);
}

.snippet-time {
  font-size: 12px;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}

.snippet-actions {
  margin-left: auto;
}

.code-out {
  margin: 0;
  padding: 10px 12px;
  border-radius: 6px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  color: var(--text);
  white-space: pre-wrap;
  word-break: break-word;
  font-family: var(--font-mono);
  font-size: 12px;
  line-height: 18px;
}

.kv-grid {
  display: grid;
  grid-template-columns: 120px minmax(0, 1fr);
  gap: 10px 12px;
  margin: 0;
  align-items: center;
}

.kv-grid dt {
  font-size: 13px;
  color: var(--text-muted);
}

.kv-grid dd {
  margin: 0;
  font-size: 13px;
  color: var(--text);
  overflow-wrap: anywhere;
}

.kv-inline {
  display: inline-flex;
  align-items: center;
  gap: 8px;
}

.cap-tags {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.status-pill {
  --pill-color: var(--text-muted);
  --pill-bg: var(--surface-subtle);
  display: inline-flex;
  align-items: center;
  min-height: 22px;
  padding: 0 8px;
  border-radius: 999px;
  border: 1px solid color-mix(in srgb, var(--pill-color) 28%, transparent);
  background: var(--pill-bg);
  color: var(--pill-color);
  font-size: 12px;
  font-weight: 600;
  line-height: 1;
  white-space: nowrap;
  flex: none;
}

.status-pill[data-tone="success"] {
  --pill-color: var(--success);
  --pill-bg: var(--success-soft);
}

.status-pill[data-tone="warning"] {
  --pill-color: var(--warning);
  --pill-bg: var(--warning-soft);
}

.status-pill[data-tone="info"] {
  --pill-color: var(--info);
  --pill-bg: var(--info-soft);
}

.mono {
  font-family: var(--font-mono);
  font-size: 12px;
}

.tabular {
  font-variant-numeric: tabular-nums;
}

.muted {
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
}

.widget-view {
  padding: 10px 12px;
  height: 100vh;
  box-sizing: border-box;
  background: var(--surface);
  color: var(--text);
  display: flex;
  flex-direction: column;
  gap: 8px;
  font-size: 12px;
}

.widget-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.widget-list {
  margin: 0;
  padding: 0;
  list-style: none;
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.widget-item {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 6px 8px;
  border-radius: 4px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
}

.widget-item-title {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
