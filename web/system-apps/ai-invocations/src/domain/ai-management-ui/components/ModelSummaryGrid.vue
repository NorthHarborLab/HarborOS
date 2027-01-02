<script setup lang="ts">
import type { DesktopAiModelUsageSummary } from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { nextTick, onMounted, ref, watch } from "vue";
import type { connectAi } from "../api";
import { modelCostLines } from "../definitions/costPresentation";
import { modelSummaryColumns } from "../definitions/columns";
import type { ModelSummaryRow } from "../definitions/types";
import { exactPercent, formatGroupedDecimal } from "../definitions/usageAnalytics";

const props = defineProps<{
  dictionaries: ReturnType<typeof connectAi>["enumDictionaries"];
  rows?: DesktopAiModelUsageSummary[];
  readableFields: ReadonlySet<string>;
}>();
const emit = defineEmits<{ select: [model: string] }>();
const gridReady = ref(false);

const [Grid, gridApi] = useVbenVxeGrid<ModelSummaryRow>({
  dataResources: ["ai.usage"],
  gridOptions: {
    cellConfig: { height: 64, padding: false, verticalAlign: "center" },
    columns: modelSummaryColumns(props.readableFields),
    headerCellConfig: { height: 38, padding: false },
    maxHeight: 440,
    pagerConfig: { enabled: false },
    proxyConfig: {
      ajax: {
        query: async () => ({
          page: { total: props.rows?.length ?? 0 },
          result: (props.rows ?? []).map((row) => ({
            ...row,
            rowKey: `${row.source}:${row.model}`,
          })),
        }),
      },
      response: { list: "result" },
    },
    rowConfig: { isHover: true, keyField: "rowKey" },
    virtualXConfig: { enabled: false },
    virtualYConfig: { enabled: false },
  },
  persistenceKey: "ai-invocations-model-summary",
  tableFeatures: { export: false, refresh: false, settings: true, views: false },
  tableTitle: "按模型汇总",
});

onMounted(mountGrid);

watch(
  () => [props.rows, props.readableFields],
  () => {
    gridApi.setGridOptions({
      columns: modelSummaryColumns(props.readableFields),
    });
    if (gridReady.value) void gridApi.reload();
  },
  { deep: true, flush: "post" },
);

async function mountGrid(): Promise<void> {
  await nextTick();
  gridReady.value = true;
  await gridApi.reload();
}

function modelLabel(row: DesktopAiModelUsageSummary): string {
  return row.model || "未选择模型";
}

function formattedUsageHeadline(row: DesktopAiModelUsageSummary): string {
  const measures = [
    ["images", "张图片"],
    ["characters", "个计费字符"],
    ["videoSeconds", "秒"],
    ["totalTokens", "Tokens"],
  ] as const;
  for (const [field, unit] of measures) {
    if (!props.readableFields.has(field)) continue;
    const value = row[field];
    if (typeof value === "string") return `${formatGroupedDecimal(value)} ${unit}`;
  }
  return "用量未知";
}

function rowSuccessRate(row: DesktopAiModelUsageSummary): string | undefined {
  if (!props.readableFields.has("succeededCount") || !props.readableFields.has("requestCount"))
    return undefined;
  return exactPercent(row.succeededCount, row.requestCount);
}

function rowCacheRate(row: DesktopAiModelUsageSummary): string | undefined {
  if (
    !props.readableFields.has("cacheHitInputTokens") ||
    typeof row.cacheHitInputTokens !== "string"
  )
    return undefined;
  const hit = row.cacheHitInputTokens;
  const miss =
    props.readableFields.has("cacheMissInputTokens") && typeof row.cacheMissInputTokens === "string"
      ? row.cacheMissInputTokens
      : "0";
  const rate = exactPercent(hit, `${BigInt(hit) + BigInt(miss)}`);
  return rate ? `缓存命中 ${rate}` : undefined;
}
</script>

