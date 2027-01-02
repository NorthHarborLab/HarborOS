<script setup lang="ts">
import { EmptyState, desktopLocale, useAppFeedback } from "@mistyberry/desktop-sdk";
import type {
  DesktopLocalArchiveEntries,
  DesktopLocalArchiveEntry,
  DesktopLocalFileEntry,
} from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { File, FileArchive, Folder, FolderOutput, RefreshCw, Search, X } from "lucide-vue-next";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import { operationMessage } from "../operationMessages";
import { resolveSudoBulkGuard } from "./bulkOperations";
import { errorMessage, formatBytes } from "./format";

const props = defineProps<{
  open: boolean;
  entry?: DesktopLocalFileEntry;
  sudoMode: boolean;
  canCreate: boolean;
  loadArchiveEntries: (path: string) => Promise<DesktopLocalArchiveEntries>;
}>();

const emit = defineEmits<{
  close: [];
  "request-extract": [entry: DesktopLocalFileEntry];
}>();

const feedback = useAppFeedback();
const loading = ref(false);
const loadError = ref("");
const archiveData = ref<DesktopLocalArchiveEntries>();
const filterKeyword = ref("");

const filteredItems = computed<DesktopLocalArchiveEntry[]>(() => {
  const list = archiveData.value?.items ?? [];
  const q = filterKeyword.value.trim().toLowerCase();
  if (!q) return list;
  return list.filter((item) => item.path.toLowerCase().includes(q));
});

const extractGuard = computed(() =>
  resolveSudoBulkGuard(props.sudoMode, "将当前归档文件解压到指定目录"),
);

const [ArchiveEntriesGrid, gridApi] = useVbenVxeGrid<DesktopLocalArchiveEntry>({
  persistenceKey: "storage-local-archive-entries-v1",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    height: "100%",
    rowConfig: { keyField: "path", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    proxyConfig: {
      response: { list: "result" },
      ajax: {
        query: async () => {
          const items = filteredItems.value;
          return {
            result: items,
            page: { total: items.length },
          };
        },
      },
    },
    columns: [
      { field: "path", title: "归档内路径", minWidth: 280, slots: { default: "path" } },
      { field: "kind", title: "类型", width: 92, slots: { default: "kind" } },
      {
        field: "sizeBytes",
        title: "原始大小",
        width: 118,
        align: "right",
        slots: { default: "size" },
      },
      {
        field: "compressedBytes",
        title: "压缩后大小",
        width: 118,
        align: "right",
        slots: { default: "compressed" },
      },
      { field: "updatedAt", title: "修改时间", width: 168, slots: { default: "updated" } },
    ],
  },
});

async function refreshGrid(): Promise<void> {
  await nextTick();
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
}

async function fetchArchive(): Promise<void> {
  if (!props.entry) return;
  loading.value = true;
  loadError.value = "";
  try {
    archiveData.value = await props.loadArchiveEntries(props.entry.path);
  } catch (error) {
    archiveData.value = undefined;
    loadError.value = errorMessage(error, operationMessage("readArchiveFailed"));
    await feedback.notifyError(error, operationMessage("readArchiveFailed"));
  } finally {
    loading.value = false;
  }
  await refreshGrid();
}

watch(
  () => [props.open, props.entry?.path] as const,
  ([open]) => {
    filterKeyword.value = "";
    if (!open || !props.entry) {
      archiveData.value = undefined;
      loadError.value = "";
      return;
    }
    void fetchArchive();
  },
  { immediate: true },
);

watch(
  filterKeyword,
  () => {
    if (props.open && archiveData.value) {
      void refreshGrid();
    }
  },
  { flush: "post" },
);

onMounted(async () => {
  if (props.open && archiveData.value) {
    await refreshGrid();
  }
});
</script>

<template>
  <FormModal
    :open="open"
    :title="entry ? `浏览归档：${entry.name}` : '浏览归档内容'"
    :maximizable="true"
    :show-reset="false"
    confirm-text="关闭"
    class="lf-archive-browser-modal"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <template #footer-actions>
      <button
        v-if="entry && canCreate"
        type="button"
        class="lf-btn"
        :disabled="extractGuard.disabled"
        :aria-description="extractGuard.title"
        data-testid="archive-browser-extract-btn"
        @click="emit('request-extract', entry)"
      >
        <FolderOutput :size="14" />
        解压到…
      </button>
    </template>

    <div class="lf-archive-shell">
      <div v-if="loading" class="lf-preview-empty">正在读取归档内部条目列表…</div>

      <div v-else-if="loadError" class="lf-preview-empty">
        <EmptyState
          icon="lucide:file-archive"
          :title="operationMessage('readArchiveFailed')"
          :description="loadError"
        >
          <template #action>
            <button type="button" class="lf-btn" @click="fetchArchive">
              <RefreshCw :size="14" />
              {{ operationMessage("retryLoad") }}
            </button>
          </template>
        </EmptyState>
      </div>

      <template v-else-if="archiveData">
        <div class="lf-archive-toolbar">
          <div class="lf-preview-badges">
            <span class="lf-meta-pill info">
              <FileArchive :size="12" />
              {{ archiveData.format.toUpperCase() }}
            </span>
            <span class="lf-meta-pill num">
              共 {{ archiveData.totalEntries.toLocaleString(desktopLocale) }} 项
            </span>
            <span class="lf-meta-pill num">
              原始总计 {{ formatBytes(archiveData.totalUncompressedBytes) }}
            </span>
          </div>

          <form class="lf-search-form lf-archive-search" role="search" @submit.prevent>
            <Search :size="14" aria-hidden="true" />
            <input
              v-model="filterKeyword"
              type="search"
              placeholder="筛选归档内路径…"
              aria-label="筛选归档内路径"
              data-testid="archive-browser-search"
            />
            <button
              v-if="filterKeyword"
              type="button"
              class="lf-icon-btn lf-archive-clear-btn"
              aria-label="清空筛选"
              @click="filterKeyword = ''"
            >
              <X :size="14" />
            </button>
          </form>
        </div>

        <p v-if="archiveData.truncated" class="lf-meta-note lf-num">
          {{
            operationMessage(
              "archiveTruncatedNote",
              archiveData.items.length.toLocaleString(desktopLocale),
            )
          }}
        </p>

        <div class="lf-archive-grid-box" data-testid="archive-browser-grid">
          <ArchiveEntriesGrid>
            <template #path="{ row }">
              <div class="lf-entry-cell">
                <Folder v-if="row.kind === 'directory'" :size="14" class="lf-archive-kind-dir" />
                <File v-else :size="14" class="lf-archive-kind-file" />
                <span class="lf-mono lf-entry-name">{{ row.path }}</span>
              </div>
            </template>
            <template #kind="{ row }">
              <span class="lf-muted">{{ row.kind === "directory" ? "文件夹" : "文件" }}</span>
            </template>
            <template #size="{ row }">
              <span class="lf-num">
                {{ row.kind === "directory" ? "—" : formatBytes(row.sizeBytes) }}
              </span>
            </template>
            <template #compressed="{ row }">
              <span class="lf-num lf-muted">
                {{
                  row.kind === "directory" || row.compressedBytes <= 0
                    ? "—"
                    : formatBytes(row.compressedBytes)
                }}
              </span>
            </template>
            <template #updated="{ row }">
              <span class="lf-num lf-muted">
                {{
                  row.updatedAt
                    ? formatDesktopDateTime(row.updatedAt, { includeZoneLabel: false })
                    : "—"
                }}
              </span>
            </template>
          </ArchiveEntriesGrid>
        </div>
      </template>
    </div>
  </FormModal>
</template>
