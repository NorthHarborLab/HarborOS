<script setup lang="ts">
import DirectoryPicker from "./DirectoryPicker.vue";
import type { DesktopDevEditor } from "@mistyberry/desktop-sdk";
import type { WorkspaceOption } from "../definitions/types";
import TextInput from "@mistyberry/desktop-sdk/ui/TextInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed } from "vue";
import type { EntryModalDraft } from "../definitions/types";

const props = defineProps<{
  reader: Pick<DesktopDevEditor, "tree">;
  roots: readonly WorkspaceOption[];
  openDirModalOpen: boolean;
  openDirBusy: boolean;
  openDirDraft: string;
  entryModalOpen: boolean;
  entryModalBusy: boolean;
  entryModalDraft: EntryModalDraft;
}>();

const emit = defineEmits<{
  "update:openDirDraft": [value: string];
  "reset-open-dir": [];
  "close-open-dir": [];
  "confirm-open-dir": [];
  "update:entryTargetPath": [value: string];
  "reset-entry": [];
  "close-entry": [];
  "confirm-entry": [];
}>();

const entryModalTitle = computed(() => {
  if (props.entryModalDraft.mode === "create-file") return "新建文件";
  if (props.entryModalDraft.mode === "create-directory") return "新建文件夹";
  return "重命名文件或目录";
});

const entryModalConfirmText = computed(() => {
  if (props.entryModalDraft.mode === "rename") return "确认重命名";
  return "创建";
});

const entryFieldLabel = computed(() => {
  if (props.entryModalDraft.mode === "create-file") return "新文件相对路径";
  if (props.entryModalDraft.mode === "create-directory") return "新文件夹相对路径";
  return "目标相对路径";
});
</script>

<template>
  <!-- 打开宿主机任意安全目录 -->
  <FormModal
    class="hw-compact-modal"
    :open="props.openDirModalOpen"
    title="打开宿主机目录"
    confirm-text="打开当前目录"
    :confirm-disabled="!openDirDraft.trim()"
    busy-text="正在探测目录…"
    :busy="props.openDirBusy"
    :maximizable="false"
    @reset="emit('reset-open-dir')"
    @cancel="emit('close-open-dir')"
    @confirm="emit('confirm-open-dir')"
  >
    <div class="cs-modal-fields">
      <DirectoryPicker
        v-if="openDirModalOpen"
        :reader="reader"
        :roots="roots"
        :path="openDirDraft"
        :busy="openDirBusy"
        @change="emit('update:openDirDraft', $event)"
      />
    </div>
  </FormModal>

  <!-- 新建文件 / 新建文件夹 / 重命名 -->
  <FormModal
    class="hw-compact-modal"
    :open="props.entryModalOpen"
    :title="entryModalTitle"
    :confirm-text="entryModalConfirmText"
    :busy="props.entryModalBusy"
    :maximizable="false"
    @reset="emit('reset-entry')"
    @cancel="emit('close-entry')"
    @confirm="emit('confirm-entry')"
  >
    <div class="cs-modal-fields">
      <p v-if="props.entryModalDraft.mode === 'rename'" class="cs-field-hint">
        原路径：<code>{{ props.entryModalDraft.fromRelativePath }}</code>
      </p>
      <label class="field">
        <span>{{ entryFieldLabel }}</span>
        <TextInput
          type="text"
          placeholder="例如 src/utils/helper.ts"
          :model-value="props.entryModalDraft.targetPath"
          :disabled="props.entryModalBusy"
          @update:model-value="emit('update:entryTargetPath', $event)"
        />
      </label>
    </div>
  </FormModal>
</template>
