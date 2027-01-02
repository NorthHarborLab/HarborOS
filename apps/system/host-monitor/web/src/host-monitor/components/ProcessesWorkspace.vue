<script setup lang="ts">
import { desktopLocale } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { ChevronDown, Shield, User, X } from "lucide-vue-next";
import { computed, nextTick, ref, watch } from "vue";
import { processColumns } from "../definitions/columns";
import { DEFAULT_PROCESS_LIMIT, getProcessStateFilters } from "../definitions/constants";
import type {
  HostMonitorSnapshot,
  HostMonitorSnapshotQuery,
  HostProcessItem,
  ProcessSortField,
  ProcessSortOrder,
  ProcessStateFilter,
} from "../definitions/types";
import {
  classifyCpuHeatTier,
  classifyDiskRateHeatTier,
  classifyMemoryHeatTier,
  classifyProcessState,
  errorMessage,
  formatByteRate,
  formatBytes,
  formatPercent,
  processDisplayName,
  resolveProcessDiskTotalRate,
  resolveProcessSortQuery,
} from "../helpers";
import { t } from "../i18n";

const props = defineProps<{
  snapshot?: HostMonitorSnapshot;
  searchQuery: string;
  userFilter: string;
  canManage: boolean;
  actionBusy: boolean;
  modalBlocking: boolean;
  openingDirectoryPid?: number | null;
}>();

const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error"];
  query: [value: HostMonitorSnapshotQuery];
  "update:userFilter": [username: string];
  "open-detail": [process: HostProcessItem];
  "focus-ports": [process: HostProcessItem];
  "open-directory": [process: HostProcessItem];
  "open-priority": [process: HostProcessItem];
  "terminate-graceful": [process: HostProcessItem];
  "terminate-force": [process: HostProcessItem];
}>();

const moreMenu = ref<HTMLElement>();
const selected = ref<HostProcessItem>();
let trigger: HTMLElement | undefined;

async function showMore(event: MouseEvent, row: HostProcessItem) {
  const button = event.currentTarget;
  const menu = moreMenu.value;
  if (!(button instanceof HTMLElement) || !menu) return;
  if (menu.matches(":popover-open")) {
    menu.hidePopover();
    if (button === trigger) return;
  }
  trigger = button;
  selected.value = row;
  await nextTick();
  const rect = button.getBoundingClientRect();
  menu.showPopover();
  menu.style.left = Math.max(4, rect.right - menu.offsetWidth) + "px";
  menu.style.top =
    (rect.bottom + menu.offsetHeight + 6 < innerHeight
      ? rect.bottom + 4
      : Math.max(4, rect.top - menu.offsetHeight - 4)) + "px";
  menu.querySelector("button")?.focus({ preventScroll: true });
}

function menuToggled() {
  if (!moreMenu.value?.matches(":popover-open")) {
    selected.value = undefined;
    if (gridApi.isMounted) void gridApi.query({}, { silent: true });
  }
}

const stateFilter = ref<ProcessStateFilter>("all");
const sortBy = ref<ProcessSortField>("cpu");
const sortOrder = ref<ProcessSortOrder>("desc");
const totalProcesses = ref(0);
const displayedCount = ref(0);
const knownUsers = ref<string[]>([]);

const stateFilterPills = computed(() => getProcessStateFilters());
const activeStateQueryValue = computed(
  () => stateFilterPills.value.find((item) => item.key === stateFilter.value)?.backendQueryValue,
);

