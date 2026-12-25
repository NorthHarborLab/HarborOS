<script setup lang="ts">
import { RefreshCw, Server } from "lucide-vue-next";
import type {
  AggregatedSystemStatus,
  AggregatedModuleStatus,
} from "../definitions/foundationModules";

defineProps<{ aggregated?: AggregatedSystemStatus; loading: boolean; checkedAt: string }>();
defineEmits<{ refresh: [] }>();

function stateLabel(service: AggregatedModuleStatus) {
  if (!service.reported) return "未上报";
  return service.ready ? "正常" : "未就绪";
}
</script>
<template>
  <section
    class="info-pane"
    id="panel-status"
    data-testid="panel-status"
    role="tabpanel"
    aria-labelledby="tab-status"
  >
    <header class="context-toolbar">
      <div class="toolbar-meta">
        <span>单体宿主 10 个内嵌基础模块实时运行状态</span>
        <span v-if="checkedAt" class="checked-time">上次检查：{{ checkedAt }}</span>
      </div>
      <button
        type="button"
        class="button secondary"
        data-testid="refresh-system-status"
        :disabled="loading"
        @click="$emit('refresh')"
      >
        <RefreshCw :size="14" :stroke-width="1.75" aria-hidden="true" />刷新
      </button>
    </header>
    <section v-if="aggregated" class="status-body">
      <div class="status-summary" aria-live="polite" :class="{ healthy: aggregated.ready }">
        <span class="status-dot" />
        <div class="summary-copy">
          <strong>{{
            aggregated.ready ? "全部内嵌基础模块运行正常" : "部分内嵌基础模块尚未就绪"
          }}</strong>
          <small>
            基础模块就绪 {{ aggregated.foundationReadyCount }} / {{ aggregated.foundationTotal }}
            <template v-if="aggregated.degradedCount > 0">
              · 待恢复 {{ aggregated.degradedCount }} 项
            </template>
          </small>
        </div>
        <span class="summary-counter" data-testid="foundation-ready-counter">
          {{ aggregated.foundationReadyCount }} / {{ aggregated.foundationTotal }}
        </span>
      </div>
      <div class="service-grid">
        <article
          v-for="service in aggregated.modules"
          :key="service.appId"
          :data-testid="`module-card-${service.appId}`"
        >
          <Server :size="16" class="module-icon" :stroke-width="1.75" aria-hidden="true" />
          <div class="module-info">
            <div class="module-header">
              <b>{{ service.name }}</b>
              <strong :class="{ ready: service.ready }">{{ stateLabel(service) }}</strong>
            </div>
            <small class="module-summary">{{ service.summary }}</small>
            <small class="service-app-id">模块标识：{{ service.appId }}</small>
            <small v-if="!service.ready" class="recovery-hint">{{ service.recoveryHint }}</small>
          </div>
        </article>
      </div>
    </section>
    <div v-else class="empty-state">
      {{ loading ? "正在读取内嵌基础模块状态…" : "暂时无法读取服务状态" }}
    </div>
  </section>
</template>
