<script setup lang="ts">
import { t } from "../locale";
import AppPageTransition from "@mistyberry/desktop-sdk/ui/AppPageTransition.vue";
import {
  Activity,
  ArrowLeftRight,
  Code2,
  Database,
  Eye,
  FileCode2,
  FileSpreadsheet,
  FolderOpen,
  GitCompareArrows,
  Info,
  Loader2,
  Network,
  Plus,
  Table2,
  Users,
  Wrench,
  X,
} from "lucide-vue-next";
import { computed, reactive, shallowRef, watch, watchEffect } from "vue";
import type { DbStudioApi } from "../api";
import type {
  ActiveDbTarget,
  AdhocSqliteEntry,
  DesktopDbConnection,
  ErDiagramTab,
  RelationalWorkspaceTab,
  TableBrowseTab,
  TableDesignerTab,
} from "../definitions/types";
import {
  EnhancedSqlQueryPane,
  TableDataWorkbenchPane,
  type DataWorkbenchApi,
  type ForeignKeyDrilldownEvent,
  type SqlCatalogSchemaContext,
} from "../features/data";
import {
  DataSyncPane,
  ErDiagramPane,
  RoutineDesignerPane,
  ServerMonitorPane,
  StructureSyncPane,
  TableDesignerPane,
  UserPrivilegeDesignerPane,
  ViewDesignerPane,
  type RunConfirmedWriteFn,
  type SchemaApi,
} from "../features/schema";
import TableStructureTabPane from "./TableStructureTabPane.vue";

const props = defineProps<{
  tabs: RelationalWorkspaceTab[];
  activeTabId: string | null;
  activeTarget: ActiveDbTarget | null;
  connections: DesktopDbConnection[];
  adhocFiles: AdhocSqliteEntry[];
  api: DbStudioApi;
  dataApi: DataWorkbenchApi;
  schemaApi: SchemaApi;
  canQuery: boolean;
  canWrite: boolean;
  canManage: boolean;
  hasRelationalTarget: boolean;
  availableDatabasesByTarget: Record<string, string[]>;
  availableSchemasByTarget: Record<string, string[]>;
  schemaContextByTarget: Record<string, SqlCatalogSchemaContext>;
  runConfirmedWrite: RunConfirmedWriteFn;
  requestTabWriteConfirmation: (
    tab: RelationalWorkspaceTab,
    info: {
      title: string;
      operationKindLabel: string;
      previewText: string;
      serverMessage: string;
    },
  ) => Promise<boolean>;
}>();