const [ProcessGrid, gridApi] = useVbenVxeGrid<HostProcessItem>({
  persistenceKey: "host-monitor-processes-grid-v2",
  dataRefreshBlocked: () => props.actionBusy || props.modalBlocking,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: processColumns(),
    height: "100%",
    rowConfig: { keyField: "pid", isHover: true },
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
            const resolved = resolveProcessSortQuery({ sort, sorts });
            sortBy.value = resolved.sortBy;
            sortOrder.value = resolved.sortOrder;

            emit("query", {
              search: props.searchQuery.trim() || undefined,
              user: props.userFilter.trim() || undefined,
              state: activeStateQueryValue.value,
              sortBy: resolved.sortBy,
              sortOrder: resolved.sortOrder,
              limit: DEFAULT_PROCESS_LIMIT,
            });

            const snapshot = props.snapshot;
            if (!snapshot) return { result: [], page: { total: 0 } };
            totalProcesses.value = snapshot.totalProcesses;
            knownUsers.value = snapshot.users.map((u) => u.username);

            const items =
              stateFilter.value === "all"
                ? snapshot.processes
                : snapshot.processes.filter(
                    (proc) => classifyProcessState(proc.state).group === stateFilter.value,
                  );

            displayedCount.value = items.length;
            return { result: items, page: { total: items.length } };
          } catch (error) {
            emit("notify", errorMessage(error, t("sampleProcessSnapshotFailed")), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

watch(desktopLocale, () => {
  if (gridApi.isMounted) {
    gridApi.setGridOptions({ columns: processColumns() });
  }
});

async function selectStateFilter(next: ProcessStateFilter): Promise<void> {
  if (stateFilter.value === next) return;
  stateFilter.value = next;
  if (gridApi.isMounted) await gridApi.reload();
}

function onUserSelectChange(event: Event): void {
  const target = event.target as HTMLSelectElement;
  emit("update:userFilter", target.value);
}

function clearUserFilter(): void {
  emit("update:userFilter", "");
}

watch(
  () => [props.searchQuery, props.userFilter] as const,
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
    if (selected.value) {
      const current = props.snapshot?.processes.find((item) => item.pid === selected.value?.pid);
      if (
        current &&
        current.startTimeUtc === selected.value.startTimeUtc &&
        current.name === selected.value.name
      ) {
        selected.value = current;
        return;
      }
      moreMenu.value?.hidePopover();
    }
    if (gridApi.isMounted) await gridApi.query({}, { silent: Boolean(previous) });
  },
  { flush: "post" },
);

function loadMountedSnapshot() {
  if (props.snapshot && gridApi.isMounted) return gridApi.reload();
}
</script>

<template>
  <section
    class="hm-workspace hm-processes"
    :aria-label="t('processesAria')"
    data-testid="processes-workspace"
  >
    <div class="hm-subtoolbar">
      <div class="hm-filter-pills" role="tablist" :aria-label="t('processStateFilterAria')">
        <button
          v-for="pill in stateFilterPills"
          :key="pill.key"
          type="button"
          role="tab"
          class="hm-filter-pill"
          :class="{ active: stateFilter === pill.key }"
          :aria-selected="stateFilter === pill.key"
          @click="selectStateFilter(pill.key)"
        >
          {{ pill.label }}
        </button>
      </div>

      <div class="hm-user-filter-wrap">
        <User :size="14" aria-hidden="true" />
        <select
          :value="userFilter"
          class="hm-compact-select"
          :aria-label="t('userFilterAria')"
          data-testid="processes-user-select"
          @change="onUserSelectChange"
        >
          <option value="">{{ t("allUsers") }}</option>
          <option v-for="uname in knownUsers" :key="uname" :value="uname">
            {{ uname }}
          </option>
        </select>
        <button
          v-if="userFilter"
          type="button"
          class="hm-chip-clear"
          :aria-description="t('clearUserFilterDesc', { user: userFilter })"
          @click="clearUserFilter"
        >
          <span>{{ userFilter }}</span>
          <X :size="14" />
        </button>
      </div>

      <div class="hm-subtoolbar-right hm-num">
        <span class="hm-summary-stat">
          {{ t("showingProcessesStat", { shown: displayedCount, total: totalProcesses }) }}
        </span>
      </div>
    </div>

    <div class="hm-grid-container" @scroll.capture="moreMenu?.hidePopover()">
      <ProcessGrid @vue:mounted="loadMountedSnapshot">
        <template #name="{ row }">
          <div class="hm-proc-title-row">
            <button
              type="button"
              class="hm-proc-link"
              :aria-description="
                [row.name, row.unitName, row.commandLine].filter(Boolean).join(' · ')
              "
              @click="emit('open-detail', row)"
            >
              {{ processDisplayName(row) }}
            </button>
            <span
              v-if="row.isProtected"
              class="hm-protected-tag"
              :aria-label="t('protectedProcessAria')"
              ><Shield :size="14"
            /></span>
          </div>
        </template>

        <template #pid="{ row }">
          <span class="hm-mono hm-num">{{ row.pid }}</span>
        </template>

        <template #state="{ row }">
          <span class="hm-status-pill" :data-tone="classifyProcessState(row.state).tone">
            {{ classifyProcessState(row.state).label }}
          </span>
        </template>

        <template #username="{ row }">
          <button
            type="button"
            class="hm-user-cell-btn hm-mono"
            :aria-description="t('filterByUserCellDesc', { user: row.username, uid: row.uid })"
            @click="emit('update:userFilter', row.username)"
          >
            {{ row.username }}
          </button>
        </template>

        <template #cpu="{ row }">
          <div class="hm-heat-cell hm-num" :data-heat="classifyCpuHeatTier(row.cpuPercent)">
            <strong>{{ formatPercent(row.cpuPercent) }}</strong>
          </div>
        </template>

        <template #memory="{ row }">
          <div class="hm-heat-cell hm-num" :data-heat="classifyMemoryHeatTier(row.memoryPercent)">
            <strong>{{ formatBytes(row.memoryRssBytes) }}</strong>
          </div>
        </template>
        <template #disk="{ row }">
          <div
            class="hm-heat-cell hm-num"
            :data-heat="classifyDiskRateHeatTier(resolveProcessDiskTotalRate(row))"
          >
            {{ formatByteRate(resolveProcessDiskTotalRate(row)) }}
          </div>
        </template>
        <template #threads="{ row }">
          <span class="hm-num">{{ row.threads }}</span>
        </template>

        <template #nice="{ row }">
          <span class="hm-mono hm-num" :class="{ 'hm-accent-strong': row.nice < 0 }">
            {{ row.nice > 0 ? `+${row.nice}` : row.nice }}
          </span>
        </template>

        <template #actions="{ row }">
          <div class="table-row-actions">
            <button type="button" class="table-row-action" @click="emit('open-detail', row)">
              {{ t("details") }}
            </button>
            <button
              v-if="canManage"
              type="button"
              class="table-row-action"
              :disabled="actionBusy || row.isProtected"
              :aria-description="
                row.isProtected ? t('protectedCannotTerminateDesc') : t('sendSigtermDesc')
              "
              @click="emit('terminate-graceful', row)"
            >
              {{ t("endTask") }}
            </button>
            <button
              type="button"
              class="table-row-action"
              popovertarget="process-options"
              aria-controls="process-options"
              :aria-expanded="selected?.pid === row.pid"
              @click.prevent.stop="showMore($event, row)"
            >
              {{ t("more") }}<ChevronDown :size="14" />
            </button>
          </div>
        </template>
      </ProcessGrid>
    </div>
    <div
      id="process-options"
      ref="moreMenu"
      popover="auto"
      role="group"
      :aria-label="t('moreProcessActionsAria')"
      class="hm-process-menu"
      @toggle="menuToggled"
      @click="moreMenu?.hidePopover()"
      @keydown.esc="trigger?.focus({ preventScroll: true })"
    >
      <template v-if="selected">
        <button type="button" :disabled="selected.pid < 1" @click="emit('focus-ports', selected)">
          {{ t("viewListeningPorts") }}
        </button>
        <button
          type="button"
          :disabled="openingDirectoryPid != null"
          @click="emit('open-directory', selected)"
        >
          {{
            openingDirectoryPid === selected.pid ? t("locatingDirectory") : t("openContainingDir")
          }}
        </button>
        <template v-if="canManage">
          <button
            type="button"
            :disabled="actionBusy || selected.isProtected"
            @click="emit('open-priority', selected)"
          >
            {{ t("priority") }}
          </button>
          <button
            type="button"
            class="danger"
            :disabled="actionBusy || selected.isProtected"
            @click="emit('terminate-force', selected)"
          >
            {{ t("forceKill") }}
          </button>
        </template>
      </template>
    </div>
  </section>
</template>
