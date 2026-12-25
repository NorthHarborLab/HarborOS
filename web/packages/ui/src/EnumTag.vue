<script setup lang="ts">
import type { DesktopEnumDictionaries, DesktopEnumDictionary } from "@desktop/contracts";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { desktopEnumEntry, loadDesktopEnumDictionary } from "./enumDictionary";

const props = withDefaults(
  defineProps<{
    dictionaries?: DesktopEnumDictionaries;
    dictionary: string;
    value?: unknown;
    unavailableLabel?: string;
  }>(),
  { unavailableLabel: "无查看权限" },
);

const loaded = ref<DesktopEnumDictionary>();
const failed = ref(false);
let retryTimer: number | undefined;
let attempts = 0;
const entry = computed(() => desktopEnumEntry(loaded.value, props.value));
const label = computed(() => {
  if (props.value === undefined) return props.unavailableLabel;
  if (props.value === null || props.value === "") return "—";
  return entry.value?.label ?? String(props.value);
});
const color = computed(() => entry.value?.color ?? "neutral");
const description = computed(() => entry.value?.description?.trim() || undefined);

async function load(): Promise<void> {
  failed.value = false;
  try {
    loaded.value = await loadDesktopEnumDictionary(props.dictionary, props.dictionaries);
    attempts = 0;
  } catch {
    failed.value = true;
    if (!props.dictionaries && attempts++ < 20)
      retryTimer = window.setTimeout(() => void load(), 100);
  }
}

onMounted(load);
watch(() => [props.dictionaries, props.dictionary] as const, load);
onBeforeUnmount(() => window.clearTimeout(retryTimer));
</script>

<template>
  <span
    class="desktop-enum-tag"
    :class="`desktop-enum-tag--${color}`"
    :aria-description="description"
    :data-dictionary="dictionary"
    :data-dictionary-missing="failed || undefined"
  >
    {{ label }}
  </span>
</template>

<style scoped>
.desktop-enum-tag {
  display: inline-flex;
  min-height: 24px;
  align-items: center;
  border: 1px solid color-mix(in srgb, var(--enum-color) 30%, transparent);
  border-radius: 999px;
  background: var(--enum-bg, color-mix(in srgb, var(--enum-color) 11%, transparent));
  color: var(--enum-color);
  font-size: 12px;
  font-weight: 600;
  line-height: 1;
  padding: 0 9px;
  white-space: nowrap;
}
.desktop-enum-tag--primary {
  --enum-color: var(--accent);
  --enum-bg: var(--accent-soft);
}
.desktop-enum-tag--success {
  --enum-color: var(--success);
  --enum-bg: var(--success-soft);
}
.desktop-enum-tag--warning {
  --enum-color: var(--warning);
  --enum-bg: var(--warning-soft);
}
.desktop-enum-tag--danger {
  --enum-color: var(--danger);
  --enum-bg: var(--danger-soft);
}
.desktop-enum-tag--info {
  --enum-color: var(--info);
  --enum-bg: var(--info-soft);
}
.desktop-enum-tag--neutral {
  --enum-color: var(--neutral, var(--text-muted));
  --enum-bg: var(--neutral-soft, var(--surface-subtle));
}
</style>
