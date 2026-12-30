<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { VoiceVisualState } from "../types";

const props = defineProps<{
  state: VoiceVisualState | "writing";
  audioLevel: number;
  compact?: boolean;
}>();

const canvasRef = ref<HTMLCanvasElement | null>(null);
let animation: number | undefined;
let media: MediaQueryList;
let resize: ResizeObserver;
let theme: MutationObserver;
let amplitude = 0;

// Sample the signal as a set of phase-shifted traces. The static frame remains
// legible with reduced motion, including after a desktop theme change.
function draw(time: number) {
  animation = undefined;
  const canvas = canvasRef.value;
  const ctx = canvas?.getContext("2d");
  if (!canvas || !ctx || document.hidden || !canvas.clientWidth) return;
  const w = canvas.clientWidth;
  const h = canvas.clientHeight;
  const dpr = Math.min(2, window.devicePixelRatio);
  if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
    canvas.width = Math.round(w * dpr);
    canvas.height = Math.round(h * dpr);
  }
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, w, h);
  const root = document.documentElement.dataset;
  const dark = root.theme === "dark";
  const moving = props.state !== "idle" && !media.matches && root.reducedMotion !== "true";
  const audio = props.state === "speaking" || props.state === "listening";
  const speed = audio ? 2.8 : props.state === "writing" ? 1.8 : 0.8;
  const timePhase = moving ? (time * speed) / 1000 : 0;
  const level = audio ? Math.max(props.audioLevel, 0.18 + Math.sin(timePhase * 4) * 0.13) : 0;
  amplitude = moving ? amplitude * 0.76 + level * 0.24 : 0;
  const ink = ctx.createLinearGradient(0, 0, w, 0);
  const palette = dark
    ? ["#768afe", "#73ebff", "#8b99ff", "#f7b9ff", "#afa0ff", "#80dfff", "#938bff"]
    : ["#beb6ff", "#5bc8ff", "#3d52fa", "#da96ea", "#655cf9", "#9bbfff", "#968bff"];
  palette.forEach((color, i) => ink.addColorStop(i / (palette.length - 1), color));
  ctx.strokeStyle = ink;
  ctx.lineCap = "round";
  const steps = Math.min(320, Math.ceil(w / 3));
  for (let layer = 0; layer < 3; layer++) {
    const lanes = layer === 0 ? 28 : 14;
    for (let i = 0; i < lanes; i++) {
      const v = i / (lanes - 1) - 0.5;
      const phase = timePhase * (1 - layer * 0.13) + v * 1.45 + layer * 1.65;
      ctx.globalAlpha = (layer === 0 ? 0.3 : 0.13) * (dark ? 1.25 : 1);
      ctx.lineWidth = i % 3 === 0 ? h * 0.019 : h * 0.009;
      ctx.beginPath();
      for (let step = 0; step <= steps; step++) {
        const u = step / steps;
        const envelope = Math.sin(Math.PI * u);
        const signal = Math.sin(14 * u - phase + 2.4) + 0.22 * Math.sin(23 * u + phase);
        const depth = (0.23 - 0.04 * layer + amplitude * 0.09) * Math.pow(envelope, 1.3);
        const y = 0.5 + signal * depth + v * (0.12 + 0.1 * envelope) + (layer - 1) * 0.025;
        ctx.lineTo(u * w, y * h);
      }
      ctx.stroke();
    }
  }
  if (moving) animation = requestAnimationFrame(draw);
}
function refresh() {
  if (animation !== undefined) cancelAnimationFrame(animation);
  animation = requestAnimationFrame(draw);
}
onMounted(() => {
  media = matchMedia("(prefers-reduced-motion: reduce)");
  media.addEventListener("change", refresh);
  document.addEventListener("visibilitychange", refresh);
  theme = new MutationObserver(refresh);
  theme.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ["data-theme", "data-reduced-motion"],
  });
  resize = new ResizeObserver(refresh);
  if (canvasRef.value) resize.observe(canvasRef.value);
  refresh();
});
watch(() => [props.state, props.compact], refresh);
onBeforeUnmount(() => {
  if (animation !== undefined) cancelAnimationFrame(animation);
  media?.removeEventListener("change", refresh);
  document.removeEventListener("visibilitychange", refresh);
  theme?.disconnect();
  resize?.disconnect();
});
</script>

<template>
  <canvas
    ref="canvasRef"
    class="mind-wave"
    :class="{ 'is-compact': compact }"
    :data-phase="state"
    aria-hidden="true"
  />
</template>
