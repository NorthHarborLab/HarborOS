<script setup lang="ts">
import { EmptyState, type DesktopAiDailyUsage } from "@mistyberry/desktop-sdk";
import type { BarSeriesOption, LineSeriesOption } from "echarts/charts";
import { computed, ref, watch } from "vue";
import { dailyTokenTrendData, formatGroupedDecimal } from "../definitions/usageAnalytics";
import { t } from "../i18n";
import EChartCanvas, { type AnalyticsChartOption, type ChartThemeTokens } from "./EChartCanvas.vue";

const props = defineProps<{
  accessible: boolean;
  canReadCache: boolean;
  canReadIo: boolean;
  canReadTotal: boolean;
  dailyUsage?: DesktopAiDailyUsage[];
  endDate: string;
  startDate: string;
}>();

const mode = ref<"cache" | "io">("io");
const trend = computed(() => dailyTokenTrendData(props.dailyUsage, props.startDate, props.endDate));
const showCacheTab = computed(() => props.canReadCache && trend.value.hasCacheData);

watch(showCacheTab, (available) => {
  if (!available && mode.value === "cache") mode.value = "io";
});

const hasData = computed(
  () =>
    trend.value.total.some((item) => item.raw !== "0") ||
    trend.value.input.some((item) => item.raw !== "0") ||
    trend.value.output.some((item) => item.raw !== "0"),
);

function compactAxisValue(value: number): string {
  if (Math.abs(value) >= 1_000_000) return `${(value / 1_000_000).toFixed(1)}M`;
  if (Math.abs(value) >= 1_000) return `${(value / 1_000).toFixed(1)}K`;
  return String(value);
}

function buildOption(tokens: ChartThemeTokens): AnalyticsChartOption {
  const data = trend.value;
  const barMaxWidth = data.dates.length <= 14 ? 24 : 16;
  const series: Array<BarSeriesOption | LineSeriesOption> = [];

  const hitName = t("analytics.slice.cacheHit");
  const missName = t("analytics.slice.cacheMiss");
  const inName = t("cost.inputTokens");
  const outName = t("cost.outputTokens");
  const totalName = t("cost.totalTokens");

  if (mode.value === "cache" && showCacheTab.value) {
    series.push(
      {
        barMaxWidth,
        data: data.cacheHit.map((item) => item.value),
        itemStyle: { color: tokens.success },
        name: hitName,
        stack: "tokens",
        type: "bar",
      },
      {
        barMaxWidth,
        data: data.cacheMiss.map((item) => item.value),
        itemStyle: { color: tokens.cyan },
        name: missName,
        stack: "tokens",
        type: "bar",
      },
    );
    if (props.canReadIo) {
      series.push({
        barMaxWidth,
        data: data.output.map((item) => item.value),
        itemStyle: { borderRadius: [3, 3, 0, 0], color: tokens.purple },
        name: outName,
        stack: "tokens",
        type: "bar",
      });
    }
  } else if (props.canReadIo) {
    series.push(
      {
        barMaxWidth,
        data: data.input.map((item) => item.value),
        itemStyle: { color: tokens.cyan },
        name: inName,
        stack: "tokens",
        type: "bar",
      },
      {
        barMaxWidth,
        data: data.output.map((item) => item.value),
        itemStyle: { borderRadius: [3, 3, 0, 0], color: tokens.purple },
        name: outName,
        stack: "tokens",
        type: "bar",
      },
    );
  }

  if (props.canReadTotal) {
    series.push({
      areaStyle: props.canReadIo ? undefined : { color: tokens.accent, opacity: 0.14 },
      data: data.total.map((item) => item.value),
      itemStyle: { color: tokens.accent },
      lineStyle: { color: tokens.accent, width: 2 },
      name: totalName,
      showSymbol: data.dates.length <= 31,
      smooth: 0.2,
      symbolSize: 6,
      type: "line",
    });
  }

  return {
    grid: { bottom: 24, containLabel: true, left: 8, right: 12, top: 38 },
    legend: {
      itemHeight: 10,
      itemWidth: 12,
      right: 6,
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
        const date = data.dates[index] ?? "";
        const lines: string[] = [`<strong>${date}</strong>`];
        if (props.canReadTotal)
          lines.push(
            t("charts.tipKeyValue", {
              label: totalName,
              value: formatGroupedDecimal(data.total[index]?.raw ?? "0"),
            }),
          );
        if (mode.value === "cache" && showCacheTab.value) {
          lines.push(
            t("charts.tipKeyValue", {
              label: hitName,
              value: formatGroupedDecimal(data.cacheHit[index]?.raw ?? "0"),
            }),
            t("charts.tipKeyValue", {
              label: missName,
              value: formatGroupedDecimal(data.cacheMiss[index]?.raw ?? "0"),
            }),
          );
          if (props.canReadIo)
            lines.push(
              t("charts.tipKeyValue", {
                label: outName,
                value: formatGroupedDecimal(data.output[index]?.raw ?? "0"),
              }),
            );
        } else if (props.canReadIo) {
          lines.push(
            t("charts.tipKeyValue", {
              label: inName,
              value: formatGroupedDecimal(data.input[index]?.raw ?? "0"),
            }),
            t("charts.tipKeyValue", {
              label: outName,
              value: formatGroupedDecimal(data.output[index]?.raw ?? "0"),
            }),
          );
        }
        return lines.join("<br/>");
      },
    },
    xAxis: {
      axisLabel: { color: tokens.textMuted, hideOverlap: true },
      axisLine: { lineStyle: { color: tokens.border } },
      axisTick: { show: false },
      data: data.dates,
      type: "category",
    },
    yAxis: {
      axisLabel: {
        color: tokens.textMuted,
        formatter: (value: number) => compactAxisValue(value),
      },
      splitLine: { lineStyle: { color: tokens.border, type: "dashed" } },
      type: "value",
    },
  };
}
</script>

<template>
  <section class="chart-card" aria-labelledby="daily-token-title" data-testid="daily-token-chart">
    <header class="section-heading">
      <div>
        <h2 id="daily-token-title">{{ t("charts.tokenTitle") }}</h2>
        <p>{{ t("charts.tokenSubtitle") }}</p>
      </div>
      <div class="chart-header-controls">
        <span
          v-if="accessible && hasData && trend.peakDate && trend.peakTokens !== '0'"
          class="chart-summary-pill"
        >
          {{ t("charts.tokenPeak", { count: formatGroupedDecimal(trend.peakTokens) }) }}
        </span>
        <div
          v-if="accessible && hasData && showCacheTab"
          class="segmented-tabs"
          :aria-label="t('charts.tokenSplitAria')"
        >
          <button type="button" :class="{ active: mode === 'io' }" @click="mode = 'io'">
            {{ t("charts.tokenModeIo") }}
          </button>
          <button type="button" :class="{ active: mode === 'cache' }" @click="mode = 'cache'">
            {{ t("charts.tokenModeCache") }}
          </button>
        </div>
      </div>
    </header>
    <EmptyState
      v-if="!accessible"
      compact
      icon="lucide:shield-off"
      :title="t('charts.tokenNoPerm')"
    />
    <EmptyState v-else-if="!hasData" compact icon="lucide:cpu" :title="t('charts.tokenEmpty')" />
    <EChartCanvas
      v-else
      :aria-label="t('charts.tokenAria')"
      :build-option="buildOption"
      :height="216"
      :render-key="[dailyUsage, startDate, endDate, mode, showCacheTab, canReadIo, canReadTotal]"
    />
  </section>
</template>
