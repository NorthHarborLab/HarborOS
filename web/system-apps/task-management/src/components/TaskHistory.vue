<script setup lang="ts">
import type { ScheduledTaskExecution } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { onBeforeUnmount, onMounted, ref } from "vue";
import { X } from "lucide-vue-next";
import { client, errorMessage } from "../api";
import { historyColumns } from "../definitions/columns";
import { schedule, stateLabel, time } from "../definitions/format";
import { resource } from "../definitions/permissions";
import type { TaskRow } from "../definitions/types";
const props = defineProps<{ task: TaskRow }>();
const emit = defineEmits<{ close: [] }>();
const error = ref("");
const currentTask = ref(props.task);
const loadedOnce = ref(false);
const updatedAt = ref("");
const [HistoryGrid, gridApi] = useVbenVxeGrid<ScheduledTaskExecution>({
  permissionResource: resource,
  tableFeatures: { export: false, filter: false, refresh },
  gridOptions: {
    columns: historyColumns,
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    rowConfig: { isHover: true, keyField: "id" },
    toolbarConfig: { custom: true },
    proxyConfig: {
      ajax: {
        query: async (input) => {
          try {
            const [latest, page] = await Promise.all([
              client.scheduledTasks.get(props.task.id),
              client.scheduledTasks.history(props.task.id, {
                page: input.page?.currentPage ?? 1,
                pageSize: input.page?.pageSize ?? 20,
              }),
            ]);
            currentTask.value = latest;
            error.value = "";
            loadedOnce.value = true;
            updatedAt.value = time(new Date().toISOString());
            return { result: page.items, page: { total: page.total } };
          } catch (caught) {
            error.value = errorMessage(caught);
            throw caught;
          }
        },
      },
    },
  },
});
async function refresh(silent = false) {
  if (!gridApi.isMounted) return;
  try {
    await gridApi.query({}, { silent });
  } catch {
    // The persistent error distinguishes stale history from an empty result.
  }
}
async function mounted() {
  if (gridApi.isMounted) {
    try {
      await gridApi.reload();
    } catch {
      // The proxy query renders the error and retry action.
    }
  }
}
let timer: ReturnType<typeof setInterval> | undefined;
onMounted(() => {
  timer = setInterval(() => {
    if (document.visibilityState === "visible") void refresh(true);
  }, 5000);
});
onBeforeUnmount(() => clearInterval(timer));
</script>
<template>
  <aside class="task-history" aria-label="任务执行详情" data-testid="task-history">
    <header class="history-header">
      <div>
        <small>任务详情</small>
        <h2>{{ currentTask.name ?? currentTask.id }}</h2>
      </div>
      <button class="icon-button" type="button" aria-label="关闭详情" @click="emit('close')">
        <X :size="18" />
      </button>
    </header>
    <dl class="task-overview">
      <template v-if="currentTask.targetService !== undefined"
        ><dt>所属模块</dt>
        <dd>{{ currentTask.targetService }}</dd></template
      >
      <template v-if="currentTask.executorKey !== undefined"
        ><dt>执行器</dt>
        <dd>{{ currentTask.executorKey }}</dd></template
      >
      <template v-if="currentTask.scheduleKind !== undefined"
        ><dt>执行周期</dt>
        <dd>{{ schedule(currentTask) }}</dd></template
      >
      <template v-if="currentTask.lastStatus !== undefined"
        ><dt>最近状态</dt>
        <dd>{{ stateLabel(currentTask.lastStatus) }}</dd></template
      >
      <template v-if="currentTask.lastErrorMessage"
        ><dt>失败原因</dt>
        <dd class="error-text">{{ currentTask.lastErrorMessage }}</dd></template
      >
      <template v-if="currentTask.description"
        ><dt>说明</dt>
        <dd>{{ currentTask.description }}</dd></template
      >
    </dl>
    <section class="history-grid-shell" :class="{ 'query-failed': error && !loadedOnce }">
      <HistoryGrid @vue:mounted="mounted">
        <template #toolbar-actions><strong class="section-label">执行历史</strong></template>
        <template #toolbar-tools
          ><span v-if="loadedOnce" class="refresh-status">每 5 秒自动更新</span></template
        >
        <template #source="{ row }">{{
          row.source === "manual" ? "手动执行" : row.source === "scheduled" ? "周期触发" : "—"
        }}</template>
        <template #status="{ row }"
          ><span class="status-pill" :data-state="row.status">{{
            stateLabel(row.status)
          }}</span></template
        >
        <template #scheduledAt="{ row }">{{ time(row.scheduledAt) }}</template>
        <template #completedAt="{ row }">{{ time(row.completedAt) }}</template>
      </HistoryGrid>
      <div
        v-if="error"
        class="query-error"
        :class="{ 'query-error--stale': loadedOnce }"
        role="alert"
      >
        <strong>{{
          loadedOnce ? "更新失败，当前显示上次成功加载的执行历史" : "执行历史加载失败"
        }}</strong>
        <p>{{ error }}</p>
        <button class="button" @click="refresh()">重新加载</button>
      </div>
    </section>
  </aside>
</template>
