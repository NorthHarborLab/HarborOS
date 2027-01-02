<script setup lang="ts">
import {
  EmptyState,
  desktopLocale,
  useAppFeedback,
  type ScheduledTaskExecution,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { X } from "lucide-vue-next";
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import { client, errorMessage } from "../api";
import { buildHistoryColumns } from "../definitions/columns";
import { schedule, stateLabel, time } from "../definitions/format";
import { resource } from "../definitions/permissions";
import type { TaskRow } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{ task: TaskRow }>();
const emit = defineEmits<{ close: [] }>();
const feedback = useAppFeedback(client);
const queryFailed = ref(false);
const currentTask = ref(props.task);
const loadedOnce = ref(false);
let lastNotifiedError = "";

const [HistoryGrid, gridApi] = useVbenVxeGrid<ScheduledTaskExecution>({
  permissionResource: resource,
  tableFeatures: { export: false, filter: false, refresh: () => refresh(false) },
  gridOptions: {
    columns: buildHistoryColumns(),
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
            queryFailed.value = false;
            lastNotifiedError = "";
            loadedOnce.value = true;
            return { result: page.items, page: { total: page.total } };
          } catch (caught) {
            queryFailed.value = true;
            const msg = errorMessage(caught);
            if (msg !== lastNotifiedError) {
              lastNotifiedError = msg;
              void feedback.notifyError(caught, t("loadHistoryFailed"));
            }
            throw caught;
          }
        },
      },
    },
  },
});

watch(desktopLocale, () => {
  gridApi.setGridOptions({ columns: buildHistoryColumns() });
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

async function mounted() {
  if (gridApi.isMounted) {
    try {
      await gridApi.reload();
    } catch {
      // Error notification is handled via host feedback in proxyConfig.ajax.query.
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
  <aside class="task-history" :aria-label="t('taskHistoryAria')" data-testid="task-history">
    <header class="history-header">
      <div>
        <small>{{ t("taskDetailsCaption") }}</small>
        <h2>{{ currentTask.name ?? currentTask.id }}</h2>
      </div>
      <button
        class="icon-button"
        type="button"
        :aria-label="t('closeDetailsAria')"
        @click="emit('close')"
      >
        <X :size="18" />
      </button>
    </header>
    <dl class="task-overview">
      <template v-if="currentTask.targetService !== undefined">
        <dt>{{ t("fieldTargetModule") }}</dt>
        <dd>{{ currentTask.targetService }}</dd>
      </template>
      <template v-if="currentTask.executorKey !== undefined">
        <dt>{{ t("colExecutor") }}</dt>
        <dd>{{ currentTask.executorKey }}</dd>
      </template>
      <template v-if="currentTask.scheduleKind !== undefined">
        <dt>{{ t("colSchedule") }}</dt>
        <dd>{{ schedule(currentTask) }}</dd>
      </template>
      <template v-if="currentTask.lastStatus !== undefined">
        <dt>{{ t("colLastStatus") }}</dt>
        <dd>{{ stateLabel(currentTask.lastStatus) }}</dd>
      </template>
      <template v-if="currentTask.lastErrorMessage">
        <dt>{{ t("colFailureReason") }}</dt>
        <dd class="error-text">{{ currentTask.lastErrorMessage }}</dd>
      </template>
      <template v-if="currentTask.description">
        <dt>{{ t("colDescription") }}</dt>
        <dd>{{ currentTask.description }}</dd>
      </template>
    </dl>
    <section class="history-grid-shell" :class="{ 'query-failed': queryFailed && !loadedOnce }">
      <HistoryGrid @vue:mounted="mounted">
        <template #toolbar-actions>
          <strong class="section-label">{{ t("actionHistory") }}</strong>
        </template>
        <template #toolbar-tools>
          <span v-if="loadedOnce" class="refresh-status">{{ t("autoRefresh5s") }}</span>
        </template>
        <template #source="{ row }">{{
          row.source === "manual"
            ? t("triggerManual")
            : row.source === "scheduled"
              ? t("triggerScheduled")
              : "—"
        }}</template>
        <template #status="{ row }">
          <span class="status-pill" :data-state="row.status">{{ stateLabel(row.status) }}</span>
        </template>
        <template #scheduledAt="{ row }">{{ time(row.scheduledAt) }}</template>
        <template #completedAt="{ row }">{{ time(row.completedAt) }}</template>
      </HistoryGrid>
      <div v-if="queryFailed && !loadedOnce" class="grid-empty-overlay">
        <EmptyState
          icon="lucide:cloud-off"
          :title="t('loadHistoryFailed')"
          :description="t('loadHistoryFailedDesc')"
          compact
        >
          <button type="button" class="button" @click="refresh(false)">
            {{ t("reload") }}
          </button>
        </EmptyState>
      </div>
    </section>
  </aside>
</template>
