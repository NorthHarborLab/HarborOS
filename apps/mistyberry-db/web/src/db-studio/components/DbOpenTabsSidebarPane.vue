<script setup lang="ts">
import {
  Activity,
  ArrowLeftRight,
  Code2,
  Eye,
  FileCode2,
  FileSpreadsheet,
  GitCompareArrows,
  Info,
  Loader2,
  Network,
  PanelLeftClose,
  Plus,
  Users,
  Wrench,
  X,
} from "lucide-vue-next";
import { computed } from "vue";
import type { RelationalWorkspaceTab } from "../definitions/types";
import { t } from "../locale";

const props = withDefaults(
  defineProps<{
    tabs: RelationalWorkspaceTab[];
    activeTabId: string | null;
    busyTabIds?: Record<string, boolean>;
    dirtyTabIds?: Record<string, boolean>;
    canOpenNewSql?: boolean;
  }>(),
  {
    busyTabIds: () => ({}),
    dirtyTabIds: () => ({}),
    canOpenNewSql: true,
  },
);

const emit = defineEmits<{
  "collapse-panel": [];
  "select-tab": [tabId: string];
  "close-tab": [tabId: string];
  "close-clean-tabs": [];
  "new-sql-tab": [];
}>();

const hasCleanTabs = computed(() => props.tabs.some((tab) => !props.dirtyTabIds[tab.id]));

function isBusy(tab: RelationalWorkspaceTab): boolean {
  return Boolean(props.busyTabIds[tab.id] || (tab.kind === "sql" && tab.executing));
}

function isDirty(tabId: string): boolean {
  return Boolean(props.dirtyTabIds[tabId]);
}
</script>

<template>
  <aside
    class="db-sidebar db-open-tabs-pane"
    data-testid="db-open-tabs-sidebar-pane"
    :aria-label="t('已打开标签')"
  >
    <header class="db-sidebar-pane-head">
      <strong>{{ t("已打开标签") }}</strong>
      <div class="db-sidebar-pane-actions">
        <button
          v-if="canOpenNewSql"
          type="button"
          class="db-mini-icon-btn"
          :aria-label="t('新建查询')"
          :title="t('新建查询')"
          @click="emit('new-sql-tab')"
        >
          <Plus :size="14" />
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

    <div v-if="tabs.length > 0" class="db-open-tabs-toolbar">
      <span class="db-count-pill db-tabular">{{ tabs.length }}</span>
      <button
        type="button"
        class="table-row-action"
        :disabled="!hasCleanTabs"
        :title="t('关闭除未保存变更/活跃事务外的所有标签页')"
        data-testid="btn-close-clean-tabs"
        @click="emit('close-clean-tabs')"
      >
        {{ t("关闭已保存标签") }}
      </button>
    </div>

    <div class="db-tree-scroll">
      <div v-if="tabs.length === 0" class="db-sidebar-empty">
        <p>{{ t("当前没有打开的工作区标签") }}</p>
      </div>

      <div v-else class="db-open-tabs-list">
        <div
          v-for="tab in tabs"
          :key="tab.id"
          role="button"
          tabindex="0"
          class="db-open-tab-row"
          :class="{ 'is-active': activeTabId === tab.id }"
          data-testid="open-tab-sidebar-item"
          @click="emit('select-tab', tab.id)"
          @keydown.enter.prevent="emit('select-tab', tab.id)"
        >
          <Loader2 v-if="isBusy(tab)" :size="14" class="db-node-icon db-spin" />
          <FileCode2 v-else-if="tab.kind === 'sql'" :size="14" class="db-node-icon" />
          <FileSpreadsheet v-else-if="tab.kind === 'browse'" :size="14" class="db-node-icon" />
          <Wrench v-else-if="tab.kind === 'table-designer'" :size="14" class="db-node-icon" />
          <Eye v-else-if="tab.kind === 'view-designer'" :size="14" class="db-node-icon" />
          <Code2 v-else-if="tab.kind === 'routine-designer'" :size="14" class="db-node-icon" />
          <Users v-else-if="tab.kind === 'user-designer'" :size="14" class="db-node-icon" />
          <GitCompareArrows
            v-else-if="tab.kind === 'structure-sync'"
            :size="14"
            class="db-node-icon"
          />
          <ArrowLeftRight v-else-if="tab.kind === 'data-sync'" :size="14" class="db-node-icon" />
          <Network v-else-if="tab.kind === 'er-diagram'" :size="14" class="db-node-icon" />
          <Activity v-else-if="tab.kind === 'server-monitor'" :size="14" class="db-node-icon" />
          <Info v-else :size="14" class="db-node-icon" />

          <div class="db-open-tab-meta">
            <div class="db-open-tab-title-line">
              <span class="db-open-tab-title">{{ tab.title }}</span>
              <span v-if="isDirty(tab.id)" class="db-tag" data-tone="warning">
                {{ t("未保存") }}
              </span>
            </div>
            <small class="db-open-tab-sub">{{ tab.targetLabel }}</small>
          </div>

          <button
            type="button"
            class="db-mini-icon-btn is-danger"
            :aria-label="t(`关闭标签 ${tab.title}`, `Close ${tab.title}`)"
            @click.stop="emit('close-tab', tab.id)"
          >
            <X :size="14" />
          </button>
        </div>
      </div>
    </div>
  </aside>
</template>
