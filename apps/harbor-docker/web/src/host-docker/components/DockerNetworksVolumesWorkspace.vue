<script setup lang="ts">
import { t } from "../i18n";
import type {
  DesktopHostDockerNetworkItem,
  DesktopHostDockerPruneTarget,
  DesktopHostDockerVolumeItem,
} from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { HardDrive, Network, Search, Trash2, X } from "lucide-vue-next";
import { nextTick, onMounted, ref } from "vue";
import type { HostDockerModuleApi } from "../api";
import { networkColumns, volumeColumns } from "../definitions/columns";
import type { DockerStorageSubTab } from "../definitions/types";
import { errorMessage, formatBytes, formatDateTime } from "../helpers";

const props = defineProps<{
  api: HostDockerModuleApi;
  canManage: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error"];
  "open-prune": [target: DesktopHostDockerPruneTarget];
}>();

const subTab = ref<DockerStorageSubTab>("networks");
const searchDraft = ref("");
const appliedSearch = ref("");
const networksCount = ref(0);
const volumesCount = ref(0);

const [NetworkGrid, networkGridApi] = useVbenVxeGrid<DesktopHostDockerNetworkItem>({
  persistenceKey: "host-docker-networks-grid",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: networkColumns(),
    height: "100%",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          try {
            const list = await props.api.networks();
            networksCount.value = list.length;
            const kw = appliedSearch.value.toLowerCase();
            const filtered = kw
              ? list.filter(
                  (item) =>
                    item.name.toLowerCase().includes(kw) ||
                    item.driver.toLowerCase().includes(kw) ||
                    (item.subnet ?? "").toLowerCase().includes(kw),
                )
              : list;
            return { result: filtered, page: { total: filtered.length } };
          } catch (error) {
            emit("notify", errorMessage(error, t("读取 Docker 网络列表失败")), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

const [VolumeGrid, volumeGridApi] = useVbenVxeGrid<DesktopHostDockerVolumeItem>({
  persistenceKey: "host-docker-volumes-grid",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: volumeColumns(),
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
            const list = await props.api.volumes();
            volumesCount.value = list.length;
            const kw = appliedSearch.value.toLowerCase();
            const filtered = kw
              ? list.filter(
                  (item) =>
                    item.name.toLowerCase().includes(kw) ||
                    item.driver.toLowerCase().includes(kw) ||
                    item.mountpoint.toLowerCase().includes(kw),
                )
              : list;
            return { result: filtered, page: { total: filtered.length } };
          } catch (error) {
            emit("notify", errorMessage(error, t("读取 Docker 数据卷列表失败")), "error");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});

async function switchSubTab(next: DockerStorageSubTab): Promise<void> {
  if (subTab.value === next) return;
  subTab.value = next;
  await nextTick();
  if (next === "networks" && networkGridApi.isMounted) {
    await networkGridApi.reload();
  } else if (next === "volumes" && volumeGridApi.isMounted) {
    await volumeGridApi.reload();
  }
}

async function submitSearch(): Promise<void> {
  appliedSearch.value = searchDraft.value.trim();
  if (subTab.value === "networks" && networkGridApi.isMounted) {
    await networkGridApi.reload();
  } else if (subTab.value === "volumes" && volumeGridApi.isMounted) {
    await volumeGridApi.reload();
  }
}

async function clearSearch(): Promise<void> {
  searchDraft.value = "";
  if (!appliedSearch.value) return;
  appliedSearch.value = "";
  await submitSearch();
}

async function refresh(): Promise<void> {
  if (subTab.value === "networks" && networkGridApi.isMounted) {
    await networkGridApi.query();
  } else if (subTab.value === "volumes" && volumeGridApi.isMounted) {
    await volumeGridApi.query();
  }
}

defineExpose({ refresh });

onMounted(async () => {
  await nextTick();
  if (networkGridApi.isMounted) await networkGridApi.reload();
});
</script>

<template>
  <section class="hd-workspace" :aria-label="t('Docker 网络与数据卷工作区')">
    <div class="hd-subbar">
      <div class="hd-pills" role="tablist" :aria-label="t('网络与存储卷切换')">
        <button
          type="button"
          role="tab"
          class="hd-pill"
          :class="{ active: subTab === 'networks' }"
          :aria-selected="subTab === 'networks'"
          @click="switchSubTab('networks')"
        >
          <Network :size="14" />
          <span>{{ t("Docker 网络") }}</span>
          <strong v-if="networksCount > 0" class="hd-tab-badge">{{ networksCount }}</strong>
        </button>
        <button
          type="button"
          role="tab"
          class="hd-pill"
          :class="{ active: subTab === 'volumes' }"
          :aria-selected="subTab === 'volumes'"
          @click="switchSubTab('volumes')"
        >
          <HardDrive :size="14" />
          <span>{{ t("持久化数据卷 (Volumes)") }}</span>
          <strong v-if="volumesCount > 0" class="hd-tab-badge">{{ volumesCount }}</strong>
        </button>
      </div>

      <form class="hd-search-form" role="search" @submit.prevent="submitSearch">
        <Search :size="14" aria-hidden="true" />
        <input
          v-model="searchDraft"
          type="search"
          :placeholder="
            subTab === 'networks' ? t('搜索网络名称、驱动或子网…') : t('搜索数据卷名或宿主机路径…')
          "
          :aria-label="t('搜索网络或数据卷')"
        />
        <button
          v-if="searchDraft || appliedSearch"
          type="button"
          class="hd-clear-btn"
          :aria-label="t('清空搜索')"
          @click="clearSearch"
        >
          <X :size="14" />
        </button>
      </form>

      <div v-if="canManage" class="hd-subbar-right">
        <button
          v-if="subTab === 'networks'"
          type="button"
          class="button"
          :disabled="busy"
          @click="emit('open-prune', 'networks')"
        >
          <Trash2 :size="14" />
          {{ t("清理未使用网络") }}
        </button>
        <button
          v-else
          type="button"
          class="button danger-soft"
          :disabled="busy"
          @click="emit('open-prune', 'volumes')"
        >
          <Trash2 :size="14" />
          {{ t("清理未使用数据卷") }}
        </button>
      </div>
    </div>

    <div class="hd-grid-box">
      <NetworkGrid v-if="subTab === 'networks'">
        <template #name="{ row }">
          <div class="hd-cell-title-row">
            <span class="hd-cell-primary hd-mono">{{ row.name }}</span>
            <span v-if="row.builtin" class="hd-mini-tag">{{ t("内置网络") }}</span>
            <span v-if="row.internal" class="hd-mini-tag" data-tone="warning">{{
              t("内部隔离")
            }}</span>
          </div>
        </template>

        <template #shortId="{ row }">
          <span class="hd-mono">{{ row.shortId }}</span>
        </template>

        <template #driver="{ row }">
          <span class="hd-mono">{{ row.driver }} · {{ row.scope }}</span>
        </template>

        <template #subnet="{ row }">
          <span class="hd-mono">{{ row.subnet || "—" }}</span>
        </template>

        <template #gateway="{ row }">
          <span class="hd-mono">{{ row.gateway || "—" }}</span>
        </template>

        <template #containers="{ row }">
          <span class="hd-num">{{ row.containersCount }}</span>
        </template>
      </NetworkGrid>

      <VolumeGrid v-else>
        <template #name="{ row }">
          <span class="hd-cell-primary hd-mono">{{ row.name }}</span>
        </template>

        <template #driver="{ row }">
          <span class="hd-mono">{{ row.driver }} · {{ row.scope }}</span>
        </template>

        <template #size="{ row }">
          <strong class="hd-mono hd-num">{{ formatBytes(row.sizeBytes) }}</strong>
        </template>

        <template #containers="{ row }">
          <span class="hd-num">
            {{ row.containersCount !== null ? row.containersCount : "—" }}
          </span>
        </template>

        <template #mountpoint="{ row }">
          <span class="hd-mono hd-muted">{{ row.mountpoint || "—" }}</span>
        </template>

        <template #createdAt="{ row }">
          <span class="hd-num hd-muted">{{ formatDateTime(row.createdAt) }}</span>
        </template>
      </VolumeGrid>
    </div>
  </section>
</template>
