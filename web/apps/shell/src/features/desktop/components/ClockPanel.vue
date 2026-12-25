<script setup lang="ts">
import { computed, defineAsyncComponent, onMounted, ref } from "vue";
import { ChevronDown, ChevronUp, Minus, Play, Plus, Square } from "lucide-vue-next";
import type { AppManifest } from "@desktop/core";
import { useAuthStore } from "../../auth/store";
import { useNotificationStore } from "../../notifications/store";
import InboxPanel from "../../inbox/components/InboxPanel.vue";
import { formatDesktopTime, toDesktopZonedParts } from "@desktop/ui/dateTime";
import type { StorageService } from "@desktop/contracts";
import { WEEKDAY_NAMES } from "../../builtins/calendar/calendar";
import type { StoredMemo } from "../../builtins/memos/memoStore";

const CalendarApp = defineAsyncComponent(() => import("../../builtins/calendar/CalendarApp.vue"));
const props = defineProps<{
  now: Date;
  memos: readonly StoredMemo[];
  apps: readonly AppManifest[];
  calendarStorage?: StorageService;
}>();
const emit = defineEmits<{ close: []; openMemo: [id: string] }>();
const auth = useAuthStore();
const notifications = useNotificationStore();
const expanded = defineModel<boolean>("expanded", { required: true });
const panel = ref<HTMLElement>();
const calendar = ref<InstanceType<typeof CalendarApp>>();
const time = computed(() => formatDesktopTime(props.now));
const date = computed(() => {
  const parts = toDesktopZonedParts(props.now);
  if (!parts) return "";
  return `${parts.month}月${parts.day}日, ${WEEKDAY_NAMES[parts.weekdayIndex] ?? ""}`;
});
const remaining = computed(() =>
  Math.max(
    0,
    Math.ceil((notifications.focusUntil - Math.max(props.now.getTime(), Date.now())) / 1000),
  ),
);
const countdown = computed(
  () => `${Math.floor(remaining.value / 60)}:${String(remaining.value % 60).padStart(2, "0")}`,
);
function toggleFocus() {
  if (remaining.value) {
    notifications.focusUntil = 0;
  } else {
    notifications.toast = undefined;
    notifications.focusUntil = Date.now() + notifications.focusMinutes * 60_000;
  }
}
onMounted(() => panel.value?.focus({ preventScroll: true }));
</script>
<template>
  <section
    id="desktop-clock-panel"
    ref="panel"
    class="clock-panel"
    role="dialog"
    aria-label="日期和时间"
    tabindex="-1"
    @keydown.esc.stop.prevent="emit('close')"
  >
    <InboxPanel
      v-if="auth.can('notification.inbox/read')"
      class="clock-card"
      :apps="apps"
      :focusing="!!remaining"
    />
    <section class="clock-card clock-date-card">
      <header class="clock-heading">
        <button type="button" class="clock-today" aria-label="今天" @click="calendar?.goToday()">
          <time class="clock-panel-time">{{ time }}</time>
          <span>{{ date }}</span>
        </button>
        <button
          type="button"
          class="clock-button"
          :aria-label="expanded ? '折叠日历' : '展开日历'"
          :aria-expanded="expanded"
          aria-controls="clock-calendar"
          @click="expanded = !expanded"
        >
          <ChevronDown v-if="expanded" :size="16" />
          <ChevronUp v-else :size="16" />
        </button>
      </header>
      <div id="clock-calendar" v-show="expanded" class="clock-calendar">
        <CalendarApp
          ref="calendar"
          compact
          :now="now"
          :memos="memos"
          :storage="calendarStorage"
          @open-memo="emit('openMemo', $event)"
        />
      </div>
      <footer class="clock-panel-footer">
        <template v-if="!remaining">
          <button
            class="clock-button"
            type="button"
            aria-label="减少专注时间"
            :disabled="notifications.focusMinutes <= 5"
            @click="notifications.focusMinutes -= 5"
          >
            <Minus :size="16" />
          </button>
          <span
            ><b>{{ notifications.focusMinutes }}</b> 分钟</span
          >
          <button
            class="clock-button"
            type="button"
            aria-label="增加专注时间"
            :disabled="notifications.focusMinutes >= 240"
            @click="notifications.focusMinutes += 5"
          >
            <Plus :size="16" />
          </button>
        </template>
        <span v-else role="timer"
          >专注剩余 <b>{{ countdown }}</b></span
        >
        <button
          type="button"
          class="clock-button focus-action"
          :aria-description="remaining ? '结束专注' : '专注期间暂停桌面通知弹窗'"
          @click="toggleFocus"
        >
          <Square v-if="remaining" :size="14" fill="currentColor" />
          <Play v-else :size="14" fill="currentColor" />
          {{ remaining ? "结束专注" : "开始专注" }}
        </button>
      </footer>
    </section>
  </section>
