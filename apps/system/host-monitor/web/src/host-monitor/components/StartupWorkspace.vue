<script setup lang="ts">
import { desktopLocale } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import type { HostMonitorModuleApi } from "../api";
import { startupColumns } from "../definitions/columns";
import { getStartupStateFilters } from "../definitions/constants";
import type { HostStartupItem, StartupStateFilter } from "../definitions/types";
import {
  classifyStartupAutostart,
  classifyStartupRuntime,
  errorMessage,
  filterAndSortStartupItems,
  formatBytes,
  formatPercent,
} from "../helpers";
import { t } from "../i18n";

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
const startupFilterPills = computed(() => getStartupStateFilters());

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
            emit("notify", errorMessage(error, t("loadStartupFailed")), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

watch(desktopLocale, () => {
  if (gridApi.isMounted) {
    gridApi.setGridOptions({ columns: startupColumns() });
  }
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
    :aria-label="t('startupWorkspaceAria')"
    data-testid="startup-workspace"
  >
    <div class="hm-subtoolbar">
      <div class="hm-filter-pills" role="tablist" :aria-label="t('startupFilterAria')">
        <button
          v-for="pill in startupFilterPills"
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
          {{
            t("startupSummaryStat", {
              enabled: enabledCount,
              disabled: disabledCount,
              total: allItems.length,
            })
          }}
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
                    ? t('startupNeedAllowSudoDesc')
                    : classifyStartupAutostart(row.unitFileState).isEnabled
                      ? t('disableUnitAutostartDesc', { unit: row.unitName })
                      : t('enableUnitAutostartDesc', { unit: row.unitName })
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
                  classifyStartupAutostart(row.unitFileState).isEnabled
                    ? t("disableAutostartBtn")
                    : t("enableAutostartBtn")
                }}
              </button>
              <span v-else class="hm-muted">{{ t("systemManaged") }}</span>
            </template>
            <span v-else class="hm-muted">{{ t("readOnly") }}</span>
          </div>
        </template>
      </StartupGrid>
    </div>
  </section>
</template>
