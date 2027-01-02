<script setup lang="ts">
import { t } from "../i18n";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Download, Search, Terminal, X } from "lucide-vue-next";
import { onMounted, ref, watch } from "vue";
import type { HostDockerModuleApi } from "../api";
import { registryColumns } from "../definitions/columns";
import type { RegistryReference } from "../definitions/types";
import { errorMessage, formatBytes } from "../helpers";
import { registryReferences } from "../registry";

const props = defineProps<{
  api: HostDockerModuleApi;
  canManage: boolean;
  busy: boolean;
  hasRecentJob: boolean;
}>();
const emit = defineEmits<{
  notify: [message: string, kind: "error"];
  "open-pull": [reference?: string];
  "open-job-drawer": [];
}>();
const registry = ref("");
const registries = ref<string[]>([]);
const searchDraft = ref("");
const search = ref("");
const [RegistryGrid, gridApi] = useVbenVxeGrid<RegistryReference>({
  persistenceKey: "host-docker-registry-grid",
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: registryColumns(props.canManage),
    height: "100%",
    rowConfig: { keyField: "reference", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          try {
            const entries = registryReferences(await props.api.images());
            registries.value = [...new Set(entries.map((item) => item.registry))];
            if (!registries.value.includes(registry.value)) registry.value = "";
            const result = entries.filter(
              (item) =>
                (!registry.value || registry.value === item.registry) &&
                (!search.value ||
                  item.reference.toLowerCase().includes(search.value) ||
                  item.registry.toLowerCase().includes(search.value)),
            );
            return { result, page: { total: result.length } };
          } catch (error) {
            emit("notify", errorMessage(error, t("读取本地映像的仓库来源失败")), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

watch(
  () => props.canManage,
  (allowed) => gridApi.setGridOptions({ columns: registryColumns(allowed) }),
);

async function applyFilter(): Promise<void> {
  search.value = searchDraft.value.trim().toLowerCase();
  if (gridApi.isMounted) await gridApi.reload();
}
async function refresh(): Promise<void> {
  if (gridApi.isMounted) await gridApi.query();
}
defineExpose({ refresh });
onMounted(applyFilter);
</script>

<template>
  <section class="hd-workspace" :aria-label="t('镜像仓库')">
    <div class="hd-subbar">
      <select
        v-model="registry"
        class="hd-select"
        :aria-label="t('仓库地址')"
        @change="applyFilter"
      >
        <option value="">{{ t("全部仓库") }}</option>
        <option v-for="host in registries" :key="host" :value="host">{{ host }}</option>
      </select>
      <form class="hd-search-form" role="search" @submit.prevent="applyFilter">
        <Search :size="14" aria-hidden="true" />
        <input
          v-model="searchDraft"
          type="search"
          :placeholder="t('搜索仓库、标签或摘要')"
          :aria-label="t('搜索镜像仓库')"
        />
        <button
          v-if="search || searchDraft"
          type="button"
          class="hd-clear-btn"
          :aria-label="t('清空搜索')"
          @click="
            searchDraft = '';
            applyFilter();
          "
        >
          <X :size="14" />
        </button>
      </form>
      <div class="hd-subbar-right">
        <button v-if="hasRecentJob" type="button" class="button" @click="emit('open-job-drawer')">
          <Terminal :size="14" />{{ t("拉取进度") }}
        </button>
        <button
          v-if="canManage"
          class="button primary"
          type="button"
          :disabled="busy"
          @click="emit('open-pull')"
        >
          <Download :size="14" />{{ t("拉取镜像") }}
        </button>
      </div>
    </div>
    <div class="hd-grid-box">
      <RegistryGrid>
        <template #repository="{ row }"
          ><span class="hd-mono">{{ row.repository }}</span></template
        >
        <template #size="{ row }">{{ formatBytes(row.sizeBytes) }}</template>
        <template #actions="{ row }">
          <div v-if="canManage" class="table-row-actions">
            <button
              type="button"
              class="table-row-action"
              :disabled="busy"
              @click="emit('open-pull', row.reference)"
            >
              {{ t("重新拉取") }}
            </button>
          </div>
        </template>
      </RegistryGrid>
    </div>
    <footer>
      {{ t("仅显示本地映像关联的仓库。")
      }}<span v-if="canManage">{{ t("拉取其他映像时，可直接输入完整镜像地址。") }}</span>
    </footer>
  </section>
</template>

<style scoped>
.hd-select {
  max-width: min(28vw, 300px);
}
footer {
  padding: 8px 12px;
  font-size: 12px;
  color: var(--text-muted);
  border-top: 1px solid var(--border);
  background: var(--surface-muted);
}
</style>
