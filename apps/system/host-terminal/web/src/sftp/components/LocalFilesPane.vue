<script setup lang="ts">
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { operationMessage } from "../../operationMessages";
import {
  ArrowUp,
  ArrowUpRight,
  ExternalLink,
  File,
  Folder,
  FolderSymlink,
  HardDrive,
  Plus,
  Search,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { TerminalSftpApi } from "../api";
import { localFilesColumns } from "../definitions/columns";
import { LOCAL_PAGE_SIZE, SEARCH_DEBOUNCE_MS, SFTP_DRAG_MIME } from "../definitions/constants";
import type {
  DesktopLocalFileMount,
  DesktopLocalFilePlace,
  LocalPaneRow,
  SftpDragPayload,
} from "../definitions/types";
import {
  buildPosixBreadcrumbs,
  canAcceptPaneDrop,
  decodeDragPayload,
  encodeDragPayload,
  errorMessage,
  extractPosixBasename,
  formatBytes,
  formatDateTimeCompact,
  getParentPosixPath,
  isForbiddenError,
  mapLocalEntryToPaneRow,
  normalizePosixPath,
  sortLocalPaneRows,
  validateAbsolutePosixPath,
} from "../helpers";

const props = defineProps<{
  api: TerminalSftpApi;
  currentPath: string;
  canReadLocalFiles: boolean;
  canTransfer: boolean;
  remoteUnsupported: boolean;
  selectedHostId: string;
  remotePath: string;
  places: readonly DesktopLocalFilePlace[];
  mounts: readonly DesktopLocalFileMount[];
  transferBusy: boolean;
}>();

const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
  "update:currentPath": [nextPath: string];
  "upload-paths": [localPaths: string[]];
  "reveal-local": [path: string];
  "drop-remote-entry": [payload: SftpDragPayload];
  "local-read-denied": [];
}>();

const pathInputDraft = ref(props.currentPath);
const searchDraft = ref("");
const appliedSearch = ref("");
const showHidden = ref(false);
const selectedPaths = ref<string[]>([]);

const manualSourceDraft = ref("");
const manualStagedRows = ref<LocalPaneRow[]>([]);
const manualValidationError = ref("");

const dragOverActive = ref(false);
let dragEnterDepth = 0;
let searchTimer: number | undefined;

watch(
  () => props.currentPath,
  (next) => {
    pathInputDraft.value = next;
  },
);

watch(searchDraft, (next) => {
  if (searchTimer !== undefined) window.clearTimeout(searchTimer);
  searchTimer = window.setTimeout(() => {
    appliedSearch.value = next.trim();
  }, SEARCH_DEBOUNCE_MS);
});

onBeforeUnmount(() => {
  if (searchTimer !== undefined) window.clearTimeout(searchTimer);
});

const breadcrumbs = computed(() => buildPosixBreadcrumbs(props.currentPath));
const parentPath = computed(() => getParentPosixPath(props.currentPath));

const uploadBlockedReason = computed(() => {
  if (!props.canTransfer) return "当前账号缺少 host.sftp/transfer 传输权限";
  if (!props.selectedHostId) return "请先连接远程 SSH 主机";
  if (props.remoteUnsupported) return "当前远程 SSH 服务器不支持 SFTP 子系统，无法上传";
  return "";
});

const canUploadNow = computed(() => !uploadBlockedReason.value && !props.transferBusy);

function syncCheckedRows(): void {
  const records = gridApi.grid?.getCheckboxRecords?.() ?? [];
  selectedPaths.value = records.map((item) => item.path);
}

