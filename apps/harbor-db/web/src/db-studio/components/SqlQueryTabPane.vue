<script setup lang="ts">
import { t } from "../locale";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { AlertTriangle, Download, Play } from "lucide-vue-next";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import { buildDynamicResultColumns } from "../definitions/columns";
import { ENGINE_META, SQL_MAX_ROWS_OPTIONS, SQL_TIMEOUT_OPTIONS } from "../definitions/constants";
import type { DesktopDbResultSet, GridFlatRow, SqlQueryTab } from "../definitions/types";
import {
  mapPositionalRowsToFlatRecords,
  sanitizeExportFileName,
  serializeRowsToCsv,
  serializeRowsToJson,
  triggerTextFileDownload,
} from "../helpers/exportAndGrid";
import SqlMonacoEditor from "./SqlMonacoEditor.vue";

const props = defineProps<{
  tab: SqlQueryTab;
  canQuery: boolean;
  canWrite: boolean;
}>();

const emit = defineEmits<{
  "update:sql": [sql: string];
  "update:max-rows": [maxRows: number];
  "update:timeout-seconds": [timeoutSeconds: number];
  "update:active-result-set": [index: number];
  "execute-sql": [selectedText: string];
  notify: [message: string, kind?: "success" | "error"];
}>();

const editorRef = ref<{ getSelectedText: () => string; focus: () => void }>();
const hasSelection = ref(false);

const monacoLanguage = computed(() => ENGINE_META[props.tab.engine].monacoLanguage);

const activeResultSet = computed<DesktopDbResultSet | null>(() => {
  const sets = props.tab.result?.resultSets ?? [];
  if (sets.length === 0) return null;
  return sets[props.tab.activeResultSetIndex] ?? sets[0] ?? null;
});

const hasTabularColumns = computed(() => (activeResultSet.value?.columns.length ?? 0) > 0);

const [ResultGrid, gridApi] = useVbenVxeGrid<GridFlatRow>({
  persistenceKey: `db-studio-sql-result-${props.tab.id}`,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: buildDynamicResultColumns([], false),
    height: "100%",
    rowConfig: { keyField: "__rowKey", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          const rs = activeResultSet.value;
          if (!rs || rs.columns.length === 0) {
            return { result: [], page: { total: 0 } };
          }
          const rows = mapPositionalRowsToFlatRecords(
            rs.columns,
            rs.rows,
            `rs${props.tab.activeResultSetIndex}`,
          );
          return {
            result: rows,
            page: { total: rows.length },
          };
        },
      },
    },
  },
});

async function syncResultGrid(): Promise<void> {
  const rs = activeResultSet.value;
  if (!gridApi.isMounted) return;
  gridApi.setGridOptions({
    columns: buildDynamicResultColumns(rs?.columns ?? [], false),
  });
  await nextTick();
  if (gridApi.isMounted && rs && rs.columns.length > 0) {
    await gridApi.reload();
  }
}

watch(
  () => [props.tab.result, props.tab.activeResultSetIndex, hasTabularColumns.value] as const,
  async () => {
    await nextTick();
    await syncResultGrid();
  },
  { flush: "post" },
);

onMounted(async () => {
  await nextTick();
  await syncResultGrid();
});

function handleRunClick(): void {
  const selected = editorRef.value?.getSelectedText() ?? "";
  emit("execute-sql", selected);
}

function handleExport(format: "csv" | "json"): void {
  const rs = activeResultSet.value;
  if (!rs || rs.columns.length === 0) return;
  const stem = `${props.tab.targetLabel}_${rs.title ?? "result"}`;
  if (format === "csv") {
    const csv = serializeRowsToCsv(rs.columns, rs.rows, true);
    triggerTextFileDownload(csv, sanitizeExportFileName(stem, "csv"), "text/csv;charset=utf-8");
    emit(
      "notify",
      t(`已导出 ${rs.rows.length} 行 CSV 数据`, `Exported ${rs.rows.length} rows to CSV`),
    );
  } else {
    const json = serializeRowsToJson(rs.columns, rs.rows);
    triggerTextFileDownload(
      json,
      sanitizeExportFileName(stem, "json"),
      "application/json;charset=utf-8",
    );
    emit(
      "notify",
      t(`已导出 ${rs.rows.length} 行 JSON 数据`, `Exported ${rs.rows.length} rows to JSON`),
    );
  }
}

function classificationTone(cls: string): "info" | "warning" | "danger" {
  if (cls === "ddl") return "danger";
  if (cls === "write") return "warning";
  return "info";
}
</script>

