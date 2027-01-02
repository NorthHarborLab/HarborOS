<script setup lang="ts">
import {
  AppSidebarLayout,
  EmptyState,
  MotionTransition,
  SearchBox,
  desktopLocale,
  type AppNavItem,
  type ScheduledTaskState,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Plus } from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { client, errorMessage } from "./api";
import ConfiguredExecutorsPane from "./components/ConfiguredExecutorsPane.vue";
import TaskEditor from "./components/TaskEditor.vue";
import TaskHistory from "./components/TaskHistory.vue";
import { buildTaskColumns } from "./definitions/columns";
import { ownerAppLabel, schedule, sourceLabel, stateLabel, time } from "./definitions/format";
import { resource } from "./definitions/permissions";
import type { TaskDraft, TaskRow } from "./definitions/types";
import { t } from "./i18n";
import { useTaskManagement } from "./useTaskManagement";

type SourceFilter = "all" | "user" | "app" | "memo";
type Tab = "schedules" | "executors";

const manager = useTaskManagement();
const activeTab = ref<Tab>("schedules");
const sidebarCollapsed = ref(false);
const search = ref("");
const status = ref<ScheduledTaskState | "">("");
const sourceFilter = ref<SourceFilter>("all");
const queryFailed = ref(false);
const loadedOnce = ref(false);
const appliedSearch = ref("");
const appliedStatus = ref<ScheduledTaskState | "">("");
const appliedSource = ref<SourceFilter>("all");
let lastNotifiedError = "";

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "schedules",
    label: t("tabSchedules"),
    icon: "lucide:calendar-clock",
  },
  {
    id: "executors",
    label: t("tabExecutors"),
    icon: "lucide:cpu",
    hidden: !manager.executorActions.read,
  },
]);

const [TaskGrid, gridApi] = useVbenVxeGrid<TaskRow>({
  permissionResource: resource,
  dataRefreshBlocked: () => manager.busy.value || manager.editorOpen.value,
  tableFeatures: { export: false, filter: false, refresh: () => refresh(false) },
  gridOptions: {
    columns: buildTaskColumns(),
    cellConfig: { height: 56, padding: false },
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    rowConfig: { isHover: true, keyField: "id" },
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
            queryFailed.value = false;
            lastNotifiedError = "";
            loadedOnce.value = true;
            return { result: result.items, page: { total: result.total } };
          } catch (caught) {
            queryFailed.value = true;
            const msg = errorMessage(caught);
            if (msg !== lastNotifiedError) {
              lastNotifiedError = msg;
              void manager.feedback.notifyError(caught, t("loadTasksFailed"));
            }
            throw caught;
          }
        },
      },
    },
  },
});

watch(desktopLocale, () => {
  gridApi.setGridOptions({ columns: buildTaskColumns() });
});

async function refresh(silent = false) {
  if (!gridApi.isMounted) return;
  if (!silent) lastNotifiedError = "";
  try {
    await gridApi.query({}, { silent });
  } catch {
    // Error notification is handled via host feedback in proxyConfig.ajax.query.
  }
}

