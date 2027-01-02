<script setup lang="ts">
import { EmptyState, type DesktopAiUsageSummary } from "@mistyberry/desktop-sdk";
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
import { t } from "../i18n";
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
    items.push({ key: "model", label: t("charts.rankByModel") });
  if (usageFieldReadable(props.usage, "providerSummaries"))
    items.push({ key: "provider", label: t("charts.rankByProvider") });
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

const metricLabels = computed<Record<RankingMetric, string>>(() => ({
  cost: t("columns.knownCost"),
  requests: t("cost.metricRequests"),
  tokens: t("columns.tokens"),
}));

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
        name: t("charts.seriesSucceeded"),
        stack: "rank",
        type: "bar",
      },
      {
        barWidth,
        data: ordered.map((item) => item.tertiary?.value ?? 0),
        itemStyle: { color: tokens.danger },
        name: t("charts.seriesFailed"),
        stack: "rank",
        type: "bar",
      },
    );
    if (ordered.some((item) => item.quaternary && item.quaternary.raw !== "0")) {
      series.push({
        barWidth,
        data: ordered.map((item) => item.quaternary?.value ?? 0),
        itemStyle: { borderRadius: [0, 3, 3, 0], color: tokens.warning },
        name: t("charts.seriesUnknown"),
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
        name: t("cost.inputTokens"),
        stack: "rank",
        type: "bar",
      },
      {
        barWidth,
        data: ordered.map((item) => item.tertiary?.value ?? 0),
        itemStyle: { borderRadius: [0, 3, 3, 0], color: tokens.purple },
        name: t("cost.outputTokens"),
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
        name: t("charts.rankAiBilling"),
        stack: "rank",
        type: "bar",
      },
      {
        barWidth,
        data: ordered.map((item) => item.tertiary?.value ?? 0),
        itemStyle: { color: tokens.warning },
        name: t("usage.videoEstimated"),
        stack: "rank",
        type: "bar",
      },
      {
        barWidth,
        data: ordered.map((item) => item.quaternary?.value ?? 0),
        itemStyle: { borderRadius: [0, 3, 3, 0], color: tokens.success },
        name: t("usage.videoConfirmed"),
        stack: "rank",
        type: "bar",
      },
    );
  } else {
    series.push({
      barWidth,
      data: ordered.map((item) => item.primary.value),
      itemStyle: { borderRadius: [0, 3, 3, 0], color: tokens.accent },
      name: metricLabels.value[data.metric],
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
        const title = row.subtitle ? `${row.label} (${row.subtitle})` : row.label;
        const lines = [
          `<strong>${title}</strong>`,
          t("charts.rankTipTotal", {
            amount: formatGroupedDecimal(row.primary.raw),
            unit: data.unit,
          }),
        ];
        if (data.metric === "requests" && row.secondary && row.tertiary) {
          lines.push(
            t("charts.rankTipReqSplit", {
              ok: formatGroupedDecimal(row.secondary.raw),
              fail: formatGroupedDecimal(row.tertiary.raw),
            }),
          );
        } else if (data.metric === "tokens" && row.secondary && row.tertiary) {
          lines.push(
            t("charts.rankTipTokSplit", {
              input: formatGroupedDecimal(row.secondary.raw),
              output: formatGroupedDecimal(row.tertiary.raw),
            }),
          );
        } else if (data.metric === "cost" && row.secondary && row.tertiary && row.quaternary) {
          if (row.secondary.raw !== "0")
            lines.push(
              t("charts.tipKeyValue", {
                label: t("charts.rankAiBilling"),
                value: `${row.secondary.raw} ${data.unit}`,
              }),
            );
          if (row.tertiary.raw !== "0")
            lines.push(
              t("charts.tipKeyValue", {
                label: t("usage.videoEstimated"),
                value: `${row.tertiary.raw} ${data.unit}`,
              }),
            );
          if (row.quaternary.raw !== "0")
            lines.push(
              t("charts.tipKeyValue", {
                label: t("usage.videoConfirmed"),
                value: `${row.quaternary.raw} ${data.unit}`,
              }),
            );
        }
        if (row.filterKey && dimension.value !== "provider") lines.push(t("charts.rankTipClick"));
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
        <h2 id="dimension-ranking-title">{{ t("charts.rankTitle") }}</h2>
        <p>
          {{ t("charts.rankSubtitle")
          }}<span v-if="dimension === 'model'">{{ t("charts.rankClickHint") }}</span>
        </p>
      </div>
      <div class="chart-toolbar-row">
        <div
          v-if="availableDimensions.length > 1"
          class="segmented-tabs"
          :aria-label="t('charts.rankDimAria')"
        >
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
          <div
            v-if="availableMetrics.length > 1"
            class="segmented-tabs"
            :aria-label="t('charts.rankMetricAria')"
          >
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
            :aria-label="t('charts.rankCurrencyAria')"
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

    <EmptyState
      v-if="availableDimensions.length === 0 || availableMetrics.length === 0"
      compact
      icon="lucide:shield-off"
      :title="t('charts.rankNoPerm')"
    />
    <EmptyState
      v-else-if="!ranking.readable || ranking.entries.length === 0"
      compact
      :icon="!ranking.readable ? 'lucide:shield-off' : 'lucide:bar-chart-3'"
      :title="ranking.emptyMessage"
    />
    <EChartCanvas
      v-else
      :aria-label="t('charts.rankAria', { dimension, metric: metricLabels[metric] })"
      :build-option="buildOption"
      :height="Math.max(214, 58 + ranking.entries.length * 26)"
      :render-key="[dimension, metric, selectedCurrency, ranking.entries]"
      @select-index="onBarSelect"
    />
  </section>
</template>
