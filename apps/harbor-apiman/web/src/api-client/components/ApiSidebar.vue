<script setup lang="ts">
import { t } from "../locale";
import {
  ChevronDown,
  ChevronRight,
  FolderPlus,
  History,
  Layers,
  Search,
  Trash2,
  X,
} from "lucide-vue-next";
import { computed, ref } from "vue";
import type {
  DesktopApiCollection,
  DesktopApiHistorySummary,
  DesktopApiRequest,
  SidebarTabKind,
} from "../definitions/types";
import {
  classifyHttpMethodTone,
  classifyHttpStatus,
  formatBytes,
  formatClockTime,
  formatDurationMs,
} from "../helpers";

const props = defineProps<{
  activeTab: SidebarTabKind;
  collections: DesktopApiCollection[];
  history: DesktopApiHistorySummary[];
  activeSavedRequestId: string | null;
  activeHistoryId: string | null;
  historyLoadingId: string | null;
}>();

const emit = defineEmits<{
  "update:active-tab": [tab: SidebarTabKind];
  "create-collection": [];
  "edit-collection": [collection: DesktopApiCollection];
  "delete-collection": [collection: DesktopApiCollection];
  "export-collection": [collection: DesktopApiCollection];
  "new-request-in-collection": [collection: DesktopApiCollection];
  "open-saved-request": [request: DesktopApiRequest];
  "delete-saved-request": [request: DesktopApiRequest];
  "open-history-item": [item: DesktopApiHistorySummary];
  "clear-history": [];
}>();

const searchKeyword = ref("");
const collapsedCollectionIds = ref<Set<string>>(new Set());

function isExpanded(collectionId: string): boolean {
  return !collapsedCollectionIds.value.has(collectionId);
}

function toggleCollection(collectionId: string): void {
  const next = new Set(collapsedCollectionIds.value);
  if (next.has(collectionId)) {
    next.delete(collectionId);
  } else {
    next.add(collectionId);
  }
  collapsedCollectionIds.value = next;
}

const normalizedKeyword = computed(() => searchKeyword.value.trim().toLowerCase());

const filteredCollections = computed(() => {
  const kw = normalizedKeyword.value;
  if (!kw) return props.collections;
  const result: DesktopApiCollection[] = [];
  for (const col of props.collections) {
    const colMatches =
      col.name.toLowerCase().includes(kw) || (col.description?.toLowerCase().includes(kw) ?? false);
    const matchingReqs = col.requests.filter(
      (req) =>
        req.name.toLowerCase().includes(kw) ||
        req.url.toLowerCase().includes(kw) ||
        req.method.toLowerCase().includes(kw),
    );
    if (colMatches) {
      result.push(col);
    } else if (matchingReqs.length > 0) {
      result.push({ ...col, requests: matchingReqs });
    }
  }
  return result;
});

const filteredHistory = computed(() => {
  const kw = normalizedKeyword.value;
  if (!kw) return props.history;
  return props.history.filter(
    (item) =>
      item.resolvedUrl.toLowerCase().includes(kw) ||
      item.method.toLowerCase().includes(kw) ||
      String(item.statusCode ?? "").includes(kw),
  );
});
</script>

