<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { onBeforeUnmount, ref, watch } from "vue";
const props = defineProps<{ open: boolean; busy: boolean }>();
const emit = defineEmits<{ cancel: []; submit: [code: string] }>();
const code = ref("");
const error = ref("");
watch(
  () => props.open,
  () => {
    code.value = "";
    error.value = "";
  },
);
function submit(): void {
  if (props.busy) return;
  if (!/^[0-9]{6}$/.test(code.value)) {
    error.value = "请输入有效的当次验证码";
    return;
  }
  const value = code.value;
  code.value = "";
  emit("submit", value);
}
onBeforeUnmount(() => {
  code.value = "";
  error.value = "";
});
</script>
<template>
  <FormModal
    :open="open"
    :busy="busy"
    title="验证 MFA"
    confirm-text="验证"
    :show-reset="false"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="secret-form">
      <p>查看或编辑密钥值需要本次 MFA 验证。</p>
      <label
        >验证码<input
          v-model="code"
          :disabled="busy"
          inputmode="numeric"
          maxlength="6"
          autocomplete="one-time-code"
          @keydown.enter.prevent="submit"
      /></label>
      <p v-if="error" class="form-error">{{ error }}</p>
    </div>
  </FormModal>
</template>
