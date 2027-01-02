<script setup lang="ts">
import { t } from "../locale";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import {
  AlertTriangle,
  Copy,
  FileCode2,
  FileSpreadsheet,
  KeyRound,
  Loader2,
  RefreshCw,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { DbStudioApi } from "../api";
import {
  buildTableIndexColumns,
  buildTableStructureColumns,
  type TableIndexRow,
} from "../definitions/columns";
import type {
  DesktopDbColumnInfo,
  DesktopDbTableDescription,
  TableStructureTab,
} from "../definitions/types";
import { extractErrorMessage } from "../helpers/writeConfirmation";

const props = defineProps<{
  tab: TableStructureTab;
  api: DbStudioApi;
  canQuery: boolean;
}>();

const emit = defineEmits<{
  "browse-table": [];
  "open-select-sql": [columnNames: string[]];
  "open-ddl-in-sql": [ddl: string];
  "query-by-column": [columnName: string];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error"];
}>();

type SectionMode = "columns" | "indexes" | "ddl";
const activeSection = ref<SectionMode>("columns");
const loading = ref(false);
const loadError = ref<string | null>(null);
const description = ref<DesktopDbTableDescription | null>(null);

watch(loading, (busy) => emit("loading-change", busy), { immediate: true });

onBeforeUnmount(() => {
  emit("loading-change", false);
});

const primaryKeyColumns = computed(() =>
  (description.value?.columns ?? []).filter((c) => c.isPrimaryKey).map((c) => c.name),
);

const [ColumnsGrid, columnsGridApi] = useVbenVxeGrid<DesktopDbColumnInfo>({
  persistenceKey: `db-studio-struct-cols-${props.tab.id}`,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: buildTableStructureColumns(),
    height: "100%",
    rowConfig: { keyField: "name", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          const cols = description.value?.columns ?? [];
          return { result: cols, page: { total: cols.length } };
        },
      },
    },
  },
});

const [IndexesGrid, indexesGridApi] = useVbenVxeGrid<TableIndexRow>({
  persistenceKey: `db-studio-struct-idx-${props.tab.id}`,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: buildTableIndexColumns(),
    height: "100%",
    rowConfig: { keyField: "name", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          const rows: TableIndexRow[] = (description.value?.indexes ?? []).map((idx) => ({
            ...idx,
            columnsText: idx.columns.join(", "),
          }));
          return { result: rows, page: { total: rows.length } };
        },
      },
    },
  },
});

async function loadStructure(): Promise<void> {
  if (loading.value) return;
  loading.value = true;
  loadError.value = null;
  try {
    const result = await props.api.describeTable({
      ...props.tab.target,
      schema: props.tab.schema,
      table: props.tab.table,
    });
    description.value = result;
    await nextTick();
    if (columnsGridApi.isMounted) await columnsGridApi.reload();
    if (indexesGridApi.isMounted) await indexesGridApi.reload();
  } catch (error) {
    const msg = extractErrorMessage(
      error,
      t(`读取表 ${props.tab.table} 结构失败`, `Could not read structure of ${props.tab.table}`),
    );
    loadError.value = msg;
    emit("notify", msg, "error");
  } finally {
    loading.value = false;
  }
}

onMounted(async () => {
  await nextTick();
  await loadStructure();
});

async function switchSection(next: SectionMode): Promise<void> {
  activeSection.value = next;
  await nextTick();
  if (next === "columns" && columnsGridApi.isMounted) {
    await columnsGridApi.reload();
  } else if (next === "indexes" && indexesGridApi.isMounted) {
    await indexesGridApi.reload();
  }
}

async function copyText(text: string, label: string): Promise<void> {
  try {
    await props.api.copyText(text);
    emit("notify", t(`已复制${label}`, `Copied ${label}`));
  } catch {
    emit("notify", t(`复制${label}失败`, `Could not copy ${label}`), "error");
  }
}
</script>