</template>
<style scoped>
.clock-panel {
  --available: calc(100dvh - var(--taskbar-height, 40px) - 24px);
  --inset: 20px;
  position: fixed;
  right: 12px;
  bottom: calc(var(--taskbar-height, 40px) + 10px);
  z-index: 10015;
  display: flex;
  flex-direction: column;
  gap: 14px;
  width: min(420px, calc(100vw - 24px));
  max-height: var(--available);
  font-family: var(--font-sans);
  font-size: 14px;
  font-weight: 400;
  line-height: 20px;
  font-variant-numeric: tabular-nums;
  color: var(--text);
  outline: none;
}
.clock-card {
  display: flex;
  flex-direction: column;
  min-height: 0;
  overflow: hidden;
  background: color-mix(in srgb, var(--surface-glass) 18%, var(--canvas));
  backdrop-filter: blur(24px) saturate(180%);
  border: 1px solid var(--border-strong);
  border-radius: 10px;
  box-shadow: var(--shadow-elevated);
}
.clock-date-card {
  flex: none;
  max-height: var(--available);
}
.clock-card + .clock-date-card {
  max-height: calc(var(--available) - min(34dvh, 220px) - 14px);
}
.clock-heading,
.clock-panel-footer {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: space-between;
  padding: 0 var(--inset);
}
.clock-heading {
  height: 80px;
}
.clock-today {
  display: grid;
  justify-items: start;
  gap: 4px;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  padding: 0;
  font-size: 13px;
  line-height: 18px;
}
.clock-panel-time {
  color: var(--text-strong);
  font-size: 20px;
  font-weight: 600;
  line-height: 28px;
}
.clock-today:hover,
.clock-today:hover .clock-panel-time {
  color: var(--accent-text);
}
.clock-calendar,
.clock-panel-footer {
  background: color-mix(in srgb, var(--surface) 94%, transparent);
  border-top: 1px solid var(--border);
}
.clock-calendar {
  overflow: auto;
  overscroll-behavior: contain;
}
.clock-panel-footer {
  height: 52px;
  gap: 16px;
  color: var(--text-muted);
}
.clock-panel-footer b {
  font-weight: 600;
  color: var(--text);
}
.clock-panel :deep(.clock-button) {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  gap: 5px;
  height: 30px;
  min-width: 30px;
  padding: 0 14px;
  border: 1px solid var(--border);
  border-radius: 5px;
  color: var(--text);
  background: var(--control);
  font-size: 13px;
  font-weight: 400;
  line-height: 1;
  white-space: nowrap;
}
.clock-panel :deep(.clock-button[aria-label]:has(svg)) {
  padding: 0;
}
.clock-panel :deep(.clock-button svg) {
  display: block;
  flex: none;
}
.clock-panel :deep(.clock-button:disabled) {
  opacity: 0.45;
}
.clock-panel :deep(.clock-button:not(:disabled):hover) {
  background: var(--control-hover);
}
.clock-panel :deep(.clock-button:not(:disabled):active) {
  background: var(--control-active);
}
.clock-panel :deep(.clock-button[aria-pressed="true"]) {
  color: var(--on-accent);
  background: var(--accent);
}
.focus-action {
  margin-left: auto;
}
@media (max-height: 950px) {
  .clock-heading {
    height: 72px;
  }
  .clock-panel-footer {
    height: 48px;
  }
}
@media (max-height: 730px) {
  .clock-panel {
    gap: 8px;
  }
  .clock-heading {
    height: 64px;
  }
  .clock-today {
    gap: 0;
  }
  .clock-card + .clock-date-card {
    max-height: calc(var(--available) - 180px);
  }
}
@media (max-width: 400px) {
  .clock-panel {
    --inset: 12px;
  }
  .clock-panel-footer {
    gap: 8px;
  }
}
@media (max-height: 490px) {
  .clock-panel {
    overflow-y: auto;
  }
  .clock-card {
    flex: none;
    max-height: 210px;
  }
  .clock-date-card,
  .clock-card + .clock-date-card {
    max-height: var(--available);
  }
}
</style>
