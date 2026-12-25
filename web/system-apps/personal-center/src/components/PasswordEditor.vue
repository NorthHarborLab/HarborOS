<script setup lang="ts">
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { reactive, watch } from "vue";
const props = defineProps<{ open: boolean; busy: boolean; minLength: number; maxLength: number }>();
const emit = defineEmits<{ cancel: []; save: [currentPassword: string, newPassword: string] }>();
const draft = reactive({ currentPassword: "", newPassword: "", repeatPassword: "" });
function reset() {
  if (!props.busy)
    Object.assign(draft, { currentPassword: "", newPassword: "", repeatPassword: "" });
}
watch(() => props.open, reset);
function submit() {
  if (
    !draft.currentPassword ||
    draft.newPassword.length < props.minLength ||
    draft.newPassword.length > props.maxLength ||
    draft.newPassword !== draft.repeatPassword
  )
    return;
  emit("save", draft.currentPassword, draft.newPassword);
}
</script>
<template>
  <FormModal
    :open="open"
    title="修改密码"
    confirm-text="更新密码并退出"
    :busy="busy"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <p class="editor-description">
      修改密码将通过 Linux PAM
      同步更新当前宿主机系统账号的登录密码；更新后全部会话与设备信任失效，需要重新登录。
    </p>
    <label class="form-field"
      >当前密码<input
        v-model="draft.currentPassword"
        type="password"
        autocomplete="current-password"
    /></label>
    <label class="form-field"
      >新密码<input
        v-model="draft.newPassword"
        type="password"
        autocomplete="new-password"
        :minlength="minLength"
        :maxlength="maxLength"
    /></label>
    <label class="form-field"
      >确认新密码<input v-model="draft.repeatPassword" type="password" autocomplete="new-password"
    /></label>
  </FormModal>
</template>
