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
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";

export type AnalyticsChartOption = ComposeOption<
  | BarSeriesOption
  | GridComponentOption
  | LegendComponentOption
  | LineSeriesOption
  | PieSeriesOption
  | TooltipComponentOption
>;

export interface ChartThemeTokens {
  accent: string;
  accentSoft: string;
  border: string;
  cyan: string;
  danger: string;
  isDark: boolean;
  purple: string;
  reducedMotion: boolean;
  success: string;
  surface: string;
  surfaceElevated: string;
  teal: string;
  text: string;
  textMuted: string;
  textStrong: string;
  warning: string;
}

use([
  BarChart,
  CanvasRenderer,
  GridComponent,
  LegendComponent,
  LineChart,
  PieChart,
  TooltipComponent,
]);

const props = defineProps<{
  buildOption: (tokens: ChartThemeTokens) => AnalyticsChartOption | undefined;
  height?: number;
  renderKey?: unknown;
}>();

const emit = defineEmits<{
  selectIndex: [dataIndex: number];
}>();

const host = ref<HTMLElement>();
let chart: ECharts | undefined;
let resizeObserver: ResizeObserver | undefined;
let themeObserver: MutationObserver | undefined;
let motionQuery: MediaQueryList | undefined;

watch(
  () => [props.renderKey, props.buildOption],
  () => void renderChart(),
  { deep: true },
);

onMounted(() => {
  if (!host.value) return;
  chart = init(host.value);
  chart.on("click", onChartClick);
  resizeObserver = new ResizeObserver(() => chart?.resize());
  resizeObserver.observe(host.value);
  themeObserver = new MutationObserver(() => void renderChart());
  themeObserver.observe(document.documentElement, {
    attributeFilter: ["class", "data-theme", "style"],
    attributes: true,
  });
  motionQuery = window.matchMedia("(prefers-reduced-motion: reduce)");
  motionQuery.addEventListener("change", onMotionChange);
  void renderChart();
});

onBeforeUnmount(() => {
  motionQuery?.removeEventListener("change", onMotionChange);
  resizeObserver?.disconnect();
  themeObserver?.disconnect();
  chart?.off("click", onChartClick);
  chart?.dispose();
  chart = undefined;
});

function onChartClick(params: ECElementEvent): void {
  if (typeof params.dataIndex === "number") emit("selectIndex", params.dataIndex);
}

function onMotionChange(): void {
  void renderChart();
}

function readThemeTokens(element: HTMLElement): ChartThemeTokens {
  const styles = getComputedStyle(element);
  const rootTheme = document.documentElement.getAttribute("data-theme");
  const isDark = rootTheme === "dark" || document.documentElement.classList.contains("dark");
  const token = (name: string, fallback: string) =>
    styles.getPropertyValue(name).trim() || fallback;
  return {
    accent: token("--accent", isDark ? "#4cc2ff" : "#0067c0"),
    accentSoft: token("--accent-soft", isDark ? "rgb(76 194 255 / 16%)" : "rgb(0 103 192 / 12%)"),
    border: token("--border", "transparent"),
    cyan: token("--chart-cyan", token("--accent", "currentColor")),
    danger: token("--danger", "currentColor"),
    isDark,
    purple: token("--chart-purple", token("--accent", "currentColor")),
    reducedMotion: motionQuery?.matches ?? false,
    success: token("--success", "currentColor"),
    surface: token("--surface", "transparent"),
    surfaceElevated: token("--surface-elevated", "transparent"),
    teal: token("--chart-teal", token("--success", "currentColor")),
    text: token("--text", "currentColor"),
    textMuted: token("--text-muted", "currentColor"),
    textStrong: token("--text-strong", "currentColor"),
    warning: token("--warning", "currentColor"),
  };
}

async function renderChart(): Promise<void> {
  await nextTick();
  if (!chart || !host.value) return;
  const tokens = readThemeTokens(host.value);
  const option = props.buildOption(tokens);
  if (!option) {
    chart.clear();
    return;
  }
  chart.setOption(
    {
      animation: !tokens.reducedMotion,
      animationDuration: tokens.reducedMotion ? 0 : 180,
      ...option,
    },
    true,
  );
}
</script>

<template>
  <div ref="host" class="echart-canvas" role="img" :style="{ height: `${height ?? 220}px` }" />
</template>
