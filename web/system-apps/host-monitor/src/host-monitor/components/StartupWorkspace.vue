<script setup lang="ts">
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import type { HostMonitorModuleApi } from "../api";
import { startupColumns } from "../definitions/columns";
import { STARTUP_STATE_FILTERS } from "../definitions/constants";
import type { HostStartupItem, StartupStateFilter } from "../definitions/types";
import {
  classifyStartupAutostart,
  classifyStartupRuntime,
  errorMessage,
  filterAndSortStartupItems,
  formatBytes,
  formatPercent,
} from "../helpers";

const props = defineProps<{
  api: HostMonitorModuleApi;
  searchQuery: string;
  canManage: boolean;
  allowSudo: boolean;
  actionBusy: boolean;
}>();

const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error"];
  "startup-count-change": [count: number];
  "toggle-startup": [item: HostStartupItem, enabled: boolean];
}>();

const stateFilter = ref<StartupStateFilter>("all");
const allItems = ref<HostStartupItem[]>([]);

const enabledCount = computed(
  () =>
    allItems.value.filter((item) => classifyStartupAutostart(item.unitFileState).isEnabled).length,
);

const disabledCount = computed(
  () =>
    allItems.value.filter((item) => item.unitFileState.trim().toLowerCase() === "disabled").length,
);

const [StartupGrid, gridApi] = useVbenVxeGrid<HostStartupItem>({
  persistenceKey: "host-monitor-startup-grid-v1",
  dataRefreshBlocked: () => props.actionBusy,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: startupColumns(),
    height: "100%",
    rowConfig: { keyField: "unitName", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "unitName", order: "asc" },
      orders: ["asc", "desc", null],
    },
    proxyConfig: {
      sort: true,
      response: { list: "result" },
      ajax: {
        query: async ({ sort, sorts }) => {
          try {
            const response = await props.api.startupItems();
            allItems.value = response.items;
            emit("startup-count-change", response.items.length);

            const filtered = filterAndSortStartupItems(
              response.items,
              stateFilter.value,
              props.searchQuery,
              { sort, sorts },
            );
            return { result: filtered, page: { total: filtered.length } };
          } catch (error) {
            emit("notify", errorMessage(error, "加载宿主机 systemd 自启服务失败"), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

async function selectFilter(next: StartupStateFilter): Promise<void> {
  if (stateFilter.value === next) return;
  stateFilter.value = next;
  if (gridApi.isMounted) await gridApi.reload();
}

watch(
  () => props.searchQuery,
  async () => {
    if (gridApi.isMounted) {
      await gridApi.reload();
    }
  },
  { flush: "post" },
);

async function refresh(silent = false): Promise<void> {
  if (!gridApi.isMounted) return;
  if (silent && props.actionBusy) return;
  await gridApi.query({}, { silent });
}

defineExpose({ refresh });

onMounted(async () => {
  await nextTick();
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
});
</script>

<template>
  <section
    class="hm-workspace"
    aria-label="宿主机 systemd 开机自启应用"
    data-testid="startup-workspace"
  >
    <div class="hm-subtoolbar">
      <div class="hm-filter-pills" role="tablist" aria-label="自启服务筛选">
        <button
          v-for="pill in STARTUP_STATE_FILTERS"
          :key="pill.key"
          type="button"
          role="tab"
          class="hm-filter-pill"
          :class="{ active: stateFilter === pill.key }"
          :aria-selected="stateFilter === pill.key"
          @click="selectFilter(pill.key)"
        >
          {{ pill.label }}
        </button>
      </div>

      <div class="hm-subtoolbar-right hm-num">
        <span class="hm-summary-stat">
          已启用 <strong>{{ enabledCount }}</strong> · 已禁用 <strong>{{ disabledCount }}</strong> ·
          共 <strong>{{ allItems.length }}</strong> 项
        </span>
      </div>
    </div>

    <div class="hm-grid-container">
      <StartupGrid>
        <template #unit="{ row }">
          <div class="hm-proc-name-cell">
            <strong class="hm-mono hm-proc-unit-title">{{ row.unitName }}</strong>
            <span class="hm-proc-cmd">{{ row.description || "—" }}</span>
          </div>
        </template>

        <template #autostart="{ row }">
          <span
            class="hm-status-pill"
            :data-tone="classifyStartupAutostart(row.unitFileState).tone"
          >
            {{ classifyStartupAutostart(row.unitFileState).label }}
          </span>
        </template>

        <template #runtime="{ row }">
          <span
            class="hm-status-pill"
            :data-tone="classifyStartupRuntime(row.activeState, row.subState).tone"
          >
            {{ classifyStartupRuntime(row.activeState, row.subState).label }}
          </span>
        </template>

        <template #pid="{ row }">
          <span class="hm-mono hm-num" :class="{ 'hm-muted': row.mainPid <= 0 }">
            {{ row.mainPid > 0 ? row.mainPid : "—" }}
          </span>
        </template>

        <template #cpu="{ row }">
          <span class="hm-num" :class="{ 'hm-muted': row.cpuUsagePercent === null }">
            {{ formatPercent(row.cpuUsagePercent) }}
          </span>
        </template>

        <template #memory="{ row }">
          <span class="hm-num" :class="{ 'hm-muted': row.memoryCurrentBytes === null }">
            {{ formatBytes(row.memoryCurrentBytes) }}
          </span>
        </template>

        <template #actions="{ row }">
          <div class="table-row-actions">
            <template v-if="canManage">
              <button
                v-if="classifyStartupAutostart(row.unitFileState).canToggle"
                type="button"
                class="table-row-action"
                :data-danger="
                  classifyStartupAutostart(row.unitFileState).isEnabled ? 'true' : undefined
                "
                :disabled="actionBusy || !allowSudo"
                :aria-description="
                  !allowSudo
                    ? '切换 systemd 开机自启需要 AllowSudo 权限'
                    : classifyStartupAutostart(row.unitFileState).isEnabled
                      ? `禁用 ${row.unitName} 开机自启`
                      : `启用 ${row.unitName} 开机自启`
                "
                @click="
                  emit(
                    'toggle-startup',
                    row,
                    !classifyStartupAutostart(row.unitFileState).isEnabled,
                  )
                "
              >
                {{
                  classifyStartupAutostart(row.unitFileState).isEnabled ? "禁用自启" : "启用自启"
                }}
              </button>
              <span v-else class="hm-muted"> 系统托管 </span>
            </template>
            <span v-else class="hm-muted">只读</span>
          </div>
        </template>
      </StartupGrid>
    </div>
  </section>
</template>