<template>
  <section class="db-sql-pane" data-testid="sql-query-pane">
    <div class="db-pane-actionbar">
      <div class="db-actionbar-left">
        <button
          type="button"
          class="button db-toolbar-btn primary"
          :disabled="tab.executing || (!canQuery && !canWrite)"
          :aria-description="t('执行选中 SQL 或全文 (Ctrl+Enter)')"
          data-testid="btn-execute-sql"
          @click="handleRunClick"
        >
          <Play :size="14" />
          <span>
            {{
              tab.executing
                ? t("执行中…")
                : hasSelection
                  ? t("执行选中 SQL (Ctrl+Enter)")
                  : t("执行 SQL (Ctrl+Enter)")
            }}
          </span>
        </button>

        <label class="db-inline-control">
          <span>{{ t("上限") }}</span>
          <select
            class="db-compact-select db-tabular"
            :value="tab.maxRows"
            :disabled="tab.executing"
            :aria-label="t('单结果集最大返回行数')"
            @change="emit('update:max-rows', Number(($event.target as HTMLSelectElement).value))"
          >
            <option v-for="n in SQL_MAX_ROWS_OPTIONS" :key="n" :value="n">
              {{ n }} {{ t("行") }}
            </option>
          </select>
        </label>

        <label class="db-inline-control">
          <span>{{ t("超时") }}</span>
          <select
            class="db-compact-select db-tabular"
            :value="tab.timeoutSeconds"
            :disabled="tab.executing"
            :aria-label="t('语句执行超时秒数')"
            @change="
              emit('update:timeout-seconds', Number(($event.target as HTMLSelectElement).value))
            "
          >
            <option v-for="sec in SQL_TIMEOUT_OPTIONS" :key="sec" :value="sec">
              {{ sec }} {{ t("秒") }}
            </option>
          </select>
        </label>
      </div>

      <div v-if="tab.result" class="db-actionbar-right db-tabular">
        <span class="db-pill" :data-tone="classificationTone(tab.result.classification)">
          {{ tab.result.classification.toUpperCase() }}
        </span>
        <span class="db-stat-chip">{{ t("耗时") }} {{ tab.result.durationMs }} ms</span>
        <span class="db-stat-chip"
          >{{ t("累计影响") }} {{ tab.result.totalAffectedRows }} {{ t("行") }}</span
        >
      </div>
    </div>

    <div class="db-sql-editor-box">
      <SqlMonacoEditor
        ref="editorRef"
        :model-value="tab.sql"
        :language="monacoLanguage"
        @update:model-value="emit('update:sql', $event)"
        @execute-shortcut="emit('execute-sql', $event)"
        @selection-state="hasSelection = $event"
      />
    </div>

    <div class="db-sql-results-box">
      <div v-if="tab.lastError" class="db-error-banner" role="alert">
        <strong>{{ t("执行失败") }}</strong>
        <span class="db-mono">{{ tab.lastError }}</span>
      </div>

      <template v-else-if="tab.result">
        <div class="db-resultset-bar">
          <div class="db-resultset-tabs" role="tablist" :aria-label="t('SQL 多结果集切换')">
            <button
              v-for="(rs, idx) in tab.result.resultSets"
              :key="idx"
              type="button"
              role="tab"
              class="db-resultset-tab db-tabular"
              :class="{ 'is-active': tab.activeResultSetIndex === idx }"
              :aria-selected="tab.activeResultSetIndex === idx"
              @click="emit('update:active-result-set', idx)"
            >
              <span>{{ rs.title || t(`结果集 #${idx + 1}`, `Result #${idx + 1}`) }}</span>
              <span class="db-count-pill">
                {{
                  rs.columns.length > 0
                    ? t(`${rs.rowCount} 行`, `${rs.rowCount} rows`)
                    : t(`影响 ${rs.affectedRows ?? 0}`, `Affected ${rs.affectedRows ?? 0}`)
                }}
              </span>
            </button>
          </div>

          <div v-if="activeResultSet && hasTabularColumns" class="db-export-group">
            <button
              type="button"
              class="button db-toolbar-btn"
              :aria-description="t('将当前结果集导出为 UTF-8 CSV 文件')"
              data-testid="btn-export-csv"
              @click="handleExport('csv')"
            >
              <Download :size="14" />
              <span>{{ t("导出 CSV") }}</span>
            </button>
            <button
              type="button"
              class="button db-toolbar-btn"
              :aria-description="t('将当前结果集导出为结构化 JSON 文件')"
              data-testid="btn-export-json"
              @click="handleExport('json')"
            >
              <Download :size="14" />
              <span>{{ t("导出 JSON") }}</span>
            </button>
          </div>
        </div>

        <div
          v-if="activeResultSet?.truncated"
          class="db-truncation-banner db-tabular"
          role="status"
          data-testid="truncation-banner"
        >
          <AlertTriangle :size="14" />
          <span>
            {{
              activeResultSet.message ||
              t(
                `当前结果集已达到 ${tab.maxRows} 行上限并截断，请补充 WHERE 条件或调高行数上限。`,
                `Results truncated at ${tab.maxRows} rows. Add a WHERE clause or increase the limit.`,
              )
            }}
          </span>
        </div>

        <div v-show="hasTabularColumns" class="db-result-grid-host">
          <ResultGrid>
            <template #cell="{ row, column }">
              <span v-if="row[column.field] === null" class="db-null-badge db-mono">NULL</span>
              <span
                v-else-if="
                  typeof row[column.field] === 'number' || typeof row[column.field] === 'boolean'
                "
                class="db-mono db-tabular"
              >
                {{ String(row[column.field]) }}
              </span>
              <span v-else class="db-cell-text">{{ row[column.field] }}</span>
            </template>
          </ResultGrid>
        </div>

        <div v-if="activeResultSet && !hasTabularColumns" class="db-nonquery-summary db-tabular">
          <strong>{{ activeResultSet.message || t("语句执行完成") }}</strong>
          <span v-if="activeResultSet.affectedRows !== null">
            {{ t("影响行数") }} {{ activeResultSet.affectedRows }}
          </span>
        </div>
      </template>

      <div v-else class="db-pane-placeholder">
        {{ t("在上方编辑器输入 SQL 语句，按") }} <kbd class="db-kbd">Ctrl+Enter</kbd>
        {{ t("执行全文或选中片段。") }}
      </div>
    </div>
  </section>
</template>
