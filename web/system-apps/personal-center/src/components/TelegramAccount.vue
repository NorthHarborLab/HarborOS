<script setup lang="ts">
import type { DesktopSelfState } from "@harbor/desktop-sdk";
import { computed } from "vue";
import { formatTelegramAccount } from "../definitions/personalDetails";

const props = defineProps<{ state: DesktopSelfState; busy: boolean; compact?: boolean }>();
const emit = defineEmits<{ bind: []; unbind: [] }>();
const label = computed(() => formatTelegramAccount(props.state));
</script>

<template>
  <span class="telegram-account" :class="{ compact }">
    <span class="identity">
      <span v-if="!state.telegramBound">{{ compact ? "未绑定机器人" : "未绑定" }}</span>
      <template v-else>
        <span v-if="label !== '已绑定'">{{ label }}</span>
        <span class="bound">已绑定</span>
      </template>
    </span>
    <span class="actions">
      <button v-if="!state.telegramBound" type="button" :disabled="busy" @click="emit('bind')">
        {{ compact ? "立即绑定" : "绑定 Telegram" }}
      </button>
      <template v-else>
        <button type="button" :disabled="busy" @click="emit('bind')">重新绑定</button>
        <button type="button" class="unlink" :disabled="busy" @click="emit('unbind')">
          解除绑定
        </button>
      </template>
    </span>
  </span>
</template>

<style scoped>
.telegram-account,
.identity,
.actions {
  display: flex;
  align-items: center;
  gap: 4px 8px;
  flex-wrap: wrap;
}
.telegram-account {
  justify-content: space-between;
}
.compact {
  align-items: flex-start;
  flex-direction: column;
}
.identity {
  min-width: 0;
  overflow-wrap: anywhere;
}
.bound {
  color: var(--success);
  background: var(--success-soft);
  font-size: 12px;
  padding: 1px 8px;
  border-radius: 4px;
  white-space: nowrap;
}
.actions {
  gap: 12px;
}
button {
  min-height: 28px;
  background: transparent;
  border: 0;
  padding: 0;
  white-space: nowrap;
  color: var(--accent-text);
}
button:hover:not(:disabled) {
  text-decoration: underline;
}
.unlink {
  color: var(--danger);
}
</style>
