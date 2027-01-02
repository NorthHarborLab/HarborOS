<script setup lang="ts">
import { watch } from "vue";
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import TextInput from "@mistyberry/desktop-sdk/ui/TextInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { RemoteFormDraft, RemoteFormErrors } from "../helpers/gitReview";

const feedback = useAppFeedback();
const props = defineProps<{
  open: boolean;
  busy: boolean;
  editingRemoteName: string | null;
  draft: RemoteFormDraft;
  errors: RemoteFormErrors;
}>();

watch(
  () => props.errors,
  (errors) => {
    const messages = Object.values(errors).filter(Boolean);
    if (props.open && messages.length) void feedback.tip.error(messages.join("\n"));
  },
);

const emit = defineEmits<{
  "update:draft": [value: RemoteFormDraft];
  reset: [];
  cancel: [];
  submit: [];
}>();

function updateField<K extends keyof RemoteFormDraft>(key: K, value: RemoteFormDraft[K]): void {
  emit("update:draft", {
    ...props.draft,
    [key]: value,
  });
}
</script>

<template>
  <FormModal
    class="hw-compact-modal"
    :open="open"
    :maximizable="false"
    :title="editingRemoteName ? `修改远程仓库 · ${editingRemoteName}` : '配置 Git 远程仓库'"
    :busy="busy"
    confirm-text="保存远程配置"
    busy-text="保存中…"
    @cancel="emit('cancel')"
    @reset="emit('reset')"
    @confirm="emit('submit')"
  >
    <div class="desktop-form-grid hw-remote">
      <label class="dw-field">
        <span class="dw-field-label">远程名称 <em>*</em></span>
        <TextInput
          type="text"
          maxlength="128"
          class="dw-mono"
          :disabled="busy || Boolean(editingRemoteName)"
          :aria-invalid="Boolean(errors.name)"
          :model-value="draft.name"
          placeholder="origin"
          data-testid="remote-name-input"
          @update:model-value="updateField('name', $event)"
        />
      </label>

      <label class="dw-field">
        <span class="dw-field-label">远程仓库 URL <em>*</em></span>
        <TextInput
          type="text"
          maxlength="1024"
          class="dw-mono"
          :disabled="busy"
          :aria-invalid="Boolean(errors.url)"
          :model-value="draft.url"
          placeholder="git@github.com:org/repo.git 或 https://github.com/org/repo.git"
          data-testid="remote-url-input"
          @update:model-value="updateField('url', $event)"
        />
        <small class="dw-field-hint">
          支持标准 SSH (<code class="dw-inline-code">git@host:org/repo.git</code>) 或 HTTPS
          地址；保存后可点击「测试远程连接」验证凭据连通性。
        </small>
      </label>
    </div>
  </FormModal>
</template>