<template>
  <section
    class="chart-card model-summary-section"
    aria-labelledby="model-summary-title"
    data-testid="model-summary-grid"
  >
    <template v-if="rows === undefined || rows.length === 0">
      <header class="section-heading">
        <div>
          <h2 id="model-summary-title">按模型汇总</h2>
          <p>汇总各模型请求次数、执行成功率、Token 明细与已知计费成本</p>
        </div>
      </header>
      <div class="section-state">
        {{ rows === undefined ? "无查看模型汇总的权限" : "当前筛选范围暂无模型用量" }}
      </div>
    </template>
    <Grid v-show="rows !== undefined && rows.length > 0">
      <template #table-title>
        <div class="model-summary-heading">
          <div class="model-summary-title-row">
            <h2 id="model-summary-title">按模型汇总</h2>
            <span v-if="rows?.length" class="chart-summary-pill">共 {{ rows.length }} 个模型</span>
          </div>
          <p>汇总各模型请求次数、执行成功率、Token 明细与已知计费成本</p>
        </div>
      </template>
      <template #identity="{ row }">
        <div class="cell-stack">
          <strong class="cell-primary-title" :title="modelLabel(row)">{{ modelLabel(row) }}</strong>
          <span v-if="row.source === 'speech'" class="cell-secondary">配音</span>
          <EnumTag
            v-else
            :dictionaries="dictionaries"
            dictionary="enum.ai-source"
            :value="row.source"
          />
        </div>
      </template>
      <template #requests="{ row }">
        <div class="cell-inline-metric">
          <strong class="numeric-value">{{ formatGroupedDecimal(row.requestCount) }}</strong>
          <span class="cell-secondary">次</span>
        </div>
      </template>
      <template #result="{ row }">
        <div class="cell-stack compact-stack">
          <div class="inline-values">
            <span class="success-text">{{ formatGroupedDecimal(row.succeededCount) }}</span>
            <span class="cell-secondary" aria-hidden="true">/</span>
            <span class="danger-text">{{ formatGroupedDecimal(row.failedCount) }}</span>
          </div>
          <span v-if="rowSuccessRate(row)" class="cell-secondary">
            成功率 {{ rowSuccessRate(row) }}
          </span>
        </div>
      </template>
      <template #usage="{ row }">
        <div class="cell-stack compact-stack">
          <strong class="numeric-value">{{ formattedUsageHeadline(row) }}</strong>
          <span
            v-if="
              (row.source === 'ai' || row.source === 'embedding') && row.inputTokens !== undefined
            "
            class="cell-secondary"
          >
            输入 {{ formatGroupedDecimal(row.inputTokens) }} · 输出
            {{ formatGroupedDecimal(row.outputTokens) }}
          </span>
          <span v-if="rowCacheRate(row)" class="cell-secondary">{{ rowCacheRate(row) }}</span>
        </div>
      </template>
      <template #costs="{ row }">
        <div v-if="modelCostLines(row).length" class="cell-stack compact-stack">
          <span v-for="line in modelCostLines(row)" :key="line" class="numeric-value">{{
            line
          }}</span>
        </div>
        <span v-else class="cell-secondary">暂无已知成本</span>
      </template>
      <template #unknown="{ row }">
        <span
          class="numeric-value"
          :class="{
            'cell-secondary': !row.costUnknownCount || row.costUnknownCount === '0',
            'warning-text': Boolean(row.costUnknownCount && row.costUnknownCount !== '0'),
          }"
        >
          {{
            row.costUnknownCount !== undefined && row.costUnknownCount !== null
              ? `${formatGroupedDecimal(row.costUnknownCount)} 笔`
              : "—"
          }}
        </span>
      </template>
      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            v-if="row.model"
            class="table-row-action link-button"
            type="button"
            @click="emit('select', row.model)"
          >
            查看调用记录
          </button>
          <span v-else class="cell-secondary">无法筛选</span>
        </div>
      </template>
    </Grid>
  </section>
</template>
