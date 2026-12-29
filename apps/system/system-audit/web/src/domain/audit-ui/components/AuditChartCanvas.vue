<script setup lang="ts">
import {
  BarChart,
  LineChart,
  PieChart,
  type BarSeriesOption,
  type LineSeriesOption,
  type PieSeriesOption,
} from "echarts/charts";
import {
  GridComponent,
  LegendComponent,
  TooltipComponent,
  type GridComponentOption,
  type LegendComponentOption,
  type TooltipComponentOption,
} from "echarts/components";
import { init, use, type ComposeOption, type ECharts, type ECElementEvent } from "echarts/core";
import { CanvasRenderer } from "echarts/renderers";
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { AuditChart } from "../definitions/analytics";
import { desktopLocale, t } from "../i18n";

type ChartOption = ComposeOption<
  | BarSeriesOption
  | LineSeriesOption
  | PieSeriesOption
  | GridComponentOption
  | LegendComponentOption
  | TooltipComponentOption
>;
use([
  BarChart,
  LineChart,
  PieChart,
  GridComponent,
  LegendComponent,
  TooltipComponent,
  CanvasRenderer,
]);
const props = defineProps<{ model: AuditChart; title: string }>();
const emit = defineEmits<{ selectIndex: [index: number] }>();
const host = ref<HTMLElement>();
let chart: ECharts | undefined;
let resize: ResizeObserver | undefined;
let theme: MutationObserver | undefined;
let motion: MediaQueryList | undefined;

function options(element: HTMLElement, model: AuditChart): ChartOption {
  const rootStyles = getComputedStyle(document.documentElement);
  const elementStyles = getComputedStyle(element);
  const token = (name: string) =>
    rootStyles.getPropertyValue(name).trim() || elementStyles.getPropertyValue(name).trim();
  const accent = token("--accent");
  const soft = token("--accent-soft");
  const surface = token("--surface");
  const border = token("--border");
  const text = token("--text");
  const muted = token("--text-muted");
  const strong = token("--text-strong");
  const success = token("--success");
  const danger = token("--danger");
  const warning = token("--warning");
  const outcomes = [success, danger, warning];
  const base: ChartOption = {
    animation: !motion?.matches,
    animationDuration: 180,
    animationDurationUpdate: 160,
    textStyle: {
      fontFamily: rootStyles.fontFamily || elementStyles.fontFamily,
      color: text,
      fontSize: 12,
    },
    tooltip: {
      triggerOn: "click",
      trigger: model.type === "trend" ? "axis" : "item",
      axisPointer: { type: "shadow", shadowStyle: { color: soft } },
      confine: true,
      renderMode: "richText",
      backgroundColor: token("--surface-elevated"),
      borderColor: border,
      textStyle: { color: strong },
      transitionDuration: 0,
    },
  };
  const legend: LegendComponentOption = {
    bottom: 0,
    itemWidth: 12,
    itemHeight: 10,
    textStyle: { color: muted },
    selectedMode: false,
  };
  if (model.type === "pie")
    return {
      ...base,
      legend,
      color: model.dimension === "outcome" ? outcomes : [accent, success, warning, danger],
      series: [
        {
          type: "pie",
          center: ["50%", "44%"],
          radius: ["44%", "72%"],
          itemStyle: { borderColor: surface, borderWidth: 2 },
          label: { color: strong, formatter: "{d}%", show: true },
          minShowLabelAngle: 10,
          data: model.items.map((item) => ({ name: item.label || item.key, value: item.count })),
        },
      ],
    };
  if (model.type === "bar")
    return {
      ...base,
      grid: { top: 4, bottom: 4, left: "36%", right: 52 },
      xAxis: { type: "value", show: false, minInterval: 1 },
      yAxis: {
        type: "category",
        inverse: true,
        axisTick: { show: false },
        axisLine: { show: false },
        axisLabel: {
          color: muted,
          interval: 0,
          width: Math.floor(element.clientWidth * 0.32),
          overflow: "truncate",
        },
        data: model.items.map((item) => item.label || item.key),
      },
      series: [
        {
          type: "bar",
          barMaxWidth: 16,
          itemStyle: { color: accent, borderRadius: [0, 4, 4, 0] },
          showBackground: true,
          backgroundStyle: { color: soft },
          label: { show: true, position: "right", color: strong },
          data: model.items.map((item) => item.count),
        },
      ],
    };
  const { points } = model;
  const outcomeNames = [t("outcome.Succeeded"), t("outcome.Failed"), t("chart.deniedShort")];
  const bars: BarSeriesOption[] = model.outcomes
    ? (["succeeded", "failed", "denied"] as const).map((key, i) => ({
        type: "bar",
        name: outcomeNames[i] ?? key,
        stack: "outcome",
        barMaxWidth: 28,
        itemStyle: { color: outcomes[i] ?? accent },
        data: points.map((p) => p[key] ?? 0),
      }))
    : [];
  return {
    ...base,
    legend,
    grid: { left: 44, right: 20, top: 18, bottom: 54 },
    xAxis: {
      type: "category",
      data: points.map((p) => p.date),
      axisLabel: {
        color: muted,
        showMaxLabel: true,
        hideOverlap: true,
        formatter: (value: string) => value.slice(5),
      },
      axisLine: { lineStyle: { color: border } },
      axisTick: { show: false },
    },
    yAxis: {
      type: "value",
      minInterval: 1,
      axisLabel: { color: muted },
      splitLine: { lineStyle: { color: border } },
    },
    series: [
      ...bars,
      {
        type: "line",
        name: t("chart.totalEvents"),
        symbol: "circle",
        symbolSize: 6,
        itemStyle: { color: accent },
        data: points.map((p) => p.total),
      },
    ],
  };
}

function render() {
  if (host.value && chart) chart.setOption(options(host.value, props.model), true);
}
function select(event: ECElementEvent) {
  if (typeof event.dataIndex === "number") emit("selectIndex", event.dataIndex);
}
watch(() => props.model, render, { flush: "post" });
watch(desktopLocale, render, { flush: "post" });
onMounted(() => {
  if (!host.value) return;
  chart = init(host.value);
  chart.on("click", select);
  resize = new ResizeObserver(() => {
    chart?.resize();
    if (props.model.type === "bar") render();
  });
  resize.observe(host.value);
  theme = new MutationObserver(render);
  theme.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ["class", "data-theme", "style"],
  });
  motion = window.matchMedia("(prefers-reduced-motion: reduce)");
  motion.addEventListener("change", render);
  render();
});
onBeforeUnmount(() => {
  motion?.removeEventListener("change", render);
  theme?.disconnect();
  resize?.disconnect();
  chart?.off("click", select);
  chart?.dispose();
  chart = undefined;
});
</script>

<template>
  <div ref="host" class="audit-canvas" role="img" :aria-label="title" />
</template>
