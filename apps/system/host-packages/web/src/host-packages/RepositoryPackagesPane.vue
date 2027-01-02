<script setup lang="ts">
import { operationMessage } from "../operationMessages";
import type { DesktopHostPackages, DesktopHostRepositoryPackageItem } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Database, RotateCw } from "lucide-vue-next";
import { nextTick } from "vue";
import {
  orderRepositoryItems,
  repositoryQuery,
  type PackageCatalog,
  type PackageText,
} from "./catalog";
import { repositoryPackageColumns } from "./columns";
import PackageName from "./PackageName.vue";
import PackageSummary from "./PackageSummary.vue";

const props = defineProps<{
  hostPackages: DesktopHostPackages;
  search: string;
  catalog: PackageCatalog;
  awaitCatalog: () => Promise<void>;
  jobBusy: boolean;
  confirmOpen: boolean;
  canManage: boolean;
  allowSudo: boolean;
  backendAvailable: boolean;
  packageText: (name: string) => PackageText | undefined;
}>();

const emit = defineEmits<{
  openDetail: [name: string];
  installPackage: [name: string];
  aptUpdate: [];
  limitedSearch: [];
  loadError: [error: unknown];
}>();

const [RepositoryGrid, gridApi] = useVbenVxeGrid<DesktopHostRepositoryPackageItem>({
  persistenceKey: "host-packages-repository-grid",
  dataRefreshBlocked: () => props.jobBusy || props.confirmOpen,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: repositoryPackageColumns(),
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
          const query = props.search.trim();
          if (!query) {
            return { result: [], page: { total: 0 } };
          }
          try {
            if (/\p{Script=Han}/u.test(query)) {
              await props.awaitCatalog();
            }
            const request = repositoryQuery(query, props.catalog);
            if (request.limited) {
              emit("limitedSearch");
            }
            const res = await props.hostPackages.search(request.query, 100);
            return { result: orderRepositoryItems(res.items, query), page: { total: res.total } };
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
  <div class="hp-grid-wrap" :aria-label="operationMessage('repoGridAria')">
    <div v-if="!search" class="hp-repo-guide">
      <div class="hp-guide-icon">
        <Database :size="24" />
      </div>
      <h2>{{ operationMessage("repoGuideHeading") }}</h2>
      <p>{{ operationMessage("repoGuideDesc") }}</p>
      <div class="hp-guide-actions">
        <button
          v-if="canManage"
          type="button"
          class="button primary"
          :disabled="jobBusy || !allowSudo || !backendAvailable"
          @click="emit('aptUpdate')"
        >
          <RotateCw :size="14" />
          {{ operationMessage("repoGuideUpdateBtn") }}
        </button>
      </div>
    </div>

    <RepositoryGrid v-if="search" @vue:mounted="reload()">
      <template #name="{ row }">
        <PackageName
          :name="row.name"
          :text="packageText(row.name)"
          @open="emit('openDetail', $event)"
        />
      </template>

      <template #installed="{ row }">
        <span class="hp-status-pill" :data-tone="row.installed ? 'success' : 'neutral'">
          {{
            row.installed ? operationMessage("installedTag") : operationMessage("notInstalledTag")
          }}
        </span>
      </template>

      <template #version="{ row }">
        <span class="hp-mono hp-num">
          {{ row.installedVersion || row.version || "—" }}
        </span>
      </template>

      <template #summary="{ row }">
        <PackageSummary :text="packageText(row.name)" :summary="row.summary" />
      </template>

      <template #actions="{ row }">
        <div class="table-row-actions">
          <template v-if="canManage">
            <button
              v-if="!row.installed"
              type="button"
              class="table-row-action"
              :disabled="!allowSudo || jobBusy"
              @click="emit('installPackage', row.name)"
            >
              {{ operationMessage("installAction") }}
            </button>
            <button v-else type="button" class="table-row-action" disabled>
              {{ operationMessage("installedTag") }}
            </button>
          </template>
          <button type="button" class="table-row-action" @click="emit('openDetail', row.name)">
            {{ operationMessage("detailAction") }}
          </button>
        </div>
      </template>
    </RepositoryGrid>
  </div>
</template>
