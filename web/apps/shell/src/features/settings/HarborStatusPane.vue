<script setup lang="ts">
import { computed } from "vue";
import { RefreshCw, Server } from "lucide-vue-next";
import { getShellLabels, isEnglish } from "./i18n";
import type { AggregatedKernelStatus, SupportedLocale } from "./types";

const props = defineProps<{
  status?: AggregatedKernelStatus;
  loading: boolean;
  checkedAt: string;
  error: string;
  locale: SupportedLocale;
}>();

const emit = defineEmits<{ refresh: [] }>();
const en = computed(() => isEnglish(props.locale));
const labels = computed(() => getShellLabels(props.locale));
</script>

<template>
  <section
    id="settings-panel-status"
    class="settings-pane"
    role="tabpanel"
    aria-labelledby="settings-tab-status"
    data-testid="settings-panel-status"
  >
    <header class="pane-header">
      <div>
        <h2>{{ labels.tabs.status }}</h2>
        <p>
          {{
            en
              ? "Live health status of all 8 MistyBerry microkernel subsystems."
              : "微内核 8 个基础子系统实时运行状态"
          }}
          <span v-if="checkedAt" class="checked-time">
            · {{ en ? `Checked ${checkedAt}` : `上次检查：${checkedAt}` }}
          </span>
        </p>
      </div>
      <button
        type="button"
        class="btn secondary"
        data-testid="settings-refresh-status"
        :disabled="loading"
        @click="emit('refresh')"
      >
        <RefreshCw :size="14" />{{ labels.refresh }}
      </button>
    </header>

    <div v-if="error" class="pane-alert error" role="alert">{{ error }}</div>

    <div v-if="status" class="status-body">
      <div class="status-summary" :class="{ healthy: status.ready }" aria-live="polite">
        <span class="status-dot" />
        <div class="summary-copy">
          <strong>{{
            status.ready
              ? en
                ? "All microkernel subsystems are healthy"
                : "全部微内核子系统运行正常"
              : en
                ? "Some subsystems require attention"
                : "部分子系统尚未就绪"
          }}</strong>
          <small>
            {{
              en
                ? `Subsystems ready ${status.readyCount} / ${status.total}`
                : `基础子系统就绪 ${status.readyCount} / ${status.total}`
            }}
            <template v-if="status.degradedCount > 0">
              · {{ en ? `${status.degradedCount} degraded` : `待恢复 ${status.degradedCount} 项` }}
            </template>
          </small>
        </div>
        <span class="summary-counter" data-testid="settings-status-counter">
          {{ status.readyCount }} / {{ status.total }}
        </span>
      </div>

      <div class="service-grid">
        <article
          v-for="item in status.subsystems"
          :key="item.id"
          class="module-card"
          :data-testid="`settings-subsystem-${item.id}`"
        >
          <Server :size="16" class="module-icon" aria-hidden="true" />
          <div class="module-info">
            <div class="module-header">
              <b>{{ item.name }}</b>
              <strong :class="{ ready: item.ready }">
                {{
                  item.ready
                    ? en
                      ? "Healthy"
                      : "正常"
                    : en
                      ? "Degraded"
                      : "未就绪"
                }}
              </strong>
            </div>
            <small class="module-summary">{{ item.summary }}</small>
            <small class="module-id">{{ item.id }}</small>
            <small v-if="!item.ready" class="recovery-hint">{{ item.recoveryHint }}</small>
          </div>
        </article>
      </div>
    </div>
    <div v-else class="empty-state">
      {{
        loading
          ? en
            ? "Loading microkernel status…"
            : "正在读取微内核子系统状态…"
          : en
            ? "Unable to load service status"
            : "暂时无法读取服务状态"
      }}
    </div>
  </section>
</template>

<style scoped>
.settings-pane {
  display: flex;
  flex-direction: column;
  gap: 16px;
  min-height: 100%;
}
.pane-header {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
}
.pane-header h2 {
  margin: 0;
  color: var(--text-strong);
  font-size: 18px;
  font-weight: 600;
}
.pane-header p {
  margin: 4px 0 0;
  color: var(--text-muted);
  font-size: 13px;
}
.checked-time {
  font-variant-numeric: tabular-nums;
}
.btn {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 32px;
  padding: 0 12px;
  border-radius: 4px;
  border: 1px solid var(--border-strong);
  background: var(--control);
  color: var(--text);
  font-size: 13px;
  cursor: pointer;
  flex: none;
}
.btn.secondary:hover:not(:disabled) {
  background: var(--control-hover);
}
.btn:disabled {
  opacity: 0.55;
  cursor: default;
}
.pane-alert.error {
  padding: 10px 12px;
  border-radius: 6px;
  color: var(--danger);
  background: var(--danger-subtle);
  border: 1px solid var(--danger-border);
  font-size: 13px;
}
.status-body {
  display: grid;
  gap: 14px;
}
.status-summary {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 14px 16px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--surface-subtle);
}
.status-dot {
  width: 10px;
  height: 10px;
  border-radius: 999px;
  background: var(--danger);
  flex: none;
}
.status-summary.healthy .status-dot {
  background: #107c10;
}
.summary-copy {
  display: grid;
  gap: 2px;
  flex: 1;
  min-width: 0;
}
.summary-copy strong {
  color: var(--text-strong);
  font-size: 14px;
}
.summary-copy small {
  color: var(--text-muted);
  font-size: 12px;
}
.summary-counter {
  color: var(--accent-text);
  background: var(--accent-soft);
  padding: 4px 10px;
  border-radius: 999px;
  font-size: 13px;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.service-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
}
.module-card {
  display: flex;
  align-items: flex-start;
  gap: 10px;
  padding: 12px 14px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--surface-subtle);
}
.module-icon {
  margin-top: 2px;
  color: var(--accent-text);
  flex: none;
}
.module-info {
  display: grid;
  gap: 3px;
  min-width: 0;
  flex: 1;
}
.module-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}
.module-header b {
  color: var(--text-strong);
  font-size: 13px;
  font-weight: 600;
}
.module-header strong {
  font-size: 12px;
  color: var(--danger);
}
.module-header strong.ready {
  color: #107c10;
}
.module-summary {
  color: var(--text-muted);
  font-size: 12px;
  line-height: 1.4;
}
.module-id {
  color: var(--text-subtle);
  font-family: var(--font-mono);
  font-size: 11px;
}
.recovery-hint {
  color: var(--danger);
  font-size: 12px;
}
.empty-state {
  padding: 32px;
  text-align: center;
  color: var(--text-muted);
  font-size: 13px;
}
@media (max-width: 720px) {
  .service-grid {
    grid-template-columns: 1fr;
  }
}
</style>
