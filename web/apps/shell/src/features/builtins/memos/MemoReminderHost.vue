<script setup lang="ts">
import { Bell, X } from "lucide-vue-next";
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import type { StoredMemo } from "./memoStore";
defineProps<{ memos: readonly StoredMemo[]; error: string }>();
const emit = defineEmits<{ open: [memo: StoredMemo]; dismiss: [memo: StoredMemo] }>();
function formatTime(value: string) {
  return formatDesktopDateTime(value, { includeSeconds: false, includeZoneLabel: false });
}
</script>
<template>
  <aside
    v-if="memos.length || error"
    class="memo-reminders"
    aria-label="备忘提醒"
    aria-live="polite"
  >
    <p v-if="error" role="alert">{{ error }}</p>
    <article v-for="memo in memos" :key="memo.id" class="memo-reminder">
      <Bell class="reminder-icon" :size="28" aria-hidden="true" />
      <div class="reminder-copy">
        <strong>备忘提醒</strong>
        <p>
          <span>{{ memo.title }}</span
          ><time>{{ formatTime(memo.reminderAt!) }}</time>
        </p>
      </div>
      <button
        type="button"
        class="reminder-open"
        :aria-label="`查看备忘：${memo.title}`"
        @click="emit('open', memo)"
      >
        查看
      </button>
      <button
        type="button"
        class="reminder-close"
        :aria-label="`关闭提醒：${memo.title}`"
        @click="emit('dismiss', memo)"
      >
        <X :size="18" />
      </button>
    </article>
  </aside>
</template>
<style scoped>
.memo-reminders {
  position: fixed;
  right: 16px;
  bottom: calc(var(--taskbar-height, 40px) + 16px);
  z-index: 10012;
  width: min(540px, calc(100vw - 32px));
  max-height: min(400px, calc(100dvh - 100px));
  overflow-y: auto;
  display: grid;
  gap: 10px;
  color: var(--text);
}
.memo-reminder,
.memo-reminders > p {
  margin: 0;
  padding: 16px 18px;
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  border: 1px solid var(--border);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
}
.memo-reminder {
  display: flex;
  gap: 16px;
  align-items: center;
}
.reminder-icon {
  flex: 0 0 auto;
  color: var(--accent-text);
}
.reminder-copy {
  min-width: 0;
  flex: 1;
}
.reminder-copy strong {
  color: var(--text-strong);
  font-size: 15px;
  font-weight: 600;
}
.reminder-copy p {
  display: flex;
  gap: 10px;
  margin: 5px 0 0;
  font-size: 12px;
}
.reminder-copy span {
  min-width: 0;
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
}
time {
  flex: 0 0 auto;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}
button {
  flex: 0 0 auto;
  color: inherit;
  background: transparent;
  border: 0;
  border-radius: 4px;
  cursor: pointer;
}
button:hover {
  background: var(--control-hover);
}
.reminder-open {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-height: 32px;
  padding: 0 14px;
  color: var(--accent-text);
  border: 1px solid var(--border-strong);
  font: inherit;
  font-size: 13px;
  line-height: 1;
  text-align: center;
  vertical-align: middle;
  white-space: nowrap;
}
.reminder-close {
  display: grid;
  place-items: center;
  padding: 4px;
}
@media (max-width: 560px) {
  .memo-reminder {
    gap: 10px;
    padding: 12px;
  }
  .reminder-copy p {
    flex-direction: column;
    gap: 3px;
  }
  .reminder-open {
    padding: 8px 10px;
  }
}
</style>
