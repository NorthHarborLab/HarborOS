<script setup lang="ts">
import type { HostMonitorSnapshot } from "../definitions/types";
import { formatBytes, formatPercent, formatTemperature } from "../helpers";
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
      <h2>温度</h2>
      <span class="hm-perf-subtitle">各传感器实时读数</span>
    </header>
    <p v-if="!temperatures.length" class="hm-muted">未检测到可读取的温度传感器</p>
    <div class="hm-temperature-grid">
      <section class="hm-sensor" v-for="sensor in temperatures" :key="sensor.id">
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
          :aria-label="sensor.label + ' 温度趋势'"
        />
      </section>
    </div>
  </template>
  <template v-else>
    <header class="hm-perf-heading">
      <h2>GPU</h2>
      <span class="hm-perf-subtitle">驱动未提供的指标显示为 —</span>
    </header>
    <p v-if="!gpus.length" class="hm-muted">未检测到可读取的 GPU 设备</p>
    <section class="hm-sensor" v-for="gpu in gpus" :key="gpu.id">
      <div class="hm-perf-header">
        <strong>{{ gpu.name }}</strong
        ><span class="hm-muted">{{ gpu.id }} · {{ gpu.driver || "未知驱动" }}</span>
      </div>
      <div class="hm-metrics-grid">
        <div class="hm-stat-block">
          <span class="hm-stat-label">利用率</span
          ><strong class="hm-stat-primary hm-num">{{
            formatPercent(gpu.utilizationPercent)
          }}</strong>
        </div>
        <div class="hm-stat-block">
          <span class="hm-stat-label">GPU 温度</span
          ><strong class="hm-stat-primary hm-num">{{
            formatTemperature(gpu.temperatureCelsius)
          }}</strong>
        </div>
        <div class="hm-stat-block">
          <span class="hm-stat-label">显存使用量 / 总量</span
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
        top-left-label="GPU 利用率"
        top-right-label="100%"
        aria-label="GPU 利用率趋势"
      />
      <SvgTrendChart
        v-if="gpu.temperatureCelsius != null"
        :series="telemetry.gpuTemperature[gpu.id] ?? []"
        :height="120"
        tone="warning"
        top-left-label="GPU 温度"
        :max-value="Math.max(100, gpu.temperatureCelsius)"
        aria-label="GPU 温度趋势"
      />
    </section>
  </template>
</template>
