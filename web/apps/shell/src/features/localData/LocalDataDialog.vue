<script setup lang="ts">
import { computed, watch } from "vue";
import { Cloud, Database, RefreshCw, Trash2, Wrench } from "lucide-vue-next";
import FormModal from "@desktop/ui/FormModal.vue";
import { useVbenVxeGrid } from "@desktop/ui/grid";
import type { StorageStatus } from "@desktop/contracts";
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import { formatStorageBytes, type DesktopStorageCoordinator } from "./desktopStorageSync";

interface StorageRow {
  id: string;
  name: string;
  status: StorageStatus;
}

const props = defineProps<{
  open: boolean;
  coordinator: DesktopStorageCoordinator;
  rows: StorageRow[];
  maintenanceBusy: boolean;
}>();

const emit = defineEmits<{
  close: [];
  clearApp: [id: string];
  clearAll: [];
  rebuild: [];
  reload: [];
  inspect: [];
}>();

const busy = computed(() => props.maintenanceBusy || props.coordinator.state.value === "loading");
const temporaryStorage = computed(() => props.rows.some((row) => !row.status.persistent));
const totalBytes = computed(() => props.rows.reduce((sum, row) => sum + row.status.usedBytes, 0));
const lastSyncedLabel = computed(() =>
  props.coordinator.lastSyncedAt.value
    ? formatDesktopDateTime(props.coordinator.lastSyncedAt.value)
    : "尚未同步",
);
const syncStateLabel = computed(() => {
  switch (props.coordinator.state.value) {
    case "loading":
      return "正在从服务器加载…";
    case "syncing":
      return `正在写入服务器（待提交 ${props.coordinator.pendingCount.value} 项）`;
    case "synced":
      return "与服务器保持实时双写";
    case "error":
      return "同步异常，将保留本地缓存";
    default:
      return "等待初始化";
  }
});

const [StorageGrid, gridApi] = useVbenVxeGrid<StorageRow>({
  persistenceKey: "desktop-app-storage-cache",
  tableFeatures: { export: false, views: false, refresh: false },
  gridOptions: {
    height: "100%",
    data: props.rows,
    columns: [
      { field: "name", title: "应用", minWidth: 170 },
      { field: "status.usedBytes", title: "缓存占用", minWidth: 110, slots: { default: "usage" } },
      { field: "status.backend", title: "存储引擎", minWidth: 130, slots: { default: "backend" } },
      { field: "id", title: "操作", width: 92, slots: { default: "actions" } },
    ],
    pagerConfig: { enabled: false },
    rowConfig: { keyField: "id" },
    toolbarConfig: { enabled: false },
  },
});

watch(
  () => props.rows,
  (rows) => gridApi.setGridOptions({ data: rows }),
);
watch(
  () => props.open,
  (open) => {
    if (open) emit("inspect");
  },
);

function backendLabel(status: StorageStatus): string {
  if (status.backend === "opfs-sqlite") return "OPFS SQLite";
  if (status.backend === "indexeddb") return "IndexedDB 回退";
  return "内存临时缓存";
}
</script>

<template>
  <FormModal
    class="local-data-dialog"
    :open="open"
    title="应用数据与本地缓存"
    :busy="busy"
    :show-reset="false"
    confirm-text="关闭"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div class="storage-dialog">
      <p class="storage-description">
        登录后自动从服务器加载全部个人应用数据到浏览器 SQLite
        缓存。界面、布局、日历、备忘录、计算器与锁屏密码校验信息在变更时同时写入本地缓存与服务器。
      </p>

      <div class="status-grid">
        <article class="status-card">
          <div class="status-title"><Database :size="16" /><span>本地缓存状态</span></div>
          <strong>{{ temporaryStorage ? "存在临时回退存储" : "OPFS SQLite 已就绪" }}</strong>
          <small
            >已占用 {{ formatStorageBytes(totalBytes) }} · 共 {{ rows.length }} 个命名空间</small
          >
        </article>
        <article class="status-card">
          <div class="status-title"><Cloud :size="16" /><span>服务器双写状态</span></div>
          <strong>{{ syncStateLabel }}</strong>
          <small>最近同步：{{ lastSyncedLabel }}</small>
        </article>
      </div>

      <p v-if="coordinator.lastError.value" class="storage-error" role="alert">
        {{ coordinator.lastError.value }}
      </p>

      <div class="storage-actions">
        <button
          type="button"
          class="action-button primary"
          :disabled="busy"
          @click="emit('reload')"
        >
          <RefreshCw :size="14" />从服务器重新加载缓存
        </button>
        <button type="button" class="action-button" :disabled="busy" @click="emit('rebuild')">
          <Wrench :size="14" />重建本地缓存库
        </button>
        <button
          type="button"
          class="action-button danger"
          :disabled="busy"
          @click="emit('clearAll')"
        >
          <Trash2 :size="14" />清空全部应用数据
        </button>
      </div>

      <div class="storage-table">
        <StorageGrid>
          <template #usage="{ row }">{{ formatStorageBytes(row.status.usedBytes) }}</template>
          <template #backend="{ row }">{{ backendLabel(row.status) }}</template>
          <template #actions="{ row }">
            <button
              type="button"
              class="row-action"
              :disabled="busy"
              @click="emit('clearApp', row.id)"
            >
              清空数据
            </button>
          </template>
        </StorageGrid>
      </div>
    </div>
  </FormModal>
</template>

<style scoped>
.local-data-dialog {
  width: min(860px, calc(100vw - 32px));
}
.storage-dialog {
  display: grid;
  gap: 14px;
  min-width: 0;
}
.storage-description {
  margin: 0;
  color: var(--text-muted);
  font-size: 13px;
  line-height: 1.6;
}
.status-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.status-card {
  display: grid;
  gap: 4px;
  padding: 12px 14px;
  background: var(--surface-subtle);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.status-title {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--text-muted);
  font-size: 12px;
}
.status-card strong {
  color: var(--text-strong);
  font-size: 14px;
  font-weight: 600;
}
.status-card small {
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}
.storage-error {
  margin: 0;
  padding: 8px 12px;
  color: var(--danger);
  background: var(--danger-subtle);
  border: 1px solid var(--danger-border);
  border-radius: 6px;
  font-size: 13px;
}
.storage-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
}
.action-button {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 32px;
  padding: 0 12px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font-size: 13px;
  cursor: pointer;
}
.action-button:hover:not(:disabled) {
  background: var(--control-hover);
}
.action-button.primary {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.action-button.primary:hover:not(:disabled) {
  background: var(--accent-hover);
}
.action-button.danger {
  color: var(--danger);
}
.action-button:disabled {
  opacity: 0.55;
  cursor: default;
}
.storage-table {
  height: min(360px, 46vh);
  min-height: 220px;
}
.row-action {
  padding: 0;
  color: var(--danger);
  background: transparent;
  border: 0;
  font-size: 13px;
  cursor: pointer;
}
.row-action:hover:not(:disabled) {
  text-decoration: underline;
}
.row-action:disabled {
  opacity: 0.5;
  cursor: default;
}
@media (max-width: 640px) {
  .status-grid {
    grid-template-columns: 1fr;
  }
}
</style>