const [LocalGrid, gridApi] = useVbenVxeGrid<LocalPaneRow>({
  persistenceKey: "host-terminal-sftp-local-grid-v1",
  permissionResource: () => (props.canReadLocalFiles ? "storage.local-file" : "host.sftp"),
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridEvents: {
    checkboxChange: () => syncCheckedRows(),
    checkboxAll: () => syncCheckedRows(),
  },
  gridOptions: {
    columns: localFilesColumns(),
    height: "100%",
    size: "mini",
    rowConfig: { keyField: "path", isHover: true },
    checkboxConfig: { highlight: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: false },
    sortConfig: {
      remote: true,
      trigger: "cell",
      defaultSort: { field: "name", order: "asc" },
      orders: ["asc", "desc", null],
    },
    proxyConfig: {
      sort: true,
      response: { list: "result" },
      ajax: {
        query: async ({ sort, sorts }) => {
          selectedPaths.value = [];
          if (!props.canReadLocalFiles) {
            const keyword = appliedSearch.value.toLowerCase();
            const filtered = keyword
              ? manualStagedRows.value.filter(
                  (row) =>
                    row.name.toLowerCase().includes(keyword) ||
                    row.path.toLowerCase().includes(keyword),
                )
              : manualStagedRows.value;
            const sorted = sortLocalPaneRows(filtered, { sort, sorts });
            return {
              result: sorted,
              page: { total: sorted.length },
            };
          }

          try {
            const targetPath = normalizePosixPath(props.currentPath, "/");
            const firstPage = await props.api.localEntries({
              path: targetPath,
              showHidden: showHidden.value,
              ...(appliedSearch.value ? { search: appliedSearch.value } : {}),
              page: 1,
              pageSize: LOCAL_PAGE_SIZE,
              sudo: false,
            });

            if (firstPage.currentPath && firstPage.currentPath !== props.currentPath) {
              emit("update:currentPath", firstPage.currentPath);
            }
            if (firstPage.blockedReason) {
              emit(
                "notify",
                operationMessage("localPathRestricted", firstPage.blockedReason),
                "warning",
              );
            }

            const collected = [...firstPage.items];
            let nextPage = 2;
            while (collected.length < firstPage.total && firstPage.items.length > 0) {
              const more = await props.api.localEntries({
                path: firstPage.currentPath || targetPath,
                showHidden: showHidden.value,
                ...(appliedSearch.value ? { search: appliedSearch.value } : {}),
                page: nextPage,
                pageSize: LOCAL_PAGE_SIZE,
                sudo: false,
              });
              if (more.items.length === 0) break;
              collected.push(...more.items);
              nextPage += 1;
              if (nextPage > 20) break;
            }

            const mapped = collected.map(mapLocalEntryToPaneRow);
            const sorted = sortLocalPaneRows(mapped, { sort, sorts });
            return {
              result: sorted,
              page: { total: sorted.length },
            };
          } catch (error) {
            if (isForbiddenError(error)) {
              emit("local-read-denied");
              return {
                result: sortLocalPaneRows(manualStagedRows.value, { sort, sorts }),
                page: { total: manualStagedRows.value.length },
              };
            }
            emit("notify", errorMessage(error, operationMessage("localListLoadFailed")), "error");
            return {
              result: [],
              page: { total: 0 },
            };
          }
        },
      },
    },
  },
});

watch(
  () =>
    [props.currentPath, props.canReadLocalFiles, appliedSearch.value, showHidden.value] as const,
  async () => {
    if (gridApi.isMounted) {
      await gridApi.reload();
    }
  },
  { flush: "post" },
);

async function refresh(silent = false): Promise<void> {
  if (!gridApi.isMounted) return;
  await gridApi.query({}, { silent });
}

async function reload(): Promise<void> {
  if (!gridApi.isMounted) return;
  await gridApi.reload();
}

defineExpose({ refresh, reload });

onMounted(async () => {
  await nextTick();
  if (gridApi.isMounted) {
    await gridApi.reload();
  }
});

function navigateToPath(target: string): void {
  const normalized = normalizePosixPath(target, "/");
  pathInputDraft.value = normalized;
  if (normalized === props.currentPath) {
    void reload();
    return;
  }
  emit("update:currentPath", normalized);
}

function submitPathJump(): void {
  const check = validateAbsolutePosixPath(pathInputDraft.value, "本机目录路径");
  if (!check.ok) {
    emit("notify", check.reason, "error");
    return;
  }
  navigateToPath(check.path);
}

function handleQuickPlaceChange(event: Event): void {
  const target = (event.target as HTMLSelectElement).value;
  if (!target) return;
  navigateToPath(target);
}

function submitSearch(): void {
  if (searchTimer !== undefined) window.clearTimeout(searchTimer);
  appliedSearch.value = searchDraft.value.trim();
}

