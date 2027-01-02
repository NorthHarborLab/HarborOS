<script setup lang="ts">
import { FormModal, useAppFeedback } from "@mistyberry/desktop-sdk";
import { onBeforeUnmount, ref, watch } from "vue";
import { desktop } from "../api";
import { t } from "../i18n";

const props = defineProps<{ open: boolean; busy: boolean }>();
const emit = defineEmits<{ cancel: []; submit: [code: string] }>();
const feedback = useAppFeedback(desktop);
const code = ref("");

watch(
  () => props.open,
  () => {
    code.value = "";
  },
);

function submit(): void {
  if (props.busy) return;
  if (!/^[0-9]{6}$/.test(code.value)) {
    void feedback.tip.error(t("mfa.invalidCode"));
    return;
  }
  const value = code.value;
  code.value = "";
  emit("submit", value);
}

onBeforeUnmount(() => {
  code.value = "";
});
</script>

<template>
  <FormModal
    :open="open"
    :busy="busy"
    :maximizable="false"
    :title="t('mfa.title')"
    :confirm-text="t('mfa.confirm')"
    :show-reset="false"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="secret-form">
      <p class="form-help">{{ t("mfa.prompt") }}</p>
      <label>
        {{ t("mfa.codeLabel") }}
        <input
          v-model="code"
          :disabled="busy"
          inputmode="numeric"
          maxlength="6"
          autocomplete="one-time-code"
          @keydown.enter.prevent="submit"
        />
      </label>
    </div>
  </FormModal>
</template>
