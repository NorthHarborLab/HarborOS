<script setup lang="ts">
import { capabilityOptions, hasCapability, setCapability } from "../definitions/settingsRules";

const props = defineProps<{ modelValue: string; disabled?: boolean }>();
const emit = defineEmits<{ "update:modelValue": [value: string] }>();

function toggle(capability: string, event: Event): void {
  emit(
    "update:modelValue",
    setCapability(props.modelValue, capability, (event.target as HTMLInputElement).checked),
  );
}
</script>

<template>
  <div class="capability-picker" role="group" aria-label="支持能力">
    <label v-for="[value, label] in capabilityOptions" :key="value" class="capability-option">
      <input
        type="checkbox"
        :checked="hasCapability(modelValue, value)"
        :disabled="disabled"
        @change="toggle(value, $event)"
      />
      <span>{{ label }}</span>
    </label>
  </div>
</template>
