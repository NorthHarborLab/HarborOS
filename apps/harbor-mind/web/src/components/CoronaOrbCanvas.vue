<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { VoiceVisualState } from "../types";

const props = defineProps<{
  state: VoiceVisualState;
  audioLevel: number;
  vitalFluxPercent: number;
  compact?: boolean;
  statusText: string;
}>();

const canvasRef = ref<HTMLCanvasElement | null>(null);
let rafId: number | null = null;
let phase = 0;
let reducedMotion = false;
let mediaQuery: MediaQueryList | null = null;

function readThemePalette(): {
  isLight: boolean;
  accentRgb: [number, number, number];
  amberRgb: [number, number, number];
  violetRgb: [number, number, number];
} {
  if (typeof document === "undefined") {
    return {
      isLight: false,
      accentRgb: [96, 205, 255],
      amberRgb: [255, 190, 107],
      violetRgb: [192, 132, 252],
    };
  }
  const isLight = document.documentElement.getAttribute("data-theme") === "light";
  return isLight
    ? {
        isLight: true,
        accentRgb: [0, 103, 192],
        amberRgb: [180, 83, 9],
        violetRgb: [124, 58, 237],
      }
    : {
        isLight: false,
        accentRgb: [96, 205, 255],
        amberRgb: [255, 190, 107],
        violetRgb: [192, 132, 252],
      };
}

function renderFrame(): void {
  const canvas = canvasRef.value;
  if (!canvas) return;
  const ctx = canvas.getContext("2d");
  if (!ctx) return;

  const dpr = typeof window !== "undefined" ? Math.min(2, window.devicePixelRatio || 1) : 1;
  const cssWidth = canvas.clientWidth || (props.compact ? 420 : 620);
  const cssHeight = props.compact ? 54 : 182;
  const targetW = Math.round(cssWidth * dpr);
  const targetH = Math.round(cssHeight * dpr);
  if (canvas.width !== targetW || canvas.height !== targetH) {
    canvas.width = targetW;
    canvas.height = targetH;
  }

  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, cssWidth, cssHeight);

  const { isLight, accentRgb, amberRgb, violetRgb } = readThemePalette();
  const baseAmp =
    props.state === "speaking"
      ? 0.92
      : props.state === "listening"
        ? Math.max(0.45, props.audioLevel)
        : props.state === "thinking"
          ? 0.58
          : props.state === "prelude"
            ? 0.38
            : 0.16;

  const activeRgb =
    props.state === "listening" || props.state === "prelude"
      ? amberRgb
      : props.state === "thinking"
        ? violetRgb
        : accentRgb;

  const cx = cssWidth / 2;
  const cy = cssHeight / 2;

  if (props.compact) {
    const barCount = 32;
    const spacing = Math.min(11, (cssWidth - 32) / barCount);
    const startX = cx - ((barCount - 1) * spacing) / 2;
    for (let i = 0; i < barCount; i += 1) {
      const dist = Math.abs(i - (barCount - 1) / 2) / (barCount / 2);
      const env = Math.max(0.15, 1 - dist * 0.78);
      const wave = reducedMotion
        ? 0.45
        : Math.abs(Math.sin(phase * 2.4 + i * 0.45)) * 0.7 +
          Math.abs(Math.cos(phase * 1.6 - i * 0.3)) * 0.3;
      const h = Math.max(4, env * (6 + baseAmp * 32 * wave));
      const rgb = i % 4 === 0 ? amberRgb : activeRgb;
      ctx.fillStyle = `rgba(${rgb[0]}, ${rgb[1]}, ${rgb[2]}, ${isLight ? 0.78 : 0.86})`;
      ctx.fillRect(startX + i * spacing - 1.5, cy - h / 2, 3, h);
    }
  } else {
    // Radial Corona Halo
    const halo = ctx.createRadialGradient(cx, cy, 8, cx, cy, 86);
    halo.addColorStop(0, `rgba(${activeRgb[0]}, ${activeRgb[1]}, ${activeRgb[2]}, ${isLight ? 0.22 : 0.34})`);
    halo.addColorStop(0.55, `rgba(${violetRgb[0]}, ${violetRgb[1]}, ${violetRgb[2]}, ${isLight ? 0.09 : 0.14})`);
    halo.addColorStop(1, "rgba(0, 0, 0, 0)");
    ctx.fillStyle = halo;
    ctx.beginPath();
    ctx.arc(cx, cy, 86, 0, Math.PI * 2);
    ctx.fill();

    // Precision Polar Rings
    const rings = [42, 62, 80];
    rings.forEach((r, idx) => {
      ctx.beginPath();
      ctx.setLineDash(idx === 1 ? [3, 5] : []);
      ctx.arc(cx, cy, r, 0, Math.PI * 2);
      ctx.strokeStyle = isLight ? "rgba(0, 103, 192, 0.14)" : "rgba(255, 255, 255, 0.09)";
      ctx.lineWidth = 1;
      ctx.stroke();
    });
    ctx.setLineDash([]);

    // 4 Multi-Harmonic Ferrofluid Acoustic Filaments
    const layerColors = [activeRgb, violetRgb, amberRgb, accentRgb];
    for (let layer = 0; layer < 4; layer += 1) {
      const col = layerColors[layer] ?? accentRgb;
      const baseR = 34 + layer * 6.5;
      ctx.beginPath();
      for (let a = 0; a <= Math.PI * 2 + 0.04; a += 0.04) {
        const dyn = reducedMotion
          ? Math.sin(a * (4 + layer * 2)) * 3
          : Math.sin(a * (4 + layer * 2) + phase * (1.7 + layer * 0.45)) * (3 + baseAmp * (11 - layer * 1.8)) +
            Math.cos(a * (3 + layer) - phase * 2.1) * (1.8 + baseAmp * 5.2);
        const r = baseR + dyn;
        const x = cx + Math.cos(a) * r;
        const y = cy + Math.sin(a) * r;
        if (a === 0) ctx.moveTo(x, y);
        else ctx.lineTo(x, y);
      }
      ctx.closePath();
      ctx.strokeStyle = `rgba(${col[0]}, ${col[1]}, ${col[2]}, ${0.88 - layer * 0.16})`;
      ctx.lineWidth = layer === 0 ? 2.2 : 1.35;
      ctx.stroke();
    }

    // Orbital Corona Particles
    const particleCount = Math.max(18, Math.round((props.vitalFluxPercent / 100) * 44));
    for (let i = 0; i < particleCount; i += 1) {
      const a = (i / particleCount) * Math.PI * 2 + (reducedMotion ? 0 : phase * 0.28 * (i % 2 === 0 ? 1 : -1));
      const r = 30 + ((i * 17) % 44) + (reducedMotion ? 0 : Math.sin(phase * 1.9 + i) * (2 + baseAmp * 6));
      const px = cx + Math.cos(a) * r;
      const py = cy + Math.sin(a) * r;
      const pCol = i % 5 === 0 ? amberRgb : activeRgb;
      ctx.fillStyle = `rgba(${pCol[0]}, ${pCol[1]}, ${pCol[2]}, 0.85)`;
      ctx.beginPath();
      ctx.arc(px, py, i % 4 === 0 ? 2.1 : 1.3, 0, Math.PI * 2);
      ctx.fill();
    }

    // Left & Right Symmetric FFT Wings
    const wingBars = Math.min(15, Math.max(6, Math.floor((cssWidth / 2 - 110) / 9)));
    for (const side of [-1, 1]) {
      for (let b = 0; b < wingBars; b += 1) {
        const x = cx + side * (98 + b * 8.5);
        const wave = reducedMotion
          ? 0.35
          : Math.abs(Math.sin(phase * 2.8 + b * 0.48)) * Math.exp(-b * 0.065);
        const barHalf = Math.max(2.5, (4 + baseAmp * 26) * wave);
        const wCol = b < 5 ? activeRgb : violetRgb;
        ctx.fillStyle = `rgba(${wCol[0]}, ${wCol[1]}, ${wCol[2]}, ${isLight ? 0.68 : 0.76})`;
        ctx.fillRect(x - 1.5, cy - barHalf, 3, barHalf * 2);
      }
    }
  }

  if (!reducedMotion && typeof window !== "undefined" && !document.hidden) {
    phase += 0.036;
    rafId = window.requestAnimationFrame(renderFrame);
  } else {
    rafId = null;
  }
}

