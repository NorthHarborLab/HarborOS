<script setup lang="ts">
import { desktopLocale } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { UserCheck } from "lucide-vue-next";
import { ref, watch } from "vue";
import { userColumns } from "../definitions/columns";
import type { HostMonitorSnapshot, HostUserMetric } from "../definitions/types";
import {
  classifyCpuHeatTier,
  classifyMemoryHeatTier,
  errorMessage,
  formatBytes,
  formatPercent,
  sortUserMetrics,
} from "../helpers";
import { t } from "../i18n";

const props = defineProps<{
  snapshot?: HostMonitorSnapshot;
  searchQuery: string;
}>();

const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error"];
  "view-user-processes": [username: string];
}>();

const userTotal = ref(0);
const activeProcessSum = ref(0);

const [UsersGrid, gridApi] = useVbenVxeGrid<HostUserMetric>({
  persistenceKey: "host-monitor-users-grid-v1",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: userColumns(),
    height: "100%",
    rowConfig: { keyField: "username", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "cpuPercent", order: "desc" },
      orders: ["desc", "asc", null],
    },
    proxyConfig: {
      sort: true,
      response: { list: "result" },
      ajax: {
        query: async ({ sort, sorts }) => {
          try {
            const snapshot = props.snapshot;
            if (!snapshot) return { result: [], page: { total: 0 } };

            const kw = props.searchQuery.trim().toLowerCase();
            const filtered = kw
              ? snapshot.users.filter(
                  (u) => u.username.toLowerCase().includes(kw) || String(u.uid).includes(kw),
                )
              : snapshot.users;

            const sorted = sortUserMetrics(filtered, { sort, sorts });
            userTotal.value = sorted.length;
            activeProcessSum.value = sorted.reduce((acc, item) => acc + item.processCount, 0);
            return { result: sorted, page: { total: sorted.length } };
          } catch (error) {
            emit("notify", errorMessage(error, t("loadUserMetricsFailed")), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

watch(desktopLocale, () => {
  if (gridApi.isMounted) {
    gridApi.setGridOptions({ columns: userColumns() });
  }
});

watch(
  () => props.searchQuery,
  async () => {
    if (gridApi.isMounted) {
      await gridApi.reload();
    }
  },
  { flush: "post" },
);

watch(
  () => props.snapshot,
  async (_, previous) => {
    if (gridApi.isMounted) await gridApi.query({}, { silent: Boolean(previous) });
  },
  { flush: "post" },
);

function loadMountedSnapshot() {
  if (props.snapshot && gridApi.isMounted) return gridApi.reload();
}
</script>

<template>
  <section class="hm-workspace" :aria-label="t('usersWorkspaceAria')" data-testid="users-workspace">
    <div class="hm-subtoolbar">
      <div class="hm-subtoolbar-title">
        <UserCheck :size="14" />
        <span>{{ t("usersSubtoolbarTitle") }}</span>
      </div>
      <div class="hm-subtoolbar-right hm-num">
        <span class="hm-summary-stat">
          {{ t("usersSummaryStat", { users: userTotal, procs: activeProcessSum }) }}
        </span>
      </div>
    </div>

    <div class="hm-grid-container">
      <UsersGrid @vue:mounted="loadMountedSnapshot">
        <template #username="{ row }">
          <div class="hm-user-primary">
            <strong class="hm-mono">{{ row.username }}</strong>
            <span v-if="row.uid === 0" class="hm-unit-badge">{{ t("rootAccountBadge") }}</span>
          </div>
        </template>

        <template #uid="{ row }">
          <span class="hm-mono hm-num">{{ row.uid }}</span>
        </template>

        <template #processCount="{ row }">
          <strong class="hm-num">{{ row.processCount }}</strong>
        </template>

        <template #threadCount="{ row }">
          <span class="hm-num">{{ row.threadCount }}</span>
        </template>

        <template #cpu="{ row }">
          <div class="hm-heat-cell hm-num" :data-heat="classifyCpuHeatTier(row.cpuPercent)">
            <strong>{{ formatPercent(row.cpuPercent) }}</strong>
          </div>
        </template>

        <template #memory="{ row }">
          <div
            class="hm-heat-cell hm-heat-stack hm-num"
            :data-heat="classifyMemoryHeatTier(row.memoryPercent)"
          >
            <strong>{{ formatBytes(row.memoryBytes) }}</strong>
            <small>{{ formatPercent(row.memoryPercent) }}</small>
          </div>
        </template>

        <template #actions="{ row }">
          <div class="table-row-actions">
            <button
              type="button"
              class="table-row-action"
              :data-testid="`view-user-processes-${row.username}`"
              @click="emit('view-user-processes', row.username)"
            >
              {{ t("viewProcesses") }}
            </button>
          </div>
        </template>
      </UsersGrid>
    </div>
  </section>
</template>
