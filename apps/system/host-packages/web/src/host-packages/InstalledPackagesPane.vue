<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import type { DesktopHostInstalledPackageItem, DesktopHostPackages } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { nextTick } from "vue";
import type { PackageText } from "./catalog";
import { installedPackageColumns } from "./columns";
import { classifyInstalledStatus, formatBytes, resolveInstalledSortQuery } from "./helpers";
import PackageName from "./PackageName.vue";
import PackageSummary from "./PackageSummary.vue";

const PAGE_SIZE = 50;

const props = defineProps<{
  hostPackages: DesktopHostPackages;
  search: string;
  jobBusy: boolean;
  confirmOpen: boolean;
  canManage: boolean;
  allowSudo: boolean;
  packageText: (name: string) => PackageText | undefined;
}>();

const emit = defineEmits<{
  openDetail: [name: string];
  removePackage: [row: DesktopHostInstalledPackageItem];
  loadError: [error: unknown];
}>();

const [InstalledGrid, gridApi] = useVbenVxeGrid<DesktopHostInstalledPackageItem>({
  persistenceKey: "host-packages-installed-grid",
  permissionResource: "host.package",
  dataRefreshBlocked: () => props.jobBusy || props.confirmOpen,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: installedPackageColumns(),
    height: "100%",
    rowConfig: { keyField: "name", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "name", order: "asc" },
      orders: ["desc", "asc", null],
    },
    proxyConfig: {
      sort: true,
      ajax: {
        query: async ({ page, sort, sorts }) => {
          try {
            const { sortBy, sortOrder } = resolveInstalledSortQuery({ sort, sorts });
            const res = await props.hostPackages.installed({
              search: props.search || undefined,
              sortBy,
              sortOrder,
              page: page?.currentPage ?? 1,
              pageSize: page?.pageSize ?? PAGE_SIZE,
            });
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

async function reload(preservePage = false): Promise<void> {
  await nextTick();
  if (!gridApi.isMounted) return;
  if (preservePage) await gridApi.query();
  else await gridApi.reload();
}

defineExpose({ reload });
</script>

<template>
  <div class="hp-grid-wrap" :aria-label="operationMessage('installedGridAria')">
    <InstalledGrid @vue:mounted="reload(true)">
      <template #name="{ row }">
        <PackageName
          :name="row.name"
          :text="packageText(row.name)"
          @open="emit('openDetail', $event)"
        >
          <span v-if="row.protected" class="hp-mini-tag warning">
            {{ operationMessage("coreProtectedTag") }}
          </span>
        </PackageName>
      </template>

      <template #version="{ row }">
        <span class="hp-mono hp-num">{{ row.version || "—" }}</span>
      </template>

      <template #size="{ row }">
        <span class="hp-num">{{ formatBytes(row.installedSizeBytes) }}</span>
      </template>

      <template #arch="{ row }">
        <span class="hp-mono hp-muted">{{ row.architecture || "—" }}</span>
      </template>

      <template #status="{ row }">
        <span class="hp-status-pill" :data-tone="classifyInstalledStatus(row.status).tone">
          {{ classifyInstalledStatus(row.status).label }}
        </span>
      </template>

      <template #summary="{ row }">
        <PackageSummary :text="packageText(row.name)" :summary="row.summary" />
      </template>

      <template #actions="{ row }">
        <div class="table-row-actions">
          <button type="button" class="table-row-action" @click="emit('openDetail', row.name)">
            {{ operationMessage("detailAction") }}
          </button>
          <button
            v-if="canManage"
            type="button"
            class="table-row-action"
            data-danger="true"
            :disabled="row.protected || !allowSudo || jobBusy"
            @click="emit('removePackage', row)"
          >
            {{
              row.protected ? operationMessage("protectedAction") : operationMessage("removeAction")
            }}
          </button>
        </div>
      </template>
    </InstalledGrid>
  </div>
</template>
