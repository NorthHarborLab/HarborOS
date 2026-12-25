<script setup lang="ts">
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import {
  computed,
  defineComponent,
  h,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
  type PropType,
} from "vue";
import {
  Ban,
  ChevronLeft,
  ChevronRight,
  Download,
  Eye,
  RefreshCw,
  RotateCcw,
  Undo2,
  Trash2,
  X,
} from "lucide-vue-next";
import type { UnifiedTask, UnifiedTaskStatus } from "./models";
import { isTaskActive, isTaskTerminal } from "./models";
import { useDesktopFeedbackStore } from "../feedback/store";
import { useDesktopTaskStore } from "./store";

const props = defineProps<{ apps?: readonly { id: string; name: string }[] }>();
const emit = defineEmits<{ close: [] }>();
const tasks = useDesktopTaskStore();
const feedback = useDesktopFeedbackStore();
const panel = ref<HTMLElement>();
const confirmingCleanup = ref(false);
const statusFilter = ref<"all" | "active" | "history" | UnifiedTaskStatus>("all");
const sourceFilter = ref("all");
const historyPage = ref(1);
const historyPageSize = 20;
let returnFocus: HTMLElement | undefined;

const cleanupBusy = computed(() => confirmingCleanup.value || tasks.cleaning);
const sources = computed(() =>
  [...new Set(tasks.allItems.map((task) => sourceName(task)))].sort((a, b) =>
    a.localeCompare(b, "zh-CN"),
  ),
);
const filtered = computed(() =>
  tasks.allItems.filter((task) => {
    if (sourceFilter.value !== "all" && sourceName(task) !== sourceFilter.value) return false;
    if (statusFilter.value === "active") return isTaskActive(task);
    if (statusFilter.value === "history") return isTaskTerminal(task);
    if (statusFilter.value !== "all")
      return task.statusReadable && task.status === statusFilter.value;
    return true;
  }),
);
const active = computed(() => filtered.value.filter(isTaskActive));
const history = computed(() => filtered.value.filter(isTaskTerminal));
const unavailable = computed(() =>
  filtered.value.filter((task) => !isTaskActive(task) && !isTaskTerminal(task)),
);
const historyPages = computed(() => Math.max(1, Math.ceil(history.value.length / historyPageSize)));
const visibleHistory = computed(() =>
  history.value.slice(
    (historyPage.value - 1) * historyPageSize,
    historyPage.value * historyPageSize,
  ),
);

watch([statusFilter, sourceFilter], () => (historyPage.value = 1));
watch(historyPages, (pages) => {
  if (historyPage.value > pages) historyPage.value = pages;
});

onMounted(() => {
  returnFocus = document.activeElement instanceof HTMLElement ? document.activeElement : undefined;
  panel.value?.focus({ preventScroll: true });
});
onBeforeUnmount(() => returnFocus?.focus({ preventScroll: true }));

function sourceName(task: UnifiedTask): string {
  if (task.resource !== "local") return task.sourceLabel;
  return props.apps?.find((app) => app.id === task.sourceAppId)?.name ?? task.sourceLabel;
}

function date(value: string | null): string {
  if (!value) return "未授权查看";
  return formatDesktopDateTime(value, { includeSeconds: false, includeZoneLabel: false });
}

function progressText(task: UnifiedTask): string {
  const label = activeStatusLabel(task);
  return task.progress === null ? label : `${label} · ${task.progress.toFixed(2)}%`;
}

function activeStatusLabel(task: UnifiedTask): string {
  return task.cancellationRequested && isTaskActive(task) ? "正在请求取消" : task.statusLabel;
}

async function primary(task: UnifiedTask): Promise<void> {
  if (task.canDownload) await tasks.download(task);
  else if (task.resource === "local" && task.localTask) await tasks.open(task.localTask);
  else await tasks.showDetails(task);
}

function primaryLabel(task: UnifiedTask): string {
  if (task.canDownload) return "下载";
  if (
    task.resource === "local" &&
    task.localTask?.retryable &&
    ["failed", "interrupted"].includes(task.status)
  )
    return "返回应用重试";
  return task.resource === "local" ? "打开来源应用" : "查看详情";
}

