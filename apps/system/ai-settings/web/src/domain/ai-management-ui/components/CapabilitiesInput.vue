<script setup lang="ts">
import { computed } from "vue";
import { getCapabilityOptions, hasCapability, setCapability } from "../definitions/settingsRules";
import { t } from "../i18n";

const props = defineProps<{ modelValue: string; disabled?: boolean }>();
const emit = defineEmits<{ "update:modelValue": [value: string] }>();

const options = computed(() => getCapabilityOptions());

function toggle(capability: string, event: Event): void {
  emit(
    "update:modelValue",
    setCapability(props.modelValue, capability, (event.target as HTMLInputElement).checked),
  );
}
</script>

<template>
  <div class="capability-picker" role="group" :aria-label="t('supportedCapabilitiesAria')">
    <label v-for="[value, label] in options" :key="value" class="capability-option">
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
