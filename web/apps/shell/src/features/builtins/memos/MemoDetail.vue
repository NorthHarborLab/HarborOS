<script setup lang="ts">
import FormModal from "@desktop/ui/FormModal.vue";
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import type { StoredMemo } from "./memoStore";
defineProps<{ memo?: StoredMemo }>();
const emit = defineEmits<{ close: [] }>();
</script>
<template>
  <FormModal
    :open="Boolean(memo)"
    title="备忘详情"
    confirm-text="关闭"
    :show-reset="false"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <article v-if="memo" class="memo-detail">
      <h2>{{ memo.title }}</h2>
      <p class="memo-meta">
        {{ memo.completed ? "已完成" : "未完成"
        }}<template v-if="memo.reminderAt">
          · 提醒时间：{{
            formatDesktopDateTime(memo.reminderAt, { includeSeconds: false })
          }}</template
        >
      </p>
      <p class="memo-content">{{ memo.content || "未填写内容" }}</p>
    </article>
  </FormModal>
</template>
<style scoped>
.memo-detail {
  min-width: 0;
  overflow-wrap: anywhere;
}
h2 {
  margin: 0 0 12px;
  font-size: 20px;
  color: var(--text-strong);
}
.memo-meta {
  color: var(--text-muted);
  font-size: 12px;
}
.memo-content {
  white-space: pre-wrap;
  line-height: 1.7;
}
</style>
