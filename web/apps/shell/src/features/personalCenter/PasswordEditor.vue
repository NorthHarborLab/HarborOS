<script setup lang="ts">
import FormModal from "@desktop/ui/FormModal.vue";
import { computed, reactive, ref, watch } from "vue";
import type { SupportedLocale } from "../settings/types";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  minLength: number;
  maxLength: number;
  locale: SupportedLocale;
  error?: string;
}>();

const emit = defineEmits<{
  cancel: [];
  save: [currentPassword: string, newPassword: string];
}>();

const en = computed(() => props.locale === "en-US");
const draft = reactive({ currentPassword: "", newPassword: "", repeatPassword: "" });
const localError = ref("");

function reset() {
  if (props.busy) return;
  Object.assign(draft, { currentPassword: "", newPassword: "", repeatPassword: "" });
  localError.value = "";
}

watch(() => props.open, reset);

function submit() {
  localError.value = "";
  if (!draft.currentPassword) {
    localError.value = en.value ? "Enter your current password." : "请输入当前密码";
    return;
  }
  if (draft.newPassword.length < props.minLength || draft.newPassword.length > props.maxLength) {
    localError.value = en.value
      ? `Password must be ${props.minLength}-${props.maxLength} characters.`
      : `新密码长度需在 ${props.minLength} 至 ${props.maxLength} 个字符之间`;
    return;
  }
  if (draft.newPassword !== draft.repeatPassword) {
    localError.value = en.value ? "New passwords do not match." : "两次输入的新密码不一致";
    return;
  }
  emit("save", draft.currentPassword, draft.newPassword);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="en ? 'Change Password' : '修改密码'"
    :confirm-text="en ? 'Update Password' : '更新密码'"
    :maximizable="false"
    :busy="busy"
    :draft-error="localError || error || ''"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <p class="pc-editor-description">
      {{
        en
          ? "Updating your password synchronizes the host Linux account via PAM and revokes other active sessions."
          : "修改密码将通过 Linux PAM 同步更新当前宿主机系统账号的登录密码；更新后其他活动会话将失效。"
      }}
    </p>
    <div class="pc-password-fields">
      <label class="form-field">
        <span>{{ en ? "Current Password" : "当前密码" }}</span>
        <input
          v-model="draft.currentPassword"
          type="password"
          autocomplete="current-password"
          :disabled="busy"
        />
      </label>
      <label class="form-field">
        <span>{{ en ? "New Password" : "新密码" }}</span>
        <input
          v-model="draft.newPassword"
          type="password"
          autocomplete="new-password"
          :minlength="minLength"
          :maxlength="maxLength"
          :disabled="busy"
        />
      </label>
      <label class="form-field">
        <span>{{ en ? "Confirm New Password" : "确认新密码" }}</span>
        <input
          v-model="draft.repeatPassword"
          type="password"
          autocomplete="new-password"
          :disabled="busy"
        />
      </label>
    </div>
  </FormModal>
</template>

<style scoped>
.pc-editor-description {
  margin: 0 0 14px;
  font-size: 12px;
  line-height: 18px;
  color: var(--text-muted);
}
.pc-password-fields {
  display: grid;
  gap: 12px;
}
.form-field {
  display: flex;
  flex-direction: column;
  gap: 6px;
  font-size: 13px;
  color: var(--text-strong);
}
.form-field input {
  min-height: 34px;
  padding: 6px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  background: var(--control);
  color: var(--text-strong);
}
</style>
