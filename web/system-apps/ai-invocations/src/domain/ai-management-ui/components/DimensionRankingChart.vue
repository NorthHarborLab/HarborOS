<script setup lang="ts">
import type { DesktopAiUsageSummary } from "@mistyberry/desktop-sdk";
import type { BarSeriesOption } from "echarts/charts";
import { computed, ref, watch } from "vue";
import { usageFieldReadable } from "../definitions/costPresentation";
import {
  dimensionRankingData,
  formatGroupedDecimal,
  rankingAvailableMetrics,
  type RankingDimension,
  type RankingMetric,
} from "../definitions/usageAnalytics";
import EChartCanvas, { type AnalyticsChartOption, type ChartThemeTokens } from "./EChartCanvas.vue";

const props = defineProps<{
  usage?: DesktopAiUsageSummary;
}>();

const emit = defineEmits<{
  selectModel: [model: string];
}>();

const dimension = ref<RankingDimension>("model");
const metric = ref<RankingMetric>("requests");
const selectedCurrency = ref("");

const availableDimensions = computed<Array<{ key: RankingDimension; label: string }>>(() => {
  if (!props.usage) return [];
  const items: Array<{ key: RankingDimension; label: string }> = [];
  if (usageFieldReadable(props.usage, "modelSummaries"))
    items.push({ key: "model", label: "按模型" });
  if (usageFieldReadable(props.usage, "providerSummaries"))
    items.push({ key: "provider", label: "按供应商" });
  return items;
});

const availableMetrics = computed(() => rankingAvailableMetrics(props.usage));

watch(
  availableDimensions,
  (dims) => {
    if (dims.length > 0 && !dims.some((item) => item.key === dimension.value))
      dimension.value = dims[0]!.key;
  },
  { immediate: true },
);

watch(
  availableMetrics,
  (metrics) => {
    if (metrics.length > 0 && !metrics.includes(metric.value)) metric.value = metrics[0]!;
  },
  { immediate: true },
);

const ranking = computed(() =>
  dimensionRankingData(
    props.usage,
    dimension.value,
    metric.value,
    selectedCurrency.value || undefined,
  ),
);

watch(
  () => ranking.value.currencies,
  (currencies) => {
    if (!currencies.includes(selectedCurrency.value)) selectedCurrency.value = currencies[0] ?? "";
  },
  { immediate: true },
);

const metricLabels: Record<RankingMetric, string> = {
  cost: "已知成本",
  requests: "请求数",
  tokens: "Token",
};

function onBarSelect(dataIndex: number): void {
  const ordered = [...ranking.value.entries].reverse();
  const target = ordered[dataIndex];
  if (!target?.filterKey) return;
  if (dimension.value === "model") emit("selectModel", target.filterKey);
}

