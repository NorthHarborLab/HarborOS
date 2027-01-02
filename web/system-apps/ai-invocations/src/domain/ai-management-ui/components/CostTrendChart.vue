<script setup lang="ts">
import type { DesktopAiDailyCost } from "@mistyberry/desktop-sdk";
import type { BarSeriesOption, LineSeriesOption } from "echarts/charts";
import { computed, ref, watch } from "vue";
import { costTrendData, trendCurrencies } from "../definitions/trend";
import { addExactDecimals, formatGroupedDecimal } from "../definitions/usageAnalytics";
import EChartCanvas, { type AnalyticsChartOption, type ChartThemeTokens } from "./EChartCanvas.vue";

const props = defineProps<{
  accessible: boolean;
  dailyCosts?: DesktopAiDailyCost[];
  endDate: string;
  startDate: string;
}>();

const selectedCurrency = ref("");
const chartMode = ref<"bar" | "line">("line");
const currencies = computed(() => trendCurrencies(props.dailyCosts));

watch(
  currencies,
  (values) => {
    if (!values.includes(selectedCurrency.value)) selectedCurrency.value = values[0] ?? "";
  },
  { immediate: true },
);

const currentTrend = computed(() =>
  selectedCurrency.value
    ? costTrendData(props.dailyCosts, props.startDate, props.endDate, selectedCurrency.value)
    : undefined,
);

const periodTotalText = computed(() => {
  if (!currentTrend.value || !selectedCurrency.value) return "";
  const sum = addExactDecimals(currentTrend.value.total.map((item) => item.raw));
  return `${formatGroupedDecimal(sum)} ${selectedCurrency.value}`;
});

function buildOption(tokens: ChartThemeTokens): AnalyticsChartOption | undefined {
  const trend = currentTrend.value;
  if (!trend || !selectedCurrency.value) return undefined;
  const rawSeries: Record<string, string[]> = {
    "AI 估算": trend.ai.map((item) => item.raw),
    视频预估: trend.videoEstimated.map((item) => item.raw),
    视频确认: trend.videoConfirmed.map((item) => item.raw),
  };

  const series: Array<BarSeriesOption | LineSeriesOption> =
    chartMode.value === "bar"
      ? [
          barSeries(
            "AI 估算",
            trend.ai.map((item) => item.value),
            tokens.accent,
            trend.dates.length,
          ),
          barSeries(
            "视频预估",
            trend.videoEstimated.map((item) => item.value),
            tokens.warning,
            trend.dates.length,
          ),
          barSeries(
            "视频确认",
            trend.videoConfirmed.map((item) => item.value),
            tokens.success,
            trend.dates.length,
            true,
          ),
        ]
      : [
          lineSeries(
            "AI 估算",
            trend.ai.map((item) => item.value),
            tokens.accent,
            true,
          ),
          lineSeries(
            "视频预估",
            trend.videoEstimated.map((item) => item.value),
            tokens.warning,
          ),
          lineSeries(
            "视频确认",
            trend.videoConfirmed.map((item) => item.value),
            tokens.success,
          ),
        ];

  return {
    color: [tokens.accent, tokens.warning, tokens.success],
    grid: { bottom: 26, containLabel: true, left: 8, right: 14, top: 40 },
    legend: {
      itemHeight: 10,
      itemWidth: 12,
      right: 8,
      textStyle: { color: tokens.textMuted, fontSize: 12 },
      top: 0,
    },
    series,
    tooltip: {
      triggerOn: "click",
      backgroundColor: tokens.surfaceElevated,
      borderColor: tokens.border,
      textStyle: { color: tokens.text, fontSize: 12 },
      trigger: "axis",
      formatter(params) {
        const items = Array.isArray(params) ? params : [params];
        const index = items[0]?.dataIndex ?? 0;
        const date = typeof items[0]?.name === "string" ? items[0].name : "";
        const lines = items.map((item) => {
          const name = String(item.seriesName ?? "");
          return `${item.marker ?? ""}${name}：${rawSeries[name]?.[index] ?? "—"} ${selectedCurrency.value}`;
        });
        const dayTotal = trend.total[index]?.raw ?? "0";
        const unknown = trend.unknownCounts[index] ?? "0";
        const footer = [`当日已知合计：${dayTotal} ${selectedCurrency.value}`];
        if (unknown !== "0") footer.push(`当日成本未知：${unknown} 笔`);
        return [`<strong>${date}</strong>`, ...lines, ...footer].join("<br/>");
      },
    },
    xAxis: {
      axisLabel: { color: tokens.textMuted, hideOverlap: true },
      axisLine: { lineStyle: { color: tokens.border } },
      axisTick: { show: false },
      boundaryGap: chartMode.value === "bar",
      data: trend.dates,
      type: "category",
    },
    yAxis: {
      axisLabel: { color: tokens.textMuted },
      splitLine: { lineStyle: { color: tokens.border, type: "dashed" } },
      type: "value",
    },
  };
}

function lineSeries(
  name: string,
  data: Array<number | null>,
  color: string,
  area = false,
): LineSeriesOption {
  return {
    areaStyle: area ? { color, opacity: 0.12 } : undefined,
    data,
    itemStyle: { color },
    lineStyle: { color, width: 2 },
    name,
    showSymbol: data.length <= 31,
    smooth: 0.2,
    symbolSize: 6,
    type: "line",
  };
}

function barSeries(
  name: string,
  data: Array<number | null>,
  color: string,
  daysCount: number,
  roundedTop = false,
): BarSeriesOption {
  return {
    barMaxWidth: daysCount <= 14 ? 24 : 16,
    data,
    itemStyle: {
      borderRadius: roundedTop ? [3, 3, 0, 0] : [0, 0, 0, 0],
      color,
    },
    name,
    stack: "cost",
    type: "bar",
  };
}
</script>

<template>
  <section
    class="trend-section chart-card"
    aria-labelledby="cost-trend-title"
    data-testid="cost-trend"
  >
    <header class="section-heading">
      <div>
        <h2 id="cost-trend-title">每日成本趋势</h2>
        <p>金额按币种和费用类型分别展示，日期空档仅在图表中补零</p>
      </div>
      <div v-if="currencies.length" class="chart-header-controls">
        <span v-if="periodTotalText" class="chart-summary-pill"
          >区间合计 {{ periodTotalText }}</span
        >
        <div class="segmented-tabs" aria-label="成本图表类型">
          <button
            type="button"
            :class="{ active: chartMode === 'line' }"
            @click="chartMode = 'line'"
          >
            折线
          </button>
          <button type="button" :class="{ active: chartMode === 'bar' }" @click="chartMode = 'bar'">
            堆叠柱状
          </button>
        </div>
        <div class="currency-tabs" aria-label="趋势币种">
          <button
            v-for="currency in currencies"
            :key="currency"
            type="button"
            :class="{ active: selectedCurrency === currency }"
            :data-testid="`trend-currency-${currency}`"
            @click="selectedCurrency = currency"
          >
            {{ currency }}
          </button>
        </div>
      </div>
    </header>
    <div v-if="!accessible" class="section-state">无查看每日成本趋势的权限</div>
    <div v-else-if="!currencies.length" class="section-state">当前筛选范围暂无已知成本趋势</div>
    <EChartCanvas
      v-else
      :aria-label="`${selectedCurrency} 每日成本趋势`"
      :build-option="buildOption"
      :height="210"
      :render-key="[dailyCosts, startDate, endDate, selectedCurrency, chartMode]"
    />
  </section>
</template>
