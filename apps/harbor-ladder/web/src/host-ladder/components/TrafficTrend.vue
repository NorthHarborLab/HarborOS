<script setup lang="ts">
import { computed, useId } from "vue";
import { bytes } from "../telemetry";
const props = defineProps<{ down: number[]; up?: number[]; mini?: boolean }>();
const id = useId();
const max = computed(() => Math.max(1024, ...props.down, ...(props.up ?? [])) * 1.15);
function points(values: number[]) {
  return values
    .map((v, i) => [((60 - values.length + i) * 1000) / 59, 100 - (v * 96) / max.value].join(","))
    .join(" ");
}
const line = computed(() => points(props.down));
const fill = computed(() =>
  props.down.length
    ? "M " + ((60 - props.down.length) * 1000) / 59 + " 100 L " + line.value + " L1000 100Z"
    : "",
);
</script>
<template>
  <div class="chart" :class="{ mini }">
    <div v-if="!mini" class="ticks">
      <span v-for="n in [4, 3, 2, 1, 0]" :key="n">{{ bytes((max * n) / 4) }}</span>
    </div>
    <svg viewBox="0 0 1000 100" preserveAspectRatio="none" aria-label="流量趋势">
      <defs>
        <linearGradient :id="id" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0%" stop-color="var(--accent)" stop-opacity=".28" />
          <stop offset="100%" stop-color="var(--accent)" stop-opacity=".025" />
        </linearGradient>
      </defs>
      <path v-if="fill" :d="fill" :fill="'url(#' + id + ')'" />
      <polyline
        :points="line"
        fill="none"
        stroke="var(--accent)"
        stroke-width="2"
        vector-effect="non-scaling-stroke"
      />
      <polyline
        v-if="up"
        :points="points(up)"
        fill="none"
        stroke="var(--upload)"
        stroke-width="1.8"
        vector-effect="non-scaling-stroke"
      />
    </svg>
    <div v-if="!mini" class="axis">
      <span v-for="time in [60, 50, 40, 30, 20, 10, 0]" :key="time">{{
        time ? time + " 秒" : "现在"
      }}</span>
    </div>
  </div>
</template>