<template>
  <section class="db-structure-pane" data-testid="table-structure-pane">
    <div class="db-pane-actionbar">
      <div class="db-actionbar-left">
        <div class="db-segmented" role="tablist" :aria-label="t('表结构分栏')">
          <button
            type="button"
            role="tab"
            class="db-segment-btn db-tabular"
            :class="{ 'is-active': activeSection === 'columns' }"
            :aria-selected="activeSection === 'columns'"
            @click="switchSection('columns')"
          >
            <span>{{ t("列定义 (") }}{{ description?.columns.length ?? 0 }})</span>
          </button>
          <button
            type="button"
            role="tab"
            class="db-segment-btn db-tabular"
            :class="{ 'is-active': activeSection === 'indexes' }"
            :aria-selected="activeSection === 'indexes'"
            @click="switchSection('indexes')"
          >
            <span>{{ t("索引 (") }}{{ description?.indexes.length ?? 0 }})</span>
          </button>
          <button
            type="button"
            role="tab"
            class="db-segment-btn"
            :class="{ 'is-active': activeSection === 'ddl' }"
            :aria-selected="activeSection === 'ddl'"
            @click="switchSection('ddl')"
          >
            <span>{{ t("建表 DDL") }}</span>
          </button>
        </div>

        <span v-if="primaryKeyColumns.length > 0" class="db-pill" data-tone="info">
          <KeyRound :size="14" />
          <span class="db-mono">PK: {{ primaryKeyColumns.join(", ") }}</span>
        </span>
      </div>

      <div class="db-actionbar-right">
        <button
          type="button"
          class="button db-toolbar-btn"
          :aria-description="t('切换到该表的数据分页浏览标签')"
          @click="emit('browse-table')"
        >
          <FileSpreadsheet :size="14" />
          <span>{{ t("浏览表数据") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="!canQuery"
          :aria-description="t('按全部列名生成 SELECT 查询')"
          @click="
            emit(
              'open-select-sql',
              (description?.columns ?? []).map((c) => c.name),
            )
          "
        >
          <FileCode2 :size="14" />
          <span>{{ t("生成 SELECT") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="loading"
          :aria-description="t('重新读取表结构与 DDL')"
          @click="loadStructure"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loading }" />
          <span>{{ t("刷新") }}</span>
        </button>
      </div>
    </div>

    <div class="ns-designer-body">
      <div
        v-if="loading"
        class="ns-loading-overlay"
        role="status"
        aria-busy="true"
        aria-live="polite"
      >
        <Loader2 :size="16" class="db-spin" />
        <span>{{ t("正在加载表结构…") }}</span>
      </div>

      <div v-else-if="loadError" class="ns-error-overlay" role="alert">
        <div class="ns-error-card">
          <AlertTriangle :size="16" class="ns-error-icon" />
          <strong>{{ t("加载表设计器失败") }}</strong>
          <p>{{ loadError }}</p>
          <button type="button" class="button primary" @click="loadStructure">
            <RefreshCw :size="14" />
            <span>{{ t("重试") }}</span>
          </button>
        </div>
      </div>

      <div v-show="!loadError && activeSection === 'columns'" class="db-browse-grid-host">
        <ColumnsGrid>
          <template #name="{ row }">
            <strong class="db-mono">{{ row.name }}</strong>
          </template>
          <template #dataType="{ row }">
            <code class="db-mono">{{ row.dataType }}</code>
          </template>
          <template #pk="{ row }">
            <span v-if="row.isPrimaryKey" class="db-pill" data-tone="info">{{ t("主键") }}</span>
            <span v-else class="db-muted-text">—</span>
          </template>
          <template #nullable="{ row }">
            <span class="db-pill" :data-tone="row.nullable ? 'neutral' : 'warning'">
              {{ row.nullable ? "YES" : "NOT NULL" }}
            </span>
          </template>
          <template #defaultValue="{ row }">
            <code v-if="row.defaultValue !== null" class="db-mono">{{ row.defaultValue }}</code>
            <span v-else class="db-null-badge db-mono">NULL</span>
          </template>
          <template #actions="{ row }">
            <div class="table-row-actions">
              <button
                type="button"
                class="table-row-action"
                @click="copyText(row.name, t(`列名 ${row.name}`, `column ${row.name}`))"
              >
                {{ t("复制列名") }}
              </button>
              <button
                type="button"
                class="table-row-action"
                :disabled="!canQuery"
                @click="emit('query-by-column', row.name)"
              >
                {{ t("按列查询") }}
              </button>
            </div>
          </template>
        </ColumnsGrid>
      </div>

      <div v-show="!loadError && activeSection === 'indexes'" class="db-browse-grid-host">
        <IndexesGrid>
          <template #name="{ row }">
            <strong class="db-mono">{{ row.name }}</strong>
          </template>
          <template #unique="{ row }">
            <span class="db-pill" :data-tone="row.unique ? 'success' : 'neutral'">
              {{ row.unique ? "UNIQUE" : t("普通索引") }}
            </span>
          </template>
          <template #columnsText="{ row }">
            <code class="db-mono">{{ row.columnsText }}</code>
          </template>
        </IndexesGrid>
      </div>

      <div v-if="!loadError && activeSection === 'ddl'" class="db-ddl-box">
        <div class="db-ddl-toolbar">
          <span class="db-muted-text">{{ t("源库逆向或元数据提取的建表/视图定义") }}</span>
          <div class="db-export-group">
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="!description?.ddl"
              @click="description?.ddl && copyText(description.ddl, t('DDL 语句'))"
            >
              <Copy :size="14" />
              <span>{{ t("复制 DDL") }}</span>
            </button>
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="!description?.ddl || !canQuery"
              @click="description?.ddl && emit('open-ddl-in-sql', description.ddl)"
            >
              <FileCode2 :size="14" />
              <span>{{ t("在 SQL 标签打开") }}</span>
            </button>
          </div>
        </div>
        <pre class="db-ddl-pre db-mono">{{
          description?.ddl || t("（当前对象未提供 DDL 文本）")
        }}</pre>
      </div>
    </div>
  </section>
</template>
