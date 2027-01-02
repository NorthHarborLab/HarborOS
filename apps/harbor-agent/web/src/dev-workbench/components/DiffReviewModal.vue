<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type {
  DesktopDevGitDiff,
  ParsedUnifiedDiff,
  SelectedDiffTarget,
} from "../definitions/types";
import UnifiedDiffViewer from "./UnifiedDiffViewer.vue";

defineProps<{
  open: boolean;
  target: SelectedDiffTarget | null;
  diff: DesktopDevGitDiff | null;
  parsed: ParsedUnifiedDiff;
  loading: boolean;
}>();

const emit = defineEmits<{
  close: [];
  "copy-diff": [content: string];
}>();
</script>

<template>
  <FormModal
    class="dw-diff-modal"
    :open="open"
    :title="target ? `Unified Diff 代码审阅 · ${target.path}` : 'Unified Diff 代码审阅'"
    :show-reset="false"
    confirm-text="关闭"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div class="dw-diff-modal-body">
      <UnifiedDiffViewer
        :target="target"
        :diff="diff"
        :parsed="parsed"
        :loading="loading"
        :allow-expand="false"
        @copy-diff="emit('copy-diff', $event)"
      />
    </div>
  </FormModal>
</template>