async function cleanHistory(task?: UnifiedTask): Promise<void> {
  if (cleanupBusy.value) return;
  confirmingCleanup.value = true;
  try {
    const message = task
      ? `清理“${task.title}”的记录？服务器记录只会在当前账号的任务中心隐藏。`
      : `清理 ${history.value.length} 条历史记录？服务器记录只会在当前账号的任务中心隐藏，进行中的任务会保留。`;
    if (await feedback.question(message, "清理任务记录", "清理"))
      await tasks.clearUnifiedHistory(task);
  } finally {
    confirmingCleanup.value = false;
  }
}

function close(): void {
  emit("close");
}

const TaskRow = defineComponent({
  props: { task: { type: Object as PropType<UnifiedTask>, required: true } },
  setup(rowProps) {
    return () => {
      const task = rowProps.task;
      const actions = [
        h(
          "button",
          {
            class: "task-action",
            "aria-label": `${primaryLabel(task)}：${task.title}`,
            onClick: () => void primary(task),
          },
          [
            task.canDownload
              ? h(Download, { size: 15 })
              : task.resource === "local" && task.localTask?.retryable
                ? h(RotateCcw, { size: 15 })
                : h(Eye, { size: 15 }),
            h("span", primaryLabel(task)),
          ],
        ),
      ];
      if (task.canCancel)
        actions.push(
          h(
            "button",
            {
              class: "task-action danger",
              "aria-label": `取消：${task.title}`,
              disabled: tasks.isCancelling(task.id),
              onClick: () => void tasks.cancel(task),
            },
            [h(Ban, { size: 15 }), h("span", tasks.isCancelling(task.id) ? "正在取消…" : "取消")],
          ),
        );
      if (isTaskTerminal(task))
        actions.push(
          h(
            "button",
            {
              class: "task-action task-remove",
              "aria-label": `清理：${task.title}`,
              disabled: cleanupBusy.value,
              onClick: () => void cleanHistory(task),
            },
            [h(Trash2, { size: 15 })],
          ),
        );
      return h("article", { class: "task-row" }, [
        h("button", { class: "task-row-main", onClick: () => void tasks.showDetails(task) }, [
          h("strong", task.title),
          h("span", task.detail || task.error || task.statusLabel),
          h("small", `${sourceName(task)} · ${date(task.updatedAt)}`),
          isTaskActive(task)
            ? h("div", { class: "task-progress-line" }, [
                h("span", progressText(task)),
                h(
                  "div",
                  {
                    class: ["task-progress", task.progress === null ? "indeterminate" : ""],
                    role: "progressbar",
                    "aria-valuenow": task.progress ?? undefined,
                  },
                  task.progress === null ? [] : [h("i", { style: { width: `${task.progress}%` } })],
                ),
              ])
            : h("span", { class: `task-status status-${task.status}` }, task.statusLabel),
        ]),
        h("div", { class: "task-row-actions" }, actions),
      ]);
    };
  },
});
</script>

