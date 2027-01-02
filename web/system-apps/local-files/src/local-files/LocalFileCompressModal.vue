<script setup lang="ts">
import type { DesktopLocalArchiveFormat, DesktopLocalFileEntry } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ref, watch } from "vue";
import {
  ARCHIVE_FORMAT_OPTIONS,
  resolveCompressTargetPath,
  suggestArchiveFileName,
  switchArchiveFileNameFormat,
} from "./bulkOperations";
import { expandHomeAlias, isWithinHome, OUTSIDE_HOME_SUDO_NOTICE } from "./homeScope";

const props = defineProps<{
  open: boolean;
  sources: DesktopLocalFileEntry[];
  currentDirectoryPath: string;
  homePath: string;
  sudoMode: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [
    payload: {
      sourcePaths: string[];
      targetPath: string;
      format: DesktopLocalArchiveFormat;
      overwrite: boolean;
    },
  ];
}>();

const format = ref<DesktopLocalArchiveFormat>("zip");
const targetName = ref("");
const overwrite = ref(false);
const validationError = ref("");

let initialFormat: DesktopLocalArchiveFormat = "zip";
let initialTargetName = "";

function resetToInitial(): void {
  format.value = initialFormat;
  targetName.value = initialTargetName;
  overwrite.value = false;
  validationError.value = "";
}

watch(
  () =>
    [props.open, props.currentDirectoryPath, props.sources.map((s) => s.path).join("\n")] as const,
  ([open]) => {
    if (!open) return;
    initialFormat = "zip";
    initialTargetName = suggestArchiveFileName(props.sources, props.currentDirectoryPath, "zip");
    resetToInitial();
  },
  { immediate: true },
);

function onFormatChange(nextFormat: DesktopLocalArchiveFormat): void {
  format.value = nextFormat;
  targetName.value = switchArchiveFileNameFormat(targetName.value, nextFormat);
  validationError.value = "";
}

function submit(): void {
  if (!props.sources.length) return;
  const rawInput = targetName.value.trim().startsWith("~")
    ? expandHomeAlias(targetName.value.trim(), props.homePath)
    : targetName.value;
  const resolved = resolveCompressTargetPath(props.currentDirectoryPath, rawInput, format.value);
  if (!resolved.ok) {
    validationError.value = resolved.reason;
    return;
  }
  if (!props.sudoMode && props.homePath && !isWithinHome(resolved.targetPath, props.homePath)) {
    validationError.value = OUTSIDE_HOME_SUDO_NOTICE;
    return;
  }
  validationError.value = "";
  emit("confirm", {
    sourcePaths: props.sources.map((item) => item.path),
    targetPath: resolved.targetPath,
    format: format.value,
    overwrite: overwrite.value,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="`压缩 ${sources.length} 项为归档文件`"
    :busy="busy"
    :maximizable="false"
    :show-reset="true"
    confirm-text="开始压缩"
    cancel-text="取消"
    busy-text="正在提交…"
    @reset="resetToInitial"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="lf-form-stack">
      <label class="lf-field">
        <span>归档格式</span>
        <select
          :value="format"
          data-testid="local-file-compress-format"
          @change="
            onFormatChange(($event.target as HTMLSelectElement).value as DesktopLocalArchiveFormat)
          "
        >
          <option v-for="opt in ARCHIVE_FORMAT_OPTIONS" :key="opt.value" :value="opt.value">
            {{ opt.label }}
          </option>
        </select>
      </label>

      <label class="lf-field">
        <span>目标归档文件名（默认保存在当前目录，也可填写绝对路径）</span>
        <input
          v-model="targetName"
          class="lf-mono"
          type="text"
          maxlength="512"
          placeholder="例如：backup.zip"
          data-testid="local-file-compress-target"
          required
          @input="validationError = ''"
        />
        <small v-if="validationError" class="lf-field-error">{{ validationError }}</small>
      </label>

      <div class="lf-field">
        <span>同名文件处理</span>
        <label class="square-switch-row">
          <input
            v-model="overwrite"
            type="checkbox"
            class="square-switch-input"
            data-testid="local-file-compress-overwrite"
          />
          <strong>{{
            overwrite ? "已开启：覆盖同名归档文件" : "已关闭：若同名已存在则报错保护"
          }}</strong>
        </label>
      </div>
    </div>
  </FormModal>
</template>