function restartLoop(): void {
  if (rafId !== null && typeof window !== "undefined") {
    window.cancelAnimationFrame(rafId);
    rafId = null;
  }
  renderFrame();
}

function onVisibilityChange(): void {
  if (typeof document !== "undefined" && !document.hidden) {
    restartLoop();
  }
}

onMounted(() => {
  if (typeof window !== "undefined") {
    mediaQuery = window.matchMedia("(prefers-reduced-motion: reduce)");
    reducedMotion = mediaQuery.matches;
    mediaQuery.addEventListener("change", (ev) => {
      reducedMotion = ev.matches;
      restartLoop();
    });
    document.addEventListener("visibilitychange", onVisibilityChange);
  }
  restartLoop();
});

watch(
  () => [props.state, props.compact, props.vitalFluxPercent],
  () => {
    if (rafId === null) {
      restartLoop();
    }
  },
);

onBeforeUnmount(() => {
  if (rafId !== null && typeof window !== "undefined") {
    window.cancelAnimationFrame(rafId);
    rafId = null;
  }
  if (typeof document !== "undefined") {
    document.removeEventListener("visibilitychange", onVisibilityChange);
  }
});
</script>

<template>
  <div class="corona-orb-stage" :class="{ 'is-compact': compact }" role="img" :aria-label="statusText">
    <canvas ref="canvasRef" class="corona-canvas" />
    <div class="corona-caption">
      <span class="corona-dot" :data-state="state" />
      <span>{{ statusText }}</span>
    </div>
  </div>
</template>
