<script setup lang="ts">
import { useDesktopFormatters } from "@mistyberry/desktop-sdk";
import {
  formatTaskChipTime,
  isMcpProvenance,
  isTaskOverdue,
} from "../boardDomain";
import { t } from "../i18n";
import type { BoardTask, WidgetSummary } from "../types";

defineProps<{
  summary: WidgetSummary | null;
  state: "loading" | "ready" | "error";
  busy?: boolean;
  nowMs: number;
}>();

const emit = defineEmits<{
  openBoard: [];
  focusTask: [task: BoardTask];
  retry: [];
}>();

const boardIconUrl = `${import.meta.env.BASE_URL}icon.svg`;
const { locale, resolvedTimeZone } = useDesktopFormatters();
</script>

<template>
  <main class="board-widget" data-testid="board-widget">
    <header class="board-widget-header">
      <div class="board-widget-brand">
        <img
          :src="boardIconUrl"
          alt=""
          aria-hidden="true"
          width="18"
          height="18"
          class="board-widget-icon"
        />
        <strong>{{ t("widgetTitle") }}</strong>
      </div>
      <button type="button" class="button compact" @click="emit('openBoard')">
        <span>{{ t("widgetOpenApp") }}</span>
      </button>
    </header>

    <p v-if="state === 'loading' && !summary" class="board-widget-status" role="status">
      {{ t("widgetLoading") }}
    </p>

    <button
      v-else-if="state === 'error' && !summary"
      type="button"
      class="button compact"
      :disabled="busy"
      @click="emit('retry')"
    >
      {{ t("widgetRetry") }}
    </button>

    <template v-else-if="summary">
      <div class="board-widget-metrics tabular">
        <div class="widget-metric-pill">
          <span class="widget-metric-label">{{ t("widgetMetricTodo") }}</span>
          <strong>{{ summary.todoCount }}</strong>
        </div>
        <div class="widget-metric-pill" data-tone="accent">
          <span class="widget-metric-label">{{ t("widgetMetricInProgress") }}</span>
          <strong>{{ summary.inProgressCount }}</strong>
        </div>
        <div
          class="widget-metric-pill"
          :data-tone="summary.overdueCount > 0 ? 'danger' : 'neutral'"
        >
          <span class="widget-metric-label">{{ t("widgetMetricOverdue") }}</span>
          <strong>{{ summary.overdueCount }}</strong>
        </div>
      </div>

      <ul v-if="summary.focusTasks.length" class="board-widget-list">
        <li v-for="task in summary.focusTasks.slice(0, 4)" :key="task.taskId">
          <button
            type="button"
            class="board-widget-task"
            :data-widget-task-id="task.taskId"
            @click="emit('focusTask', task)"
          >
            <span
              class="widget-status-dot"
              :data-status="task.status"
              aria-hidden="true"
            />
            <span class="widget-task-title">{{ task.title }}</span>
            <span
              v-if="isMcpProvenance(task)"
              class="board-chip mono"
              data-tone="info"
            >
              MCP
            </span>
            <span
              v-if="task.dueAtMs"
              class="board-chip tabular"
              :data-tone="isTaskOverdue(task, nowMs) ? 'danger' : 'neutral'"
            >
              {{ formatTaskChipTime(task.dueAtMs, locale, resolvedTimeZone) }}
            </span>
          </button>
        </li>
      </ul>

      <p v-else class="board-widget-status">{{ t("widgetEmptyFocus") }}</p>
    </template>
  </main>
</template>

<style scoped>
.board-widget {
  display: flex;
  flex-direction: column;
  gap: 10px;
  width: 100%;
  height: 100%;
  padding: 12px 14px;
  box-sizing: border-box;
  overflow: hidden;
  background-color: var(--surface);
  color: var(--text);
}

.board-widget-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.board-widget-brand {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  color: var(--text-strong);
  font-size: 13px;
}

.board-widget-icon {
  display: block;
  width: 18px;
  height: 18px;
  flex: none;
  border-radius: 4px;
}

.board-widget-metrics {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 8px;
}

.widget-metric-pill {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  padding: 6px 10px;
  background-color: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.widget-metric-pill[data-tone="accent"] {
  background-color: var(--accent-subtle);
  border-color: var(--accent-border);
}

.widget-metric-pill[data-tone="danger"] {
  background-color: var(--danger-soft);
  border-color: color-mix(in srgb, var(--danger) 30%, transparent);
}

.widget-metric-pill[data-tone="danger"] strong {
  color: var(--danger);
}

.widget-metric-label {
  font-size: 12px;
  color: var(--text-muted);
  white-space: nowrap;
}

.widget-metric-pill strong {
  font-size: 14px;
  font-weight: 600;
  color: var(--text-strong);
}

.board-widget-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
  margin: 0;
  padding: 0;
  list-style: none;
  overflow-y: auto;
}

.board-widget-task {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  min-height: 30px;
  padding: 4px 8px;
  font-family: var(--font-sans);
  font-size: 12px;
  color: var(--text);
  text-align: left;
  background-color: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
}

.board-widget-task:hover {
  background-color: var(--control-hover);
  border-color: var(--accent-border);
}

.widget-status-dot {
  width: 8px;
  height: 8px;
  flex: none;
  background-color: var(--text-muted);
  border-radius: 999px;
}

.widget-status-dot[data-status="in_progress"] {
  background-color: var(--accent);
}

.widget-status-dot[data-status="blocked"] {
  background-color: var(--warning);
}

.widget-task-title {
  flex: 1 1 auto;
  min-width: 0;
  font-weight: 500;
  color: var(--text-strong);
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.board-widget-status {
  margin: auto 0;
  font-size: 12px;
  color: var(--text-muted);
}
</style>
