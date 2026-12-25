<script setup lang="ts">
import { computed } from "vue";
import DatePicker from "@desktop/ui/DatePicker.vue";
import CalendarApp from "../calendar/CalendarApp.vue";
import type { StoredMemo } from "./memoStore";
import { reminderInput } from "./reminders";
const props = defineProps<{
  value: string;
  enabled: boolean;
  error: string;
  memos: readonly StoredMemo[];
  busy: boolean;
}>();
const emit = defineEmits<{ change: [value: string, enabled: boolean]; openMemo: [id: string] }>();
const selectedDate = computed(() => props.value.slice(0, 10));
function toggle(event: Event) {
  const enabled = (event.target as HTMLInputElement).checked;
  emit(
    "change",
    props.value || reminderInput(new Date(Date.now() + 3600_000).toISOString()),
    enabled,
  );
}
function chooseDate(date: string) {
  if (!props.busy) emit("change", `${date}T${props.value.slice(11, 16) || "09:00"}`, true);
}
</script>
<template>
  <aside class="memo-schedule" aria-label="提醒设置">
    <h3>提醒</h3>
    <label class="reminder-toggle"
      ><input type="checkbox" :checked="enabled" :disabled="busy" @change="toggle" /><span
        >设置日期和时间提醒</span
      ></label
    >
    <div class="reminder-datetime">
      <DatePicker
        mode="datetime"
        aria-label="提醒时间"
        :model-value="value"
        :disabled="!enabled || busy"
        :aria-invalid="Boolean(error)"
        @update:model-value="emit('change', $event, true)"
      />
    </div>
    <p v-if="error" class="reminder-error" role="alert">{{ error }}</p>
    <p class="reminder-hint">按本机时间同步至任务中心。服务端定时推送，错过后下次打开补显。</p>
    <CalendarApp
      compact
      embedded
      :selected-date="selectedDate"
      :memos="memos"
      @select-date="chooseDate"
      @open-memo="emit('openMemo', $event)"
    />
  </aside>
</template>
<style scoped>
.memo-schedule {
  min-width: 0;
  padding: 24px;
  background: var(--surface-muted);
  border-left: 1px solid var(--border);
}
h3 {
  margin: 0 0 18px;
  font-size: 17px;
  font-weight: 600;
  color: var(--text-strong);
}
.reminder-toggle {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
  cursor: pointer;
}
.reminder-toggle input {
  width: 16px;
  height: 16px;
  margin: 0;
  accent-color: var(--accent);
}
.reminder-datetime {
  width: 100%;
  min-width: 0;
  margin-top: 12px;
}
.reminder-hint {
  margin: 10px 0 16px;
  color: var(--text-muted);
  font-size: 12px;
  line-height: 1.6;
}
.reminder-error {
  margin: 8px 0 0;
  color: var(--danger);
  font-size: 12px;
}
@container desktop-form (max-width: 720px) {
  .memo-schedule {
    border-left: 0;
    border-top: 1px solid var(--border);
    padding: 20px;
  }
}
</style>
