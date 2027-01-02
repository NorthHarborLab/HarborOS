<script setup lang="ts">
import { watch } from "vue";
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import TextInput from "@mistyberry/desktop-sdk/ui/TextInput.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { BranchCreateDraft, BranchCreateErrors } from "../helpers/gitReview";

const feedback = useAppFeedback();
const props = defineProps<{
  open: boolean;
  busy: boolean;
  currentBranch: string | null;
  draft: BranchCreateDraft;
  errors: BranchCreateErrors;
}>();

watch(
  () => props.errors,
  (errors) => {
    const messages = Object.values(errors).filter(Boolean);
    if (props.open && messages.length) void feedback.tip.error(messages.join("\n"));
  },
);

const emit = defineEmits<{
  "update:draft": [value: BranchCreateDraft];
  reset: [];
  cancel: [];
  submit: [];
}>();

function updateField<K extends keyof BranchCreateDraft>(key: K, value: BranchCreateDraft[K]): void {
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
    title="新建并切换本地 Git 分支"
    :busy="busy"
    confirm-text="创建并检出"
    busy-text="切换中…"
    @cancel="emit('cancel')"
    @reset="emit('reset')"
    @confirm="emit('submit')"
  >
    <div class="desktop-form-grid hw-remote">
      <p class="dw-modal-lead">
        在当前工作区执行
        <code class="dw-inline-code">git checkout -b</code>
        创建并检出新分支。切换前请先保存文件。
      </p>

      <label class="dw-field">
        <span class="dw-field-label">新分支名称 <em>*</em></span>
        <TextInput
          type="text"
          maxlength="128"
          class="dw-mono"
          :disabled="busy"
          :aria-invalid="Boolean(errors.branch)"
          :model-value="draft.branch"
          placeholder="例如：feat/git-graph-view"
          data-testid="create-branch-name-input"
          @update:model-value="updateField('branch', $event)"
        />
      </label>

      <label class="dw-field">
        <span class="dw-field-label">起始基准分支或提交（可选）</span>
        <TextInput
          type="text"
          maxlength="128"
          class="dw-mono"
          :disabled="busy"
          :aria-invalid="Boolean(errors.startPoint)"
          :model-value="draft.startPoint"
          :placeholder="
            currentBranch ? `留空默认基于当前 ${currentBranch}` : '留空默认基于当前 HEAD'
          "
          data-testid="create-branch-startpoint-input"
          @update:model-value="updateField('startPoint', $event)"
        />
      </label>
    </div>
  </FormModal>
</template>
