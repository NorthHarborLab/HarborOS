<script setup lang="ts">
import {
  ChevronDown,
  ChevronRight,
  Clock,
  FileCode2,
  Folder,
  FolderOpen,
  History,
  Loader2,
  PanelLeftClose,
  Play,
  Plus,
  RefreshCw,
  Search,
  Trash2,
  X,
} from "lucide-vue-next";
import { computed, onMounted, reactive, ref, watch } from "vue";
import { ENGINE_META } from "../definitions/constants";
import type { ActiveDbTarget } from "../definitions/types";
import type { DataWorkbenchApi, QueryHistoryItem, SavedQueryItem } from "../features/data";
import { extractErrorMessage } from "../helpers/writeConfirmation";
import { t } from "../locale";

const props = defineProps<{
  activeTarget: ActiveDbTarget | null;
  dataApi: DataWorkbenchApi;
  canQuery: boolean;
}>();

const emit = defineEmits<{
  "collapse-panel": [];
  "new-sql-tab": [];
  "open-saved-query": [query: SavedQueryItem];
  "open-history-sql": [item: QueryHistoryItem];
  "saved-queries-changed": [];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

type QueriesPaneMode = "saved" | "history";

const mode = ref<QueriesPaneMode>("saved");
const scopeCurrentOnly = ref(false);
const filterText = ref("");

const savedLoading = ref(false);
const savedError = ref<string | null>(null);
const savedQueries = ref<SavedQueryItem[]>([]);

const historyLoading = ref(false);
const historyError = ref<string | null>(null);
const historyItems = ref<QueryHistoryItem[]>([]);

const deletingId = ref<string | null>(null);
const clearingHistory = ref(false);
const expandedFolders = reactive<Record<string, boolean>>({});

const activeConnectionId = computed<string | null>(() =>
  props.activeTarget?.kind === "connection" ? props.activeTarget.connectionId : null,
);

const isRelationalActive = computed<boolean>(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].isRelational : false,
);

const normalizedFilter = computed(() => filterText.value.trim().toLowerCase());

interface SavedQueryFolderGroup {
  folderKey: string;
  folderName: string;
  items: SavedQueryItem[];
}

const groupedSavedQueries = computed<SavedQueryFolderGroup[]>(() => {
  const kw = normalizedFilter.value;
  const connId = scopeCurrentOnly.value ? activeConnectionId.value : null;

  const matched = savedQueries.value.filter((sq) => {
    if (connId && sq.connectionId && sq.connectionId !== connId) return false;
    if (!kw) return true;
    return (
      sq.name.toLowerCase().includes(kw) ||
      (sq.folder?.toLowerCase().includes(kw) ?? false) ||
      sq.sqlText.toLowerCase().includes(kw)
    );
  });

  const groups = new Map<string, SavedQueryItem[]>();
  const defaultFolderLabel = t("默认查询目录");
  for (const item of matched) {
    const folderName = item.folder?.trim() || defaultFolderLabel;
    const list = groups.get(folderName);
    if (list) list.push(item);
    else groups.set(folderName, [item]);
  }

  return Array.from(groups.entries()).map(([folderName, items]) => ({
    folderKey: `sq-folder:${folderName}`,
    folderName,
    items,
  }));
});

const filteredHistory = computed<QueryHistoryItem[]>(() => {
  const kw = normalizedFilter.value;
  const connId = scopeCurrentOnly.value ? activeConnectionId.value : null;
  return historyItems.value.filter((item) => {
    if (connId && item.connectionId && item.connectionId !== connId) return false;
    if (!kw) return true;
    return (
      item.sqlText.toLowerCase().includes(kw) ||
      (item.database?.toLowerCase().includes(kw) ?? false) ||
      (item.errorMessage?.toLowerCase().includes(kw) ?? false)
    );
  });
});

function isFolderExpanded(folderKey: string): boolean {
  return expandedFolders[folderKey] ?? true;
}

function toggleFolder(folderKey: string): void {
  expandedFolders[folderKey] = !isFolderExpanded(folderKey);
}

async function loadSavedQueries(): Promise<void> {
  if (savedLoading.value) return;
  savedLoading.value = true;
  savedError.value = null;
  try {
    savedQueries.value = await props.dataApi.listSavedQueries();
  } catch (error) {
    const msg = extractErrorMessage(error, t("加载已保存查询失败"));
    savedError.value = msg;
    emit("notify", msg, "error");
  } finally {
    savedLoading.value = false;
  }
}

