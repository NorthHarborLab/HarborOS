<script setup lang="ts">
import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";

defineProps<{ modelValue: boolean; disabled?: boolean; pending?: boolean }>();
const emit = defineEmits<{ "update:modelValue": [enabled: boolean] }>();
const t = createTranslator({
  label: { "zh-CN": "TUN 模式", "en-US": "TUN mode" },
  on: { "zh-CN": "已开启", "en-US": "On" },
  off: { "zh-CN": "已关闭", "en-US": "Off" },
  pending: { "zh-CN": "待发布", "en-US": "Pending publication" },
});
</script>

<template>
  <button
    type="button"
    role="switch"
    class="tun-switch"
    :aria-label="t('label')"
    :aria-checked="modelValue"
    :aria-description="pending ? t('pending') : undefined"
    :disabled="disabled"
    @click="emit('update:modelValue', !modelValue)"
  >
    {{ t("label") }}
    <span class="track" aria-hidden="true"></span>
    <span class="state">{{ t(modelValue ? "on" : "off") }}</span>
    <span v-if="pending" class="pending">{{ t("pending") }}</span>
  </button>
</template>

<style scoped>
.tun-switch {
  display: inline-flex;
  flex: none;
  align-items: center;
  justify-content: flex-start;
  gap: 8px;
  white-space: nowrap;
  width: fit-content;
  min-height: 32px;
  border: 0;
  border-radius: 4px;
  padding: 0;
  background: transparent;
  font-size: 13px;
}
.track {
  display: flex;
  align-items: center;
  flex: none;
  box-sizing: border-box;
  width: 40px;
  height: 24px;
  padding: 2px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
}
.track::after {
  content: "";
  width: 18px;
  height: 18px;
  flex: none;
  border-radius: 2px;
  background: var(--text-muted);
  transition: transform var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}
.tun-switch[aria-checked="true"] .track {
  border-color: var(--accent);
  background: var(--accent);
}
.tun-switch[aria-checked="true"] .track::after {
  transform: translateX(16px);
  background: var(--on-accent);
}
.state {
  flex: none;
  font-weight: 500;
}
.pending {
  color: var(--text-muted);
}
@media (prefers-reduced-motion: reduce) {
  .track::after {
    transition: none;
  }
}
@media (forced-colors: active) {
  .track::after {
    background: ButtonText !important;
  }
}
</style>
