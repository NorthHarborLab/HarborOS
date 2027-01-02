<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type { DesktopSftpEntry } from "../definitions/types";
import { formatBytes } from "../helpers";

const props = defineProps<{
  open: boolean;
  entry: DesktopSftpEntry | null;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [payload: { path: string; recursive: boolean }];
}>();

const recursiveConfirmed = ref(false);

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      recursiveConfirmed.value = false;
    }
  },
);

const isDirectory = computed(() => props.entry?.kind === "directory");

const confirmDisabled = computed(() => {
  if (!props.entry) return true;
  if (isDirectory.value && !recursiveConfirmed.value) return true;
  return false;
});

function handleConfirm(): void {
  if (!props.entry || confirmDisabled.value) return;
  emit("confirm", {
    path: props.entry.fullPath,
    recursive: isDirectory.value ? recursiveConfirmed.value : false,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="isDirectory ? '删除远程文件夹' : '删除远程文件'"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-disabled="confirmDisabled"
    :confirm-text="isDirectory ? '递归删除文件夹' : '确认删除'"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="handleConfirm"
  >
    <div v-if="entry" class="rf-modal-form">
      <p class="rf-modal-lead">
        即将从远程主机永久删除
        <strong>{{ isDirectory ? "目录" : entry.isSymlink ? "符号链接" : "文件" }}</strong>
        <code class="rf-inline-code rf-mono">{{ entry.name }}</code>
        <template v-if="!isDirectory">
          （大小 <span class="rf-mono rf-num">{{ formatBytes(entry.sizeBytes) }}</span
          >）
        </template>
        ：
      </p>

      <code class="rf-path-banner rf-mono">{{ entry.fullPath }}</code>

      <div v-if="isDirectory" class="rf-field">
        <label class="square-switch-row" for="rf-delete-recursive">
          <input
            id="rf-delete-recursive"
            v-model="recursiveConfirmed"
            class="square-switch-input"
            type="checkbox"
            :disabled="busy"
          />
          <strong
            >确认递归删除该目录及其全部子目录与文件（{{
              recursiveConfirmed ? "已勾选" : "未勾选"
            }}）</strong
          >
        </label>
      </div>

      <div class="rf-alert-banner" data-tone="danger" role="alert">
        <AlertTriangle :size="16" />
        <span>远程 SFTP 删除操作不可逆且不会进入回收站，请核对目标路径无误后再确认执行。</span>
      </div>
    </div>
  </FormModal>
</template>
