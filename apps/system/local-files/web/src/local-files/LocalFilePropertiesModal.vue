<script setup lang="ts">
import { desktopLocale } from "@mistyberry/desktop-sdk";
import type { DesktopLocalFileProperties, DesktopLocalFileSize } from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Calculator } from "lucide-vue-next";
import { computed, reactive, ref, watch } from "vue";
import { resolveFileVisual } from "./fileIcons";
import {
  formatBytes,
  formatOctal,
  formatSymbolic,
  matrixToMode,
  modeToMatrix,
  parseOctal,
  type PermissionMatrix,
} from "./format";

const props = defineProps<{
  open: boolean;
  properties?: DesktopLocalFileProperties;
  canChmod: boolean;
  sudoMode?: boolean;
  busy: boolean;
  sizeBusy: boolean;
  calculatedSize?: DesktopLocalFileSize;
}>();

const emit = defineEmits<{
  cancel: [];
  savePermissions: [
    payload: { path: string; unixMode: number; recursive: boolean; readOnly?: boolean },
  ];
  calculateSize: [path: string];
}>();

const matrix = reactive<PermissionMatrix>(modeToMatrix(0o644));
const octalText = ref("0644");
const octalError = ref("");
const recursive = ref(false);
const initialMode = ref(0o644);

function syncFromMode(mode: number): void {
  const next = modeToMatrix(mode);
  Object.assign(matrix.owner, next.owner);
  Object.assign(matrix.group, next.group);
  Object.assign(matrix.other, next.other);
  octalText.value = formatOctal(mode);
  octalError.value = "";
}

watch(
  () => [props.open, props.properties] as const,
  ([open, details]) => {
    if (!open || !details) return;
    const mode = details.entry.unixMode ?? 0o644;
    initialMode.value = mode;
    recursive.value = false;
    syncFromMode(mode);
  },
  { immediate: true },
);

const visual = computed(() => {
  const entry = props.properties?.entry;
  if (!entry) return resolveFileVisual({ name: "file", entryKind: "file", extension: "" });
  return resolveFileVisual({
    name: entry.name,
    entryKind: entry.entryKind,
    extension: entry.extension,
  });
});

const currentMode = computed(() => matrixToMode(matrix));
const symbolicPreview = computed(() =>
  formatSymbolic(currentMode.value, props.properties?.entry.entryKind ?? "file"),
);
const canEditMode = computed(
  () =>
    props.canChmod &&
    Boolean(props.properties?.supportsUnixMode) &&
    (Boolean(props.properties?.entry.writable) || Boolean(props.sudoMode)) &&
    !props.properties?.blockedWriteReason,
);
const sizeDisplay = computed(() => {
  if (props.calculatedSize && props.calculatedSize.path === props.properties?.entry.path) {
    return `${formatBytes(props.calculatedSize.totalBytes)}（${props.calculatedSize.fileCount.toLocaleString(desktopLocale.value)} 个文件，${props.calculatedSize.directoryCount.toLocaleString(desktopLocale.value)} 个目录）`;
  }
  const entry = props.properties?.entry;
  if (!entry) return "—";
  if (entry.entryKind === "directory") {
    return entry.sizeIndexed
      ? `${formatBytes(entry.sizeBytes)}（已索引：${entry.recursiveFileCount.toLocaleString(desktopLocale.value)} 个文件，${entry.recursiveDirectoryCount.toLocaleString(desktopLocale.value)} 个目录）`
      : "未统计（点击右侧按钮计算）";
  }
  return `${formatBytes(entry.sizeBytes)}（${entry.sizeBytes.toLocaleString(desktopLocale.value)} 字节）`;
});

function onCheckboxChange(): void {
  octalText.value = formatOctal(matrixToMode(matrix));
  octalError.value = "";
}

function onOctalInput(): void {
  const parsed = parseOctal(octalText.value);
  if (parsed === null) {
    octalError.value = "请输入 0000 到 0777 之间的八进制权限";
    return;
  }
  octalError.value = "";
  const next = modeToMatrix(parsed);
  Object.assign(matrix.owner, next.owner);
  Object.assign(matrix.group, next.group);
  Object.assign(matrix.other, next.other);
}

function onReset(): void {
  syncFromMode(initialMode.value);
  recursive.value = false;
}

function onConfirm(): void {
  if (!props.properties) return;
  if (!canEditMode.value) {
    emit("cancel");
    return;
  }
  const parsed = parseOctal(octalText.value);
  if (parsed === null) {
    octalError.value = "请输入 0000 到 0777 之间的八进制权限";
    return;
  }
  emit("savePermissions", {
    path: props.properties.entry.path,
    unixMode: parsed,
    recursive: recursive.value && props.properties.entry.entryKind === "directory",
  });
}

const roles = [
  { key: "owner" as const, label: "所有者 (User)" },
  { key: "group" as const, label: "所属组 (Group)" },
  { key: "other" as const, label: "其他用户 (Others)" },
];
</script>