function clearSearch(): void {
  if (searchTimer !== undefined) window.clearTimeout(searchTimer);
  searchDraft.value = "";
  appliedSearch.value = "";
}

function handleUploadSelected(): void {
  if (!canUploadNow.value) return;
  syncCheckedRows();
  if (selectedPaths.value.length === 0) return;
  emit("upload-paths", [...selectedPaths.value]);
}

function stageManualLocalPath(uploadImmediately: boolean): void {
  const check = validateAbsolutePosixPath(manualSourceDraft.value, "待上传本机绝对路径");
  if (!check.ok) {
    manualValidationError.value = check.reason;
    emit("notify", check.reason, "warning");
    return;
  }
  if (check.path === "/") {
    const message = operationMessage("localRootUploadBlocked");
    manualValidationError.value = message;
    emit("notify", message, "warning");
    return;
  }
  manualValidationError.value = "";
  const name = extractPosixBasename(check.path);
  const parent = getParentPosixPath(check.path) ?? "/";
  if (!manualStagedRows.value.some((item) => item.path === check.path)) {
    manualStagedRows.value = [
      {
        path: check.path,
        parentPath: parent,
        name,
        entryKind: "file",
        sizeBytes: 0,
        modeOctal: "—",
        modeText: "手动指定",
        modifiedAt: new Date().toISOString(),
        isHidden: name.startsWith("."),
        isManualStaged: true,
      },
      ...manualStagedRows.value,
    ];
    void reload();
  }
  manualSourceDraft.value = "";
  if (uploadImmediately && canUploadNow.value) {
    emit("upload-paths", [check.path]);
  }
}

function removeManualStagedRow(path: string): void {
  manualStagedRows.value = manualStagedRows.value.filter((item) => item.path !== path);
  void reload();
}

function handleRowDragStart(event: DragEvent, row: LocalPaneRow): void {
  if (!event.dataTransfer || !canUploadNow.value) return;
  const payload: SftpDragPayload = {
    side: "local",
    path: row.path,
    name: row.name,
    entryKind: row.entryKind,
  };
  const encoded = encodeDragPayload(payload);
  event.dataTransfer.effectAllowed = "copy";
  event.dataTransfer.setData(SFTP_DRAG_MIME, encoded);
  event.dataTransfer.setData("text/plain", encoded);
}

function handlePaneDragEnter(event: DragEvent): void {
  if (!canUploadNow.value) return;
  const types = Array.from(event.dataTransfer?.types ?? []);
  if (!types.includes(SFTP_DRAG_MIME) && !types.includes("text/plain")) return;
  dragEnterDepth += 1;
  dragOverActive.value = true;
}

function handlePaneDragOver(event: DragEvent): void {
  if (!canUploadNow.value) return;
  event.preventDefault();
  if (event.dataTransfer) {
    event.dataTransfer.dropEffect = "copy";
  }
}

function handlePaneDragLeave(): void {
  dragEnterDepth = Math.max(0, dragEnterDepth - 1);
  if (dragEnterDepth === 0) {
    dragOverActive.value = false;
  }
}

function handlePaneDrop(event: DragEvent): void {
  event.preventDefault();
  dragEnterDepth = 0;
  dragOverActive.value = false;
  if (!canUploadNow.value) return;
  const raw =
    event.dataTransfer?.getData(SFTP_DRAG_MIME) || event.dataTransfer?.getData("text/plain");
  const payload = decodeDragPayload(raw);
  if (
    !canAcceptPaneDrop(
      "local",
      payload,
      props.canTransfer && !props.remoteUnsupported,
      props.selectedHostId || null,
    )
  ) {
    return;
  }
  if (payload) {
    emit("drop-remote-entry", payload);
  }
}
</script>