async function reload() {
  appliedSearch.value = search.value.trim();
  appliedStatus.value = status.value;
  appliedSource.value = sourceFilter.value;
  lastNotifiedError = "";
  if (gridApi.isMounted) {
    try {
      await gridApi.reload();
    } catch {
      // Error notification is handled via host feedback in proxyConfig.ajax.query.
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
    !(await manager.feedback.message.question({
      title: t("deleteTaskTitle"),
      content: t("deleteTaskConfirm", { name: row.name ?? row.id }),
    }))
  ) {
    return;
  }
  if (await manager.remove(row)) await refresh();
}

function openOwnerApp(row: TaskRow) {
  if (!row.ownerAppId) return;
  void client.window.open(row.ownerAppId).catch((caught) => {
    void manager.feedback.notifyError(caught, t("openOwnerAppFailed"));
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
    <AppSidebarLayout
      v-model="activeTab"
      v-model:collapsed="sidebarCollapsed"
      :items="navItems"
      :loading="manager.loading.visible.value"
      :loading-text="manager.loading.text.value"
      :aria-label="t('navAriaLabel')"
      :content-padding="false"
      persistence-key="task-management.sidebar"
    >
      <section
        v-if="manager.ready.value && manager.actions.read && activeTab === 'schedules'"
        class="grid-shell"
        :class="{ 'query-failed': queryFailed && !loadedOnce }"
      >
        <TaskGrid @vue:mounted="mounted">
          <template #toolbar-actions>
            <SearchBox
              v-if="manager.visible.name"
              v-model="search"
              :aria-label="t('searchTaskAria')"
              :placeholder="t('searchTaskPlaceholder')"
              @search="reload"
              @clear="reload"
            />
            <select v-model="sourceFilter" :aria-label="t('sourceFilterAria')" @change="reload">
              <option value="all">{{ t("sourceAll") }}</option>
              <option value="user">{{ t("sourceUser") }}</option>
              <option value="app">{{ t("sourceApp") }}</option>
              <option value="memo">{{ t("sourceMemo") }}</option>
            </select>
            <select
              v-if="manager.visible.lastStatus"
              v-model="status"
              :aria-label="t('statusFilterAria')"
              @change="reload"
            >
              <option value="">{{ t("statusAll") }}</option>
              <option value="succeeded">{{ t("stateSucceeded") }}</option>
              <option value="failed">{{ t("stateFailed") }}</option>
              <option value="running">{{ t("stateRunning") }}</option>
              <option value="retrying">{{ t("stateRetrying") }}</option>
            </select>
          </template>
          <template #toolbar-tools>
            <span v-if="loadedOnce" class="refresh-status">{{ t("autoRefresh5s") }}</span>
            <button
              v-if="manager.actions.create"
              type="button"
              class="button primary"
              :disabled="manager.busy.value"
              @click="manager.edit()"
            >
              <Plus :size="14" />{{ t("createTask") }}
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
              {{ row.enabled ? t("enabledState") : t("pausedState") }}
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
            <div class="table-row-actions" :aria-label="t('taskActionsAria')">
              <button type="button" class="table-row-action" @click="manager.selected.value = row">
                {{ t("actionHistory") }}
              </button>
              <template v-if="row.managementMode === 'app'">
                <button
                  v-if="row.ownerAppId && row.ownerAppId !== 'builtin-memos'"
                  type="button"
                  class="table-row-action"
                  @click="openOwnerApp(row)"
                >
                  {{ t("actionOpenApp") }}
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
                  {{ t("actionRunNow") }}
                </button>
                <button
                  v-if="manager.actions.edit"
                  type="button"
                  class="table-row-action"
                  :disabled="manager.busy.value"
                  @click="manager.edit(row)"
                >
                  {{ t("actionEdit") }}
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
                  {{ row.enabled ? t("actionPause") : t("actionEnable") }}
                </button>
                <button
                  v-if="manager.actions.delete"
                  type="button"
                  class="table-row-action"
                  data-danger="true"
                  :disabled="manager.busy.value"
                  @click="remove(row)"
                >
                  {{ t("actionDelete") }}
                </button>
              </template>
            </div>
          </template>
        </TaskGrid>
        <div
          v-if="queryFailed && !loadedOnce"
          class="grid-empty-overlay"
          data-testid="task-query-failure"
        >
          <EmptyState
            icon="lucide:cloud-off"
            :title="t('loadTasksFailed')"
            :description="t('loadTasksFailedDesc')"
          >
            <button type="button" class="button" @click="refresh(false)">
              {{ t("reload") }}
            </button>
          </EmptyState>
        </div>
      </section>

      <ConfiguredExecutorsPane
        v-else-if="manager.ready.value && manager.executorActions.read && activeTab === 'executors'"
        :can-create="manager.executorActions.create"
        :can-edit="manager.executorActions.edit"
        :can-delete="manager.executorActions.delete"
      />

      <div v-else-if="manager.initFailed.value" class="unavailable">
        <EmptyState
          icon="lucide:cloud-off"
          :title="t('loadTasksFailed')"
          :description="t('loadTasksFailedDesc')"
        >
          <button type="button" class="button" @click="manager.initialize()">
            {{ t("reload") }}
          </button>
        </EmptyState>
      </div>

      <div v-else-if="manager.ready.value" class="unavailable">
        <EmptyState
          icon="lucide:lock-keyhole"
          :title="t('noReadPermissionTitle')"
          :description="t('noReadPermissionDesc')"
        />
      </div>
    </AppSidebarLayout>

    <TaskEditor
      :open="manager.editorOpen.value"
      :creating="!manager.editingId.value"
      :busy="manager.busy.value"
      :editable-fields="manager.editableFields.value"
      :initial="manager.initial.value"
      :executors="manager.executors.value"
      :configured-executors="manager.configuredExecutors.value"
      @cancel="manager.editorOpen.value = false"
      @save="save"
    />
    <MotionTransition preset="panel">
      <TaskHistory
        v-if="manager.selected.value"
        :key="manager.selected.value.id"
        :task="manager.selected.value"
        @close="manager.selected.value = undefined"
      />
    </MotionTransition>
  </main>
</template>
