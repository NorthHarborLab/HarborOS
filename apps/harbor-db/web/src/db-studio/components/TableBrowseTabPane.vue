<script setup lang="ts">
import { t } from "../locale";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Download, FileCode2, Filter, RefreshCw, RotateCcw } from "lucide-vue-next";
import { computed, nextTick, onMounted, reactive, ref } from "vue";
import type { DbStudioApi } from "../api";
import { buildDynamicResultColumns } from "../definitions/columns";
import { TABLE_FILTER_OPERATORS, TABLE_PAGE_SIZES } from "../definitions/constants";
import type {
  DesktopDbCellValue,
  DesktopDbResultColumn,
  DesktopDbSortOrder,
  GridFlatRow,
  TableBrowseTab,
} from "../definitions/types";
import {
  mapPositionalRowsToFlatRecords,
  resolveOriginalColumnName,
  sanitizeExportFileName,
  serializeRowsToCsv,
  serializeRowsToJson,
  triggerTextFileDownload,
} from "../helpers/exportAndGrid";
import { extractErrorMessage } from "../helpers/writeConfirmation";

const props = defineProps<{
  tab: TableBrowseTab;
  api: DbStudioApi;
  canQuery: boolean;
}>();

const emit = defineEmits<{
  "open-select-sql": [columnNames: string[]];
  notify: [message: string, kind?: "success" | "error"];
}>();

const columnsMeta = ref<DesktopDbResultColumn[]>([]);
const lastPageRows = ref<DesktopDbCellValue[][]>([]);
const totalRows = ref(0);
const lastDurationMs = ref(0);

const filterDraft = reactive({
  column: "",
  operator: "eq",
  value: "",
});

const appliedFilter = reactive({
  column: "",
  operator: "eq",
  value: "",
});

const selectedOperatorMeta = computed(
  () =>
    TABLE_FILTER_OPERATORS.find((op) => op.value === filterDraft.operator) ??
    TABLE_FILTER_OPERATORS[0],
);

let lastColumnSignature = "";

const [BrowseGrid, gridApi] = useVbenVxeGrid<GridFlatRow>({
  persistenceKey: `db-studio-browse-${props.tab.targetKey}-${props.tab.schema ?? "default"}-${props.tab.table}`,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: buildDynamicResultColumns([], true),
    height: "100%",
    rowConfig: { keyField: "__rowKey", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: {
      enabled: true,
      currentPage: 1,
      pageSize: 50,
      pageSizes: [...TABLE_PAGE_SIZES],
    },
    sortConfig: {
      remote: true,
      trigger: "cell",
      orders: ["asc", "desc", null],
    },
    proxyConfig: {
      sort: true,
      response: { list: "result" },
      ajax: {
        query: async ({ page, sort }) => {
          try {
            const currentPage = page?.currentPage ?? 1;
            const pageSize = page?.pageSize ?? 50;
            const rawSortOrder =
              sort?.order === "asc" || sort?.order === "desc"
                ? (sort.order as DesktopDbSortOrder)
                : null;
            const sortColumn = rawSortOrder
              ? resolveOriginalColumnName(sort?.field, columnsMeta.value)
              : null;

            const hasFilter = Boolean(appliedFilter.column.trim());
            const opNeedsVal =
              TABLE_FILTER_OPERATORS.find((op) => op.value === appliedFilter.operator)
                ?.needsValue ?? true;

            const response = await props.api.browseTableRows({
              ...props.tab.target,
              schema: props.tab.schema,
              table: props.tab.table,
              page: currentPage,
              pageSize,
              sortColumn: sortColumn ?? undefined,
              sortOrder: sortColumn && rawSortOrder ? rawSortOrder : undefined,
              filterColumn: hasFilter ? appliedFilter.column : undefined,
              filterOperator: hasFilter ? appliedFilter.operator : undefined,
              filterValue: hasFilter && opNeedsVal ? appliedFilter.value : undefined,
            });

            columnsMeta.value = response.columns;
            lastPageRows.value = response.rows;
            totalRows.value = response.total;
            lastDurationMs.value = response.durationMs;

            const sig = response.columns.map((c) => `${c.name}:${c.dataType ?? ""}`).join("|");
            if (sig !== lastColumnSignature && gridApi.isMounted) {
              lastColumnSignature = sig;
              gridApi.setGridOptions({
                columns: buildDynamicResultColumns(response.columns, true),
              });
            }

            const flat = mapPositionalRowsToFlatRecords(
              response.columns,
              response.rows,
              `p${response.page}`,
            );
            return {
              result: flat,
              page: { total: response.total },
            };
          } catch (error) {
            emit(
              "notify",
              extractErrorMessage(
                error,
                t(
                  `读取表 ${props.tab.table} 数据失败`,
                  `Could not read rows from ${props.tab.table}`,
                ),
              ),
              "error",
            );
            return {
              result: [],
              page: { total: 0 },
            };
          }
        },
      },
    },
  },
});

