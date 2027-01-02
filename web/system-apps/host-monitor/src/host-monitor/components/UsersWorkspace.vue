<script setup lang="ts">
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { UserCheck } from "lucide-vue-next";
import { nextTick, onMounted, ref, watch } from "vue";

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
            emit("notify", errorMessage(error, "加载宿主机活跃用户资源统计失败"), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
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
  async () => {
    if (gridApi.isMounted) await gridApi.query({}, { silent: true });
  },
  { flush: "post" },
);

onMounted(async () => {
  await nextTick();
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
});
</script>

<template>
  <section class="hm-workspace" aria-label="宿主机活跃用户资源聚合" data-testid="users-workspace">
    <div class="hm-subtoolbar">
      <div class="hm-subtoolbar-title">
        <UserCheck :size="14" />
        <span>按 Linux 系统用户聚合当前运行与睡眠进程资源占用</span>
      </div>
      <div class="hm-subtoolbar-right hm-num">
        <span class="hm-summary-stat">
          活跃用户 <strong>{{ userTotal }}</strong> 名 · 合计进程
          <strong>{{ activeProcessSum }}</strong> 个
        </span>
      </div>
    </div>

    <div class="hm-grid-container">
      <UsersGrid>
        <template #username="{ row }">
          <div class="hm-user-primary">
            <strong class="hm-mono">{{ row.username }}</strong>
            <span v-if="row.uid === 0" class="hm-unit-badge">root 特权账户</span>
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
              查看进程
            </button>
          </div>
        </template>
      </UsersGrid>
    </div>
  </section>
</template>