async function loadHistory(): Promise<void> {
  if (historyLoading.value) return;
  historyLoading.value = true;
  historyError.value = null;
  try {
    historyItems.value = await props.dataApi.listQueryHistory({ limit: 150 });
  } catch (error) {
    const msg = extractErrorMessage(error, t("加载 SQL 执行历史失败"));
    historyError.value = msg;
    emit("notify", msg, "error");
  } finally {
    historyLoading.value = false;
  }
}

async function reload(): Promise<void> {
  if (mode.value === "saved") {
    await loadSavedQueries();
  } else {
    await loadHistory();
  }
}

async function handleDeleteSaved(item: SavedQueryItem): Promise<void> {
  if (deletingId.value) return;
  deletingId.value = item.id;
  try {
    await props.dataApi.deleteSavedQuery(item.id);
    savedQueries.value = savedQueries.value.filter((q) => q.id !== item.id);
    emit("notify", t("已删除保存的查询"), "success");
    emit("saved-queries-changed");
  } catch (error) {
    emit("notify", extractErrorMessage(error, t("删除保存的查询失败")), "error");
  } finally {
    deletingId.value = null;
  }
}

async function handleClearHistory(): Promise<void> {
  if (clearingHistory.value || historyItems.value.length === 0) return;
  clearingHistory.value = true;
  try {
    await props.dataApi.clearQueryHistory();
    historyItems.value = [];
    emit("notify", t("已清空 SQL 执行历史"), "success");
  } catch (error) {
    emit("notify", extractErrorMessage(error, t("清空 SQL 执行历史失败")), "error");
  } finally {
    clearingHistory.value = false;
  }
}

watch(mode, (next) => {
  if (next === "history" && historyItems.value.length === 0 && !historyLoading.value) {
    void loadHistory();
  } else if (next === "saved" && savedQueries.value.length === 0 && !savedLoading.value) {
    void loadSavedQueries();
  }
});

onMounted(() => {
  void loadSavedQueries();
});

defineExpose({ reload });
</script>

