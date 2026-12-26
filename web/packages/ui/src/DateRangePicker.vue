<script setup lang="ts">
import type { DateRange, DateRangePickerProps } from "./calendarPicker";
import CalendarInput from "./CalendarInput.vue";

const props = withDefaults(defineProps<DateRangePickerProps>(), { clearable: true });
const emit = defineEmits<{
  "update:modelValue": [value: DateRange];
  "update:start": [value: string];
  "update:end": [value: string];
  preset: [id: string, value: DateRange];
  change: [value: DateRange, presetId?: string];
}>();
function commit(value: DateRange, presetId?: string) {
  if (presetId) emit("preset", presetId, value);
  emit("update:modelValue", value);
  emit("update:start", value[0]);
  emit("update:end", value[1]);
  emit("change", value, presetId);
}
</script>

<template>
  <CalendarInput
    v-bind="props"
    range
    :start="start ?? modelValue?.[0]"
    :end="end ?? modelValue?.[1]"
    @commit="commit"
  />
</template>
