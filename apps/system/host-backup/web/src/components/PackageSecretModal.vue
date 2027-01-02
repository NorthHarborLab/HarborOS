<script setup lang="ts">
import { FormModal } from "@mistyberry/desktop-sdk";
import { ref, watch } from "vue";
import { t } from "../backupMessages";

const props = defineProps<{
  open: boolean;
  title: string;
  description: string;
  confirmText: string;
  busy: boolean;
}>();
const emit = defineEmits<{
  cancel: [];
  confirm: [password: string];
}>();

const password = ref("");
watch(
  () => props.open,
  () => {
    password.value = "";
  },
);

function submit() {
  if (!props.busy && password.value) emit("confirm", password.value);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="title"
    class="narrow-modal"
    :confirm-text="confirmText"
    :maximizable="false"
    :show-reset="false"
    :busy="busy"
    :confirm-disabled="!password"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <p class="modal-description">{{ description }}</p>
    <label class="field">
      {{ t("secretPasswordLabel") }}
      <input
        v-model="password"
        type="password"
        autocomplete="current-password"
        :placeholder="t('secretPasswordPlaceholder')"
        :disabled="busy"
      />
    </label>
  </FormModal>
</template>