<template>
  <section
    class="rf-pane-card"
    :class="{ 'is-drop-target': dragOverActive }"
    aria-label="本机目录左栏"
    data-testid="local-files-pane"
    @dragenter="handlePaneDragEnter"
    @dragover="handlePaneDragOver"
    @dragleave="handlePaneDragLeave"
    @drop="handlePaneDrop"
  >
    <div class="rf-pane-header">
      <div class="rf-pane-title-row">
        <div class="rf-pane-badge-title">
          <HardDrive :size="14" />
          <strong>本机目录</strong>
          <span v-if="!canReadLocalFiles" class="rf-pill" data-tone="warning">手动路径模式</span>
        </div>

        <div class="rf-pane-actions">
          <button
            type="button"
            class="button primary rf-compact-btn"
            :disabled="!canUploadNow || selectedPaths.length === 0"
            :aria-description="
              uploadBlockedReason ||
              (selectedPaths.length === 0
                ? '请勾选需要上传至右侧远程目录的本机文件或文件夹'
                : `将选中的 ${selectedPaths.length} 项上传至远程 ${remotePath}`)
            "
            data-testid="local-upload-selected-btn"
            @click="handleUploadSelected"
          >
            <span>上传 -&gt;</span>
            <span v-if="selectedPaths.length > 0" class="rf-btn-counter rf-num">
              ({{ selectedPaths.length }})
            </span>
          </button>

          <button
            type="button"
            class="button rf-compact-btn"
            :aria-description="`在“本机文件”应用中定位打开 ${currentPath}`"
            data-testid="local-reveal-current-btn"
            @click="emit('reveal-local', currentPath)"
          >
            <ExternalLink :size="14" />
            <span>本机文件</span>
          </button>
        </div>
      </div>

      <div class="rf-nav-bar">
        <button
          type="button"
          class="button rf-icon-btn"
          :disabled="!parentPath"
          aria-label="返回上级本机目录"
          @click="parentPath && navigateToPath(parentPath)"
        >
          <ArrowUp :size="14" />
        </button>

        <select
          v-if="canReadLocalFiles && (places.length > 0 || mounts.length > 0)"
          class="rf-compact-select rf-places-select"
          :value="''"
          aria-label="快速跳转常用本机位置或挂载点"
          @change="handleQuickPlaceChange"
        >
          <option value="">位置…</option>
          <optgroup v-if="places.length > 0" label="常用目录">
            <option v-for="place in places" :key="place.id" :value="place.path">
              {{ place.name }} ({{ place.path }})
            </option>
          </optgroup>
          <optgroup v-if="mounts.length > 0" label="磁盘挂载点">
            <option v-for="mnt in mounts" :key="mnt.mountPath" :value="mnt.mountPath">
              {{ mnt.name }} ({{ mnt.mountPath }})
            </option>
          </optgroup>
        </select>

        <form class="rf-path-box" @submit.prevent="submitPathJump">
          <input
            v-model="pathInputDraft"
            class="rf-mono"
            type="text"
            aria-label="本机当前目录绝对路径"
            placeholder="本机目录绝对路径，如 /home/hope"
          />
          <button type="submit" class="rf-inline-action" aria-description="跳转至该本机目录">
            跳转
          </button>
        </form>
      </div>

      <div class="rf-sub-bar">
        <nav class="rf-breadcrumbs" aria-label="本机路径面包屑">
          <template v-for="(crumb, idx) in breadcrumbs" :key="crumb.path">
            <span v-if="idx > 0" class="rf-crumb-sep">/</span>
            <button
              type="button"
              class="rf-crumb-btn rf-mono"
              :class="{ 'is-current': crumb.path === currentPath }"
              @click="navigateToPath(crumb.path)"
            >
              {{ crumb.name === "/" ? "/" : crumb.name }}
            </button>
          </template>
        </nav>

        <div class="rf-filter-tools">
          <label v-if="canReadLocalFiles" class="square-switch-row rf-mini-check">
            <input v-model="showHidden" class="square-switch-input" type="checkbox" />
            <strong>隐藏项</strong>
          </label>

          <form class="rf-search-box" role="search" @submit.prevent="submitSearch">
            <Search :size="14" />
            <input
              v-model="searchDraft"
              type="search"
              placeholder="搜索本机文件…"
              aria-label="搜索本机目录条目"
              data-testid="sftp-local-search"
            />
            <button
              v-if="searchDraft || appliedSearch"
              type="button"
              class="rf-inline-clear"
              aria-label="清空搜索"
              @click="clearSearch"
            >
              <X :size="14" />
            </button>
          </form>
        </div>
      </div>
    </div>

    <div v-if="!canReadLocalFiles" class="rf-degraded-panel" data-testid="local-manual-fallback">
      <div class="rf-degraded-copy">
        <strong>未授予 storage.local-file/read 目录浏览权限 · 已启用手动路径直传模式</strong>
        <small>
          接收目录：<code class="rf-mono">{{ currentPath }}</code>
          ；输入本机绝对路径即可加入清单或上传。
        </small>
      </div>
      <form class="rf-manual-form" @submit.prevent="stageManualLocalPath(true)">
        <div class="rf-path-box rf-manual-input">
          <input
            v-model="manualSourceDraft"
            class="rf-mono"
            type="text"
            placeholder="输入待上传的本机绝对路径，如 /home/hope/build.tar.gz"
            aria-label="待上传的本机绝对路径"
            @input="manualValidationError = ''"
          />
        </div>
        <button type="button" class="button rf-compact-btn" @click="stageManualLocalPath(false)">
          <Plus :size="14" />
          <span>加入清单</span>
        </button>
        <button
          type="submit"
          class="button primary rf-compact-btn"
          :disabled="!canUploadNow"
          :aria-description="uploadBlockedReason || '上传至右侧远程目录'"
        >
          <span>上传 -&gt;</span>
        </button>
      </form>
      <p v-if="manualValidationError" class="rf-field-error">
        {{ manualValidationError }}
      </p>
    </div>

    <div class="rf-grid-wrap">
      <div v-if="dragOverActive" class="rf-drop-overlay" aria-live="polite">
        <ArrowUpRight :size="16" />
        <span
          >释放鼠标传回本机目录 <code class="rf-mono">{{ currentPath }}</code></span
        >
      </div>

      <LocalGrid>
        <template #name="{ row }">
          <div
            class="rf-entry-cell"
            :draggable="canUploadNow"
            @dragstart="handleRowDragStart($event, row)"
          >
            <Folder
              v-if="row.entryKind === 'directory'"
              :size="14"
              class="rf-entry-icon is-folder"
            />
            <FolderSymlink
              v-else-if="row.entryKind === 'symlink'"
              :size="14"
              class="rf-entry-icon is-symlink"
            />
            <File v-else :size="14" class="rf-entry-icon is-file" />

            <button
              v-if="row.entryKind === 'directory' && canReadLocalFiles"
              type="button"
              class="rf-entry-link"
              :aria-description="`进入本机目录 ${row.path}`"
              @click="navigateToPath(row.path)"
            >
              {{ row.name }}
            </button>
            <span v-else class="rf-entry-name">{{ row.name }}</span>
            <span v-if="row.isManualStaged" class="rf-pill" data-tone="neutral">手动</span>
          </div>
        </template>

        <template #size="{ row }">
          <span class="rf-mono rf-num rf-muted">
            {{
              row.entryKind === "directory"
                ? "目录"
                : row.isManualStaged
                  ? "按实际读取"
                  : formatBytes(row.sizeBytes)
            }}
          </span>
        </template>

        <template #mode="{ row }">
          <span class="rf-mono rf-num rf-muted">
            {{ row.modeOctal || "—" }}
          </span>
        </template>

        <template #modifiedAt="{ row }">
          <span class="rf-mono rf-num rf-muted">{{ formatDateTimeCompact(row.modifiedAt) }}</span>
        </template>

        <template #actions="{ row }">
          <div class="table-row-actions">
            <button
              type="button"
              class="table-row-action"
              :disabled="!canUploadNow"
              :aria-description="uploadBlockedReason || `上传 ${row.name} 至远程 ${remotePath}`"
              @click="emit('upload-paths', [row.path])"
            >
              上传 -&gt;
            </button>
            <button
              type="button"
              class="table-row-action"
              :aria-description="`在本机文件应用中定位 ${row.path}`"
              @click="emit('reveal-local', row.path)"
            >
              本机打开
            </button>
            <button
              v-if="row.isManualStaged"
              type="button"
              class="table-row-action"
              data-danger="true"
              @click="removeManualStagedRow(row.path)"
            >
              移除
            </button>
          </div>
        </template>
      </LocalGrid>
    </div>
  </section>
</template>
