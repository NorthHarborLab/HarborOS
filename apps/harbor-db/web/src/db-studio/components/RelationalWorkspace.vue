<script setup lang="ts">
import { t } from "../locale";
import AppPageTransition from "@harbor/desktop-sdk/ui/AppPageTransition.vue";
import { Database, FileCode2, FileSpreadsheet, FolderOpen, Info, Plus, X } from "lucide-vue-next";
import { computed } from "vue";
import type { DbStudioApi } from "../api";
import type { ActiveDbTarget, RelationalWorkspaceTab } from "../definitions/types";
import SqlQueryTabPane from "./SqlQueryTabPane.vue";
import TableBrowseTabPane from "./TableBrowseTabPane.vue";
import TableStructureTabPane from "./TableStructureTabPane.vue";

const props = defineProps<{
  tabs: RelationalWorkspaceTab[];
  activeTabId: string | null;
  activeTarget: ActiveDbTarget | null;
  api: DbStudioApi;
  canQuery: boolean;
  canWrite: boolean;
  canManage: boolean;
}>();

const emit = defineEmits<{
  "select-tab": [tabId: string];
  "close-tab": [tabId: string];
  "new-sql-tab": [];
  "open-create-connection": [];
  "open-adhoc-sqlite": [];
  "update-sql": [payload: { tabId: string; sql: string }];
  "update-max-rows": [payload: { tabId: string; maxRows: number }];
  "update-timeout": [payload: { tabId: string; timeoutSeconds: number }];
  "update-result-set-index": [payload: { tabId: string; index: number }];
  "execute-sql": [payload: { tabId: string; selectedText: string }];
  "open-select-from-tab": [payload: { tab: RelationalWorkspaceTab; columnNames: string[] }];
  "open-ddl-from-tab": [payload: { tab: RelationalWorkspaceTab; ddl: string }];
  "query-by-column-from-tab": [payload: { tab: RelationalWorkspaceTab; columnName: string }];
  "browse-from-structure-tab": [tab: RelationalWorkspaceTab];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const activeTab = computed(
  () => props.tabs.find((t) => t.id === props.activeTabId) ?? props.tabs[0] ?? null,
);
</script>

<template>
  <section class="db-relational-workspace" :aria-label="t('关系型数据库多标签工作区')">
    <div v-if="tabs.length > 0" class="db-tabbar" role="tablist" :aria-label="t('工作区标签页')">
      <div class="db-tabs-scroll">
        <div
          v-for="tab in tabs"
          :key="tab.id"
          role="tab"
          class="db-tab-item"
          :class="{ 'is-active': activeTab?.id === tab.id }"
          :aria-selected="activeTab?.id === tab.id"
          tabindex="0"
          @click="emit('select-tab', tab.id)"
          @keydown.enter.prevent="emit('select-tab', tab.id)"
        >
          <FileCode2 v-if="tab.kind === 'sql'" :size="14" class="db-tab-icon" />
          <FileSpreadsheet v-else-if="tab.kind === 'browse'" :size="14" class="db-tab-icon" />
          <Info v-else :size="14" class="db-tab-icon" />
          <span class="db-tab-title">
            {{ tab.title }}
          </span>
          <small class="db-tab-target">{{ tab.targetLabel }}</small>
          <button
            type="button"
            class="db-tab-close"
            :aria-label="t(`关闭标签 ${tab.title}`, `Close ${tab.title}`)"
            @click.stop="emit('close-tab', tab.id)"
          >
            <X :size="14" />
          </button>
        </div>
      </div>

      <button
        v-if="activeTarget && (canQuery || canWrite)"
        type="button"
        class="db-icon-btn db-tab-add-btn"
        :aria-label="t('新建 SQL 查询标签')"
        @click="emit('new-sql-tab')"
      >
        <Plus :size="14" />
      </button>
    </div>

    <div v-if="activeTab" class="db-tab-stage">
      <AppPageTransition :page-key="activeTab.id" direction="fade">
        <SqlQueryTabPane
          v-if="activeTab.kind === 'sql'"
          :key="activeTab.id"
          :tab="activeTab"
          :can-query="canQuery"
          :can-write="canWrite"
          @update:sql="emit('update-sql', { tabId: activeTab.id, sql: $event })"
          @update:max-rows="emit('update-max-rows', { tabId: activeTab.id, maxRows: $event })"
          @update:timeout-seconds="
            emit('update-timeout', { tabId: activeTab.id, timeoutSeconds: $event })
          "
          @update:active-result-set="
            emit('update-result-set-index', { tabId: activeTab.id, index: $event })
          "
          @execute-sql="emit('execute-sql', { tabId: activeTab.id, selectedText: $event })"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <TableBrowseTabPane
          v-else-if="activeTab.kind === 'browse'"
          :key="activeTab.id"
          :tab="activeTab"
          :api="api"
          :can-query="canQuery"
          @open-select-sql="emit('open-select-from-tab', { tab: activeTab, columnNames: $event })"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <TableStructureTabPane
          v-else
          :key="activeTab.id"
          :tab="activeTab"
          :api="api"
          :can-query="canQuery"
          @browse-table="emit('browse-from-structure-tab', activeTab)"
          @open-select-sql="emit('open-select-from-tab', { tab: activeTab, columnNames: $event })"
          @open-ddl-in-sql="emit('open-ddl-from-tab', { tab: activeTab, ddl: $event })"
          @query-by-column="
            emit('query-by-column-from-tab', { tab: activeTab, columnName: $event })
          "
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />
      </AppPageTransition>
    </div>

    <div v-else class="db-welcome-stage">
      <div class="db-welcome-card">
        <div class="db-welcome-badge">
          <Database :size="32" />
        </div>
        <h2 class="db-welcome-title">{{ t("选择连接或新建 SQL 查询") }}</h2>
        <p class="db-welcome-desc">
          {{
            t(
              "在左侧展开已保存的 SQLite / PostgreSQL / MySQL 连接以浏览表结构与分页数据，或新建 SQL 查询标签。选择 Redis 连接可浏览键值或打开命令台。",
            )
          }}
        </p>
        <div class="db-welcome-actions">
          <button
            v-if="activeTarget && (canQuery || canWrite)"
            type="button"
            class="button primary"
            @click="emit('new-sql-tab')"
          >
            <FileCode2 :size="16" />
            <span>{{ t("新建 SQL 查询") }}</span>
          </button>
          <button
            v-else-if="canManage"
            type="button"
            class="button primary"
            @click="emit('open-create-connection')"
          >
            <Plus :size="16" />
            <span>{{ t("新建数据库连接") }}</span>
          </button>
          <button type="button" class="button" @click="emit('open-adhoc-sqlite')">
            <FolderOpen :size="16" />
            <span>{{ t("打开宿主机 SQLite 文件") }}</span>
          </button>
        </div>
      </div>
    </div>
  </section>
</template>