function buildOption(tokens: ChartThemeTokens): AnalyticsChartOption | undefined {
  const data = ranking.value;
  if (!data.readable || data.entries.length === 0) return undefined;
  const ordered = [...data.entries].reverse();
  const categories = ordered.map((item) =>
    item.subtitle ? `${item.label} (${item.subtitle})` : item.label,
  );
  const barWidth = ordered.length <= 4 ? 18 : 14;
  const series: BarSeriesOption[] = [];

  if (data.metric === "requests" && ordered.some((item) => item.secondary !== undefined)) {
    series.push(
      {
        barWidth,
        data: ordered.map((item) => item.secondary?.value ?? 0),
        itemStyle: { color: tokens.success },
        name: "成功",
        stack: "rank",
        type: "bar",
      },
      {
        barWidth,
        data: ordered.map((item) => item.tertiary?.value ?? 0),
        itemStyle: { color: tokens.danger },
        name: "失败",
        stack: "rank",
        type: "bar",
      },
    );
    if (ordered.some((item) => item.quaternary && item.quaternary.raw !== "0")) {
      series.push({
        barWidth,
        data: ordered.map((item) => item.quaternary?.value ?? 0),
        itemStyle: { borderRadius: [0, 3, 3, 0], color: tokens.warning },
        name: "结果未知",
        stack: "rank",
        type: "bar",
      });
    }
  } else if (data.metric === "tokens" && ordered.some((item) => item.secondary !== undefined)) {
    series.push(
      {
        barWidth,
        data: ordered.map((item) => item.secondary?.value ?? 0),
        itemStyle: { color: tokens.cyan },
        name: "输入 Token",
        stack: "rank",
        type: "bar",
      },
      {
        barWidth,
        data: ordered.map((item) => item.tertiary?.value ?? 0),
        itemStyle: { borderRadius: [0, 3, 3, 0], color: tokens.purple },
        name: "输出 Token",
        stack: "rank",
        type: "bar",
      },
    );
  } else if (data.metric === "cost") {
    series.push(
      {
        barWidth,
        data: ordered.map((item) => item.secondary?.value ?? 0),
        itemStyle: { color: tokens.accent },
        name: "AI 计费",
        stack: "rank",
        type: "bar",
      },
      {
        barWidth,
        data: ordered.map((item) => item.tertiary?.value ?? 0),
        itemStyle: { color: tokens.warning },
        name: "视频预估",
        stack: "rank",
        type: "bar",
      },
      {
        barWidth,
        data: ordered.map((item) => item.quaternary?.value ?? 0),
        itemStyle: { borderRadius: [0, 3, 3, 0], color: tokens.success },
        name: "视频确认",
        stack: "rank",
        type: "bar",
      },
    );
  } else {
    series.push({
      barWidth,
      data: ordered.map((item) => item.primary.value),
      itemStyle: { borderRadius: [0, 3, 3, 0], color: tokens.accent },
      name: metricLabels[data.metric],
      type: "bar",
    });
  }

  return {
    grid: { bottom: 20, containLabel: true, left: 8, right: 18, top: 34 },
    legend: {
      itemHeight: 10,
      itemWidth: 12,
      right: 6,
      show: series.length > 1,
      textStyle: { color: tokens.textMuted, fontSize: 12 },
      top: 0,
    },
    series,
    tooltip: {
      triggerOn: "mousemove|click|mousewheel",
      backgroundColor: tokens.surfaceElevated,
      borderColor: tokens.border,
      textStyle: { color: tokens.text, fontSize: 12 },
      trigger: "axis",
      axisPointer: { type: "shadow" },
      formatter(params) {
        const items = Array.isArray(params) ? params : [params];
        const index = items[0]?.dataIndex ?? 0;
        const row = ordered[index];
        if (!row) return "";
        const title = row.subtitle ? `${row.label}（${row.subtitle}）` : row.label;
        const lines = [
          `<strong>${title}</strong>`,
          `合计：${formatGroupedDecimal(row.primary.raw)} ${data.unit}`,
        ];
        if (data.metric === "requests" && row.secondary && row.tertiary) {
          lines.push(
            `成功：${formatGroupedDecimal(row.secondary.raw)} 笔 · 失败：${formatGroupedDecimal(row.tertiary.raw)} 笔`,
          );
        } else if (data.metric === "tokens" && row.secondary && row.tertiary) {
          lines.push(
            `输入：${formatGroupedDecimal(row.secondary.raw)} · 输出：${formatGroupedDecimal(row.tertiary.raw)}`,
          );
        } else if (data.metric === "cost" && row.secondary && row.tertiary && row.quaternary) {
          if (row.secondary.raw !== "0") lines.push(`AI 计费：${row.secondary.raw} ${data.unit}`);
          if (row.tertiary.raw !== "0") lines.push(`视频预估：${row.tertiary.raw} ${data.unit}`);
          if (row.quaternary.raw !== "0")
            lines.push(`视频确认：${row.quaternary.raw} ${data.unit}`);
        }
        if (row.filterKey && dimension.value !== "provider") lines.push("点击柱条查看对应调用记录");
        return lines.join("<br/>");
      },
    },
    xAxis: {
      axisLabel: { color: tokens.textMuted },
      minInterval: data.metric === "cost" ? 0 : 1,
      splitLine: { lineStyle: { color: tokens.border, type: "dashed" } },
      type: "value",
    },
    yAxis: {
      axisLabel: {
        color: tokens.text,
        overflow: "truncate",
        width: 184,
      },
      axisLine: { lineStyle: { color: tokens.border } },
      axisTick: { show: false },
      data: categories,
      type: "category",
    },
  };
}
</script>

<template>
  <section
    class="chart-card"
    aria-labelledby="dimension-ranking-title"
    data-testid="dimension-ranking-chart"
  >
    <header class="section-heading section-heading--stacked">
      <div class="section-heading-copy">
        <h2 id="dimension-ranking-title">多维 Top 排行对比</h2>
        <p>
          按模型与供应商对比核心消耗排行<span v-if="dimension === 'model'"
            >，点击柱条可筛选调用记录</span
          >
        </p>
      </div>
      <div class="chart-toolbar-row">
        <div v-if="availableDimensions.length > 1" class="segmented-tabs" aria-label="排行统计维度">
          <button
            v-for="item in availableDimensions"
            :key="item.key"
            type="button"
            :class="{ active: dimension === item.key }"
            @click="dimension = item.key"
          >
            {{ item.label }}
          </button>
        </div>
        <div class="chart-toolbar-group">
          <div v-if="availableMetrics.length > 1" class="segmented-tabs" aria-label="排行统计指标">
            <button
              v-for="item in availableMetrics"
              :key="item"
              type="button"
              :class="{ active: metric === item }"
              @click="metric = item"
            >
              {{ metricLabels[item] }}
            </button>
          </div>
          <div
            v-if="metric === 'cost' && ranking.currencies.length > 1"
            class="currency-tabs"
            aria-label="排行币种"
          >
            <button
              v-for="currency in ranking.currencies"
              :key="currency"
              type="button"
              :class="{ active: selectedCurrency === currency }"
              @click="selectedCurrency = currency"
            >
              {{ currency }}
            </button>
          </div>
        </div>
      </div>
    </header>

    <div
      v-if="availableDimensions.length === 0 || availableMetrics.length === 0"
      class="section-state"
    >
      无查看多维排行统计的权限
    </div>
    <div v-else-if="!ranking.readable || ranking.entries.length === 0" class="section-state">
      {{ ranking.emptyMessage }}
    </div>
    <EChartCanvas
      v-else
      :aria-label="`${dimension} ${metricLabels[metric]}排行图`"
      :build-option="buildOption"
      :height="Math.max(214, 58 + ranking.entries.length * 26)"
      :render-key="[dimension, metric, selectedCurrency, ranking.entries]"
      @select-index="onBarSelect"
    />
  </section>
</template>
