<script setup lang="ts">
import { BarChart3, RefreshCw, Search, X } from "lucide-vue-next";
import { computed, onMounted, ref, watch } from "vue";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { resolveSemanticTypeBadge } from "./cellCodecAndMagic";
import type { DataWorkbenchApi } from "./dataApi";
import { dt } from "./dataLocale";
import type {
  ColumnAnalysisProfile,
  DesktopDbCellValue,
  DesktopDbTarget,
  SerializedFilterGroupPayload,
  TableAnalysisResult,
} from "./dataTypes";

const props = defineProps<{
  open: boolean;
  dataApi: DataWorkbenchApi;
  target: DesktopDbTarget;
  database?: string | null;
  schema?: string | null;
  table: string;
  transactionId?: string | null;
  filterTree?: SerializedFilterGroupPayload | null;
}>();

const emit = defineEmits<{
  close: [];
  "filter-by-value": [payload: { column: string; value: DesktopDbCellValue }];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const loading = ref(false);
const analysis = ref<TableAnalysisResult | null>(null);
const searchKeyword = ref("");

async function runAnalysis(): Promise<void> {
  if (loading.value || !props.open) return;
  loading.value = true;
  try {
    analysis.value = await props.dataApi.analyzeTable({
      ...props.target,
      database: props.database ?? null,
      schema: props.schema ?? null,
      table: props.table,
      transactionId: props.transactionId ?? null,
      filterTree: props.filterTree ?? null,
    });
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("数据分析请求失败")), "error");
  } finally {
    loading.value = false;
  }
}

watch(
  () => [props.open, props.table, props.schema, props.database] as const,
  ([isOpen]) => {
    if (isOpen) {
      void runAnalysis();
    }
  },
);

onMounted(() => {
  if (props.open) {
    void runAnalysis();
  }
});

const filteredColumns = computed<ColumnAnalysisProfile[]>(() => {
  const cols = analysis.value?.columns ?? [];
  const kw = searchKeyword.value.trim().toLowerCase();
  if (!kw) return cols;
  return cols.filter(
    (c) => c.column.toLowerCase().includes(kw) || c.dataType.toLowerCase().includes(kw),
  );
});

function formatPercent(ratio: number): string {
  const clamped = Math.max(0, Math.min(1, Number.isFinite(ratio) ? ratio : 0));
  return `${(clamped * 100).toFixed(1)}%`;
}

function formatNumberMetric(val: number | string | null | undefined): string {
  if (val === null || val === undefined) return "—";
  if (typeof val === "number") {
    return Number.isInteger(val) ? String(val) : val.toFixed(3);
  }
  return String(val);
}

function uniquenessRatio(col: ColumnAnalysisProfile): number {
  if (col.nonNullCount <= 0) return 0;
  return Math.min(1, col.distinctCount / col.nonNullCount);
}
</script>