<template>
  <aside
    ref="panel"
    class="task-center"
    aria-label="任务与下载中心"
    role="dialog"
    tabindex="-1"
    @keydown.esc.stop.prevent="close"
  >
    <header class="task-center-header">
      <div>
        <h2>任务与下载</h2>
        <p v-if="tasks.runningCount">{{ tasks.runningCount }} 个任务正在进行</p>
        <p v-else>本地任务与服务器后台任务</p>
      </div>
      <div class="task-center-tools">
        <button class="task-action" :disabled="cleanupBusy" @click="tasks.restoreServerHistory">
          <Undo2 :size="14" /><span>恢复隐藏</span>
        </button>
        <button
          class="task-action"
          :disabled="cleanupBusy || tasks.loading || !history.length"
          @click="cleanHistory()"
        >
          <Trash2 :size="14" /><span>{{ tasks.cleaning ? "正在清理…" : "清理历史" }}</span>
        </button>
        <button class="icon-button" aria-label="关闭任务中心" @click="close">
          <X :size="18" />
        </button>
      </div>
    </header>

    <div class="task-filters">
      <label>
        <span>状态</span>
        <select v-model="statusFilter">
          <option value="all">全部</option>
          <option value="active">进行中</option>
          <option value="history">已结束</option>
          <option value="succeeded">已完成</option>
          <option value="failed">失败</option>
          <option value="cancelled">已取消</option>
          <option value="timed-out">已超时</option>
          <option value="unknown">结果未知</option>
        </select>
      </label>
      <label>
        <span>来源</span>
        <select v-model="sourceFilter">
          <option value="all">全部来源</option>
          <option v-for="source in sources" :key="source" :value="source">{{ source }}</option>
        </select>
      </label>
      <button
        class="icon-button"
        aria-label="刷新任务"
        :disabled="tasks.loading"
        @click="tasks.refresh"
      >
        <RefreshCw :size="16" :class="{ spinning: tasks.loading }" />
      </button>
    </div>

    <div v-if="tasks.error" class="task-center-error" role="alert">{{ tasks.error }}</div>
    <div class="task-center-content">
      <section v-if="active.length" class="task-group">
        <h3>进行中</h3>
        <TaskRow v-for="task in active" :key="task.id" :task="task" />
      </section>
      <section v-if="unavailable.length" class="task-group">
        <h3>状态不可见</h3>
        <TaskRow v-for="task in unavailable" :key="task.id" :task="task" />
      </section>
      <section v-if="history.length" class="task-group">
        <h3>历史记录</h3>
        <TaskRow v-for="task in visibleHistory" :key="task.id" :task="task" />
        <nav v-if="historyPages > 1" class="task-pagination" aria-label="任务历史分页">
          <button
            class="icon-button"
            aria-label="上一页"
            :disabled="historyPage === 1"
            @click="historyPage--"
          >
            <ChevronLeft :size="16" />
          </button>
          <span>{{ historyPage }} / {{ historyPages }}（{{ history.length }} 条）</span>
          <button
            class="icon-button"
            aria-label="下一页"
            :disabled="historyPage === historyPages"
            @click="historyPage++"
          >
            <ChevronRight :size="16" />
          </button>
        </nav>
        <button
          v-if="tasks.hasMoreServerHistory"
          class="load-more"
          :disabled="tasks.loading"
          @click="tasks.loadMoreServerHistory"
        >
          {{
            tasks.loading ? "正在加载…" : `加载更多服务器历史（共 ${tasks.serverHistoryTotal} 条）`
          }}
        </button>
      </section>
      <div v-if="!tasks.loading && !filtered.length" class="task-center-empty">暂无任务记录</div>
      <div v-if="tasks.loading && !tasks.allItems.length" class="task-center-loading">
        <RefreshCw :size="16" class="spinning" />正在加载…
      </div>
    </div>

    <aside v-if="tasks.selected" class="task-detail" aria-label="任务详情">
      <header>
        <div>
          <small>{{ sourceName(tasks.selected) }}</small>
          <h3>{{ tasks.selected.title }}</h3>
        </div>
        <button class="icon-button" aria-label="关闭任务详情" @click="tasks.closeDetails">
          <X :size="16" />
        </button>
      </header>
      <div v-if="tasks.detailsLoading" class="task-center-loading">
        <RefreshCw :size="16" class="spinning" />正在加载…
      </div>
      <dl v-else>
        <dt>状态</dt>
        <dd>{{ activeStatusLabel(tasks.selected) }}</dd>
        <dt>原始状态</dt>
        <dd>{{ tasks.selected.rawStatus ?? "无权查看" }}</dd>
        <dt>任务 ID</dt>
        <dd class="mono">{{ tasks.selected.businessId }}</dd>
        <dt>创建时间</dt>
        <dd>{{ date(tasks.selected.createdAt) }}</dd>
        <dt>完成时间</dt>
        <dd>{{ tasks.selected.completedAt ? date(tasks.selected.completedAt) : "—" }}</dd>
        <dt>进度</dt>
        <dd>
          {{ tasks.selected.progress === null ? "—" : `${tasks.selected.progress.toFixed(2)}%` }}
        </dd>
        <template v-if="tasks.selected.detail">
          <dt>说明</dt>
          <dd>{{ tasks.selected.detail }}</dd>
        </template>
        <template v-if="tasks.selected.error">
          <dt>错误</dt>
          <dd class="error-text">{{ tasks.selected.error }}</dd>
        </template>
        <template v-for="field in tasks.selected.details" :key="field.label">
          <dt>{{ field.label }}</dt>
          <dd class="detail-value">{{ field.value }}</dd>
        </template>
      </dl>
      <footer v-if="tasks.selected.canDownload || tasks.selected.canCancel">
        <button
          v-if="tasks.selected.canCancel"
          class="task-action danger"
          :disabled="tasks.isCancelling(tasks.selected.id)"
          @click="tasks.cancel(tasks.selected)"
        >
          <Ban :size="14" />{{ tasks.isCancelling(tasks.selected.id) ? "正在取消…" : "取消任务" }}
        </button>
        <template v-if="tasks.selected.downloadFormats?.length">
          <button
            v-for="format in tasks.selected.downloadFormats"
            :key="format.value"
            class="task-action"
            @click="tasks.download(tasks.selected!, format.value)"
          >
            <Download :size="14" />{{ format.label }}
          </button>
        </template>
        <button
          v-else-if="tasks.selected.canDownload"
          class="task-action"
          @click="tasks.download(tasks.selected)"
        >
          <Download :size="14" />下载
        </button>
      </footer>
    </aside>
  </aside>
