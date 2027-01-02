<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import type { DesktopHostPackages, DesktopHostUpgradablePackageItem } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { nextTick } from "vue";
import type { PackageText } from "./catalog";
import { upgradablePackageColumns } from "./columns";
import { sortUpgradablePackages } from "./helpers";
import PackageName from "./PackageName.vue";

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
  counts: [payload: { total: number; securityCount: number }];
  openDetail: [name: string];
  upgradePackage: [name: string];
  loadError: [error: unknown];
}>();

const [UpgradableGrid, gridApi] = useVbenVxeGrid<DesktopHostUpgradablePackageItem>({
  persistenceKey: "host-packages-upgradable-grid",
  dataRefreshBlocked: () => props.jobBusy || props.confirmOpen,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: upgradablePackageColumns(),
    height: "100%",
    rowConfig: { keyField: "name", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          try {
            const res = await props.hostPackages.upgradable(props.search || undefined);
            emit("counts", { total: res.total, securityCount: res.securityCount });
            const ordered = sortUpgradablePackages(res.items);
            return { result: ordered, page: { total: res.total } };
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
  <div class="hp-grid-wrap" :aria-label="operationMessage('upgradableGridAria')">
    <UpgradableGrid @vue:mounted="reload()">
      <template #name="{ row }">
        <PackageName
          :name="row.name"
          :text="packageText(row.name)"
          @open="emit('openDetail', $event)"
        />
      </template>

      <template #security="{ row }">
        <span class="hp-status-pill" :data-tone="row.isSecurity ? 'danger' : 'info'">
          {{
            row.isSecurity
              ? operationMessage("securityUpdateTag")
              : operationMessage("regularUpdateTag")
          }}
        </span>
      </template>

      <template #currentVersion="{ row }">
        <span class="hp-mono hp-num hp-muted">{{ row.currentVersion || "—" }}</span>
      </template>

      <template #candidateVersion="{ row }">
        <span class="hp-mono hp-num hp-candidate-ver">{{ row.candidateVersion || "—" }}</span>
      </template>

      <template #arch="{ row }">
        <span class="hp-mono hp-muted">{{ row.architecture || "—" }}</span>
      </template>

      <template #repository="{ row }">
        <span class="hp-mono hp-muted">{{ row.repository || "—" }}</span>
      </template>

      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            v-if="canManage"
            type="button"
            class="table-row-action"
            :disabled="!allowSudo || jobBusy"
            @click="emit('upgradePackage', row.name)"
          >
            {{ operationMessage("upgradeAction") }}
          </button>
          <button type="button" class="table-row-action" @click="emit('openDetail', row.name)">
            {{ operationMessage("detailAction") }}
          </button>
        </div>
      </template>
    </UpgradableGrid>
  </div>
</template>
