<script setup lang="ts">
import DirectoryPicker from "./DirectoryPicker.vue";
import type { DesktopDevEditor } from "@harbor/desktop-sdk";
import type { WorkspaceOption } from "../definitions/types";
import TextInput from "@harbor/desktop-sdk/ui/TextInput.vue";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed } from "vue";
import type {
  DeleteModalTarget,
  EntryModalDraft,
  ReplaceConfirmTarget,
} from "../definitions/types";

const props = defineProps<{
  reader: Pick<DesktopDevEditor, "tree">;
  roots: readonly WorkspaceOption[];
  openDirModalOpen: boolean;
  openDirBusy: boolean;
  openDirDraft: string;
  openDirError: string | null;
  entryModalOpen: boolean;
  entryModalBusy: boolean;
  entryModalError: string | null;
  entryModalDraft: EntryModalDraft;
  deleteModalTarget: DeleteModalTarget | null;
  deleteModalBusy: boolean;
  discardCloseCount: number;
  replaceConfirmTarget: ReplaceConfirmTarget | null;
  replaceBusy: boolean;
  searchQuery: string;
  searchReplacement: string;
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
  "close-delete": [];
  "confirm-delete": [];
  "cancel-discard": [];
  "confirm-discard": [];
  "cancel-replace": [];
  "confirm-replace": [];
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
      <p v-if="props.openDirError" class="cs-field-error" role="alert">
        {{ props.openDirError }}
      </p>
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
      <p v-if="props.entryModalError" class="cs-field-error" role="alert">
        {{ props.entryModalError }}
      </p>
    </div>
  </FormModal>

  <!-- 删除条目确认 -->
  <FormModal
    class="hw-compact-modal"
    :open="Boolean(props.deleteModalTarget)"
    title="确认删除"
    confirm-text="确认删除"
    busy-text="删除中…"
    :busy="props.deleteModalBusy"
    :show-reset="false"
    :maximizable="false"
    initial-focus="cancel"
    @cancel="emit('close-delete')"
    @confirm="emit('confirm-delete')"
  >
    <div v-if="props.deleteModalTarget" class="cs-modal-fields">
      <p class="cs-confirm-text">
        确定要从当前工作区永久删除{{
          props.deleteModalTarget.kind === "directory" ? "文件夹及其全部子内容" : "文件"
        }}
        <code>{{ props.deleteModalTarget.relativePath }}</code>
        吗？此操作不可撤销。
      </p>
    </div>
  </FormModal>

  <!-- 关闭含未保存更改的标签确认 -->
  <FormModal
    class="hw-compact-modal"
    :open="props.discardCloseCount > 0"
    title="放弃未保存更改"
    confirm-text="放弃更改并关闭"
    :show-reset="false"
    :maximizable="false"
    initial-focus="cancel"
    @cancel="emit('cancel-discard')"
    @confirm="emit('confirm-discard')"
  >
    <div class="cs-modal-fields">
      <p class="cs-confirm-text">
        即将关闭的标签中包含
        <strong class="cs-tabular">{{ props.discardCloseCount }}</strong>
        个未保存文件，直接关闭将丢失当前缓冲区修改，是否继续？
      </p>
    </div>
  </FormModal>

  <!-- 全局替换确认 -->
  <FormModal
    class="hw-compact-modal"
    :open="Boolean(props.replaceConfirmTarget)"
    title="确认执行批量替换"
    confirm-text="确认替换"
    busy-text="替换中…"
    :busy="props.replaceBusy"
    :show-reset="false"
    :maximizable="false"
    initial-focus="cancel"
    @cancel="emit('cancel-replace')"
    @confirm="emit('confirm-replace')"
  >
    <div v-if="props.replaceConfirmTarget" class="cs-modal-fields">
      <p class="cs-confirm-text">
        将在
        <template v-if="props.replaceConfirmTarget.scope === 'file'">
          文件 <code>{{ props.replaceConfirmTarget.relativePath }}</code>
        </template>
        <template v-else>
          全部
          <strong class="cs-tabular">{{ props.replaceConfirmTarget.fileCount }}</strong> 个命中文件
        </template>
        中，把匹配的 <code>{{ props.searchQuery }}</code
        >（预计
        <strong class="cs-tabular">{{ props.replaceConfirmTarget.matchCount }}</strong>
        处）替换为
        <code>{{ props.searchReplacement || "(空字符串)" }}</code
        >。确定执行吗？
      </p>
    </div>
  </FormModal>
</template>
