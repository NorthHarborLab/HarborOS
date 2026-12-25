<script setup lang="ts">
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import type {
  DesktopDevProject,
  WorkspaceFormDraft,
  WorkspaceFormErrors,
} from "../definitions/types";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  project: DesktopDevProject | null;
  draft: WorkspaceFormDraft;
  errors: WorkspaceFormErrors;
}>();

const emit = defineEmits<{
  "update:draft": [value: WorkspaceFormDraft];
  reset: [];
  cancel: [];
  submit: [];
}>();

function updateField<K extends keyof WorkspaceFormDraft>(
  key: K,
  value: WorkspaceFormDraft[K],
): void {
  emit("update:draft", {
    ...props.draft,
    [key]: value,
  });
}
</script>

<template>
  <FormModal
    class="dw-compact-modal"
    :open="open"
    :maximizable="false"
    :title="project ? `新建并行 Git Worktree · ${project.name}` : '新建并行 Git Worktree'"
    :busy="busy"
    confirm-text="创建 Worktree"
    busy-text="切分中…"
    @cancel="emit('cancel')"
    @reset="emit('reset')"
    @confirm="emit('submit')"
  >
    <div class="dw-single-form-stack">
      <p class="dw-modal-lead">
        系统将在受控托管目录自动执行 <code class="dw-inline-code">git worktree add -b</code>
        创建独立分支与工作目录，多个 AI 会话并行修改代码互不冲突。
      </p>

      <label class="dw-field">
        <span class="dw-field-label">新建特性分支名称 <em>*</em></span>
        <input
          type="text"
          maxlength="128"
          class="dw-mono"
          :disabled="busy"
          :value="draft.branchName"
          placeholder="例如：feat/parallel-refactor"
          data-testid="worktree-branch-input"
          @input="updateField('branchName', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="errors.branchName" class="dw-field-error" role="alert">
          {{ errors.branchName }}
        </small>
      </label>

      <label class="dw-field">
        <span class="dw-field-label">工作区显示名称（可选）</span>
        <input
          type="text"
          maxlength="120"
          :disabled="busy"
          :value="draft.name"
          placeholder="留空默认采用分支名称"
          data-testid="worktree-name-input"
          @input="updateField('name', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="errors.name" class="dw-field-error" role="alert">{{ errors.name }}</small>
      </label>

      <label class="dw-field">
        <span class="dw-field-label">起始基准提交或分支（可选）</span>
        <input
          type="text"
          maxlength="128"
          class="dw-mono"
          :disabled="busy"
          :value="draft.baseRef"
          placeholder="留空默认基于主仓库当前 HEAD"
          data-testid="worktree-baseref-input"
          @input="updateField('baseRef', ($event.target as HTMLInputElement).value)"
        />
        <small v-if="errors.baseRef" class="dw-field-error" role="alert">
          {{ errors.baseRef }}
        </small>
      </label>
    </div>
  </FormModal>
</template>
