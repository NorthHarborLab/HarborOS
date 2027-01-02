<script setup lang="ts">
import { EmptyState } from "@mistyberry/desktop-sdk";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import {
  ArrowUp,
  CloudUpload,
  File,
  Folder,
  FolderPlus,
  FolderSymlink,
  RefreshCw,
  Search,
  Server,
  Terminal,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { operationMessage } from "../../operationMessages";
import type { TerminalSftpApi } from "../api";
import { remoteFilesColumns } from "../definitions/columns";
import { SEARCH_DEBOUNCE_MS, SFTP_DRAG_MIME } from "../definitions/constants";
import type {
  DesktopSftpEntry,
  DesktopSftpHost,
  SftpDragPayload,
  SftpUnsupportedIssue,
  UntrustedFingerprintIssue,
} from "../definitions/types";
import {
  buildPosixBreadcrumbs,
  canAcceptPaneDrop,
  canEditRemoteTextEntry,
  decodeDragPayload,
  describeEditDisabledReason,
  encodeDragPayload,
  errorMessage,
  formatBytes,
  formatDateTimeCompact,
  getParentPosixPath,
  isFingerprintMismatchError,
  isSftpUnsupportedError,
  isUntrustedFingerprintError,
  normalizePosixPath,
  sortRemoteEntries,
  validateAbsolutePosixPath,
} from "../helpers";

const props = defineProps<{
  api: TerminalSftpApi;
  host: DesktopSftpHost | null;
  currentPath: string;
  localPath: string;
  canWrite: boolean;
  canTransfer: boolean;
  fingerprintIssue: UntrustedFingerprintIssue | null;
  unsupportedIssue: SftpUnsupportedIssue | null;
  transferBusy: boolean;
  mutationBusy: boolean;
  modalBlocking: boolean;
}>();

const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
  "update:currentPath": [nextPath: string];
  "fingerprint-issue": [issue: UntrustedFingerprintIssue | null];
  "unsupported-issue": [issue: SftpUnsupportedIssue | null];
  "probe-fingerprint": [hostId: string];
  "retry-after-trust": [];
  "request-mkdir": [];
  "download-to-local": [entry: DesktopSftpEntry];
  "browser-download": [entry: DesktopSftpEntry];
  "request-edit": [entry: DesktopSftpEntry];
  "request-rename": [entry: DesktopSftpEntry];
  "request-chmod": [entry: DesktopSftpEntry];
  "request-delete": [entry: DesktopSftpEntry];
  "drop-local-entry": [payload: SftpDragPayload];
}>();

const pathInputDraft = ref(props.currentPath);
const searchDraft = ref("");
const appliedSearch = ref("");
const serverParentPath = ref<string | null>(null);
const genericLoadError = ref("");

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
const effectiveParentPath = computed(
  () => serverParentPath.value ?? getParentPosixPath(props.currentPath),
);

const activeUnsupportedAlert = computed<SftpUnsupportedIssue | null>(() => {
  if (!props.host) return null;
  if (props.unsupportedIssue && props.unsupportedIssue.hostId === props.host.id) {
    return props.unsupportedIssue;
  }
  return null;
});

const activeFingerprintAlert = computed<UntrustedFingerprintIssue | null>(() => {
  if (!props.host || activeUnsupportedAlert.value) return null;
  if (props.fingerprintIssue && props.fingerprintIssue.hostId === props.host.id) {
    return props.fingerprintIssue;
  }
  if (!props.host.hasPinnedFingerprint) {
    return {
      hostId: props.host.id,
      kind: "untrusted",
      message:
        "该远程主机尚未完成首次 SSH 公钥指纹确认。为防范中间人攻击，SFTP 会话要求先探测并钉扎主机公钥指纹。",
    };
  }
  return null;
});

const remoteBlocked = computed(
  () => Boolean(activeUnsupportedAlert.value) || Boolean(activeFingerprintAlert.value),
);

