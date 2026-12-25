<script setup lang="ts">
import type { DesktopLocalFileIndexStatus } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { RefreshCw, Trash2 } from "lucide-vue-next";
import { ref, watch } from "vue";
import { formatBytes } from "./format";
import {
  expandHomeAlias,
  isWithinHome,
  OUTSIDE_HOME_SUDO_NOTICE,
  resolveDefaultScopedPath,
} from "./homeScope";

const props = defineProps<{
  open: boolean;
  status?: DesktopLocalFileIndexStatus;
  defaultRoot: string;
  homePath: string;
  sudoMode: boolean;
  canManageIndex: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  refresh: [];
  scan: [payload: { rootPath: string; watchEnabled: boolean }];
  removeRoot: [rootPath: string];
}>();

const rootPath = ref("");
const scanError = ref("");
const watchEnabled = ref(true);

watch(
  () => [props.open, props.defaultRoot, props.homePath, props.sudoMode] as const,
  ([open, def, home, sudo]) => {
    if (!open) return;
    rootPath.value = resolveDefaultScopedPath(def, home, sudo);
    scanError.value = "";
    watchEnabled.value = true;
  },
  { immediate: true },
);

function startScan(): void {
  const expanded = expandHomeAlias(rootPath.value, props.homePath);
  if (!expanded) return;
  if (!props.sudoMode && props.homePath && !isWithinHome(expanded, props.homePath)) {
    scanError.value = OUTSIDE_HOME_SUDO_NOTICE;
    return;
  }
  scanError.value = "";
  emit("scan", { rootPath: expanded, watchEnabled: watchEnabled.value });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="sudoMode ? '系统全局索引 (Sudo)' : '个人主目录索引 (~/.harbor)'"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    confirm-text="关闭"
    @cancel="emit('cancel')"
    @confirm="emit('cancel')"
  >
    <div class="lf-form-stack">
      <dl v-if="status" class="lf-kv-list">
        <dt>索引作用域</dt>
        <dd>{{ sudoMode ? "系统全局索引 (Sudo)" : "个人主目录独立索引 (~/.harbor)" }}</dd>
        <dt>索引库文件</dt>
        <dd class="lf-mono">{{ status.databasePath }}</dd>
        <dt>库文件体积</dt>
        <dd class="lf-num">{{ formatBytes(status.databaseBytes) }}</dd>
        <dt>总索引条目</dt>
        <dd class="lf-num">{{ status.totalEntries.toLocaleString() }} 条</dd>
      </dl>

      <div v-if="canManageIndex" class="lf-form-stack">
        <label class="lf-field">
          <span>新增或重新扫描索引目录</span>
          <div class="lf-inline-row">
            <input
              v-model="rootPath"
              class="lf-mono"
              style="flex: 1"
              type="text"
              :placeholder="sudoMode ? '/var/log' : homePath || '/home/user'"
              @input="scanError = ''"
            />
            <button
              type="button"
              class="lf-btn primary"
              :disabled="busy || !rootPath.trim()"
              @click="startScan"
            >
              <RefreshCw :size="14" />
              扫描
            </button>
          </div>
          <small v-if="scanError" class="lf-field-error">{{ scanError }}</small>
        </label>
        <label class="lf-check-row">
          <input v-model="watchEnabled" type="checkbox" />
          <span>启用 FileSystemWatcher 实时监听变更</span>
        </label>
      </div>

      <div class="lf-inline-row" style="justify-content: space-between">
        <strong style="font-size: 13px">已登记索引目录</strong>
        <button type="button" class="lf-btn" :disabled="busy" @click="emit('refresh')">
          <RefreshCw :size="14" />刷新状态
        </button>
      </div>

      <div v-if="!status?.roots.length" class="lf-muted" style="font-size: 12px">
        尚未登记索引目录。添加目录后将使用独立 SQLite 建立本地索引并支持快速检索与目录大小汇总。
      </div>
      <div
        v-for="root in status?.roots ?? []"
        :key="root.rootPath"
        class="lf-mount-card"
        style="cursor: default"
      >
        <div class="lf-inline-row" style="justify-content: space-between">
          <span class="lf-mono" style="font-size: 12px; font-weight: 600">{{ root.rootPath }}</span>
          <span class="lf-muted" style="font-size: 11px">{{ root.status }}</span>
        </div>
        <div class="lf-mount-meta">
          <span>
            {{ root.totalFiles.toLocaleString() }} 个文件 ·
            {{ root.totalDirectories.toLocaleString() }} 个目录 ·
            {{ formatBytes(root.totalSizeBytes) }}
          </span>
          <span class="lf-inline-row" style="gap: 6px">
            <button
              v-if="canManageIndex"
              type="button"
              class="lf-btn"
              style="min-height: 24px; padding: 0 8px"
              :disabled="busy"
              @click="emit('scan', { rootPath: root.rootPath, watchEnabled: root.watchEnabled })"
            >
              重扫
            </button>
            <button
              v-if="canManageIndex"
              type="button"
              class="lf-btn danger"
              style="min-height: 24px; padding: 0 8px"
              :disabled="busy"
              @click="emit('removeRoot', root.rootPath)"
            >
              <Trash2 :size="12" />
            </button>
          </span>
        </div>
        <div v-if="root.lastError" style="color: var(--danger); font-size: 11px">
          {{ root.lastError }}
        </div>
      </div>
    </div>
  </FormModal>
</template>
