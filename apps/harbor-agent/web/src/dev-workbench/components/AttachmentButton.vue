<script setup lang="ts">
import { ChevronDown, Plus } from "lucide-vue-next";
import { tAgent } from "../agentLocale";
defineProps<{ locked: boolean; expanded?: boolean }>();
const emit = defineEmits<{ choose: []; manage: [] }>();
</script>
<template>
  <div class="attachment-actions">
    <button
      type="button"
      class="hw-icon"
      :aria-label="tAgent('附件', 'Attach files')"
      :disabled="locked"
      :title="
        tAgent('添加文件或图片，也可拖放或粘贴', 'Attach files or images, or drop or paste them')
      "
      @click="emit('choose')"
    >
      <Plus :size="17" />
    </button>
    <button
      type="button"
      class="hw-icon manage"
      :disabled="locked"
      :aria-expanded="!!expanded"
      :title="tAgent('附件管理', 'Manage attachments')"
      :aria-label="tAgent('附件管理', 'Manage attachments')"
      @click="emit('manage')"
    >
      <ChevronDown :size="14" />
    </button>
  </div>
</template>
<style scoped>
.attachment-actions {
  display: flex;
  align-items: center;
  flex: none;
}
.attachment-actions .hw-icon.manage {
  width: 20px;
  min-width: 20px;
  padding: 0;
}
</style>
