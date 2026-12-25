<script setup lang="ts">
import { CircleCheck, CircleAlert, X } from "lucide-vue-next";
import MotionTransition from "./MotionTransition.vue";
import type { ToastFeedback } from "./useToastFeedback";
defineProps<{ notice?: ToastFeedback }>();
defineEmits<{ dismiss: [] }>();
</script>
<template>
  <MotionTransition preset="toast" appear>
    <div
      v-if="notice"
      :key="notice.id"
      class="feedback-toast"
      :class="notice.type"
      :role="notice.type === 'error' ? 'alert' : 'status'"
      aria-atomic="true"
    >
      <CircleAlert v-if="notice.type === 'error'" :size="18" />
      <CircleCheck v-else :size="18" />
      <span>{{ notice.message }}</span>
      <button type="button" aria-label="关闭提示" @click="$emit('dismiss')">
        <X :size="16" />
      </button>
    </div>
  </MotionTransition>
</template>
<style scoped>
.feedback-toast {
  position: absolute;
  top: 10px;
  right: 12px;
  z-index: 100;
  display: flex;
  align-items: center;
  gap: 9px;
  width: max-content;
  max-width: min(480px, calc(100% - 24px));
  padding: 10px 12px;
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-soft);
  font-size: 13px;
}
.form-modal .feedback-toast {
  top: 54px;
}
.feedback-toast > svg {
  flex: none;
  color: var(--danger);
}
.feedback-toast.success > svg {
  color: var(--success);
}
.feedback-toast span {
  overflow-wrap: anywhere;
}
.feedback-toast button {
  flex: none;
  display: grid;
  place-items: center;
  padding: 3px;
  border-radius: 4px;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  cursor: pointer;
}
.feedback-toast button:hover:not(:disabled) {
  background: var(--control-hover);
  color: var(--text);
}
</style>