onMounted(async () => {
  await nextTick();
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
});

async function applyFilter(): Promise<void> {
  appliedFilter.column = filterDraft.column;
  appliedFilter.operator = filterDraft.operator;
  appliedFilter.value = filterDraft.value;
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
}

async function resetFilter(): Promise<void> {
  filterDraft.column = "";
  filterDraft.operator = "eq";
  filterDraft.value = "";
  appliedFilter.column = "";
  appliedFilter.operator = "eq";
  appliedFilter.value = "";
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
}

async function reloadCurrentPage(): Promise<void> {
  if (gridApi.isMounted) {
    await gridApi.query();
  }
}

function exportCurrentPage(format: "csv" | "json"): void {
  if (columnsMeta.value.length === 0) return;
  const stem = `${props.tab.table}_page`;
  if (format === "csv") {
    const csv = serializeRowsToCsv(columnsMeta.value, lastPageRows.value, true);
    triggerTextFileDownload(csv, sanitizeExportFileName(stem, "csv"), "text/csv;charset=utf-8");
    emit(
      "notify",
      t(
        `已导出当前页 ${lastPageRows.value.length} 行 CSV`,
        `Exported ${lastPageRows.value.length} rows to CSV`,
      ),
    );
  } else {
    const json = serializeRowsToJson(columnsMeta.value, lastPageRows.value);
    triggerTextFileDownload(
      json,
      sanitizeExportFileName(stem, "json"),
      "application/json;charset=utf-8",
    );
    emit(
      "notify",
      t(
        `已导出当前页 ${lastPageRows.value.length} 行 JSON`,
        `Exported ${lastPageRows.value.length} rows to JSON`,
      ),
    );
  }
}
</script>

<template>
  <section class="db-browse-pane" data-testid="table-browse-pane">
    <form class="db-pane-actionbar db-filter-bar" @submit.prevent="applyFilter">
      <div class="db-actionbar-left">
        <Filter :size="14" class="db-muted-icon" />
        <select
          v-model="filterDraft.column"
          class="db-compact-select db-mono"
          :aria-label="t('选择过滤列')"
        >
          <option value="">{{ t("（全部列 / 不过滤）") }}</option>
          <option v-for="col in columnsMeta" :key="col.name" :value="col.name">
            {{ col.name }}{{ col.dataType ? ` (${col.dataType})` : "" }}
          </option>
        </select>

        <select
          v-model="filterDraft.operator"
          class="db-compact-select"
          :disabled="!filterDraft.column"
          :aria-label="t('选择过滤运算符')"
        >
          <option v-for="op in TABLE_FILTER_OPERATORS" :key="op.value" :value="op.value">
            {{ op.label }}
          </option>
        </select>

        <input
          v-if="selectedOperatorMeta.needsValue"
          v-model="filterDraft.value"
          type="text"
          class="db-compact-input"
          :disabled="!filterDraft.column"
          :placeholder="t('输入参数化过滤值…')"
          :aria-label="t('过滤参数值')"
        />

        <button type="submit" class="button db-toolbar-btn primary">
          <span>{{ t("筛选") }}</span>
        </button>

        <button
          v-if="appliedFilter.column || filterDraft.column"
          type="button"
          class="button db-toolbar-btn"
          :aria-description="t('清除过滤条件并重置第一页')"
          @click="resetFilter"
        >
          <RotateCcw :size="14" />
          <span>{{ t("重置") }}</span>
        </button>
      </div>

      <div class="db-actionbar-right db-tabular">
        <span class="db-stat-chip"
          >{{ t("总计") }} {{ totalRows }} {{ t("行 ·") }} {{ lastDurationMs }} ms</span
        >

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="columnsMeta.length === 0"
          :aria-description="t('导出当前页为 CSV')"
          @click="exportCurrentPage('csv')"
        >
          <Download :size="14" />
          <span>CSV</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="columnsMeta.length === 0"
          :aria-description="t('导出当前页为 JSON')"
          @click="exportCurrentPage('json')"
        >
          <Download :size="14" />
          <span>JSON</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="!canQuery"
          :aria-description="t('根据当前表列生成 SELECT 查询标签')"
          @click="
            emit(
              'open-select-sql',
              columnsMeta.map((c) => c.name),
            )
          "
        >
          <FileCode2 :size="14" />
          <span>{{ t("生成 SELECT") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :aria-description="t('刷新当前页数据')"
          @click="reloadCurrentPage"
        >
          <RefreshCw :size="14" />
          <span>{{ t("刷新") }}</span>
        </button>
      </div>
    </form>

    <div class="db-browse-grid-host">
      <BrowseGrid>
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
      </BrowseGrid>
    </div>
  </section>
</template>
