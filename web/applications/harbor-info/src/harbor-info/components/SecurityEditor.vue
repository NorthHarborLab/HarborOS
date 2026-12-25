<script setup lang="ts">
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed } from "vue";
import { securityBooleanFields, securityFields } from "../definitions/constants";
import type {
  SecurityBooleanField,
  SecurityField,
  SecurityNumericField,
  SecurityValues,
} from "../definitions/types";

const props = defineProps<{
  busy: boolean;
  editableFields: SecurityField[];
  dirty: boolean;
  open: boolean;
}>();
const model = defineModel<SecurityValues>();
const emit = defineEmits<{ cancel: []; reset: []; submit: [] }>();
const editable = computed(() => new Set(props.editableFields));
function updateNumber(field: SecurityNumericField, event: Event): void {
  if (!model.value || !editable.value.has(field) || !(event.target instanceof HTMLInputElement))
    return;
  model.value = { ...model.value, [field]: event.target.valueAsNumber };
}

function updateToggle(field: SecurityBooleanField, event: Event): void {
  if (!model.value || !editable.value.has(field) || !(event.target instanceof HTMLInputElement))
    return;
  model.value = { ...model.value, [field]: event.target.checked };
}
</script>

<template>
  <FormModal
    :open="open"
    class="security-editor"
    title="编辑安全策略"
    :busy="busy"
    :confirm-disabled="!dirty"
    @cancel="emit('cancel')"
    @reset="emit('reset')"
    @confirm="emit('submit')"
  >
    <slot />
    <div v-if="model" class="security-form-grid desktop-form-grid">
      <label v-for="field in securityFields" :key="field.key" class="field">
        <span>{{ field.label }}</span>
        <small>{{ field.description ?? `${field.min}–${field.max} ${field.suffix}` }}</small>
        <input
          :name="field.key"
          :aria-label="field.label"
          :disabled="busy || !editable.has(field.key)"
          v-bind="field.rules"
          :value="model[field.key]"
          inputmode="numeric"
          type="number"
          @input="updateNumber(field.key, $event)"
        />
      </label>
      <label v-for="toggle in securityBooleanFields" :key="toggle.key" class="field field-toggle">
        <span>{{ toggle.label }}</span>
        <small>{{ toggle.description }}</small>
        <span class="square-switch-row">
          <input
            :name="toggle.key"
            :aria-label="toggle.label"
            :checked="Boolean(model[toggle.key])"
            :disabled="busy || !editable.has(toggle.key)"
            class="square-switch-input"
            type="checkbox"
            @change="updateToggle(toggle.key, $event)"
          />
          <strong>{{ model[toggle.key] ? "已开启" : "已关闭" }}</strong>
        </span>
      </label>
    </div>
  </FormModal>
</template>
