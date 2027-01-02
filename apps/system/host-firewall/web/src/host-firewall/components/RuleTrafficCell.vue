<script setup lang="ts">
import type { DesktopHostFirewallRule } from "@mistyberry/desktop-sdk";
import { computed } from "vue";
import { formatBytes, formatPacketCount } from "../definitions/formatters";
import { formatRate, verdict, type TrafficSample } from "../definitions/traffic";
import type { FirewallRuleRow } from "../definitions/types";
const props = defineProps<{
  row: FirewallRuleRow;
  history: TrafficSample[];
  counter?: DesktopHostFirewallRule;
  active: boolean;
}>();
defineEmits<{ select: [] }>();
const values = computed(() =>
  props.history.map((point) => point.rules.get(props.row.id)?.bytes ?? 0),
);
const sparkline = computed(() => {
  const max = Math.max(...values.value, 1);
  return values.value
    .map((value, index) =>
      [(index * 100) / (values.value.length - 1), 21 - (18 * value) / max].join(","),
    )
    .join(" ");
});
const totals = computed(() =>
  props.counter
    ? `累计 ${formatPacketCount(props.counter.packets)} 包 · ${formatBytes(props.counter.bytes)}，点击查看趋势`
    : "等待采样",
);
</script>
<template>
  <span v-if="row.origin !== 'server'" class="hf-muted">待应用</span>
  <button
    v-else
    type="button"
    class="fw-rate"
    :data-kind="verdict(row.target)"
    :aria-pressed="active"
    :aria-label="'查看第 ' + row.index + ' 条规则的流量趋势，' + totals"
    @click="$emit('select')"
  >
    {{ values.length ? formatRate(values.at(-1) ?? 0) : "—" }}
    <svg
      v-if="values.length > 1"
      viewBox="0 0 100 24"
      preserveAspectRatio="none"
      aria-hidden="true"
    >
      <polyline
        :points="sparkline"
        stroke="currentColor"
        stroke-width="1.6"
        vector-effect="non-scaling-stroke"
        fill="none"
      />
    </svg>
  </button>
</template>
