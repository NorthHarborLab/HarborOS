<script setup lang="ts">
import { computed } from "vue";
import type { CliQuotaTone, CompassQuotaTone } from "../definitions/costPresentation";

const props = withDefaults(
  defineProps<{
    ariaLabel?: string;
    compassTone?: CompassQuotaTone;
    fillPercent?: number;
    inactive?: boolean;
    percent: number;
    size?: "compact" | "detail";
    sublabel?: string;
    tone?: CliQuotaTone;
    valueText: string;
  }>(),
  {
    ariaLabel: "CLI 余量圆环",
    compassTone: undefined,
    fillPercent: undefined,
    inactive: false,
    size: "compact",
    sublabel: "实际剩余",
    tone: "positive",
  },
);

const CX = 60;
const CY = 60;
const RADIUS = 50;
const CIRCUMFERENCE = 2 * Math.PI * RADIUS;

const resolvedTone = computed<CompassQuotaTone | CliQuotaTone>(
  () => props.compassTone ?? props.tone ?? "green",
);

const clampedRemaining = computed(() => {
  if (!Number.isFinite(props.percent)) return 0;
  return Math.max(0, Math.min(100, props.percent));
});

const clampedFill = computed(() => {
  const source = props.fillPercent ?? props.percent;
  if (!Number.isFinite(source)) return 0;
  return Math.max(0, Math.min(100, source));
});

const dashOffset = computed(() => {
  if (props.inactive) return CIRCUMFERENCE;
  return Number((CIRCUMFERENCE * (1 - clampedFill.value / 100)).toFixed(2));
});

const splitValue = computed(() => {
  if (!props.valueText.endsWith("%")) {
    return { main: props.valueText, unit: "" };
  }
  return {
    main: props.valueText.slice(0, -1),
    unit: "%",
  };
});
</script>

<template>
  <div
    class="quota-gauge-dial"
    :class="[`size-${size}`, { inactive }]"
    :data-tone="resolvedTone"
    role="meter"
    :aria-label="ariaLabel"
    :aria-valuemin="0"
    :aria-valuemax="100"
    :aria-valuenow="inactive ? undefined : Math.round(clampedRemaining * 10) / 10"
    :aria-valuetext="valueText"
  >
    <svg viewBox="0 0 120 120" class="gauge-svg" aria-hidden="true">
      <circle :cx="CX" :cy="CY" :r="RADIUS" class="gauge-track" />
      <circle
        v-if="!inactive && clampedFill > 0"
        :cx="CX"
        :cy="CY"
        :r="RADIUS"
        class="gauge-ring-fill"
        :transform="`rotate(-90 ${CX} ${CY})`"
        :stroke-dasharray="CIRCUMFERENCE.toFixed(2)"
        :stroke-dashoffset="dashOffset"
      />
    </svg>
    <div class="gauge-center-copy">
      <div class="gauge-value-line tabular-nums">
        <span class="gauge-main-num">{{ splitValue.main }}</span
        ><span v-if="splitValue.unit" class="gauge-unit">{{ splitValue.unit }}</span>
      </div>
      <div v-if="sublabel" class="gauge-sublabel">{{ sublabel }}</div>
    </div>
  </div>
</template>

<style scoped>
:global(:root) {
  --compass-cyan: rgb(0 120 136);
  --compass-green: rgb(67 131 46);
  --compass-blue: rgb(54 100 201);
  --compass-yellow: rgb(155 112 0);
  --compass-orange: rgb(182 76 28);
  --compass-red: rgb(186 53 76);
  --compass-neutral: var(--text-muted);
}
:global(:root[data-theme="dark"]) {
  --compass-cyan: rgb(87 202 214);
  --compass-green: rgb(138 201 95);
  --compass-blue: rgb(131 169 255);
  --compass-yellow: rgb(232 190 86);
  --compass-orange: rgb(246 153 97);
  --compass-red: rgb(255 130 146);
  --compass-neutral: var(--text-muted);
}

.quota-gauge-dial {
  --gauge-color: var(--compass-green);
  container-type: inline-size;
  position: relative;
  width: min(100%, 140px);
  height: min(100%, 140px);
  width: min(100cqi, 100cqh, 152px);
  height: min(100cqi, 100cqh, 152px);
  min-width: 48px;
  min-height: 48px;
  aspect-ratio: 1;
  flex: none;
  display: inline-grid;
  place-items: center;
}
.quota-gauge-dial.size-detail {
  width: 108px;
  height: 108px;
}

.quota-gauge-dial[data-tone="cyan"] {
  --gauge-color: var(--compass-cyan);
}
.quota-gauge-dial[data-tone="green"],
.quota-gauge-dial[data-tone="positive"] {
  --gauge-color: var(--compass-green);
}
.quota-gauge-dial[data-tone="blue"] {
  --gauge-color: var(--compass-blue);
}
.quota-gauge-dial[data-tone="yellow"] {
  --gauge-color: var(--compass-yellow);
}
.quota-gauge-dial[data-tone="orange"],
.quota-gauge-dial[data-tone="warning"] {
  --gauge-color: var(--compass-orange);
}
.quota-gauge-dial[data-tone="red"],
.quota-gauge-dial[data-tone="danger"] {
  --gauge-color: var(--compass-red);
}
.quota-gauge-dial[data-tone="neutral"],
.quota-gauge-dial[data-tone="muted"] {
  --gauge-color: var(--compass-neutral);
}

.gauge-svg {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
  display: block;
}
.gauge-track {
  fill: none;
  stroke: var(--border);
  stroke: color-mix(in srgb, var(--gauge-color) 18%, var(--border));
  stroke-width: 10.5;
}
.quota-gauge-dial.inactive .gauge-track {
  stroke: var(--border);
  stroke: color-mix(in srgb, var(--text-muted) 22%, transparent);
  stroke-dasharray: 5 5;
}
.gauge-ring-fill {
  fill: none;
  stroke: var(--gauge-color);
  stroke-width: 10.5;
  stroke-linecap: butt;
  transition:
    stroke-dashoffset 240ms cubic-bezier(0.22, 1, 0.36, 1),
    stroke 180ms ease;
}

.gauge-center-copy {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  text-align: center;
  padding: 0 13%;
  pointer-events: none;
}
.gauge-value-line {
  color: var(--text-strong);
  font-size: clamp(10.5px, 19.5cqi, 26px);
  font-weight: 740;
  line-height: 1.05;
  letter-spacing: -0.02em;
  white-space: nowrap;
}
.quota-gauge-dial.inactive .gauge-value-line {
  color: var(--text-muted);
  font-size: clamp(11px, 16cqi, 16px);
  font-weight: 600;
}
.gauge-unit {
  font-size: 0.56em;
  font-weight: 650;
  margin-inline-start: 1px;
  color: var(--text-muted);
}
.gauge-sublabel {
  margin-top: 2px;
  color: var(--text-muted);
  font-size: clamp(8.5px, 10.5cqi, 11.5px);
  line-height: 1.1;
  white-space: nowrap;
}
@container (max-width: 68px) {
  .gauge-sublabel {
    display: none;
  }
}

@media (prefers-reduced-motion: reduce) {
  .gauge-ring-fill {
    transition: none !important;
  }
}
</style>
