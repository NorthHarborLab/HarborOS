<script setup lang="ts">
import { computed } from "vue";
import { TELEMETRY_HISTORY_CAPACITY } from "../definitions/constants";
import { t } from "../i18n";
import { buildSvgChartPaths, buildSvgGridLines } from "../telemetry";

export type ChartSemanticTone = "accent" | "success" | "warning" | "danger" | "info";

const props = withDefaults(
  defineProps<{
    series: readonly number[];
    secondarySeries?: readonly number[];
    capacity?: number;
    maxValue?: number;
    width?: number;
    height?: number;
    tone?: ChartSemanticTone;
    secondaryTone?: ChartSemanticTone;
    variant?: "full" | "mini" | "sparkline";
    topLeftLabel?: string;
    topRightLabel?: string;
    showTimeAxis?: boolean;
    ariaLabel?: string;
  }>(),
  {
    capacity: TELEMETRY_HISTORY_CAPACITY,
    maxValue: 100,
    width: 600,
    height: 176,
    tone: "accent",
    secondaryTone: "warning",
    variant: "full",
    showTimeAxis: false,
    ariaLabel: undefined,
  },
);

const resolvedAriaLabel = computed(() => props.ariaLabel || t("defaultChartAria"));

const gridLines = computed(() =>
  props.variant === "sparkline"
    ? { horizontalY: [], verticalX: [] }
    : buildSvgGridLines(
        props.width,
        props.height,
        props.variant === "mini" ? 2 : 4,
        props.variant === "mini" ? 4 : 6,
      ),
);

const primaryPaths = computed(() =>
  buildSvgChartPaths(props.series, {
    width: props.width,
    height: props.height,
    maxValue: props.maxValue,
    capacity: props.capacity,
    paddingY: props.variant === "sparkline" ? 1.5 : 2,
    smooth: true,
  }),
);

const secondaryPaths = computed(() =>
  props.secondarySeries
    ? buildSvgChartPaths(props.secondarySeries, {
        width: props.width,
        height: props.height,
        maxValue: props.maxValue,
        capacity: props.capacity,
        paddingY: props.variant === "sparkline" ? 1.5 : 2,
        smooth: true,
      })
    : undefined,
);
</script>

<template>
  <div class="hm-chart-shell" :data-variant="variant">
    <div v-if="topLeftLabel || topRightLabel" class="hm-chart-caption hm-num">
      <span>{{ topLeftLabel }}</span>
      <span>{{ topRightLabel }}</span>
    </div>

    <div class="hm-chart-frame" :data-tone="tone">
      <svg
        class="hm-chart-svg"
        :viewBox="`0 0 ${width} ${height}`"
        preserveAspectRatio="none"
        role="img"
        :aria-label="resolvedAriaLabel"
      >
        <g v-if="variant !== 'sparkline'" class="hm-chart-grid" aria-hidden="true">
          <line
            v-for="y in gridLines.horizontalY"
            :key="`hy-${y}`"
            x1="0"
            :y1="y"
            :x2="width"
            :y2="y"
          />
          <line
            v-for="x in gridLines.verticalX"
            :key="`vx-${x}`"
            :x1="x"
            y1="0"
            :x2="x"
            :y2="height"
          />
        </g>

        <g v-if="secondaryPaths" class="hm-chart-series secondary" :data-tone="secondaryTone">
          <path class="hm-chart-area secondary" :d="secondaryPaths.areaPath" />
          <path
            class="hm-chart-line secondary"
            :d="secondaryPaths.linePath"
            vector-effect="non-scaling-stroke"
          />
        </g>

        <g class="hm-chart-series primary" :data-tone="tone">
          <path class="hm-chart-area" :d="primaryPaths.areaPath" />
          <path
            class="hm-chart-line"
            :d="primaryPaths.linePath"
            vector-effect="non-scaling-stroke"
          />
        </g>
      </svg>
    </div>

    <div v-if="showTimeAxis" class="hm-chart-axis hm-num">
      <span>{{ t("chartAxis60s") }}</span>
      <span>0</span>
    </div>
  </div>
</template>
