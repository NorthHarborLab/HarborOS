<script setup lang="ts">
import type { DesktopSelfState } from "@desktop/contracts";
import { computed } from "vue";
import type { SupportedLocale } from "../settings/types";
import { formatTelegramAccount } from "./definitions";

const props = defineProps<{
  state: DesktopSelfState;
  busy: boolean;
  compact?: boolean;
  locale: SupportedLocale;
}>();

const emit = defineEmits<{ bind: []; unbind: [] }>();
const en = computed(() => props.locale === "en-US");
const label = computed(() => formatTelegramAccount(props.state, props.locale));
const boundBadgeText = computed(() => (en.value ? "Bound" : "已绑定"));
</script>

<template>
  <span class="telegram-account" :class="{ compact }">
    <span class="identity">
      <span v-if="!state.telegramBound">
        {{
          compact
            ? en
              ? "Not linked to bot"
              : "未绑定机器人"
            : en
              ? "Not bound"
              : "未绑定"
        }}
      </span>
      <template v-else>
        <span v-if="label !== boundBadgeText">{{ label }}</span>
        <span class="bound">{{ boundBadgeText }}</span>
      </template>
    </span>
    <span class="actions">
      <button
        v-if="!state.telegramBound"
        type="button"
        data-testid="telegram-bind-btn"
        :disabled="busy"
        @click="emit('bind')"
      >
        {{
          compact
            ? en
              ? "Bind Now"
              : "立即绑定"
            : en
              ? "Bind Telegram"
              : "绑定 Telegram"
        }}
      </button>
      <template v-else>
        <button
          type="button"
          data-testid="telegram-rebind-btn"
          :disabled="busy"
          @click="emit('bind')"
        >
          {{ en ? "Rebind" : "重新绑定" }}
        </button>
        <button
          type="button"
          class="unlink"
          data-testid="telegram-unbind-btn"
          :disabled="busy"
          @click="emit('unbind')"
        >
          {{ en ? "Unbind" : "解除绑定" }}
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
  cursor: pointer;
}
button:hover:not(:disabled) {
  text-decoration: underline;
}
button:disabled {
  opacity: 0.55;
  cursor: not-allowed;
}
.unlink {
  color: var(--danger);
}
</style>
