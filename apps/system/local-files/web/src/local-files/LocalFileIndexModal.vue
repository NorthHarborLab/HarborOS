<script setup lang="ts">
import { desktopLocale } from "@mistyberry/desktop-sdk";
import type { DesktopLocalFileIndexStatus } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { RefreshCw, RotateCcw, Save, Trash2 } from "lucide-vue-next";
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
  saveIgnoreRules: [
    payload: { ignoreRules: string; respectGitignore: boolean; rescanRootPath?: string },
  ];
}>();

const rootPath = ref("");
const scanError = ref("");
const watchEnabled = ref(true);
const ignoreRulesDraft = ref("");
const respectGitignoreDraft = ref(true);
const ignoreDirty = ref(false);

function syncIgnoreFromStatus(): void {
  ignoreRulesDraft.value = props.status?.ignoreRules ?? props.status?.defaultIgnoreRules ?? "";
  respectGitignoreDraft.value = props.status?.respectGitignore ?? true;
  ignoreDirty.value = false;
}

watch(
  () => [props.open, props.defaultRoot, props.homePath, props.sudoMode] as const,
  ([open, def, home, sudo]) => {
    if (!open) return;
    rootPath.value = resolveDefaultScopedPath(def, home, sudo);
    scanError.value = "";
    watchEnabled.value = true;
    syncIgnoreFromStatus();
  },
  { immediate: true },
);

watch(
  () => [
    props.status?.ignoreRules,
    props.status?.defaultIgnoreRules,
    props.status?.respectGitignore,
  ],
  () => {
    if (props.open && !ignoreDirty.value) {
      syncIgnoreFromStatus();
    }
  },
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

function resetIgnoreRules(): void {
  ignoreRulesDraft.value = props.status?.defaultIgnoreRules ?? "";
  respectGitignoreDraft.value = true;
  ignoreDirty.value = true;
}

function submitIgnoreRules(rescan: boolean): void {
  const expanded = rescan ? expandHomeAlias(rootPath.value, props.homePath) : "";
  if (
    rescan &&
    expanded &&
    !props.sudoMode &&
    props.homePath &&
    !isWithinHome(expanded, props.homePath)
  ) {
    scanError.value = OUTSIDE_HOME_SUDO_NOTICE;
    return;
  }
  scanError.value = "";
  emit("saveIgnoreRules", {
    ignoreRules: ignoreRulesDraft.value,
    respectGitignore: respectGitignoreDraft.value,
    ...(rescan && expanded ? { rescanRootPath: expanded } : {}),
  });
  ignoreDirty.value = false;
}
</script>

<template>
  <FormModal
    :open="open"
    :title="sudoMode ? '系统全局索引 (Sudo)' : '个人主目录索引 (~/.mistyberry)'"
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
        <dd>{{ sudoMode ? "系统全局索引 (Sudo)" : "个人主目录独立索引 (~/.mistyberry)" }}</dd>
        <dt>索引库文件</dt>
        <dd class="lf-mono">{{ status.databasePath }}</dd>
        <dt>库文件体积</dt>
        <dd class="lf-num">{{ formatBytes(status.databaseBytes) }}</dd>
        <dt>总索引条目</dt>
        <dd class="lf-num">{{ status.totalEntries.toLocaleString(desktopLocale) }} 条</dd>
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

      <section class="lf-ignore-section" data-testid="local-file-index-ignore-section">
        <div class="lf-inline-row" style="justify-content: space-between">
          <strong style="font-size: 13px">索引忽略规则（参考 .gitignore）</strong>
          <button
            v-if="canManageIndex"
            type="button"
            class="lf-btn"
            style="min-height: 24px; padding: 0 8px"
            :disabled="busy"
            data-testid="local-file-index-reset-ignore"
            @click="resetIgnoreRules"
          >
            <RotateCcw :size="12" />恢复默认规则
          </button>
        </div>
        <textarea
          v-model="ignoreRulesDraft"
          rows="7"
          class="lf-mono lf-ignore-textarea"
          data-testid="local-file-index-ignore-rules"
          :readonly="!canManageIndex"
          placeholder="node_modules/&#10;.git/&#10;*.tmp"
          @input="ignoreDirty = true"
        />
        <p class="lf-ignore-hint">
          每行一条规则：支持 # 注释、目录末尾 /（跳过整个目录树）、前导 / 根目录锚定、* / ** / ?
          通配符与 ! 反向包含。
        </p>
        <label class="lf-check-row">
          <input
            v-model="respectGitignoreDraft"
            type="checkbox"
            :disabled="!canManageIndex"
            data-testid="local-file-index-respect-gitignore"
            @change="ignoreDirty = true"
          />
          <span>同时遵循被扫描目录内的 .gitignore / .mistyberryignore 文件</span>
        </label>
        <div
          v-if="canManageIndex"
          class="lf-inline-row"
          style="justify-content: flex-end; gap: 8px"
        >
          <button
            type="button"
            class="lf-btn"
            :disabled="busy"
            data-testid="local-file-index-save-ignore"
            @click="submitIgnoreRules(false)"
          >
            <Save :size="14" />保存规则
          </button>
          <button
            type="button"
            class="lf-btn primary"
            :disabled="busy || !rootPath.trim()"
            data-testid="local-file-index-save-rescan"
            @click="submitIgnoreRules(true)"
          >
            <RefreshCw :size="14" />保存并重扫
          </button>
        </div>
      </section>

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
            {{ root.totalFiles.toLocaleString(desktopLocale) }} 个文件 ·
            {{ root.totalDirectories.toLocaleString(desktopLocale) }} 个目录 ·
            {{ formatBytes(root.totalSizeBytes) }}
            <template v-if="(root.ignoredEntries ?? 0) > 0">
              · 已忽略 {{ (root.ignoredEntries ?? 0).toLocaleString(desktopLocale) }} 项
            </template>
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
