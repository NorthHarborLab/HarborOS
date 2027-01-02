<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ref, watch } from "vue";

const props = defineProps<{
  open: boolean;
  title: string;
  description: string;
  confirmText: string;
  busy: boolean;
  error: string;
}>();
const emit = defineEmits<{
  cancel: [];
  confirm: [password: string];
}>();

const password = ref("");
watch(
  () => props.open,
  (open) => {
    if (open) password.value = "";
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
    <p style="margin: 0; color: var(--text-muted)">{{ description }}</p>
    <label class="field">
      备份包加密口令
      <input
        v-model="password"
        type="password"
        autocomplete="current-password"
        placeholder="输入创建时设置的加密密码"
        :disabled="busy"
      />
    </label>
    <div v-if="error" role="alert">{{ error }}</div>
  </FormModal>
</template>