<template>
  <aside
    v-if="props.open"
    class="dw-drawer"
    :aria-label="dt('表数据分析画像')"
    data-testid="data-analysis-drawer"
  >
    <div class="dw-drawer-header">
      <div class="dw-toolbar-group">
        <BarChart3 :size="16" />
        <h3 class="dw-drawer-title">{{ dt("表数据分析画像") }} · {{ props.table }}</h3>
      </div>

      <div class="dw-toolbar-group">
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="loading"
          @click="runAnalysis"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loading }" />
          <span>{{ dt("刷新画像") }}</span>
        </button>

        <button
          type="button"
          class="db-icon-btn"
          :aria-label="dt('关闭数据分析面板')"
          :title="dt('关闭数据分析面板')"
          @click="emit('close')"
        >
          <X :size="14" />
        </button>
      </div>
    </div>

    <div class="dw-drawer-scroll">
      <div class="db-composite-search">
        <Search :size="14" class="db-search-icon" />
        <input
          v-model="searchKeyword"
          type="text"
          class="db-composite-input"
          :placeholder="dt('搜索列名或类型…')"
          :aria-label="dt('搜索列名或类型…')"
        />
      </div>

      <div v-if="analysis" class="dw-analysis-summary dw-tabular">
        <div class="dw-metric-box">
          <span>{{ dt("总行数") }}</span>
          <strong>{{ analysis.totalRows }}</strong>
        </div>
        <div class="dw-metric-box">
          <span>{{ dt("分析列数") }}</span>
          <strong>{{ analysis.columns.length }}</strong>
        </div>
        <div class="dw-metric-box">
          <span>{{ dt("分析耗时") }}</span>
          <strong>{{ analysis.durationMs }} ms</strong>
        </div>
      </div>

      <div v-if="loading && !analysis" class="db-pane-placeholder">
        {{ dt("正在分析列空值率、基数与频次分布…") }}
      </div>

      <template v-else-if="filteredColumns.length > 0">
        <article
          v-for="col in filteredColumns"
          :key="col.column"
          class="dw-profile-card dw-tabular"
          data-testid="column-profile-card"
        >
          <div class="dw-form-card-head">
            <div class="dw-form-col-title dw-mono">
              <span class="dw-type-symbol">
                {{ resolveSemanticTypeBadge(col.dataType).symbol }}
              </span>
              <span>{{ col.column }}</span>
            </div>
            <span class="db-muted-text dw-mono">{{ col.dataType }}</span>
          </div>

          <!-- Null Rate Progress Bar -->
          <div>
            <div class="dw-stat-pair">
              <span>{{ dt("空值率") }} ({{ col.nullCount }} / {{ col.totalRows }})</span>
              <strong>{{ formatPercent(col.nullRate) }}</strong>
            </div>
            <div class="dw-rate-track">
              <div
                class="dw-rate-fill"
                :class="{ 'is-null-warn': col.nullRate > 0.25 }"
                :style="{ width: formatPercent(col.nullRate) }"
              />
            </div>
          </div>

          <!-- Cardinality & Numeric Stats -->
          <div class="dw-stats-grid">
            <div class="dw-stat-pair">
              <span>{{ dt("非空数") }}</span>
              <strong>{{ col.nonNullCount }}</strong>
            </div>
            <div class="dw-stat-pair">
              <span>{{ dt("空值数") }}</span>
              <strong>{{ col.nullCount }}</strong>
            </div>
            <div class="dw-stat-pair">
              <span>{{ dt("唯一基数") }}</span>
              <strong>{{ col.distinctCount }}</strong>
            </div>
            <div class="dw-stat-pair">
              <span>{{ dt("唯一占比") }}</span>
              <strong>{{ formatPercent(uniquenessRatio(col)) }}</strong>
            </div>

            <template
              v-if="
                col.isNumeric ||
                col.minValue !== null ||
                col.maxValue !== null ||
                col.avgValue !== null
              "
            >
              <div class="dw-stat-pair">
                <span>{{ dt("最小值") }}</span>
                <strong class="dw-mono">{{ formatNumberMetric(col.minValue) }}</strong>
              </div>
              <div class="dw-stat-pair">
                <span>{{ dt("最大值") }}</span>
                <strong class="dw-mono">{{ formatNumberMetric(col.maxValue) }}</strong>
              </div>
              <div v-if="col.avgValue !== null" class="dw-stat-pair">
                <span>{{ dt("平均值") }}</span>
                <strong class="dw-mono">{{ formatNumberMetric(col.avgValue) }}</strong>
              </div>
              <div v-if="col.sumValue !== null" class="dw-stat-pair">
                <span>{{ dt("总和") }}</span>
                <strong class="dw-mono">{{ formatNumberMetric(col.sumValue) }}</strong>
              </div>
            </template>
          </div>

          <!-- Top 10 Frequency Distribution Bars -->
          <div v-if="col.topValues.length > 0" class="dw-top-values">
            <span class="dw-section-caption">{{ dt("Top 10 高频值分布") }}</span>
            <button
              v-for="(tv, tvIdx) in col.topValues"
              :key="`${col.column}_top_${tvIdx}`"
              type="button"
              class="dw-freq-row"
              :title="dt('点击按此高频值筛选表数据')"
              @click="emit('filter-by-value', { column: col.column, value: tv.value })"
            >
              <span class="dw-freq-bar" :style="{ width: formatPercent(tv.ratio) }" />
              <span class="dw-freq-label dw-mono">{{ tv.displayText }}</span>
              <span class="dw-freq-count">{{ tv.count }} ({{ formatPercent(tv.ratio) }})</span>
            </button>
          </div>

          <div v-else class="db-muted-text">
            {{ dt("全部为NULL或空表") }}
          </div>
        </article>
      </template>

      <div v-else class="db-pane-placeholder">
        {{ dt("暂无列画像数据") }}
      </div>
    </div>
  </aside>
</template>
