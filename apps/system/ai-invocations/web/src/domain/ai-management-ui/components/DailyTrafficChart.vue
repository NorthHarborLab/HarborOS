<script setup lang="ts">
import { EmptyState, type DesktopAiDailyUsage } from "@mistyberry/desktop-sdk";
import type { BarSeriesOption, LineSeriesOption } from "echarts/charts";
import { computed } from "vue";
import { dailyTrafficTrendData, formatGroupedDecimal } from "../definitions/usageAnalytics";
import { t, useScopeStatusText } from "../i18n";
import EChartCanvas, { type AnalyticsChartOption, type ChartThemeTokens } from "./EChartCanvas.vue";

const props = defineProps<{
  accessible: boolean;
  canReadRequests: boolean;
  canReadStatus: boolean;
  canReadUnknown: boolean;
  dailyUsage?: DesktopAiDailyUsage[];
  endDate: string;
  startDate: string;
}>();

const { zoneLabel } = useScopeStatusText();

const trend = computed(() =>
  dailyTrafficTrendData(props.dailyUsage, props.startDate, props.endDate),
);

const hasData = computed(
  () =>
    trend.value.activeDays > 0 ||
    trend.value.succeeded.some((item) => item.raw !== "0") ||
    trend.value.failed.some((item) => item.raw !== "0"),
);

function buildOption(tokens: ChartThemeTokens): AnalyticsChartOption {
  const data = trend.value;
  const barMaxWidth = data.dates.length <= 14 ? 24 : 16;
  const series: Array<BarSeriesOption | LineSeriesOption> = [];

  if (props.canReadStatus) {
    series.push(
      {
        barMaxWidth,
        data: data.succeeded.map((item) => item.value),
        itemStyle: { borderRadius: [0, 0, 0, 0], color: tokens.success },
        name: t("charts.seriesSucceeded"),
        stack: "requests",
        type: "bar",
      },
      {
        barMaxWidth,
        data: data.failed.map((item) => item.value),
        itemStyle: { color: tokens.danger },
        name: t("charts.seriesFailed"),
        stack: "requests",
        type: "bar",
      },
    );
    if (props.canReadUnknown && data.unknown.some((item) => item.raw !== "0")) {
      series.push({
        barMaxWidth,
        data: data.unknown.map((item) => item.value),
        itemStyle: { borderRadius: [3, 3, 0, 0], color: tokens.warning },
        name: t("charts.seriesUnknown"),
        stack: "requests",
        type: "bar",
      });
    }
    if (props.canReadRequests) {
      series.push({
        connectNulls: true,
        data: data.successRate,
        itemStyle: { color: tokens.accent },
        lineStyle: { color: tokens.accent, width: 2 },
        name: t("charts.seriesSuccessRate"),
        showSymbol: data.dates.length <= 31,
        smooth: 0.2,
        symbolSize: 6,
        type: "line",
        yAxisIndex: 1,
      });
    }
  } else {
    series.push({
      barMaxWidth,
      data: data.total.map((item) => item.value),
      itemStyle: { borderRadius: [3, 3, 0, 0], color: tokens.accent },
      name: t("charts.seriesTotalRequests"),
      type: "bar",
    });
  }

  return {
    grid: {
      bottom: 24,
      containLabel: true,
      left: 8,
      right: props.canReadStatus && props.canReadRequests ? 14 : 10,
      top: 38,
    },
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
        if (props.canReadRequests)
          lines.push(
            t("charts.tipTotalReq", { count: formatGroupedDecimal(data.total[index]?.raw ?? "0") }),
          );
        if (props.canReadStatus) {
          lines.push(
            t("charts.tipSucceededReq", {
              count: formatGroupedDecimal(data.succeeded[index]?.raw ?? "0"),
            }),
            t("charts.tipFailedReq", {
              count: formatGroupedDecimal(data.failed[index]?.raw ?? "0"),
            }),
          );
          if (props.canReadUnknown && data.unknown[index]?.raw !== "0")
            lines.push(
              t("charts.tipUnknownReq", {
                count: formatGroupedDecimal(data.unknown[index]?.raw ?? "0"),
              }),
            );
          if (props.canReadRequests)
            lines.push(t("charts.tipSuccessRate", { rate: data.successRateText[index] ?? "—" }));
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
    yAxis:
      props.canReadStatus && props.canReadRequests
        ? [
            {
              axisLabel: { color: tokens.textMuted },
              minInterval: 1,
              splitLine: { lineStyle: { color: tokens.border, type: "dashed" } },
              type: "value",
            },
            {
              axisLabel: { color: tokens.textMuted, formatter: "{value}%" },
              max: 100,
              min: 0,
              splitLine: { show: false },
              type: "value",
            },
          ]
        : {
            axisLabel: { color: tokens.textMuted },
            minInterval: 1,
            splitLine: { lineStyle: { color: tokens.border, type: "dashed" } },
            type: "value",
          },
  };
}
</script>

<template>
  <section
    class="chart-card"
    aria-labelledby="daily-traffic-title"
    data-testid="daily-traffic-chart"
  >
    <header class="section-heading">
      <div>
        <h2 id="daily-traffic-title">{{ t("charts.trafficTitle") }}</h2>
        <p>{{ t("charts.trafficSubtitle", { zone: zoneLabel }) }}</p>
      </div>
      <span v-if="accessible && hasData && trend.peakDate" class="chart-summary-pill">
        {{
          t("charts.trafficPeak", {
            date: trend.peakDate,
            count: formatGroupedDecimal(trend.peakRequests),
          })
        }}
      </span>
    </header>
    <EmptyState
      v-if="!accessible"
      compact
      icon="lucide:shield-off"
      :title="t('charts.trafficNoPerm')"
    />
    <EmptyState
      v-else-if="!hasData"
      compact
      icon="lucide:chart-column"
      :title="t('charts.trafficEmpty')"
    />
    <EChartCanvas
      v-else
      :aria-label="t('charts.trafficAria')"
      :build-option="buildOption"
      :height="216"
      :render-key="[dailyUsage, startDate, endDate, canReadRequests, canReadStatus, canReadUnknown]"
    />
  </section>
</template>