const emit = defineEmits<{
  "select-tab": [tabId: string];
  "close-tab": [tabId: string];
  "new-sql-tab": [];
  "new-table-tab": [];
  "open-structure-sync": [];
  "open-create-connection": [];
  "open-adhoc-sqlite": [];
  "update-sql": [payload: { tabId: string; sql: string }];
  "update-sql-context": [
    payload: { tabId: string; database: string | null; schema: string | null },
  ];
  "open-select-from-tab": [payload: { tab: RelationalWorkspaceTab; columnNames: string[] }];
  "open-ddl-from-tab": [payload: { tab: RelationalWorkspaceTab; ddl: string }];
  "query-by-column-from-tab": [payload: { tab: RelationalWorkspaceTab; columnName: string }];
  "browse-from-structure-tab": [tab: RelationalWorkspaceTab];
  "open-export-from-tab": [
    payload: { tab: TableBrowseTab; database: string | null; schema: string | null; table: string },
  ];
  "open-import-from-tab": [
    payload: { tab: TableBrowseTab; database: string | null; schema: string | null; table: string },
  ];
  "navigate-foreign-key": [payload: { tab: TableBrowseTab; event: ForeignKeyDrilldownEvent }];
  "designer-saved": [payload: { tab: RelationalWorkspaceTab; objectName: string }];
  "browse-from-designer": [payload: { tab: TableDesignerTab; tableName: string }];
  "design-table-from-er": [
    payload: { tab: ErDiagramTab; tableName: string; schema?: string | null },
  ];
  "catalog-changed": [targetKey: string];
  "tab-busy-change": [payload: { tabId: string; busy: boolean }];
  "tab-dirty-change": [payload: { tabId: string; dirty: boolean }];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const activeTab = computed(
  () => props.tabs.find((tab) => tab.id === props.activeTabId) ?? props.tabs[0] ?? null,
);

const busyByTabId = reactive<Record<string, boolean>>({});
const dirtyByTabId = reactive<Record<string, boolean>>({});

function setTabBusy(tabId: string, busy: boolean): void {
  const next = Boolean(busy);
  if (Boolean(busyByTabId[tabId]) === next) return;
  if (next) {
    busyByTabId[tabId] = true;
  } else {
    delete busyByTabId[tabId];
  }
  emit("tab-busy-change", { tabId, busy: next });
}

function setTabDirty(tabId: string, dirty: boolean): void {
  const next = Boolean(dirty);
  if (Boolean(dirtyByTabId[tabId]) === next) return;
  if (next) {
    dirtyByTabId[tabId] = true;
  } else {
    delete dirtyByTabId[tabId];
  }
  emit("tab-dirty-change", { tabId, dirty: next });
}

function isTabBusy(tab: RelationalWorkspaceTab): boolean {
  return Boolean(busyByTabId[tab.id] || (tab.kind === "sql" && tab.executing));
}

function isTabDirty(tabId: string): boolean {
  return Boolean(dirtyByTabId[tabId]);
}

watch(
  () => props.tabs.map((tItem) => tItem.id),
  (ids) => {
    const alive = new Set(ids);
    for (const id of Object.keys(busyByTabId)) {
      if (!alive.has(id)) {
        delete busyByTabId[id];
      }
    }
    for (const id of Object.keys(dirtyByTabId)) {
      if (!alive.has(id)) {
        delete dirtyByTabId[id];
      }
    }
  },
);

interface ClosablePaneHandle {
  confirmBeforeClose: () => Promise<boolean>;
  hasUncommittedState?: () => boolean;
  hasUncommittedTransaction?: () => boolean;
}

const closablePanes = new Map<string, ClosablePaneHandle>();
const activeClosablePane = shallowRef<{ tabId: string; pane: ClosablePaneHandle } | null>(null);

function bindClosablePane(tabId: string, instance: unknown): void {
  if (
    instance &&
    typeof instance === "object" &&
    typeof (instance as { confirmBeforeClose?: unknown }).confirmBeforeClose === "function"
  ) {
    const pane = instance as ClosablePaneHandle;
    closablePanes.set(tabId, pane);
    activeClosablePane.value = { tabId, pane };
  } else {
    closablePanes.delete(tabId);
    if (activeClosablePane.value?.tabId === tabId) {
      activeClosablePane.value = null;
    }
  }
}

watchEffect(() => {
  const current = activeClosablePane.value;
  if (!current) return;
  const dirty = Boolean(
    current.pane.hasUncommittedState?.() || current.pane.hasUncommittedTransaction?.(),
  );
  setTabDirty(current.tabId, dirty);
});

function makeClosablePaneRef(tabId: string): (instance: unknown) => void {
  return (instance: unknown) => bindClosablePane(tabId, instance);
}

function makeTabWriteConfirmation(tab: RelationalWorkspaceTab) {
  return (info: {
    title: string;
    operationKindLabel: string;
    previewText: string;
    serverMessage: string;
  }) => props.requestTabWriteConfirmation(tab, info);
}

async function confirmBeforeCloseTab(tabId: string): Promise<boolean> {
  const pane = closablePanes.get(tabId);
  if (!pane) return true;
  return pane.confirmBeforeClose();
}

defineExpose({ confirmBeforeCloseTab });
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
          :class="{ 'is-active': activeTab?.id === tab.id, 'is-busy': isTabBusy(tab) }"
          :aria-selected="activeTab?.id === tab.id"
          :aria-busy="isTabBusy(tab)"
          tabindex="0"
          data-testid="workspace-tab-item"
          @click="emit('select-tab', tab.id)"
          @keydown.enter.prevent="emit('select-tab', tab.id)"
        >
          <Loader2
            v-if="isTabBusy(tab)"
            :size="14"
            class="db-tab-icon db-spin"
            data-testid="workspace-tab-spinner"
          />
          <FileCode2 v-else-if="tab.kind === 'sql'" :size="14" class="db-tab-icon" />
          <FileSpreadsheet v-else-if="tab.kind === 'browse'" :size="14" class="db-tab-icon" />
          <Wrench v-else-if="tab.kind === 'table-designer'" :size="14" class="db-tab-icon" />
          <Eye v-else-if="tab.kind === 'view-designer'" :size="14" class="db-tab-icon" />
          <Code2 v-else-if="tab.kind === 'routine-designer'" :size="14" class="db-tab-icon" />
          <Users v-else-if="tab.kind === 'user-designer'" :size="14" class="db-tab-icon" />
          <GitCompareArrows
            v-else-if="tab.kind === 'structure-sync'"
            :size="14"
            class="db-tab-icon"
          />
          <ArrowLeftRight v-else-if="tab.kind === 'data-sync'" :size="14" class="db-tab-icon" />
          <Network v-else-if="tab.kind === 'er-diagram'" :size="14" class="db-tab-icon" />
          <Activity v-else-if="tab.kind === 'server-monitor'" :size="14" class="db-tab-icon" />
          <Info v-else :size="14" class="db-tab-icon" />
          <span class="db-tab-title">
            {{ tab.title }}
          </span>
          <span
            v-if="isTabDirty(tab.id)"
            class="db-tab-dirty-dot"
            :title="t('未保存')"
            aria-hidden="true"
          />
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
        <EnhancedSqlQueryPane
          v-if="activeTab.kind === 'sql'"
          :key="activeTab.id"
          :ref="makeClosablePaneRef(activeTab.id)"
          :tab-id="activeTab.id"
          :sql="activeTab.sql"
          :engine="activeTab.engine"
          :target="activeTab.target"
          :target-label="activeTab.targetLabel"
          :data-api="dataApi"
          :read-only="activeTab.readOnlyTarget || !canWrite"
          :can-query="canQuery"
          :can-write="canWrite && !activeTab.readOnlyTarget"
          :initial-database="activeTab.database"
          :initial-schema="activeTab.schema"
          :available-databases="availableDatabasesByTarget[activeTab.targetKey] ?? []"
          :available-schemas="availableSchemasByTarget[activeTab.targetKey] ?? []"
          :schema-context="schemaContextByTarget[activeTab.targetKey]"
          :request-write-confirmation="makeTabWriteConfirmation(activeTab)"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @update:sql="emit('update-sql', { tabId: activeTab.id, sql: $event })"
          @update:context="emit('update-sql-context', { tabId: activeTab.id, ...$event })"
          @saved-queries-changed="emit('catalog-changed', activeTab.targetKey)"
          @ddl-executed="emit('catalog-changed', activeTab.targetKey)"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <TableDataWorkbenchPane
          v-else-if="activeTab.kind === 'browse'"
          :key="activeTab.id"
          :ref="makeClosablePaneRef(activeTab.id)"
          :tab-id="activeTab.id"
          :engine="activeTab.engine"
          :target="activeTab.target"
          :target-key="activeTab.targetKey"
          :target-label="activeTab.targetLabel"
          :database="activeTab.database"
          :schema="activeTab.schema"
          :table="activeTab.table"
          :data-api="dataApi"
          :read-only="activeTab.readOnlyTarget || !canWrite"
          :can-query="canQuery"
          :can-write="canWrite && !activeTab.readOnlyTarget"
          :initial-filter-column="activeTab.initialFilterColumn"
          :initial-filter-value="activeTab.initialFilterValue"
          :request-write-confirmation="makeTabWriteConfirmation(activeTab)"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @open-select-sql="emit('open-select-from-tab', { tab: activeTab, columnNames: $event })"
          @open-export-wizard="emit('open-export-from-tab', { tab: activeTab, ...$event })"
          @open-import-wizard="emit('open-import-from-tab', { tab: activeTab, ...$event })"
          @navigate-foreign-key="emit('navigate-foreign-key', { tab: activeTab, event: $event })"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <TableDesignerPane
          v-else-if="activeTab.kind === 'table-designer'"
          :key="`${activeTab.id}:${activeTab.subTabNonce}`"
          :engine="activeTab.engine"
          :target="activeTab.target"
          :target-label="activeTab.targetLabel"
          :schema-api="schemaApi"
          :table-name="activeTab.tableName"
          :is-new="activeTab.isNew"
          :initial-sub-tab="activeTab.initialSubTab"
          :read-only="activeTab.readOnlyTarget || !canWrite"
          :run-confirmed-write="runConfirmedWrite"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @saved="emit('designer-saved', { tab: activeTab, objectName: $event })"
          @browse-table="emit('browse-from-designer', { tab: activeTab, tableName: $event })"
          @open-sql="emit('open-ddl-from-tab', { tab: activeTab, ddl: $event })"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <ViewDesignerPane
          v-else-if="activeTab.kind === 'view-designer'"
          :key="activeTab.id"
          :engine="activeTab.engine"
          :target="activeTab.target"
          :target-label="activeTab.targetLabel"
          :schema-api="schemaApi"
          :view-name="activeTab.viewName"
          :is-materialized="activeTab.isMaterialized"
          :is-new="activeTab.isNew"
          :read-only="activeTab.readOnlyTarget || !canWrite"
          :run-confirmed-write="runConfirmedWrite"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @saved="emit('designer-saved', { tab: activeTab, objectName: $event })"
          @open-sql="emit('open-ddl-from-tab', { tab: activeTab, ddl: $event })"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <RoutineDesignerPane
          v-else-if="activeTab.kind === 'routine-designer'"
          :key="activeTab.id"
          :engine="activeTab.engine"
          :target="activeTab.target"
          :target-label="activeTab.targetLabel"
          :schema-api="schemaApi"
          :routine-name="activeTab.routineName"
          :routine-kind="activeTab.routineKind"
          :is-new="activeTab.isNew"
          :read-only="activeTab.readOnlyTarget || !canWrite"
          :run-confirmed-write="runConfirmedWrite"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @saved="emit('designer-saved', { tab: activeTab, objectName: $event })"
          @open-sql="emit('open-ddl-from-tab', { tab: activeTab, ddl: $event })"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <UserPrivilegeDesignerPane
          v-else-if="activeTab.kind === 'user-designer'"
          :key="`${activeTab.id}:${activeTab.selectionNonce}`"
          :engine="activeTab.engine"
          :target="activeTab.target"
          :target-label="activeTab.targetLabel"
          :schema-api="schemaApi"
          :initial-username="activeTab.initialUsername"
          :initial-host="activeTab.initialHost"
          :is-new="activeTab.isNew"
          :read-only="activeTab.readOnlyTarget || !canWrite"
          :run-confirmed-write="runConfirmedWrite"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @saved="emit('designer-saved', { tab: activeTab, objectName: $event })"
          @open-sql="emit('open-ddl-from-tab', { tab: activeTab, ddl: $event })"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <StructureSyncPane
          v-else-if="activeTab.kind === 'structure-sync'"
          :key="activeTab.id"
          :connections="connections"
          :adhoc-files="adhocFiles"
          :initial-source="activeTab.initialSource"
          :initial-engine="activeTab.engine"
          :schema-api="schemaApi"
          :run-confirmed-write="runConfirmedWrite"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @deployed="emit('catalog-changed', activeTab.targetKey)"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <DataSyncPane
          v-else-if="activeTab.kind === 'data-sync'"
          :key="activeTab.id"
          :connections="connections"
          :adhoc-files="adhocFiles"
          :initial-source="activeTab.initialSource"
          :initial-engine="activeTab.engine"
          :schema-api="schemaApi"
          :run-confirmed-write="runConfirmedWrite"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @deployed="emit('catalog-changed', activeTab.targetKey)"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <ErDiagramPane
          v-else-if="activeTab.kind === 'er-diagram'"
          :key="activeTab.id"
          :target="activeTab.target"
          :target-label="activeTab.targetLabel"
          :schema-api="schemaApi"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @design-table="emit('design-table-from-er', { tab: activeTab, ...$event })"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <ServerMonitorPane
          v-else-if="activeTab.kind === 'server-monitor'"
          :key="activeTab.id"
          :engine="activeTab.engine"
          :target="activeTab.target"
          :target-label="activeTab.targetLabel"
          :schema-api="schemaApi"
          :read-only="activeTab.readOnlyTarget || !canWrite"
          :run-confirmed-write="runConfirmedWrite"
          @loading-change="setTabBusy(activeTab.id, $event)"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />

        <TableStructureTabPane
          v-else
          :key="activeTab.id"
          :tab="activeTab"
          :api="api"
          :can-query="canQuery"
          @loading-change="setTabBusy(activeTab.id, $event)"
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
          <button
            v-if="activeTarget && canWrite && !activeTarget.readOnly"
            type="button"
            class="button"
            @click="emit('new-table-tab')"
          >
            <Table2 :size="16" />
            <span>{{ t("新建表") }}</span>
          </button>
          <button
            v-if="hasRelationalTarget"
            type="button"
            class="button"
            @click="emit('open-structure-sync')"
          >
            <GitCompareArrows :size="16" />
            <span>{{ t("结构同步") }}</span>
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