</template>

<style scoped>
.task-center {
  position: absolute;
  top: 12px;
  right: 12px;
  bottom: calc(var(--taskbar-height, 40px) + 16px);
  width: min(560px, calc(100vw - 24px));
  z-index: 190;
  display: flex;
  flex-direction: column;
  overflow: visible;
  color: var(--text);
  background: var(--surface-glass);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  backdrop-filter: blur(24px) saturate(180%);
}
.task-center:focus {
  outline: none;
}
.task-center-header,
.task-detail header {
  display: flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 16px 18px;
  border-bottom: 1px solid var(--border);
}
.task-center-header h2,
.task-detail h3 {
  margin: 0;
  color: var(--text-strong);
  font-size: 16px;
  font-weight: 600;
}
.task-center-header p,
.task-detail small {
  margin: 3px 0 0;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.task-center-tools,
.task-center :deep(.task-row-actions) {
  display: flex;
  align-items: center;
  gap: 6px;
}
.task-center :deep(.icon-button),
.task-center :deep(.task-action) {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: 32px;
  padding: 0 12px;
  color: var(--text);
  background: transparent;
  border: 1px solid transparent;
  border-radius: 6px;
  cursor: pointer;
  font: inherit;
  font-size: 12px;
  line-height: 1;
  text-align: center;
  vertical-align: middle;
  white-space: nowrap;
}
.task-center :deep(.icon-button > svg),
.task-center :deep(.task-action > svg) {
  display: block;
  flex: none;
}
.task-center :deep(.icon-button) {
  width: 30px;
  padding: 0;
}
.task-center :deep(.icon-button:hover),
.task-center :deep(.task-action:hover) {
  background: var(--control-hover);
  border-color: var(--border);
}
.task-center :deep(button:focus-visible),
.task-center select:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.task-center :deep(.icon-button:disabled),
.task-center :deep(.task-action:disabled) {
  opacity: 0.45;
  cursor: not-allowed;
}
.task-center :deep(.task-action.danger) {
  color: var(--danger);
}
.task-center :deep(.task-remove) {
  padding-inline: 6px;
}
.task-filters {
  display: flex;
  flex-shrink: 0;
  align-items: end;
  gap: 10px;
  padding: 10px 18px;
  border-bottom: 1px solid var(--border);
}
.task-filters label {
  display: grid;
  gap: 4px;
  min-width: 120px;
  color: var(--text-muted);
  font-size: 12px;
}
.task-filters select {
  height: 30px;
  padding: 0 26px 0 8px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}
.task-filters .icon-button {
  margin-left: auto;
}
.task-center-content {
  flex: 1;
  min-height: 0;
  padding: 10px 12px 14px;
  overflow: auto;
}
.task-group h3 {
  margin: 8px 6px 6px;
  color: var(--text-muted);
  font-size: 12px;
  font-weight: 600;
  letter-spacing: 0.04em;
}
.task-row {
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
  gap: 10px;
  align-items: center;
  padding: 10px 6px;
  border-bottom: 1px solid var(--border);
}
.task-center :deep(.task-row-main) {
  display: grid;
  gap: 3px;
  min-width: 0;
  padding: 0;
  text-align: left;
  color: inherit;
  background: transparent;
  border: 0;
  cursor: pointer;
}
.task-center :deep(.task-row-main strong),
.task-center :deep(.task-row-main span),
.task-center :deep(.task-row-main small) {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.task-center :deep(.task-row-main strong) {
  color: var(--text-strong);
  font-size: 13px;
}
.task-center :deep(.task-row-main span) {
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.task-center :deep(.task-row-main small) {
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.task-center :deep(.task-progress-line) {
  display: flex;
  align-items: center;
  gap: 8px;
}
.task-center :deep(.task-progress) {
  position: relative;
  flex: 1;
  height: 4px;
  overflow: hidden;
  background: var(--surface-subtle);
  border-radius: 999px;
}
.task-center :deep(.task-progress i) {
  display: block;
  height: 100%;
  background: var(--accent);
  border-radius: inherit;
}
.task-center :deep(.task-progress.indeterminate::after) {
  position: absolute;
  inset: 0;
  width: 36%;
  content: "";
  background: var(--accent);
  border-radius: inherit;
  animation: task-progress 1.4s ease-in-out infinite;
}
.task-center :deep(.task-status) {
  width: max-content;
  padding: 2px 8px;
  border-radius: 999px;
  color: var(--neutral, var(--text-muted));
  background: var(--neutral-soft, var(--surface-subtle));
  font-size: 12px;
  font-weight: 600;
}
.task-center :deep(.task-status.status-failed),
.task-center :deep(.task-status.status-timed-out) {
  color: var(--danger);
  background: var(--danger-soft);
}
.task-center :deep(.task-status.status-succeeded) {
  color: var(--success);
  background: var(--success-soft);
}
.task-center-error {
  padding: 8px 18px;
  color: var(--danger);
  background: var(--danger-soft);
  font-size: 12px;
}
.task-center-empty,
.task-center-loading {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 7px;
  min-height: 90px;
  color: var(--text-muted);
  font-size: 12px;
}
.task-pagination {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
  padding: 12px 0 2px;
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.load-more {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 32px;
  margin: 10px auto 0;
  padding: 0 14px;
  color: var(--accent-text);
  background: var(--control);
  border: 1px solid var(--accent-border);
  border-radius: 4px;
  line-height: 1;
  white-space: nowrap;
  cursor: pointer;
}
.load-more:hover {
  background: var(--accent-soft);
}
.task-detail {
  position: absolute;
  right: calc(100% + 10px);
  bottom: 0;
  width: min(360px, calc(100vw - 660px));
  min-width: 300px;
  max-height: 100%;
  overflow: auto;
  background: var(--surface-elevated);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
}
.task-detail dl {
  display: grid;
  grid-template-columns: 78px minmax(0, 1fr);
  gap: 10px 12px;
  margin: 0;
  padding: 16px;
  font-size: 12px;
}
.task-detail dt {
  color: var(--text-muted);
}
.task-detail dd {
  min-width: 0;
  margin: 0;
  overflow-wrap: anywhere;
  font-variant-numeric: tabular-nums;
}
.task-detail footer {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
  padding: 12px 16px;
  border-top: 1px solid var(--border);
}
.detail-value {
  white-space: pre-wrap;
}
.mono {
  font-family: var(--font-mono);
}
.error-text {
  color: var(--danger);
}
.spinning {
  animation: spin 800ms linear infinite;
}
@keyframes spin {
  to {
    transform: rotate(360deg);
  }
}
@keyframes task-progress {
  from {
    transform: translateX(-110%);
  }
  to {
    transform: translateX(300%);
  }
}
@media (max-width: 980px) {
  .task-detail {
    right: 0;
    bottom: 0;
    width: 100%;
    min-width: 0;
    height: 100%;
    z-index: 2;
  }
}
@media (max-width: 600px) {
  .task-center-header {
    flex-wrap: wrap;
    gap: 10px;
  }
  .task-center-tools {
    width: 100%;
    justify-content: flex-end;
  }
  .task-filters label {
    flex: 1;
    min-width: 0;
  }
}
@media (prefers-reduced-motion: reduce) {
  .spinning,
  .task-center :deep(.task-progress.indeterminate::after) {
    animation: none;
  }
}
</style>
