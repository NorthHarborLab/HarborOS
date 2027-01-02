<script setup lang="ts">
import {
  AppIcon,
  EmptyState,
  EnumTag,
  useDesktopFormatters,
  type DesktopEnumDictionaries,
} from "@mistyberry/desktop-sdk";
import { computed } from "vue";
import {
  formatDurationBadge,
  formatTaskChipTime,
  getMcpActor,
  isMcpProvenance,
  isTaskOverdue,
  resolveTaskSection,
} from "../boardDomain";
import { t } from "../i18n";
import type { BoardSection, BoardTask, TaskStatus } from "../types";

const props = defineProps<{
  tasks: readonly BoardTask[];
  totalCount: number;
  sections: readonly BoardSection[];
  dictionaries: DesktopEnumDictionaries;
  nowMs: number;
}>();

const emit = defineEmits<{
  openTask: [task: BoardTask];
  changeStatus: [task: BoardTask, nextStatus: TaskStatus];
  focusOnCanvas: [task: BoardTask];
  deleteTask: [task: BoardTask];
}>();

const { locale, resolvedTimeZone } = useDesktopFormatters();

const sectionNameById = computed(() => {
  const map = new Map<string, string>();
  for (const sec of props.sections) {
    map.set(sec.sectionId, sec.name);
  }
  return map;
});

function checklistDoneCount(task: BoardTask): number {
  return task.checklist.filter((c) => c.done).length;
}

function handleStatusSelect(task: BoardTask, event: Event) {
  const next = (event.target as HTMLSelectElement).value as TaskStatus;
  if (next && next !== task.status) {
    emit("changeStatus", task, next);
  }
}
</script>

<template>
  <div class="board-list-container">
    <div class="board-list-summary tabular">
      {{ t("listSummaryCount", { visible: tasks.length, total: totalCount }) }}
    </div>

    <div v-if="!tasks.length" class="board-list-empty">
      <EmptyState
        icon="lucide:list-todo"
        :title="t('emptyBoardTitle')"
        :description="t('emptyBoardDesc')"
      />
    </div>

    <div v-else class="board-table-wrap">
      <table class="board-table">
        <thead>
          <tr>
            <th>{{ t("colStatus") }}</th>
            <th>{{ t("colTitle") }}</th>
            <th>{{ t("colSwimlane") }}</th>
            <th>{{ t("colPriority") }}</th>
            <th>{{ t("colImages") }}</th>
            <th>{{ t("colChecklist") }}</th>
            <th>{{ t("colSchedule") }}</th>
            <th>{{ t("colActions") }}</th>
          </tr>
        </thead>
        <tbody>
          <tr
            v-for="task in tasks"
            :key="task.taskId"
            :data-list-task-id="task.taskId"
          >
            <td>
              <select
                class="list-status-select"
                :value="task.status"
                :aria-label="t('colStatus')"
                @change="handleStatusSelect(task, $event)"
              >
                <option value="todo">{{ t("statusTodo") }}</option>
                <option value="in_progress">{{ t("statusInProgress") }}</option>
                <option value="blocked">{{ t("statusBlocked") }}</option>
                <option value="done">{{ t("statusDone") }}</option>
                <option value="cancelled">{{ t("statusCancelled") }}</option>
              </select>
            </td>

            <td>
              <div class="list-title-cell">
                <div class="list-title-line">
                  <button
                    type="button"
                    class="list-title-btn"
                    :class="{ 'is-done': task.status === 'done' }"
                    @click="emit('openTask', task)"
                  >
                    {{ task.title }}
                  </button>
                  <span
                    v-if="isMcpProvenance(task)"
                    class="board-chip mono"
                    data-tone="info"
                    :title="t('taskMcpBadgeTitle', { actor: getMcpActor(task) ?? 'mcp' })"
                  >
                    MCP
                  </span>
                </div>
                <div v-if="task.tags.length" class="list-tags-line">
                  <span v-for="tag in task.tags" :key="tag" class="list-tag">
                    {{ tag }}
                  </span>
                </div>
              </div>
            </td>

            <td>
              <span class="board-chip">
                {{
                  (task.sectionId ? sectionNameById.get(task.sectionId) : undefined) ??
                  resolveTaskSection(task, sections)?.name ??
                  t("unassignedLane")
                }}
              </span>
            </td>

            <td>
              <EnumTag
                :dictionaries="dictionaries"
                dictionary="board.taskPriority"
                :value="task.priority"
                :unavailable-label="t('enumUnavailable')"
              />
            </td>

            <td class="tabular">
              <span v-if="task.images.length" class="board-chip" data-tone="accent">
                <AppIcon name="lucide:camera" :size="12" />
                <span>{{ task.images.length }}</span>
              </span>
              <span v-else class="list-muted-dash">—</span>
            </td>

            <td class="tabular">
              <span v-if="task.checklist.length" class="board-chip">
                {{ checklistDoneCount(task) }}/{{ task.checklist.length }}
              </span>
              <span v-else class="list-muted-dash">—</span>
            </td>

            <td>
              <div class="list-schedule-cell tabular">
                <span
                  v-if="task.dueAtMs"
                  class="board-chip"
                  :data-tone="isTaskOverdue(task, nowMs) ? 'danger' : 'neutral'"
                >
                  {{
                    isTaskOverdue(task, nowMs)
                      ? t("taskOverdueLabel", {
                          time: formatTaskChipTime(task.dueAtMs, locale, resolvedTimeZone),
                        })
                      : formatTaskChipTime(task.dueAtMs, locale, resolvedTimeZone)
                  }}
                </span>
                <span v-if="task.remindAtMs" class="board-chip" data-tone="accent">
                  <AppIcon name="lucide:bell-ring" :size="12" />
                </span>
                <span v-if="task.estimatedMinutes" class="board-chip">
                  {{ formatDurationBadge(task.estimatedMinutes, locale) }}
                </span>
                <span
                  v-if="!task.dueAtMs && !task.remindAtMs && !task.estimatedMinutes"
                  class="list-muted-dash"
                >
                  —
                </span>
              </div>
            </td>

            <td>
              <div class="table-row-actions">
                <button
                  type="button"
                  class="table-row-action"
                  @click="emit('focusOnCanvas', task)"
                >
                  {{ t("actionFocusCanvas") }}
                </button>
                <button
                  type="button"
                  class="table-row-action"
                  @click="emit('openTask', task)"
                >
                  {{ t("editAction") }}
                </button>
                <button
                  type="button"
                  class="table-row-action danger"
                  @click="emit('deleteTask', task)"
                >
                  {{ t("deleteAction") }}
                </button>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.board-list-container {
  display: flex;
  flex-direction: column;
  gap: 12px;
  padding: 14px 16px;
  height: 100%;
  box-sizing: border-box;
  overflow: auto;
}

