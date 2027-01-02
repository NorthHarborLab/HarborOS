<script setup lang="ts">
import type { DesktopLocalArchiveConflictPolicy, DesktopLocalFileEntry } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, watch } from "vue";
import { EXTRACT_CONFLICT_OPTIONS, suggestExtractTargetDirectory } from "./bulkOperations";
import {
  expandHomeAlias,
  isWithinHome,
  OUTSIDE_HOME_SUDO_NOTICE,
  resolveDefaultScopedPath,
} from "./homeScope";
import { normalizePosixPath } from "./intents";

const props = defineProps<{
  open: boolean;
  archive?: DesktopLocalFileEntry;
  currentDirectoryPath: string;
  homePath: string;
  sudoMode: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [
    payload: {
      archivePath: string;
      targetDirectory: string;
      conflictPolicy: DesktopLocalArchiveConflictPolicy;
    },
  ];
}>();

const targetDirectory = ref("");
const conflictPolicy = ref<DesktopLocalArchiveConflictPolicy>("rename");
const validationError = ref("");

let initialDirectory = "";

const subfolderSuggestion = computed(() => {
  if (!props.archive) return "";
  return suggestExtractTargetDirectory(props.archive, props.currentDirectoryPath);
});

const parentDirSuggestion = computed(() => {
  const base = props.archive?.parentPath || props.currentDirectoryPath;
  return resolveDefaultScopedPath(base, props.homePath, props.sudoMode);
});

function resetToInitial(): void {
  targetDirectory.value = initialDirectory;
  conflictPolicy.value = "rename";
  validationError.value = "";
}

watch(
  () =>
    [
      props.open,
      props.archive?.path,
      props.currentDirectoryPath,
      props.homePath,
      props.sudoMode,
    ] as const,
  ([open]) => {
    if (!open || !props.archive) return;
    const suggested = suggestExtractTargetDirectory(props.archive, props.currentDirectoryPath);
    initialDirectory = resolveDefaultScopedPath(suggested, props.homePath, props.sudoMode);
    resetToInitial();
  },
  { immediate: true },
);

function selectQuickDirectory(dir: string): void {
  if (!dir) return;
  targetDirectory.value = dir;
  validationError.value = "";
}

function submit(): void {
  if (!props.archive) return;
  const expanded = expandHomeAlias(targetDirectory.value, props.homePath);
  const normalized = normalizePosixPath(expanded);
  if (!normalized || !normalized.startsWith("/")) {
    validationError.value = "请输入以 / 或 ~ 开头的目标解压目录路径";
    return;
  }
  if (!props.sudoMode && props.homePath && !isWithinHome(normalized, props.homePath)) {
    validationError.value = OUTSIDE_HOME_SUDO_NOTICE;
    return;
  }
  validationError.value = "";
  emit("confirm", {
    archivePath: props.archive.path,
    targetDirectory: normalized,
    conflictPolicy: conflictPolicy.value,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="archive ? `解压「${archive.name}」到…` : '解压归档文件'"
    :busy="busy"
    :maximizable="false"
    :show-reset="true"
    confirm-text="开始解压"
    cancel-text="取消"
    busy-text="正在提交…"
    @reset="resetToInitial"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="lf-form-stack">
      <label class="lf-field">
        <span>目标解压目录绝对路径</span>
        <input
          v-model="targetDirectory"
          class="lf-mono"
          type="text"
          maxlength="1024"
          :placeholder="sudoMode ? '/opt/extracted' : `${homePath || '/home/user'}/extracted`"
          data-testid="local-file-extract-target"
          required
          @input="validationError = ''"
        />
        <div class="lf-quick-path-row">
          <button
            v-if="subfolderSuggestion"
            type="button"
            class="lf-cmd-link-btn"
            @click="selectQuickDirectory(subfolderSuggestion)"
          >
            同名子目录
          </button>
          <button
            v-if="parentDirSuggestion"
            type="button"
            class="lf-cmd-link-btn"
            @click="selectQuickDirectory(parentDirSuggestion)"
          >
            当前所在目录
          </button>
        </div>
        <small v-if="validationError" class="lf-field-error">{{ validationError }}</small>
      </label>

      <label class="lf-field">
        <span>同名文件冲突策略</span>
        <select v-model="conflictPolicy" data-testid="local-file-extract-conflict">
          <option v-for="opt in EXTRACT_CONFLICT_OPTIONS" :key="opt.value" :value="opt.value">
            {{ opt.label }}
          </option>
        </select>
      </label>
    </div>
  </FormModal>
</template>
