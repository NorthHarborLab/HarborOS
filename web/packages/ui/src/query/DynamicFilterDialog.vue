<script setup lang="ts">
import type { DesktopResourceQuerySchema } from "@desktop/contracts";
import DatePicker from "../DatePicker.vue";
import DateRangePicker from "../DateRangePicker.vue";
import FeedbackToast from "../FeedbackToast.vue";
import FormModal from "../FormModal.vue";
import { useToastFeedback } from "../useToastFeedback";
import { computed, reactive, useId, watch } from "vue";
import { normalizeResourceFilters, type ResourceFilterDraft } from "./resourceQuery";

const props = defineProps<{
  open: boolean;
  schema: DesktopResourceQuerySchema;
  value?: ResourceFilterDraft;
  busy?: boolean;
  title?: string;
}>();
const emit = defineEmits<{
  apply: [filters: ReturnType<typeof normalizeResourceFilters>, draft: ResourceFilterDraft];
  cancel: [];
}>();
const draft = reactive<ResourceFilterDraft>({});
const formId = useId();
const toast = useToastFeedback();
const error = toast.feedback("error");
let snapshot: ResourceFilterDraft = {};
const visibleFilters = computed(() => {
  const fields = new Map(props.schema.fields.map((field) => [field.name, field]));
  return props.schema.view.filters.filter((filter) =>
    fields.get(filter.field)?.operators.includes(filter.operator),
  );
});

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    snapshot = clone(props.value ?? {});
    replaceDraft(snapshot);
  },
);

function replaceDraft(value: ResourceFilterDraft): void {
  for (const key of Object.keys(draft)) delete draft[key];
  Object.assign(draft, clone(value));
}

function reset(): void {
  replaceDraft({});
}

function apply(): void {
  try {
    const value = clone(draft);
    emit("apply", normalizeResourceFilters(props.schema, value), value);
    error.value = "";
  } catch (caught) {
    error.value = caught instanceof Error ? caught.message : "筛选条件无效";
  }
}

function options(field: (typeof props.schema.view.filters)[number]) {
  return (
    field.options ?? props.schema.fields.find((item) => item.name === field.field)?.options ?? []
  );
}

function rangeValue(field: string, index: number): string {
  const value = draft[field];
  return Array.isArray(value) ? String(value[index] ?? "") : "";
}

function cancel(): void {
  replaceDraft(snapshot);
  emit("cancel");
}

function clone(value: ResourceFilterDraft): ResourceFilterDraft {
  return Object.fromEntries(
    Object.entries(value).map(([key, item]) => [key, Array.isArray(item) ? [...item] : item]),
  );
}
</script>

<template>
  <FormModal
    :open="open"
    :busy="busy"
    :title="title ?? '筛选'"
    confirm-text="应用"
    @cancel="cancel"
    @reset="reset"
    @confirm="apply"
  >
    <FeedbackToast :notice="toast.notice.value" @dismiss="toast.dismiss" />
    <slot name="feedback" />
    <div class="desktop-form-grid resource-filter-grid">
      <div v-for="field in visibleFilters" :key="field.field" class="resource-filter-field">
        <label :for="`${formId}-${field.field}`">{{ field.label }}</label>
        <label
          v-if="field.operator === 'isNull' || field.operator === 'isNotNull'"
          class="resource-filter-toggle"
        >
          <input
            :id="`${formId}-${field.field}`"
            v-model="draft[field.field]"
            type="checkbox"
          />启用此条件
        </label>
        <select
          v-else-if="field.control === 'select'"
          :id="`${formId}-${field.field}`"
          v-model="draft[field.field]"
          :multiple="field.operator === 'in'"
        >
          <option v-if="field.operator !== 'in'" value="">全部</option>
          <option v-for="option in options(field)" :key="option.value" :value="option.value">
            {{ option.label }}
          </option>
        </select>
        <select
          v-else-if="field.control === 'boolean'"
          :id="`${formId}-${field.field}`"
          v-model="draft[field.field]"
        >
          <option value="">全部</option>
          <option value="true">是</option>
          <option value="false">否</option>
        </select>
        <DateRangePicker
          v-else-if="field.control === 'date-range'"
          :id="`${formId}-${field.field}`"
          :aria-label="field.label"
          :start="rangeValue(field.field, 0)"
          :end="rangeValue(field.field, 1)"
          @update:model-value="draft[field.field] = $event"
        />
        <DatePicker
          v-else-if="field.control === 'date'"
          :id="`${formId}-${field.field}`"
          :aria-label="field.label"
          :placeholder="field.placeholder"
          :model-value="String(draft[field.field] ?? '')"
          @update:model-value="draft[field.field] = $event"
        />
        <input
          v-else
          :id="`${formId}-${field.field}`"
          v-model="draft[field.field]"
          :type="field.control === 'number' ? 'text' : field.control"
          :inputmode="field.control === 'number' ? 'decimal' : undefined"
          :placeholder="field.placeholder"
        />
      </div>
    </div>
  </FormModal>
</template>

<style scoped>
.resource-filter-field {
  display: grid;
  gap: 5px;
  color: var(--text-strong);
  font-size: 12px;
}
.resource-filter-field input:not([type="checkbox"]),
.resource-filter-field select {
  width: 100%;
  min-width: 0;
  min-height: 32px;
  padding: 6px 8px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  outline: 0;
  font: inherit;
}
.resource-filter-field input:focus,
.resource-filter-field select:focus {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.resource-filter-toggle {
  display: flex;
  align-items: center;
  min-height: 32px;
  gap: 8px;
  color: var(--text);
}
.resource-filter-toggle input {
  flex: none;
  width: 16px;
  height: 16px;
  margin: 0;
  accent-color: var(--accent);
}
</style>