const [RemoteGrid, gridApi] = useVbenVxeGrid<DesktopSftpEntry>({
  persistenceKey: "host-terminal-sftp-remote-grid-v1",
  permissionResource: "host.sftp",
  dataRefreshBlocked: () => props.mutationBusy || props.modalBlocking,
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: remoteFilesColumns(),
    height: "100%",
    size: "mini",
    rowConfig: { keyField: "fullPath", isHover: true },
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
          genericLoadError.value = "";
          const activeHost = props.host;
          if (!activeHost) {
            serverParentPath.value = null;
            return {
              result: [],
              page: { total: 0 },
            };
          }

          if (!activeHost.hasPinnedFingerprint) {
            serverParentPath.value = null;
            emit("unsupported-issue", null);
            emit("fingerprint-issue", {
              hostId: activeHost.id,
              kind: "untrusted",
              message:
                "该远程主机尚未钉扎公钥指纹，请点击“探测并信任指纹”完成首次密钥确认后再连接 SFTP。",
            });
            return {
              result: [],
              page: { total: 0 },
            };
          }

          try {
            const requestedPath = normalizePosixPath(props.currentPath, "/");
            const response = await props.api.listRemoteEntries(activeHost.id, requestedPath);
            emit("unsupported-issue", null);
            emit("fingerprint-issue", null);
            serverParentPath.value = response.parentPath;
            if (response.currentPath && response.currentPath !== props.currentPath) {
              emit("update:currentPath", response.currentPath);
            }
            const keyword = appliedSearch.value.toLowerCase();
            const filtered = keyword
              ? response.items.filter((item) => item.name.toLowerCase().includes(keyword))
              : response.items;
            const sorted = sortRemoteEntries(filtered, { sort, sorts });
            return {
              result: sorted,
              page: { total: sorted.length },
            };
          } catch (error) {
            serverParentPath.value = null;
            if (isSftpUnsupportedError(error)) {
              emit("fingerprint-issue", null);
              emit("unsupported-issue", {
                hostId: activeHost.id,
                message: errorMessage(
                  error,
                  "当前远程 SSH 服务器未启用或不支持 SFTP 子系统（Subsystem sftp），SSH 终端可正常使用，但无法进行文件传输。",
                ),
              });
              return { result: [], page: { total: 0 } };
            }
            if (isUntrustedFingerprintError(error)) {
              emit("unsupported-issue", null);
              emit("fingerprint-issue", {
                hostId: activeHost.id,
                kind: "untrusted",
                message: errorMessage(
                  error,
                  "远程主机尚未完成首次公钥指纹确认（HTTP 428），请先探测并信任指纹。",
                ),
              });
              return { result: [], page: { total: 0 } };
            }
            if (isFingerprintMismatchError(error)) {
              emit("unsupported-issue", null);
              emit("fingerprint-issue", {
                hostId: activeHost.id,
                kind: "mismatch",
                message: errorMessage(
                  error,
                  "远程主机公钥指纹与已钉扎记录不一致（HTTP 409），请核验主机指纹。",
                ),
              });
              return { result: [], page: { total: 0 } };
            }
            const message = errorMessage(error, operationMessage("sftpLoadFailedTitle"));
            genericLoadError.value = message;
            emit("notify", message, "error");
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
    [
      props.host?.id ?? "",
      props.host?.hasPinnedFingerprint ?? false,
      props.currentPath,
      appliedSearch.value,
    ] as const,
  async () => {
    if (gridApi.isMounted) {
      await gridApi.reload();
    }
  },
  { flush: "post" },
);

async function refresh(silent = false): Promise<void> {
  if (!gridApi.isMounted) return;
  if (silent && (props.mutationBusy || props.modalBlocking)) return;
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
  const check = validateAbsolutePosixPath(pathInputDraft.value, "远程目录路径");
  if (!check.ok) {
    emit("notify", check.reason, "error");
    return;
  }
  navigateToPath(check.path);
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

function handleRowDragStart(event: DragEvent, row: DesktopSftpEntry): void {
  if (!event.dataTransfer || !props.host || remoteBlocked.value) return;
  const payload: SftpDragPayload = {
    side: "remote",
    path: row.fullPath,
    name: row.name,
    entryKind: row.kind,
    hostId: props.host.id,
  };
  const encoded = encodeDragPayload(payload);
  event.dataTransfer.effectAllowed = "copy";
  event.dataTransfer.setData(SFTP_DRAG_MIME, encoded);
  event.dataTransfer.setData("text/plain", encoded);
}

function handlePaneDragEnter(event: DragEvent): void {
  if (!props.canTransfer || !props.host || remoteBlocked.value) return;
  const types = Array.from(event.dataTransfer?.types ?? []);
  if (!types.includes(SFTP_DRAG_MIME) && !types.includes("text/plain")) return;
  dragEnterDepth += 1;
  dragOverActive.value = true;
}

function handlePaneDragOver(event: DragEvent): void {
  if (!props.canTransfer || !props.host || remoteBlocked.value) return;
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
  if (remoteBlocked.value) return;
  const raw =
    event.dataTransfer?.getData(SFTP_DRAG_MIME) || event.dataTransfer?.getData("text/plain");
  const payload = decodeDragPayload(raw);
  if (!canAcceptPaneDrop("remote", payload, props.canTransfer, props.host?.id ?? null)) {
    return;
  }
  if (payload) {
    emit("drop-local-entry", payload);
  }
}
</script>

<template>
  <section
    class="rf-pane-card"
    :class="{ 'is-drop-target': dragOverActive }"
    aria-label="远程 SFTP 目录右栏"
    data-testid="remote-files-pane"
    @dragenter="handlePaneDragEnter"
    @dragover="handlePaneDragOver"
    @dragleave="handlePaneDragLeave"
    @drop="handlePaneDrop"
  >
    <div class="rf-pane-header">
      <div class="rf-pane-title-row">
        <div class="rf-pane-badge-title">
          <Server :size="14" />
          <strong>
            {{ host ? `远程 SFTP · ${host.name}` : "远程 SFTP 目录" }}
          </strong>
          <span v-if="host" class="rf-mono rf-muted rf-host-endpoint">
            {{ host.username }}@{{ host.host }}:{{ host.port }}
          </span>
        </div>

        <div class="rf-pane-actions">
          <button
            type="button"
            class="button rf-compact-btn"
            :disabled="!host || !canWrite || remoteBlocked || mutationBusy"
            :aria-description="
              !canWrite
                ? '当前账号缺少 host.sftp/write 远程写入权限'
                : activeUnsupportedAlert
                  ? '当前远程 SSH 服务器不支持 SFTP 子系统'
                  : !host
                    ? '请先连接远程主机'
                    : `在远程目录 ${currentPath} 下新建文件夹`
            "
            data-testid="remote-mkdir-btn"
            @click="emit('request-mkdir')"
          >
            <FolderPlus :size="14" />
            <span>新建文件夹</span>
          </button>
        </div>
      </div>

      <div class="rf-nav-bar">
        <button
          type="button"
          class="button rf-icon-btn"
          :disabled="!host || !effectiveParentPath || remoteBlocked"
          aria-label="返回上级远程目录"
          @click="effectiveParentPath && navigateToPath(effectiveParentPath)"
        >
          <ArrowUp :size="14" />
        </button>

        <form class="rf-path-box" @submit.prevent="submitPathJump">
          <input
            v-model="pathInputDraft"
            class="rf-mono"
            type="text"
            :disabled="!host || Boolean(activeUnsupportedAlert)"
            aria-label="远程 SFTP 目录绝对路径"
            placeholder="远程路径，如 /var/www 或 /etc/nginx"
          />
          <button
            type="submit"
            class="rf-inline-action"
            :disabled="!host || Boolean(activeUnsupportedAlert)"
            aria-description="跳转至该远程目录"
          >
            跳转
          </button>
        </form>
      </div>

      <div class="rf-sub-bar">
        <nav class="rf-breadcrumbs" aria-label="远程路径面包屑">
          <template v-for="(crumb, idx) in breadcrumbs" :key="crumb.path">
            <span v-if="idx > 0" class="rf-crumb-sep">/</span>
            <button
              type="button"
              class="rf-crumb-btn rf-mono"
              :class="{ 'is-current': crumb.path === currentPath }"
              :disabled="!host || remoteBlocked"
              @click="navigateToPath(crumb.path)"
            >
              {{ crumb.name === "/" ? "/" : crumb.name }}
            </button>
          </template>
        </nav>

        <div class="rf-filter-tools">
          <form class="rf-search-box" role="search" @submit.prevent="submitSearch">
            <Search :size="14" />
            <input
              v-model="searchDraft"
              type="search"
              :disabled="!host || Boolean(activeUnsupportedAlert)"
              placeholder="搜索远程文件…"
              aria-label="搜索远程 SFTP 条目"
              data-testid="sftp-remote-search"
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

    <div
      v-if="host && activeUnsupportedAlert"
      class="rf-state-box"
      data-testid="remote-sftp-unsupported-state"
    >
      <EmptyState
        compact
        icon="lucide:server-off"
        :title="operationMessage('sftpUnsupportedTitle')"
        :description="activeUnsupportedAlert.message || operationMessage('sftpUnsupportedHint')"
      >
        <template #action>
          <button
            type="button"
            class="button rf-compact-btn"
            data-testid="remote-sftp-retry-btn"
            @click="emit('retry-after-trust')"
          >
            <RefreshCw :size="14" />
            <span>{{ operationMessage("sftpRetryDetectAction") }}</span>
          </button>
        </template>
      </EmptyState>
    </div>

    <div
      v-else-if="host && activeFingerprintAlert"
      class="rf-state-box"
      data-testid="remote-fingerprint-guard"
    >
      <EmptyState
        compact
        icon="lucide:fingerprint"
        :title="
          operationMessage(
            activeFingerprintAlert.kind === 'mismatch'
              ? 'sftpFingerprintMismatchTitle'
              : 'sftpFingerprintUntrustedTitle',
          )
        "
        :description="activeFingerprintAlert.message"
      >
        <template #action>
          <button
            type="button"
            class="button primary rf-compact-btn"
            data-testid="remote-trust-fingerprint-btn"
            @click="emit('probe-fingerprint', host.id)"
          >
            <Terminal :size="14" />
            <span>{{ operationMessage("sftpProbeAndTrustAction") }}</span>
          </button>
          <button type="button" class="button rf-compact-btn" @click="emit('retry-after-trust')">
            <RefreshCw :size="14" />
            <span>{{ operationMessage("reconnectAction") }}</span>
          </button>
        </template>
      </EmptyState>
    </div>

    <div v-else-if="genericLoadError" class="rf-state-box">
      <EmptyState
        compact
        icon="lucide:wifi-off"
        :title="operationMessage('sftpLoadFailedTitle')"
        :description="genericLoadError"
      >
        <template #action>
          <button type="button" class="button rf-compact-btn" @click="reload">
            <RefreshCw :size="14" />
            <span>{{ operationMessage("sftpRetryAction") }}</span>
          </button>
        </template>
      </EmptyState>
    </div>

    <div
      v-show="
        !(host && activeUnsupportedAlert) && !(host && activeFingerprintAlert) && !genericLoadError
      "
      class="rf-grid-wrap"
    >
      <div v-if="dragOverActive" class="rf-drop-overlay" aria-live="polite">
        <CloudUpload :size="16" />
        <span
          >释放鼠标上传至远程目录 <code class="rf-mono">{{ currentPath }}</code></span
        >
      </div>

      <RemoteGrid>
        <template #name="{ row }">
          <div
            class="rf-entry-cell"
            :draggable="!remoteBlocked"
            @dragstart="handleRowDragStart($event, row)"
          >
            <Folder v-if="row.kind === 'directory'" :size="14" class="rf-entry-icon is-folder" />
            <FolderSymlink
              v-else-if="row.isSymlink || row.kind === 'symlink'"
              :size="14"
              class="rf-entry-icon is-symlink"
            />
            <File v-else :size="14" class="rf-entry-icon is-file" />

            <button
              v-if="row.kind === 'directory'"
              type="button"
              class="rf-entry-link"
              :aria-description="`进入远程目录 ${row.fullPath}`"
              @click="navigateToPath(row.fullPath)"
            >
              {{ row.name }}
            </button>
            <span v-else class="rf-entry-name">{{ row.name }}</span>
            <span v-if="row.isSymlink" class="rf-pill" data-tone="neutral">软链</span>
          </div>
        </template>

        <template #size="{ row }">
          <span class="rf-mono rf-num rf-muted">
            {{ row.kind === "directory" ? "目录" : formatBytes(row.sizeBytes) }}
          </span>
        </template>

        <template #permissions="{ row }">
          <div class="rf-perm-cell">
            <code class="rf-mono rf-num">{{ row.permissionsOctal }}</code>
            <small class="rf-mono rf-muted">{{ row.permissionsSymbolic }}</small>
          </div>
        </template>

        <template #updatedAt="{ row }">
          <span class="rf-mono rf-num rf-muted">{{ formatDateTimeCompact(row.updatedAt) }}</span>
        </template>

        <template #actions="{ row }">
          <div class="table-row-actions">
            <button
              type="button"
              class="table-row-action"
              :disabled="!canTransfer || row.isSymlink || transferBusy || remoteBlocked"
              :aria-description="
                !canTransfer
                  ? '当前账号缺少 host.sftp/transfer 传输权限'
                  : row.isSymlink
                    ? '为防范符号链接越权跳转，不支持直接传输远程软链接'
                    : `断点续传传回本机 ${localPath}`
              "
              @click="emit('download-to-local', row)"
            >
              &lt;- 传回本机
            </button>

            <button
              type="button"
              class="table-row-action"
              :disabled="row.kind !== 'file' || remoteBlocked"
              :aria-description="
                row.kind === 'file'
                  ? `签发短时下载票据并通过浏览器流式下载 ${row.name}`
                  : '仅普通远程文件支持浏览器单文件流式下载'
              "
              @click="emit('browser-download', row)"
            >
              浏览器下载
            </button>

            <button
              type="button"
              class="table-row-action"
              :disabled="!canEditRemoteTextEntry(row) || remoteBlocked"
              :aria-description="describeEditDisabledReason(row)"
              @click="emit('request-edit', row)"
            >
              {{ canWrite ? "编辑" : "查看" }}
            </button>

            <button
              type="button"
              class="table-row-action"
              :disabled="!canWrite || mutationBusy || remoteBlocked"
              :aria-description="canWrite ? `重命名 ${row.name}` : '缺少 host.sftp/write 写入权限'"
              @click="emit('request-rename', row)"
            >
              重命名
            </button>

            <button
              type="button"
              class="table-row-action"
              :disabled="!canWrite || row.isSymlink || mutationBusy || remoteBlocked"
              :aria-description="
                !canWrite
                  ? '缺少 host.sftp/write 写入权限'
                  : row.isSymlink
                    ? '符号链接不支持直接 chmod'
                    : `修改 ${row.name} 的 POSIX 八进制权限`
              "
              @click="emit('request-chmod', row)"
            >
              权限
            </button>

            <button
              type="button"
              class="table-row-action"
              data-danger="true"
              :disabled="!canWrite || mutationBusy || remoteBlocked"
              :aria-description="
                canWrite ? `删除远程 ${row.name}` : '缺少 host.sftp/write 写入权限'
              "
              @click="emit('request-delete', row)"
            >
              删除
            </button>
          </div>
        </template>
      </RemoteGrid>
    </div>
  </section>
</template>
