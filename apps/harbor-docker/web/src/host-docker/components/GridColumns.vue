<script setup lang="ts">
import { t } from "../i18n";
import { Columns3 } from "lucide-vue-next";
import { ref } from "vue";
defineProps<{ options: Record<string, string>; compact?: boolean }>();
const visible = defineModel<string[]>({ required: true });
const panel = ref<HTMLDetailsElement>();
function close(event: FocusEvent) {
  if (panel.value && !panel.value.contains(event.relatedTarget as Node | null))
    panel.value.open = false;
}
</script>
<template>
  <details
    ref="panel"
    class="hd-columns"
    @focusout="close"
    @keydown.esc="panel?.removeAttribute('open')"
  >
    <summary class="hd-link" :aria-label="t('列设置')">
      <Columns3 :size="16" /><span v-if="!compact">{{ t("列设置") }}</span>
    </summary>
    <div>
      <label v-for="(title, key) in options" :key="key"
        ><input v-model="visible" type="checkbox" :value="key" />{{ title }}</label
      >
    </div>
  </details>
</template>
<style scoped>
.hd-columns {
  position: relative;
}
summary {
  list-style: none;
}
.hd-columns div {
  position: absolute;
  top: 100%;
  left: 0;
  z-index: 20;
  min-width: 158px;
  white-space: nowrap;
  padding: 6px;
  background: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  box-shadow: var(--shadow-elevated);
}
label {
  display: flex;
  align-items: center;
  gap: 8px;
  height: 32px;
  padding: 0 8px;
  cursor: pointer;
}
label:hover {
  background: var(--control-hover);
}
</style>
