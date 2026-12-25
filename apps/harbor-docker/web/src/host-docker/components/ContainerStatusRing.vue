<script setup lang="ts">
import { t } from "../i18n";
import { onBeforeUnmount, onMounted, ref, watch } from "vue";

const props = defineProps<{
  total: number;
  states: { count: number; color: string }[];
}>();
const chart = ref<HTMLCanvasElement>();
let sizeObserver: ResizeObserver;
let themeObserver: MutationObserver;

function draw() {
  const canvas = chart.value;
  const context = canvas?.getContext("2d");
  if (!canvas || !context || !canvas.clientWidth) return;

  const size = Math.round(canvas.clientWidth * window.devicePixelRatio);
  canvas.width = canvas.height = size;
  const center = size / 2;
  context.lineWidth = size * 0.115;
  const radius = center - context.lineWidth / 2;
  const style = getComputedStyle(canvas);
  const states = props.states.filter((state) => state.count > 0);
  const sum = states.reduce((total, state) => total + state.count, 0);
  if (!sum) {
    states.push({ count: 1, color: "--hd-neutral" });
  }
  let start = -Math.PI / 2;
  for (const state of states) {
    const arc = (state.count / (sum || 1)) * 2 * Math.PI;
    const gap = states.length > 1 ? Math.min(arc / 4, 0.012) : 0;
    context.strokeStyle = style.getPropertyValue(state.color);
    context.beginPath();
    context.arc(center, center, radius, start + gap, start + arc - gap);
    context.stroke();
    start += arc;
  }
}

onMounted(() => {
  sizeObserver = new ResizeObserver(draw);
  sizeObserver.observe(chart.value!);
  themeObserver = new MutationObserver(draw);
  themeObserver.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ["style", "data-theme"],
  });
});
watch(() => props.states, draw, { flush: "post" });
onBeforeUnmount(() => {
  sizeObserver.disconnect();
  themeObserver.disconnect();
});
</script>

<template>
  <div class="hd-ring">
    <canvas ref="chart" aria-hidden="true"></canvas>
    <strong>{{ total }}</strong>
    <span>{{ t("容器总数") }}</span>
  </div>
</template>

<style scoped>
.hd-ring {
  position: relative;
  width: min(52%, 28vh, 208px);
  aspect-ratio: 1;
  display: grid;
  align-content: center;
  justify-items: center;
  gap: 4px;
  color: var(--text-muted);
}
canvas {
  position: absolute;
  width: 100%;
  height: 100%;
}
strong {
  font-size: 20px;
  line-height: 28px;
  font-weight: 600;
  color: var(--text-strong);
}
span {
  font-size: 12px;
  line-height: 16px;
}
</style>
