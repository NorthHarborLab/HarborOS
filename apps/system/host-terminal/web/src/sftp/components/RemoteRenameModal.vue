<script setup lang="ts">
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, watch } from "vue";
import { client } from "../../api";
import { operationMessage } from "../../operationMessages";
import type { DesktopSftpEntry } from "../definitions/types";
import { getParentPosixPath, joinPosixPath, validateSingleEntryName } from "../helpers";

const feedback = useAppFeedback(client);

const props = defineProps<{
  open: boolean;
  entry: DesktopSftpEntry | null;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  submit: [payload: { fromPath: string; toPath: string; overwrite: boolean }];
}>();

const nextName = ref("");
const overwrite = ref(false);
const validationError = ref("");

function syncSnapshot(): void {
  nextName.value = props.entry?.name ?? "";
  overwrite.value = false;
  validationError.value = "";
}

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      syncSnapshot();
    }
  },
);

const parentDir = computed(() =>
  props.entry ? (getParentPosixPath(props.entry.fullPath) ?? "/") : "/",
);

const targetPreview = computed(() => {
  const trimmed = nextName.value.trim();
  return trimmed ? joinPosixPath(parentDir.value, trimmed) : parentDir.value;
});

function handleConfirm(): void {
  if (!props.entry) return;
  const check = validateSingleEntryName(nextName.value, "新名称");
  if (!check.ok) {
    validationError.value = check.reason;
    void feedback.tip.warning(check.reason);
    return;
  }
  if (check.name === props.entry.name) {
    const message = operationMessage("renameSameNameError");
    validationError.value = message;
    void feedback.tip.warning(message);
    return;
  }
  validationError.value = "";
  emit("submit", {
    fromPath: props.entry.fullPath,
    toPath: joinPosixPath(parentDir.value, check.name),
    overwrite: overwrite.value,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    title="重命名远程条目"
    :busy="busy"
    :maximizable="false"
    :show-reset="true"
    confirm-text="确认重命名"
    @cancel="emit('cancel')"
    @reset="syncSnapshot"
    @confirm="handleConfirm"
  >
    <form v-if="entry" class="rf-modal-form" @submit.prevent="handleConfirm">
      <div class="rf-field">
        <label class="rf-field-label" for="rf-rename-input">新名称</label>
        <input
          id="rf-rename-input"
          v-model="nextName"
          class="rf-input"
          type="text"
          name="nextName"
          maxlength="255"
          :disabled="busy"
          @input="validationError = ''"
        />
        <small class="rf-field-hint">
          原路径 <code class="rf-mono">{{ entry.fullPath }}</code> → 新路径
          <code class="rf-mono">{{ targetPreview }}</code>
        </small>
        <p v-if="validationError" class="rf-field-error">{{ validationError }}</p>
      </div>

      <div v-if="entry.kind !== 'directory'" class="rf-field">
        <label class="square-switch-row" for="rf-rename-overwrite">
          <input
            id="rf-rename-overwrite"
            v-model="overwrite"
            class="square-switch-input"
            type="checkbox"
            :disabled="busy"
          />
          <strong>允许覆盖同名远程文件（{{ overwrite ? "已开启" : "已关闭" }}）</strong>
        </label>
      </div>
    </form>
  </FormModal>
</template>
