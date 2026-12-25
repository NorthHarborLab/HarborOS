<script setup lang="ts">
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import type { ScheduledTaskState } from "@harbor/desktop-sdk";
import { Plus, Search, X } from "lucide-vue-next";
import { nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { client, errorMessage } from "./api";
import ConfiguredExecutorsPane from "./components/ConfiguredExecutorsPane.vue";
import TaskEditor from "./components/TaskEditor.vue";
import TaskHistory from "./components/TaskHistory.vue";
import { columns } from "./definitions/columns";
import { ownerAppLabel, schedule, sourceLabel, stateLabel, time } from "./definitions/format";
import { resource } from "./definitions/permissions";
import type { TaskDraft, TaskRow } from "./definitions/types";
import { useTaskManagement } from "./useTaskManagement";

type SourceFilter = "all" | "user" | "app" | "memo";
type Tab = "schedules" | "executors";

const manager = useTaskManagement();
const activeTab = ref<Tab>("schedules");
const search = ref(""),
  status = ref<ScheduledTaskState | "">(""),
  sourceFilter = ref<SourceFilter>("all"),
  queryError = ref("");
const loadedOnce = ref(false);
const updatedAt = ref("");
const appliedSearch = ref("");
const appliedStatus = ref<ScheduledTaskState | "">("");
const appliedSource = ref<SourceFilter>("all");

const [TaskGrid, gridApi] = useVbenVxeGrid<TaskRow>({
  permissionResource: resource,
  dataRefreshBlocked: () => manager.busy.value || manager.editorOpen.value,
  tableFeatures: { export: false, filter: false, refresh },
  gridOptions: {
    columns,
    cellConfig: { height: 56, padding: false },
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    rowConfig: { height: 56, isHover: true, keyField: "id" },
    toolbarConfig: { custom: true },
    proxyConfig: {
      ajax: {
        query: async (input) => {
          if (!manager.actions.read) return { result: [], page: { total: 0 } };
          try {
            const result = await client.scheduledTasks.list({
              page: input.page?.currentPage ?? 1,
              pageSize: input.page?.pageSize ?? 20,
              ...(appliedSearch.value ? { query: appliedSearch.value } : {}),
              ...(appliedStatus.value ? { status: appliedStatus.value } : {}),
              ...(appliedSource.value !== "all" ? { source: appliedSource.value } : {}),
            });
            queryError.value = "";
            loadedOnce.value = true;
            updatedAt.value = time(new Date().toISOString());
            return { result: result.items, page: { total: result.total } };
          } catch (caught) {
            queryError.value = errorMessage(caught);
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
    // The proxy query keeps a persistent, actionable error beside the table.
  }
}

async function reload() {
  appliedSearch.value = search.value.trim();
  appliedStatus.value = status.value;
  appliedSource.value = sourceFilter.value;
  if (gridApi.isMounted) {
    try {
      await gridApi.reload();
    } catch {
      // The proxy query displays the failure; do not emit a second notification.
    }
  }
}

async function mounted() {
  if (
    manager.ready.value &&
    manager.actions.read &&
    gridApi.isMounted &&
    !gridApi.queryBusy.value
  ) {
    await reload();
  }
}

async function save(draft: TaskDraft) {
  if (await manager.save(draft)) await refresh();
}

async function toggle(row: TaskRow) {
  if (await manager.toggle(row)) await refresh();
}

async function run(row: TaskRow) {
  if (await manager.run(row)) await refresh();
}

async function remove(row: TaskRow) {
  if (
    !(await client.message.question({
      title: "删除任务",
      content: `确定删除手动任务“${row.name ?? row.id}”吗？`,
    }))
  ) {
    return;
  }
  if (await manager.remove(row)) await refresh();
}

function openOwnerApp(row: TaskRow) {
  if (!row.ownerAppId) return;
  void client.window.open(row.ownerAppId).catch((caught) => {
    manager.error.value = errorMessage(caught);
  });
}

let timer: ReturnType<typeof setInterval> | undefined;
onMounted(async () => {
  await manager.initialize();
  await nextTick();
  await mounted();
  timer = setInterval(() => {
    if (
      activeTab.value === "schedules" &&
      document.visibilityState === "visible" &&
      !manager.editorOpen.value &&
      !manager.busy.value &&
      !manager.selected.value
    ) {
      void refresh(true);
    }
  }, 5000);
});
onBeforeUnmount(() => clearInterval(timer));

watch(
  manager.permissionRevision,
  async () => {
    if (!manager.visible.name) search.value = "";
    if (!manager.visible.lastStatus) status.value = "";
    if (activeTab.value === "executors" && !manager.executorActions.read) {
      activeTab.value = "schedules";
    }
    await nextTick();
    if (activeTab.value === "schedules") await reload();
  },
  { flush: "post" },
);
</script>

<template>
  <main class="tasks-app" data-testid="task-management">
    <nav class="context-tabs" aria-label="任务管理视图">
      <button
        type="button"
        class="tab-button"
        :aria-pressed="activeTab === 'schedules'"
        @click="activeTab = 'schedules'"
      >
        任务调度
      </button>
      <button
        v-if="manager.executorActions.read"
        type="button"
        class="tab-button"
        :aria-pressed="activeTab === 'executors'"
        @click="activeTab = 'executors'"
      >
        执行器配置
      </button>
    </nav>

    <p v-if="manager.notice.value" class="notice" role="status">
      {{ manager.notice.value }}
      <button class="icon-button" aria-label="关闭提示" @click="manager.notice.value = ''">
        <X :size="14" />
      </button>
    </p>
    <p v-if="manager.error.value" class="notice error-text" role="alert">
      {{ manager.error.value }}
      <button class="icon-button" aria-label="关闭错误" @click="manager.error.value = ''">
        <X :size="14" />
      </button>
    </p>

    <section
      v-if="manager.ready.value && manager.actions.read && activeTab === 'schedules'"
      class="grid-shell"
      :class="{ 'query-failed': queryError && !loadedOnce }"
    >
      <TaskGrid @vue:mounted="mounted">
        <template #toolbar-actions>
          <label v-if="manager.visible.name" class="search">
            <Search :size="14" />
            <input
              v-model="search"
              aria-label="任务名称"
              placeholder="搜索任务名称"
              @keyup.enter="reload"
            />
          </label>
          <select v-model="sourceFilter" aria-label="任务来源" @change="reload">
            <option value="all">全部来源</option>
            <option value="user">手动任务</option>
            <option value="app">应用托管</option>
            <option value="memo">备忘提醒</option>
          </select>
          <select
            v-if="manager.visible.lastStatus"
            v-model="status"
            aria-label="执行状态"
            @change="reload"
          >
            <option value="">全部执行状态</option>
            <option value="succeeded">成功</option>
            <option value="failed">失败</option>
            <option value="running">执行中</option>
            <option value="retrying">等待重试</option>
          </select>
        </template>
        <template #toolbar-tools>
          <span v-if="loadedOnce" class="refresh-status"> 每 5 秒自动更新 </span>
          <button
            v-if="manager.actions.create"
            class="button primary"
            :disabled="manager.busy.value"
            @click="manager.edit()"
          >
            <Plus :size="14" />新建手动任务
          </button>
        </template>
        <template #task="{ row }">
          <button
            class="task-link"
            type="button"
            :data-testid="`task-${row.id}`"
            @click="manager.selected.value = row"
          >
            <strong>{{ row.name ?? row.id }}</strong>
            <small v-if="row.targetService !== undefined">{{ row.targetService }}</small>
          </button>
        </template>
        <template #source="{ row }">
          <div class="source-cell">
            <span class="source-pill" :data-mode="row.managementMode ?? 'user'">
              {{ sourceLabel(row) }}
            </span>
            <small v-if="row.managementMode === 'app'">{{ ownerAppLabel(row) }}</small>
          </div>
        </template>
        <template #schedule="{ row }">
          <span class="schedule-label">{{ schedule(row) }}</span>
          <small v-if="row.scheduleKind === 'cron' && row.timeZoneId">{{ row.timeZoneId }}</small>
        </template>
        <template #enabled="{ row }">
          <span v-if="row.enabled !== undefined" :class="row.enabled ? 'enabled' : 'muted'">
            {{ row.enabled ? "已启用" : "已暂停" }}
          </span>
          <span v-else>—</span>
        </template>
        <template #status="{ row }">
          <span class="status-pill" :data-state="row.lastStatus">
            {{ stateLabel(row.lastStatus) }}
          </span>
        </template>
        <template #nextRun="{ row }">{{ time(row.nextRunAt) }}</template>
        <template #actions="{ row }">
          <div class="table-row-actions" aria-label="任务操作">
            <button type="button" class="table-row-action" @click="manager.selected.value = row">
              执行历史
            </button>
            <template v-if="row.managementMode === 'app'">
              <button
                v-if="row.ownerAppId && row.ownerAppId !== 'builtin-memos'"
                type="button"
                class="table-row-action"
                @click="openOwnerApp(row)"
              >
                前往应用
              </button>
            </template>
            <template v-else>
              <button
                v-if="manager.actions.run"
                type="button"
                class="table-row-action"
                :disabled="manager.busy.value"
                @click="run(row)"
              >
                立即执行
              </button>
              <button
                v-if="manager.actions.edit"
                type="button"
                class="table-row-action"
                :disabled="manager.busy.value"
                @click="manager.edit(row)"
              >
                编辑
              </button>
              <button
                v-if="
                  manager.actions.edit &&
                  row.enabled !== undefined &&
                  client.permissions.canEdit(resource, 'enabled')
                "
                type="button"
                class="table-row-action"
                :disabled="manager.busy.value"
                @click="toggle(row)"
              >
                {{ row.enabled ? "暂停" : "启用" }}
              </button>
              <button
                v-if="manager.actions.delete"
                type="button"
                class="table-row-action"
                data-danger="true"
                :disabled="manager.busy.value"
                @click="remove(row)"
              >
                删除
              </button>
            </template>
          </div>
        </template>
      </TaskGrid>
      <div
        v-if="queryError"
        class="query-error"
        :class="{ 'query-error--stale': loadedOnce }"
        role="alert"
        data-testid="task-query-failure"
      >
        <strong>{{ loadedOnce ? "更新失败，当前显示上次成功加载的数据" : "任务加载失败" }}</strong>
        <p>{{ queryError }}</p>
        <button class="button" @click="refresh()">重新加载</button>
      </div>
    </section>

    <ConfiguredExecutorsPane
      v-else-if="manager.ready.value && manager.executorActions.read && activeTab === 'executors'"
      :can-create="manager.executorActions.create"
      :can-edit="manager.executorActions.edit"
      :can-delete="manager.executorActions.delete"
      @notice="manager.notice.value = $event"
      @error="manager.error.value = $event"
    />

    <div v-else class="unavailable" role="status">
      {{ manager.ready.value ? "没有任务查看权限" : manager.error.value || "正在加载任务管理…" }}
    </div>

    <TaskEditor
      :open="manager.editorOpen.value"
      :creating="!manager.editingId.value"
      :busy="manager.busy.value"
      :error="manager.editorError.value"
      :editable-fields="manager.editableFields.value"
      :initial="manager.initial.value"
      :executors="manager.executors.value"
      :configured-executors="manager.configuredExecutors.value"
      @cancel="manager.editorOpen.value = false"
      @save="save"
    />
    <TaskHistory
      v-if="manager.selected.value"
      :key="manager.selected.value.id"
      :task="manager.selected.value"
      @close="manager.selected.value = undefined"
    />
  </main>
</template>
