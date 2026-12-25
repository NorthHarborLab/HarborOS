<script setup lang="ts">
import type { DatePickerProps } from "./calendarPicker";
import CalendarInput from "./CalendarInput.vue";

const props = withDefaults(defineProps<DatePickerProps>(), { clearable: true });
const emit = defineEmits<{ "update:modelValue": [value: string] }>();
</script>

<template>
  <CalendarInput
    v-bind="props"
    :start="modelValue"
    @commit="emit('update:modelValue', $event[0])"
  />
</template>