.board-list-summary {
  font-size: 12px;
  color: var(--text-muted);
}

.board-list-empty {
  padding: 28px 16px;
  background-color: var(--surface);
  border: 1px solid var(--border);
  border-radius: 8px;
}

.board-table-wrap {
  overflow-x: auto;
  background-color: var(--surface);
  border: 1px solid var(--border);
  border-radius: 8px;
}

.board-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13px;
}

.board-table th {
  padding: 10px 12px;
  font-size: 12px;
  font-weight: 600;
  color: var(--text-muted);
  text-align: left;
  white-space: nowrap;
  background-color: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.board-table td {
  padding: 10px 12px;
  vertical-align: middle;
  border-bottom: 1px solid var(--border);
}

.board-table tbody tr:last-child td {
  border-bottom: 0;
}

.board-table tbody tr:hover {
  background-color: var(--accent-subtle);
}

.list-status-select {
  min-height: 28px;
  padding: 0 8px;
  font-family: var(--font-sans);
  font-size: 12px;
  font-weight: 500;
  color: var(--text);
  background-color: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}

.list-title-cell {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 180px;
}

.list-title-line {
  display: flex;
  align-items: center;
  gap: 8px;
}

.list-title-btn {
  padding: 0;
  font-family: var(--font-sans);
  font-size: 13px;
  font-weight: 600;
  color: var(--text-strong);
  text-align: left;
  background: transparent;
  border: 0;
  cursor: pointer;
}

.list-title-btn:hover {
  color: var(--accent-text);
  text-decoration: underline;
}

.list-title-btn.is-done {
  color: var(--text-muted);
  text-decoration: line-through;
}

.list-tags-line {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.list-tag {
  padding: 1px 7px;
  font-size: 11px;
  color: var(--text-muted);
  background-color: var(--surface-subtle);
  border-radius: 999px;
}

.list-schedule-cell {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px;
}

.list-muted-dash {
  color: var(--text-subtle);
}
</style>