<template>
  <aside
    class="db-sidebar db-queries-pane"
    data-testid="db-queries-sidebar-pane"
    :aria-label="t('查询与历史')"
  >
    <header class="db-sidebar-pane-head">
      <strong>{{ t("查询与历史") }}</strong>
      <div class="db-sidebar-pane-actions">
        <button
          type="button"
          class="db-mini-icon-btn"
          :disabled="!isRelationalActive || !canQuery"
          :aria-label="t('新建查询')"
          :title="t('新建查询')"
          data-testid="queries-pane-new-sql"
          @click="emit('new-sql-tab')"
        >
          <Plus :size="14" />
        </button>
        <button
          type="button"
          class="db-mini-icon-btn"
          :disabled="savedLoading || historyLoading"
          :aria-label="t('刷新')"
          :title="t('刷新')"
          @click="reload"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': savedLoading || historyLoading }" />
        </button>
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

    <div class="db-sidebar-subbar">
      <div class="db-segmented db-segmented-full" role="tablist">
        <button
          type="button"
          role="tab"
          class="db-segment-btn"
          :class="{ 'is-active': mode === 'saved' }"
          :aria-selected="mode === 'saved'"
          data-testid="queries-tab-saved"
          @click="mode = 'saved'"
        >
          <FileCode2 :size="14" />
          <span>{{ t("已保存查询") }}</span>
        </button>
        <button
          type="button"
          role="tab"
          class="db-segment-btn"
          :class="{ 'is-active': mode === 'history' }"
          :aria-selected="mode === 'history'"
          data-testid="queries-tab-history"
          @click="mode = 'history'"
        >
          <History :size="14" />
          <span>{{ t("执行历史") }}</span>
        </button>
      </div>

      <div class="db-queries-filter-row">
        <button
          v-if="activeConnectionId"
          type="button"
          class="db-scope-toggle-chip"
          :class="{ 'is-active': scopeCurrentOnly }"
          @click="scopeCurrentOnly = !scopeCurrentOnly"
        >
          {{ scopeCurrentOnly ? t("当前连接") : t("全部连接") }}
        </button>
        <button
          v-if="mode === 'history' && historyItems.length > 0"
          type="button"
          class="table-row-action"
          data-danger="true"
          :disabled="clearingHistory"
          @click="handleClearHistory"
        >
          {{ t("清空历史") }}
        </button>
      </div>

      <form role="search" class="db-composite-search" @submit.prevent>
        <Search :size="14" class="db-search-icon" />
        <input
          v-model="filterText"
          type="search"
          class="db-composite-input"
          :placeholder="mode === 'saved' ? t('搜索已保存查询或文件夹…') : t('搜索 SQL 执行历史…')"
          :aria-label="mode === 'saved' ? t('搜索已保存查询或文件夹…') : t('搜索 SQL 执行历史…')"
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
      <template v-if="mode === 'saved'">
        <div v-if="savedLoading && savedQueries.length === 0" class="db-sidebar-loading-row">
          <Loader2 :size="14" class="db-spin" />
          <span>{{ t("加载中") }}</span>
        </div>

        <div v-else-if="savedError" class="db-tree-retry-row">
          <span>{{ savedError }}</span>
          <button type="button" class="table-row-action" @click="loadSavedQueries">
            {{ t("重试") }}
          </button>
        </div>

        <div v-else-if="groupedSavedQueries.length === 0" class="db-sidebar-empty">
          <p>{{ t("暂无已保存的查询") }}</p>
        </div>

        <template v-else>
          <div v-for="group in groupedSavedQueries" :key="group.folderKey" class="ns-folder-group">
            <div
              class="ns-tree-row ns-indent-1"
              role="button"
              tabindex="0"
              @click="toggleFolder(group.folderKey)"
              @keydown.enter.prevent="toggleFolder(group.folderKey)"
            >
              <span class="db-chevron">
                <Loader2 v-if="savedLoading" :size="14" class="db-spin" />
                <ChevronDown v-else-if="isFolderExpanded(group.folderKey)" :size="14" />
                <ChevronRight v-else :size="14" />
              </span>
              <FolderOpen
                v-if="isFolderExpanded(group.folderKey)"
                :size="14"
                class="db-node-icon ns-folder-icon"
              />
              <Folder v-else :size="14" class="db-node-icon ns-folder-icon" />
              <span class="ns-tree-label is-strong">{{ group.folderName }}</span>
              <span class="db-count-pill db-tabular">{{ group.items.length }}</span>
            </div>

            <div v-if="isFolderExpanded(group.folderKey)" class="ns-tree-guide-children">
              <div
                v-for="sq in group.items"
                :key="sq.id"
                class="ns-tree-row ns-indent-2"
                :title="sq.sqlText"
                data-testid="saved-query-tree-item"
                @click="emit('open-saved-query', sq)"
              >
                <FileCode2 :size="14" class="db-node-icon" />
                <span class="ns-tree-label">{{ sq.name }}</span>
                <span v-if="sq.database" class="ns-tree-meta db-mono">{{ sq.database }}</span>
                <div class="ns-tree-actions" @click.stop>
                  <button
                    type="button"
                    class="db-mini-icon-btn"
                    :aria-label="t('在查询标签打开')"
                    @click="emit('open-saved-query', sq)"
                  >
                    <Play :size="14" />
                  </button>
                  <button
                    type="button"
                    class="db-mini-icon-btn is-danger"
                    :disabled="deletingId === sq.id"
                    :aria-label="t('删除已保存查询')"
                    @click="handleDeleteSaved(sq)"
                  >
                    <Loader2 v-if="deletingId === sq.id" :size="14" class="db-spin" />
                    <Trash2 v-else :size="14" />
                  </button>
                </div>
              </div>
            </div>
          </div>
        </template>
      </template>

      <template v-else>
        <div v-if="historyLoading && historyItems.length === 0" class="db-sidebar-loading-row">
          <Loader2 :size="14" class="db-spin" />
          <span>{{ t("加载中") }}</span>
        </div>

        <div v-else-if="historyError" class="db-tree-retry-row">
          <span>{{ historyError }}</span>
          <button type="button" class="table-row-action" @click="loadHistory">
            {{ t("重试") }}
          </button>
        </div>

        <div v-else-if="filteredHistory.length === 0" class="db-sidebar-empty">
          <p>{{ t("暂无SQL执行历史记录") }}</p>
        </div>

        <div v-else class="db-history-list">
          <button
            v-for="h in filteredHistory"
            :key="h.id"
            type="button"
            class="db-history-card"
            :title="h.sqlText"
            data-testid="query-history-item"
            @click="emit('open-history-sql', h)"
          >
            <div class="db-history-card-top">
              <span class="db-tag" :data-tone="h.status === 'error' ? 'danger' : 'info'">
                {{ h.classification.toUpperCase() }}
              </span>
              <span class="db-history-time db-tabular">
                <Clock :size="14" />
                {{ h.durationMs }} ms
              </span>
            </div>
            <code class="db-history-sql db-mono">{{ h.sqlText }}</code>
            <small v-if="h.errorMessage" class="db-history-err">{{ h.errorMessage }}</small>
          </button>
        </div>
      </template>
    </div>
  </aside>
</template>
