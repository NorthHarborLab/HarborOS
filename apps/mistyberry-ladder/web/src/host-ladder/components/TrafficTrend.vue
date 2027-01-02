<script setup lang="ts">
import { computed, useId } from "vue";
import { createTranslator } from "@mistyberry/desktop-sdk";
const t = createTranslator({ trend: { "zh-CN": "下载速率趋势", "en-US": "Download trend" } });
const props = defineProps<{ down: number[] }>();
const id = useId();
const max = computed(() => Math.max(1024, ...props.down) * 1.15);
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
  <div class="mini">
    <svg viewBox="0 0 1000 100" preserveAspectRatio="none" :aria-label="t('trend')">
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
    </svg>
  </div>
</template>