<template>
  <aside class="ac-sidebar" :aria-label="t('集合与历史导航栏')" data-testid="api-sidebar">
    <div class="ac-sidebar-top">
      <div class="ac-seg-group ac-seg-fill">
        <button
          type="button"
          class="ac-seg-btn"
          :class="{ active: activeTab === 'collections' }"
          @click="emit('update:active-tab', 'collections')"
        >
          <Layers :size="14" />
          <span>{{ t("集合") }}</span>
          <small class="ac-num">({{ collections.length }})</small>
        </button>
        <button
          type="button"
          class="ac-seg-btn"
          :class="{ active: activeTab === 'history' }"
          @click="emit('update:active-tab', 'history')"
        >
          <History :size="14" />
          <span>{{ t("历史") }}</span>
          <small class="ac-num">({{ history.length }})</small>
        </button>
      </div>

      <form class="ac-search-box" role="search" @submit.prevent>
        <Search :size="14" />
        <input
          v-model="searchKeyword"
          type="text"
          :placeholder="
            activeTab === 'collections' ? t('筛选集合或请求…') : t('筛选历史地址或状态码…')
          "
          :aria-label="t('筛选集合或历史记录')"
        />
        <button
          v-if="searchKeyword"
          type="button"
          class="ac-inline-clear"
          :aria-label="t('清空筛选条件')"
          @click="searchKeyword = ''"
        >
          <X :size="14" />
        </button>
      </form>
    </div>

    <!-- Collections Pane -->
    <div v-if="activeTab === 'collections'" class="ac-sidebar-pane">
      <div class="ac-sidebar-subbar">
        <span class="ac-muted-caption">{{ t("请求集合树") }}</span>
        <button
          type="button"
          class="table-row-action"
          :aria-description="t('新建接口请求集合')"
          @click="emit('create-collection')"
        >
          {{ t("+ 新建集合") }}
        </button>
      </div>

      <div v-if="filteredCollections.length === 0" class="ac-sidebar-empty">
        <FolderPlus :size="32" />
        <p>{{ searchKeyword ? t("没有匹配的请求集合") : t("暂无保存的请求集合") }}</p>
        <button
          v-if="!searchKeyword"
          type="button"
          class="button"
          @click="emit('create-collection')"
        >
          {{ t("创建首个集合") }}
        </button>
      </div>

      <div v-else class="ac-tree-scroll">
        <div v-for="col in filteredCollections" :key="col.id" class="ac-col-group">
          <div class="ac-col-header">
            <button
              type="button"
              class="ac-col-toggle"
              :aria-description="col.description || col.name"
              @click="toggleCollection(col.id)"
            >
              <ChevronDown v-if="isExpanded(col.id) || normalizedKeyword" :size="14" />
              <ChevronRight v-else :size="14" />
              <strong class="ac-col-title">{{ col.name }}</strong>
              <span class="ac-count-pill ac-num">{{ col.requests.length }}</span>
            </button>

            <div class="table-row-actions ac-col-actions">
              <button
                type="button"
                class="table-row-action"
                :aria-description="t('在此集合下新建请求')"
                @click="emit('new-request-in-collection', col)"
              >
                {{ t("新建") }}
              </button>
              <button
                type="button"
                class="table-row-action"
                :aria-description="t('编辑集合名称与说明')"
                @click="emit('edit-collection', col)"
              >
                {{ t("编辑") }}
              </button>
              <button
                type="button"
                class="table-row-action"
                :aria-description="t('导出此集合为 .http')"
                @click="emit('export-collection', col)"
              >
                {{ t("导出") }}
              </button>
              <button
                type="button"
                class="table-row-action"
                data-danger="true"
                :aria-description="t('删除集合')"
                @click="emit('delete-collection', col)"
              >
                {{ t("删除") }}
              </button>
            </div>
          </div>

          <ul v-if="isExpanded(col.id) || normalizedKeyword" class="ac-req-list">
            <li v-if="col.requests.length === 0" class="ac-req-empty">
              {{ t("此集合暂无请求模板") }}
            </li>
            <li
              v-for="req in col.requests"
              :key="req.id"
              class="ac-req-row"
              :class="{ active: activeSavedRequestId === req.id }"
            >
              <button
                type="button"
                class="ac-req-open-btn"
                :aria-description="`${req.method} ${req.url}`"
                @click="emit('open-saved-request', req)"
              >
                <span
                  class="ac-method-badge ac-mono"
                  :data-tone="classifyHttpMethodTone(req.method)"
                >
                  {{ req.method }}
                </span>
                <span class="ac-req-text">
                  <span class="ac-req-name">{{ req.name }}</span>
                  <small class="ac-req-url ac-mono">{{ req.url }}</small>
                </span>
              </button>

              <button
                type="button"
                class="table-row-action ac-req-del"
                data-danger="true"
                :aria-description="t('删除已保存请求')"
                @click="emit('delete-saved-request', req)"
              >
                {{ t("删除") }}
              </button>
            </li>
          </ul>
        </div>
      </div>
    </div>

    <!-- History Pane -->
    <div v-else class="ac-sidebar-pane">
      <div class="ac-sidebar-subbar">
        <span class="ac-muted-caption">{{ t("最近代发快照") }}</span>
        <button
          v-if="history.length > 0"
          type="button"
          class="table-row-action"
          data-danger="true"
          :aria-description="t('清空当前账户历史记录')"
          @click="emit('clear-history')"
        >
          {{ t("清空历史") }}
        </button>
      </div>

      <div v-if="filteredHistory.length === 0" class="ac-sidebar-empty">
        <Trash2 v-if="searchKeyword" :size="32" />
        <History v-else :size="32" />
        <p>{{ searchKeyword ? t("没有匹配的历史记录") : t("尚无代发请求历史") }}</p>
      </div>

      <ul v-else class="ac-history-list">
        <li v-for="item in filteredHistory" :key="item.id" class="ac-history-item">
          <button
            type="button"
            class="ac-history-btn"
            :class="{ active: activeHistoryId === item.id }"
            :disabled="historyLoadingId === item.id"
            :aria-description="item.resolvedUrl"
            @click="emit('open-history-item', item)"
          >
            <div class="ac-history-meta">
              <span
                class="ac-method-badge ac-mono"
                :data-tone="classifyHttpMethodTone(item.method)"
              >
                {{ item.method }}
              </span>
              <span
                class="ac-status-pill ac-mono ac-num"
                :data-tone="classifyHttpStatus(item.statusCode).tone"
              >
                {{ classifyHttpStatus(item.statusCode).label }}
              </span>
              <span class="ac-history-timing ac-mono ac-num">
                {{ formatDurationMs(item.durationMs) }}
              </span>
              <span class="ac-history-size ac-mono ac-num">
                {{ formatBytes(item.responseSizeBytes) }}
              </span>
            </div>
            <div class="ac-history-url ac-mono">{{ item.resolvedUrl }}</div>
            <div class="ac-history-time ac-num">{{ formatClockTime(item.occurredAt) }}</div>
          </button>
        </li>
      </ul>
    </div>
  </aside>
</template>
