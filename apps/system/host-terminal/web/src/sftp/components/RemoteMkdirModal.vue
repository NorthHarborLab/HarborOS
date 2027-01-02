<script setup lang="ts">
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, watch } from "vue";
import { client } from "../../api";
import { joinPosixPath, validateSingleEntryName } from "../helpers";

const feedback = useAppFeedback(client);

const props = defineProps<{
  open: boolean;
  parentPath: string;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [targetPath: string];
}>();

const folderName = ref("");
const validationError = ref("");

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      folderName.value = "";
      validationError.value = "";
    }
  },
);

const previewPath = computed(() => {
  const trimmed = folderName.value.trim();
  return trimmed ? joinPosixPath(props.parentPath, trimmed) : props.parentPath;
});

function resetForm(): void {
  folderName.value = "";
  validationError.value = "";
}

function handleConfirm(): void {
  const check = validateSingleEntryName(folderName.value, "文件夹名称");
  if (!check.ok) {
    validationError.value = check.reason;
    void feedback.tip.warning(check.reason);
    return;
  }
  validationError.value = "";
  emit("submit", joinPosixPath(props.parentPath, check.name));
}
</script>

<template>
  <FormModal
    :open="open"
    title="新建远程文件夹"
    :busy="busy"
    :maximizable="false"
    :show-reset="true"
    confirm-text="创建文件夹"
    @cancel="emit('cancel')"
    @reset="resetForm"
    @confirm="handleConfirm"
  >
    <form class="rf-modal-form" @submit.prevent="handleConfirm">
      <div class="rf-field">
        <label class="rf-field-label" for="rf-mkdir-name">文件夹名称</label>
        <input
          id="rf-mkdir-name"
          v-model="folderName"
          class="rf-input"
          type="text"
          name="folderName"
          maxlength="255"
          placeholder="例如 releases 或 backup-2026"
          :disabled="busy"
          @input="validationError = ''"
        />
        <small class="rf-field-hint">
          创建目标路径：<code class="rf-mono">{{ previewPath }}</code>
        </small>
        <p v-if="validationError" class="rf-field-error">{{ validationError }}</p>
      </div>
    </form>
  </FormModal>
</template>
