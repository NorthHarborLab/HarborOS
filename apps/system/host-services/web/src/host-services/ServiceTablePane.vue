<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import type {
  DesktopHostServiceControlAction,
  DesktopHostServiceItem,
  DesktopHostServiceList,
  DesktopHostServiceStateFilter,
  DesktopHostServices,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { ChevronDown, Star } from "lucide-vue-next";
import { nextTick } from "vue";
import { hostServiceColumns } from "./columns";
import {
  clampCpuBarRatio,
  classifyCpuLoadTone,
  classifyServiceRuntimeTone,
  classifyUnitFileTone,
  formatBytes,
  formatCpuPercent,
  formatServiceRuntimeLabel,
  formatUnitFileLabel,
  hasValidCpuPercent,
  resolveServiceMemoryBytes,
  resolveServiceSortQuery,
} from "./helpers";
import type { ServiceDetailTab } from "./HostServiceDetailModal.vue";

const PAGE_SIZE = 50;

const props = defineProps<{
  hostServices: DesktopHostServices;
  stateFilter: DesktopHostServiceStateFilter;
  appliedSearch: string;
  actionBusy: boolean;
  confirmOpen: boolean;
  menuUnitName?: string;
  favoriteBusyUnit: string | null;
  canControlRow: (row: DesktopHostServiceItem) => boolean;
}>();

const emit = defineEmits<{
  loaded: [result: DesktopHostServiceList];
  loadError: [error: unknown];
  toggleFavorite: [row: DesktopHostServiceItem];
  openDetail: [row: DesktopHostServiceItem, tab: ServiceDetailTab];
  requestControl: [row: DesktopHostServiceItem, action: DesktopHostServiceControlAction];
  toggleMore: [event: MouseEvent, row: DesktopHostServiceItem];
  hideMenu: [];
}>();

const [ServiceGrid, gridApi] = useVbenVxeGrid<DesktopHostServiceItem>({
  persistenceKey: "host-services-grid-v2",
  permissionResource: "host.service",
  dataRefreshBlocked: () => props.actionBusy || props.confirmOpen || Boolean(props.menuUnitName),
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: hostServiceColumns(),
    height: "100%",
    cellConfig: { height: 48, padding: false },
    headerCellConfig: { height: 36, padding: false },
    rowConfig: { keyField: "unitName", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "favorite", order: "desc" },
      orders: ["desc", "asc", null],
    },
    proxyConfig: {
      sort: true,
      ajax: {
        query: async ({ page, sort, sorts }) => {
          try {
            const { sortBy, sortOrder } = resolveServiceSortQuery({ sort, sorts });
            const res = await props.hostServices.list({
              state: props.stateFilter,
              search: props.appliedSearch || undefined,
              sortBy,
              sortOrder,
              page: page?.currentPage ?? 1,
              pageSize: page?.pageSize ?? PAGE_SIZE,
            });
            emit("loaded", res);
            return { result: res.items, page: { total: res.total } };
          } catch (error) {
            emit("loadError", error);
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

async function reload(): Promise<void> {
  await nextTick();
  if (gridApi.isMounted) await gridApi.reload();
}

async function query(silent = false): Promise<void> {
  await nextTick();
  if (gridApi.isMounted) await gridApi.query({}, { silent });
}

defineExpose({
  reload,
  query,
});
</script>

<template>
  <section
    class="hs-grid-wrap"
    :aria-label="operationMessage('gridAria')"
    @scroll.capture="emit('hideMenu')"
  >
    <ServiceGrid @vue:mounted="query()">
      <template #favorite="{ row }">
        <button
          type="button"
          class="hs-star-btn"
          :class="{ active: row.favorite }"
          :disabled="favoriteBusyUnit === row.unitName"
          :aria-label="
            row.favorite
              ? operationMessage('unpinUnitAria', row.unitName)
              : operationMessage('pinUnitAria', row.unitName)
          "
          @click="emit('toggleFavorite', row)"
        >
          <Star :size="16" />
        </button>
      </template>

      <template #unit="{ row }">
        <div class="hs-unit-cell">
          <button
            type="button"
            class="hs-unit-link hs-mono"
            :aria-description="row.unitName"
            @click="emit('openDetail', row, 'overview')"
          >
            {{ row.unitName }}
          </button>
          <span class="hs-unit-desc">
            {{ row.description || row.displayName || "—" }}
          </span>
        </div>
      </template>

      <template #runtime="{ row }">
        <span
          class="hs-status-pill"
          :data-tone="classifyServiceRuntimeTone(row.activeState, row.subState)"
        >
          {{ formatServiceRuntimeLabel(row.activeState, row.subState) }}
        </span>
      </template>

      <template #autostart="{ row }">
        <span class="hs-status-pill" :data-tone="classifyUnitFileTone(row.unitFileState)">
          {{ formatUnitFileLabel(row.unitFileState) }}
        </span>
      </template>

      <template #pid="{ row }">
        <span class="hs-mono hs-num" :class="{ 'hs-muted': row.mainPid <= 0 }">
          {{ row.mainPid > 0 ? row.mainPid : "—" }}
        </span>
      </template>

      <template #cpu="{ row }">
        <div v-if="hasValidCpuPercent(row.cpuUsagePercent)" class="hs-cpu-cell hs-num">
          <span class="hs-cpu-value">{{ formatCpuPercent(row.cpuUsagePercent) }}</span>
          <span class="hs-cpu-track" aria-hidden="true">
            <span
              class="hs-cpu-fill"
              :data-tone="classifyCpuLoadTone(row.cpuUsagePercent)"
              :style="{ transform: `scaleX(${clampCpuBarRatio(row.cpuUsagePercent)})` }"
            />
          </span>
        </div>
        <span v-else class="hs-muted hs-num">—</span>
      </template>

      <template #memory="{ row }">
        <span class="hs-num" :class="{ 'hs-muted': resolveServiceMemoryBytes(row) === null }">
          {{ formatBytes(resolveServiceMemoryBytes(row)) }}
        </span>
      </template>

      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            v-if="canControlRow(row)"
            type="button"
            class="table-row-action"
            :disabled="actionBusy"
            @click="emit('requestControl', row, 'restart')"
          >
            {{ operationMessage("restartAction") }}
          </button>
          <button type="button" class="table-row-action" @click="emit('openDetail', row, 'logs')">
            {{ operationMessage("logsAction") }}
          </button>
          <button
            type="button"
            class="table-row-action"
            popovertarget="service-options"
            aria-controls="service-options"
            :aria-expanded="menuUnitName === row.unitName"
            @click.prevent.stop="emit('toggleMore', $event, row)"
          >
            {{ operationMessage("moreAction") }}<ChevronDown :size="14" />
          </button>
        </div>
      </template>
    </ServiceGrid>
  </section>
</template>