<template>
  <FormModal
    :open="open"
    :title="properties ? `属性与权限 — ${properties.entry.name}` : '属性与权限'"
    :busy="busy"
    :maximizable="false"
    :show-reset="canEditMode"
    :confirm-text="canEditMode ? '应用权限' : '关闭'"
    @cancel="emit('cancel')"
    @reset="onReset"
    @confirm="onConfirm"
  >
    <div v-if="properties" class="lf-form-stack">
      <div class="lf-props-header">
        <span class="lf-icon-badge grid" :style="{ '--lf-icon-accent': visual.colorVar }">
          <component :is="visual.icon" :size="20" />
        </span>
        <div class="lf-props-title-col">
          <strong>{{ properties.entry.name }}</strong>
          <span class="lf-muted">{{ visual.label }}</span>
        </div>
      </div>

      <dl class="lf-kv-list">
        <dt>完整路径</dt>
        <dd class="lf-mono">{{ properties.entry.path }}</dd>
        <dt>类型</dt>
        <dd>
          {{ visual.label }}
          <small
            v-if="
              properties.entry.entryKind === 'file' &&
              properties.entry.contentType &&
              properties.entry.contentType !== visual.label
            "
            class="lf-muted"
          >
            ({{ properties.entry.contentType }})
          </small>
        </dd>
        <dt v-if="properties.entry.ownerName">所有者 / 组</dt>
        <dd v-if="properties.entry.ownerName" class="lf-mono">
          {{ properties.entry.ownerName }}:{{ properties.entry.groupName }}
        </dd>
        <dt>大小</dt>
        <dd>
          <div class="lf-inline-row" style="flex-wrap: wrap">
            <span class="lf-num">{{ sizeDisplay }}</span>
            <button
              v-if="properties.entry.entryKind === 'directory'"
              type="button"
              class="lf-btn"
              :disabled="sizeBusy"
              @click="emit('calculateSize', properties.entry.path)"
            >
              <Calculator :size="14" />
              {{ sizeBusy ? "统计中…" : "立即统计大小" }}
            </button>
          </div>
        </dd>
        <dt v-if="properties.entry.symlinkTarget">链接目标</dt>
        <dd v-if="properties.entry.symlinkTarget" class="lf-mono">
          {{ properties.entry.symlinkTarget }}
        </dd>
        <dt>修改时间</dt>
        <dd class="lf-num">
          {{ formatDesktopDateTime(properties.entry.modifiedAt, { includeZoneLabel: false }) }}
        </dd>
        <dt>访问时间</dt>
        <dd class="lf-num">
          {{ formatDesktopDateTime(properties.accessedAt, { includeZoneLabel: false }) }}
        </dd>
        <dt v-if="properties.entry.entryKind === 'directory'">直接子项</dt>
        <dd v-if="properties.entry.entryKind === 'directory'" class="lf-num">
          {{ properties.directChildCount.toLocaleString(desktopLocale) }} 项
        </dd>
      </dl>

      <p v-if="properties.blockedWriteReason" class="lf-meta-note">
        {{ properties.blockedWriteReason }}
      </p>

      <div class="lf-form-stack">
        <div class="lf-inline-row" style="justify-content: space-between">
          <strong style="font-size: 13px">POSIX 权限 (chmod)</strong>
          <span class="lf-mono lf-muted">{{ symbolicPreview }}</span>
        </div>

        <table class="lf-perm-grid">
          <thead>
            <tr>
              <th style="text-align: left">对象</th>
              <th>读取 (r)</th>
              <th>写入 (w)</th>
              <th>执行 (x)</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="role in roles" :key="role.key">
              <td>{{ role.label }}</td>
              <td>
                <input
                  v-model="matrix[role.key].r"
                  type="checkbox"
                  :disabled="!canEditMode"
                  :aria-label="`${role.label} 读取`"
                  @change="onCheckboxChange"
                />
              </td>
              <td>
                <input
                  v-model="matrix[role.key].w"
                  type="checkbox"
                  :disabled="!canEditMode"
                  :aria-label="`${role.label} 写入`"
                  @change="onCheckboxChange"
                />
              </td>
              <td>
                <input
                  v-model="matrix[role.key].x"
                  type="checkbox"
                  :disabled="!canEditMode"
                  :aria-label="`${role.label} 执行`"
                  @change="onCheckboxChange"
                />
              </td>
            </tr>
          </tbody>
        </table>

        <div class="lf-inline-row" style="flex-wrap: wrap">
          <label class="lf-field" style="flex-direction: row; align-items: center; gap: 8px">
            <span>八进制模式</span>
            <input
              v-model="octalText"
              class="lf-mono"
              style="width: 96px"
              maxlength="4"
              :disabled="!canEditMode"
              @input="onOctalInput"
            />
          </label>
          <span v-if="octalError" style="color: var(--danger); font-size: 12px">{{
            octalError
          }}</span>
        </div>

        <label
          v-if="properties.entry.entryKind === 'directory' && canEditMode"
          class="lf-check-row"
        >
          <input v-model="recursive" type="checkbox" />
          <span>递归应用到文件夹内的全部子文件与子文件夹（跳过符号链接与受保护路径）</span>
        </label>
      </div>
    </div>
  </FormModal>
</template>
