<script setup lang="ts">
import { FilterX, GlobeLock, ServerCog } from "lucide-vue-next";
import type { DesktopHostPortsSummary } from "../definitions/types";

defineProps<{
  summary: DesktopHostPortsSummary;
  displayedCount: number;
  hasActiveFilters: boolean;
  hostAgentConnected: boolean;
  canPreview: boolean;
  previewOrigin: string;
}>();

const emit = defineEmits<{
  "reset-filters": [];
}>();
</script>

<template>
  <section
    class="hp-metrics-strip"
    aria-label="宿主机监听端口指标摘要"
    data-testid="ports-metrics-strip"
  >
    <div class="hp-metrics-group hp-num">
      <div class="hp-metric-item">
        <span class="hp-metric-label">总监听数</span>
        <strong class="hp-metric-value">{{ summary.total }}</strong>
      </div>
      <span class="hp-metric-divider" aria-hidden="true" />
      <div class="hp-metric-item">
        <span class="hp-metric-label">TCP 监听</span>
        <strong class="hp-metric-value" data-tone="accent">{{ summary.tcpCount }}</strong>
      </div>
      <span class="hp-metric-divider" aria-hidden="true" />
      <div class="hp-metric-item">
        <span class="hp-metric-label">UDP 绑定</span>
        <strong class="hp-metric-value">{{ summary.udpCount }}</strong>
      </div>
      <span class="hp-metric-divider" aria-hidden="true" />
      <div class="hp-metric-item">
        <span class="hp-metric-label">全网卡暴露</span>
        <strong
          class="hp-metric-value"
          :data-tone="summary.publicCount > 0 ? 'warning' : 'neutral'"
        >
          {{ summary.publicCount }}
        </strong>
      </div>
      <span class="hp-metric-divider" aria-hidden="true" />
      <div class="hp-metric-item">
        <span class="hp-metric-label">仅本机回环</span>
        <strong class="hp-metric-value" data-tone="success">{{ summary.loopbackCount }}</strong>
      </div>

      <template v-if="hasActiveFilters">
        <span class="hp-metric-divider" aria-hidden="true" />
        <span class="hp-filter-hit-note">
          当前命中 <strong>{{ displayedCount }}</strong> 项
        </span>
        <button
          type="button"
          class="hp-reset-filter-link"
          data-testid="reset-all-filters"
          @click="emit('reset-filters')"
        >
          <FilterX :size="14" />
          <span>重置筛选</span>
        </button>
      </template>
    </div>

    <div class="hp-metrics-badges">
      <span class="hp-status-badge" :data-tone="hostAgentConnected ? 'success' : 'warning'">
        <ServerCog :size="14" />
        <span>{{
          hostAgentConnected ? "mistyberry-host-agent 已连接" : "未连接 mistyberry-host-agent"
        }}</span>
      </span>

      <span
        class="hp-status-badge hp-mono"
        :data-tone="canPreview && previewOrigin ? 'info' : 'neutral'"
        data-testid="preview-origin-badge"
      >
        <GlobeLock :size="14" />
        <span>预览源 {{ previewOrigin || ":8082" }}</span>
        <strong class="hp-badge-state">{{ canPreview ? "已就绪" : "只读" }}</strong>
      </span>
    </div>
  </section>
</template>
