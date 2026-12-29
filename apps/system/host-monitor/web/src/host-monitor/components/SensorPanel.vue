<script setup lang="ts">
import type { HostMonitorSnapshot } from "../definitions/types";
import { formatBytes, formatPercent, formatTemperature } from "../helpers";
import { t } from "../i18n";
import type { TelemetryHistoryState } from "../telemetry";
import SvgTrendChart from "./SvgTrendChart.vue";

defineProps<{
  kind: "temperature" | "gpu";
  temperatures: NonNullable<HostMonitorSnapshot["sensors"]>["temperatures"];
  gpus: NonNullable<HostMonitorSnapshot["sensors"]>["gpus"];
  telemetry: TelemetryHistoryState;
}>();
</script>
<template>
  <template v-if="kind === 'temperature'">
    <header class="hm-perf-heading">
      <h2>{{ t("temperature") }}</h2>
      <span class="hm-perf-subtitle">{{ t("liveSensorReadings") }}</span>
    </header>
    <p v-if="!temperatures.length" class="hm-muted">{{ t("noTempSensors") }}</p>
    <div class="hm-temperature-grid">
      <section v-for="sensor in temperatures" :key="sensor.id" class="hm-sensor">
        <div class="hm-perf-header">
          <span>{{ sensor.label }}</span>
          <strong class="hm-num">{{ formatTemperature(sensor.celsius) }}</strong>
        </div>
        <SvgTrendChart
          :series="telemetry.temperatures[sensor.id] ?? []"
          :width="320"
          :height="70"
          variant="mini"
          tone="warning"
          :max-value="Math.max(100, sensor.celsius)"
          :aria-label="t('sensorTempTrendAria', { label: sensor.label })"
        />
      </section>
    </div>
  </template>
  <template v-else>
    <header class="hm-perf-heading">
      <h2>GPU</h2>
      <span class="hm-perf-subtitle">{{ t("gpuMissingMetricSubtitle") }}</span>
    </header>
    <p v-if="!gpus.length" class="hm-muted">{{ t("noGpusDetected") }}</p>
    <section v-for="gpu in gpus" :key="gpu.id" class="hm-sensor">
      <div class="hm-perf-header">
        <strong>{{ gpu.name }}</strong
        ><span class="hm-muted">{{ gpu.id }} · {{ gpu.driver || t("unknownDriver") }}</span>
      </div>
      <div class="hm-metrics-grid">
        <div class="hm-stat-block">
          <span class="hm-stat-label">{{ t("utilization") }}</span
          ><strong class="hm-stat-primary hm-num">{{
            formatPercent(gpu.utilizationPercent)
          }}</strong>
        </div>
        <div class="hm-stat-block">
          <span class="hm-stat-label">{{ t("gpuTemperature") }}</span
          ><strong class="hm-stat-primary hm-num">{{
            formatTemperature(gpu.temperatureCelsius)
          }}</strong>
        </div>
        <div class="hm-stat-block">
          <span class="hm-stat-label">{{ t("vramUsedTotal") }}</span
          ><strong class="hm-stat-value hm-num"
            >{{ formatBytes(gpu.memoryUsedBytes) }} /
            {{ formatBytes(gpu.memoryTotalBytes) }}</strong
          >
        </div>
      </div>
      <SvgTrendChart
        v-if="gpu.utilizationPercent != null"
        :series="telemetry.gpuUsage[gpu.id] ?? []"
        :height="120"
        tone="info"
        :top-left-label="t('gpuUtilTop')"
        top-right-label="100%"
        :aria-label="t('gpuUtilTrendAria')"
      />
      <SvgTrendChart
        v-if="gpu.temperatureCelsius != null"
        :series="telemetry.gpuTemperature[gpu.id] ?? []"
        :height="120"
        tone="warning"
        :top-left-label="t('gpuTemperature')"
        :max-value="Math.max(100, gpu.temperatureCelsius)"
        :aria-label="t('gpuTempTrendAria')"
      />
    </section>
  </template>
</template>
