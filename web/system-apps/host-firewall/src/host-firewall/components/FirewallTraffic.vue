<script setup lang="ts">
import { formatDesktopTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { Ban, CircleCheck, Pause, Play, X } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { verdict, formatRate, windowMs, type TrafficSample } from "../definitions/traffic";
import type { FirewallRuleRow } from "../definitions/types";

const props = defineProps<{
  history: TrafficSample[];
  selected?: FirewallRuleRow;
  chain: string;
  paused: boolean;
  failed: boolean;
  changed: boolean;
  available: boolean;
}>();
const emit = defineEmits<{ clear: []; pause: [] }>();
const hovered = ref<number>();
const span = ref(windowMs);
const visiblePoints = computed(() =>
  props.history.filter((p) => (last.value?.time ?? p.time) - p.time <= span.value),
);
const tickLabels = computed(() =>
  Array.from({ length: 7 }, (_, i) => ((6 - i) * span.value) / 6000),
);
watch(
  () => props.history,
  () => {
    hovered.value = undefined;
  },
);
const last = computed(() => props.history.at(-1));
const point = computed(() => props.history.find((p) => p.time === hovered.value) ?? last.value);
const series = computed(() => {
  const selected = props.selected;
  const lines = selected
    ? [{ name: "当前规则", tone: "selected", get: (p: TrafficSample) => p.rules.get(selected.id) }]
    : [
        { name: "放行", tone: "allow", get: (p: TrafficSample) => p.allow },
        { name: "禁行", tone: "block", get: (p: TrafficSample) => p.block },
      ];
  return lines.map((line) => ({
    ...line,
    rate: point.value && line.get(point.value),
    values: visiblePoints.value.map((p) => ({ x: position(p), y: line.get(p)?.bytes ?? 0 })),
  }));
});
const peak = computed(() => Math.max(4, ...series.value.flatMap((s) => s.values.map((v) => v.y))));
const levels = [0, 1, 2, 3, 4];
function position(p: TrafficSample) {
  return 1000 * (1 - ((last.value?.time ?? p.time) - p.time) / span.value);
}
const traces = computed(() =>
  series.value.map((s) => ({
    ...s,
    points: s.values.map((v) => [v.x, 94 - (88 * v.y) / peak.value].join(",")).join(" "),
  })),
);
function inspect(event: PointerEvent) {
  const rect = (event.currentTarget as SVGElement).getBoundingClientRect();
  const x = ((event.clientX - rect.left) / rect.width) * 1000;
  hovered.value = visiblePoints.value.reduce<TrafficSample | undefined>(
    (best, p) => (!best || Math.abs(position(p) - x) < Math.abs(position(best) - x) ? p : best),
    undefined,
  )?.time;
}
const share = computed(() => {
  if (!point.value || !props.selected) return "";
  const kind = verdict(props.selected.target);
  if (kind === "other") return "";
  const total = point.value[kind].bytes;
  const bytes = point.value.rules.get(props.selected.id)?.bytes;
  if (!total || bytes === undefined) return "";
  return `占本链${kind === "allow" ? "放行" : "禁行"}规则的 ${((100 * bytes) / total).toFixed(1)}%`;
});
const hint = computed(() => {
  if (props.changed) return "宿主机配置已变化，请刷新规则";
  if (!props.available) return "暂无可用的规则计数";
  if (props.failed) return "读取失败，正在重试";
  if (!last.value) return props.paused ? "采样已暂停" : "正在采集规则计数…";
  return "";
});
</script>
<template>
  <section class="fw-chart" aria-label="已生效规则流量趋势">
    <div class="fw-line">
      <h2>{{ chain }}命中流量</h2>
      <button
        v-if="selected"
        type="button"
        class="fw-focus"
        @click="emit('clear')"
        aria-description="返回整条链"
      >
        <span>#{{ selected.index }} {{ selected.comment || selected.humanSummary }}</span>
        <X :size="14" />
      </button>
      <small v-else-if="point && hovered" class="hf-muted">{{
        formatDesktopTime(point.time)
      }}</small>
      <span v-if="share" class="hf-muted">{{ share }}</span>
      <span class="fw-spacer" />
      <small v-if="paused" class="hf-muted">已暂停</small>
      <select
        v-model.number="span"
        class="fw-span"
        aria-label="趋势时间范围"
        @change="hovered = undefined"
      >
        <option :value="60000">近 60 秒</option>
        <option :value="30000">近 30 秒</option>
      </select>
      <button
        class="fw-icon"
        type="button"
        :disabled="changed || !available"
        :aria-label="paused ? '继续采样' : '暂停采样'"
        @click="emit('pause')"
      >
        <Play v-if="paused" :size="14" /><Pause v-else :size="14" />
      </button>
    </div>
    <div class="fw-plot">
      <div class="fw-legend">
        <div v-for="line in traces" :key="line.name" :data-kind="line.tone">
          <span
            ><CircleCheck v-if="line.tone === 'allow'" :size="16" /><Ban
              v-if="line.tone === 'block'"
              :size="16"
            />{{ line.name }}</span
          >
          <strong>{{ line.rate ? formatRate(line.rate.bytes) : "—" }}</strong>
          <small v-if="line.rate && selected"
            >{{
              line.rate.packets.toLocaleString(undefined, { maximumFractionDigits: 1 })
            }}
            包/s</small
          >
        </div>
      </div>
      <div class="fw-scale">
        <span v-for="n in levels" :key="n">{{ formatRate((peak * (4 - n)) / 4) }}</span>
      </div>
      <div class="fw-graph">
        <svg
          viewBox="0 0 1000 100"
          preserveAspectRatio="none"
          role="img"
          aria-label="每秒命中字节数"
          @pointermove="inspect"
          @pointerleave="hovered = undefined"
        >
          <line
            v-for="n in levels"
            :key="n"
            x1="0"
            x2="1000"
            :y1="6 + n * 22"
            :y2="6 + n * 22"
            stroke="var(--border)"
            stroke-dasharray="4 4"
            vector-effect="non-scaling-stroke"
          />
          <line
            v-if="point"
            :x1="position(point)"
            :x2="position(point)"
            y1="0"
            y2="100"
            stroke="var(--border-strong)"
            vector-effect="non-scaling-stroke"
          />
          <g v-for="line in traces" :key="line.tone" :data-kind="line.tone">
            <polygon
              v-if="line.values.length"
              :points="line.values[0]?.x + ',94 ' + line.points + ' 1000,94'"
              fill="currentColor"
              opacity=".08"
            />
            <circle
              v-if="point && line.rate"
              :cx="position(point)"
              :cy="94 - (88 * line.rate.bytes) / peak"
              r="2.8"
              fill="currentColor"
            />
            <polyline
              :points="line.points"
              stroke="currentColor"
              stroke-width="2"
              stroke-linejoin="round"
              vector-effect="non-scaling-stroke"
              fill="none"
            />
          </g>
        </svg>
        <span v-if="hint" class="fw-graph-hint" role="status">{{ hint }}</span>
        <div class="fw-axis">
          <span v-for="tick in tickLabels" :key="tick">{{ tick ? tick + " 秒前" : "现在" }}</span>
        </div>
      </div>
    </div>
  </section>
</template>
