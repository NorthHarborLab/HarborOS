<script setup lang="ts">
import { ChevronDown, Search } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, useId, watch } from "vue";
import type { LookupItem } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  label: string;
  items: LookupItem[];
  modelValue: string[];
  disabled?: boolean;
}>();
const emit = defineEmits<{ "update:modelValue": [value: string[]] }>();
const labelId = useId();
const root = ref<HTMLElement>();
const details = ref<HTMLDetailsElement>();
const search = ref("");
const names = computed(() => new Map(props.items.map((item) => [item.id, item.name ?? item.id])));
const selectedNames = computed(() =>
  props.modelValue.map((id) => ({ id, name: names.value.get(id) ?? t("nameUnavailable") })),
);
const filtered = computed(() => {
  const keyword = search.value.trim().toLocaleLowerCase();
  return props.items.filter((item) => (item.name ?? item.id).toLocaleLowerCase().includes(keyword));
});

function toggle(id: string, checked: boolean): void {
  if (props.disabled) return;
  emit(
    "update:modelValue",
    checked ? [...props.modelValue, id] : props.modelValue.filter((value) => value !== id),
  );
}
function closeOutside(event: PointerEvent): void {
  if (event.target instanceof Node && !root.value?.contains(event.target) && details.value) {
    details.value.open = false;
  }
}
function close(): void {
  if (details.value) details.value.open = false;
}
function closeWithEscape(event: KeyboardEvent): void {
  if (!details.value?.open) return;
  event.preventDefault();
  event.stopPropagation();
  close();
}
watch(
  () => props.disabled,
  (disabled) => {
    if (disabled) close();
  },
);
onMounted(() => document.addEventListener("pointerdown", closeOutside));
onBeforeUnmount(() => document.removeEventListener("pointerdown", closeOutside));
</script>

<template>
  <div ref="root" class="field user-lookup" @keydown.esc="closeWithEscape">
    <span :id="labelId">{{ label }}</span>
    <details ref="details" @toggle="search = ''">
      <summary
        :aria-labelledby="labelId"
        :aria-disabled="disabled"
        :tabindex="disabled ? -1 : 0"
        @click="disabled && $event.preventDefault()"
      >
        <span class="lookup-selection">
          <span v-for="item in selectedNames" :key="item.id" class="lookup-chip">{{
            item.name
          }}</span>
          <span v-if="!selectedNames.length" class="empty-value">{{
            t("selectPlaceholder", { label })
          }}</span>
        </span>
        <ChevronDown :size="14" />
      </summary>
      <div class="lookup-dropdown">
        <div class="lookup-search">
          <Search :size="14" /><input
            v-model="search"
            type="search"
            :aria-label="t('searchLookupPlaceholder', { label })"
            :placeholder="t('searchLookupPlaceholder', { label })"
            autocomplete="off"
          />
        </div>
        <div class="lookup-options">
          <label v-for="item in filtered" :key="item.id" class="check-field lookup-option">
            <input
              type="checkbox"
              :checked="modelValue.includes(item.id)"
              :disabled="disabled"
              @change="toggle(item.id, ($event.target as HTMLInputElement).checked)"
            />
            <span>{{ item.name ?? item.id }}</span>
          </label>
          <p v-if="!filtered.length" class="lookup-empty">
            {{ search ? t("noMatchingOptions") : t("noAvailableOptions") }}
          </p>
        </div>
      </div>
    </details>
  </div>
</template>
