<script setup lang="ts">
import { computed, ref, watch } from "vue";
import FormModal from "@desktop/ui/FormModal.vue";
import type { LockSetupMode } from "./useScreenLock";

const props = withDefaults(
  defineProps<{
    open: boolean;
    busy: boolean;
    error: string;
    mode?: LockSetupMode;
  }>(),
  { mode: "set-and-lock" },
);
const emit = defineEmits<{
  close: [];
  save: [password: string, currentPassword?: string];
}>();

const currentPassword = ref("");
const password = ref("");
const confirmation = ref("");

const isChange = computed(() => props.mode === "change");
const title = computed(() => (isChange.value ? "修改锁屏密码" : "设置锁屏密码"));
const confirmText = computed(() => (props.mode === "set-and-lock" ? "保存并锁定" : "保存"));
const explanation = computed(() =>
  isChange.value
    ? "仅保存 PBKDF2-SHA-256 校验值到服务器并跨浏览器同步，不会保存明文密码。"
    : "此密码将以 PBKDF2-SHA-256 校验值形式加密保存到服务器。刷新当前标签页保持锁定状态，重新登录后仍可直接锁屏。",
);

const localError = computed(() => {
  if (isChange.value && !currentPassword.value && (password.value || confirmation.value)) {
    return "请输入当前锁屏密码。";
  }
  if (!password.value && !confirmation.value) return "";
  if (password.value.length < 6) return "密码至少需要 6 个字符。";
  if (password.value.length > 64) return "密码不能超过 64 个字符。";
  if (password.value !== confirmation.value) return "两次输入的密码不一致。";
  return "";
});

const valid = computed(
  () =>
    (!isChange.value || currentPassword.value.length > 0) &&
    password.value.length >= 6 &&
    password.value.length <= 64 &&
    !localError.value,
);

function reset() {
  currentPassword.value = "";
  password.value = "";
  confirmation.value = "";
}

function save() {
  if (!valid.value) return;
  emit("save", password.value, isChange.value ? currentPassword.value : undefined);
}

watch(
  () => props.open,
  (open) => {
    if (open) reset();
  },
);
</script>

<template>
  <FormModal
    :open="open"
    :title="title"
    :busy="busy"
    :maximizable="false"
    :confirm-text="confirmText"
    :confirm-disabled="!valid"
    @cancel="emit('close')"
    @confirm="save"
    @reset="reset"
  >
    <p class="lock-explanation">{{ explanation }}</p>
    <label v-if="isChange" class="lock-field">
      <span>当前锁屏密码</span>
      <input
        v-model="currentPassword"
        type="password"
        maxlength="64"
        autocomplete="current-password"
        autofocus
      />
    </label>
    <label class="lock-field">
      <span>{{ isChange ? "新锁屏密码" : "锁屏密码" }}</span>
      <input
        v-model="password"
        type="password"
        minlength="6"
        maxlength="64"
        autocomplete="new-password"
        :autofocus="!isChange"
      />
    </label>
    <label class="lock-field">
      <span>确认密码</span>
      <input
        v-model="confirmation"
        type="password"
        minlength="6"
        maxlength="64"
        autocomplete="new-password"
      />
    </label>
    <p v-if="localError || error" class="lock-error" role="alert">{{ localError || error }}</p>
  </FormModal>
</template>

<style scoped>
.lock-explanation {
  margin: 0 0 18px;
  color: var(--text-muted);
  font-size: 13px;
  line-height: 1.65;
}
.lock-field {
  display: grid;
  gap: 7px;
  margin-bottom: 14px;
  color: var(--text);
  font-size: 13px;
  font-weight: 600;
}
.lock-field input {
  height: 36px;
  padding: 0 11px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  outline: none;
}
.lock-field input:focus {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.lock-error {
  margin: 4px 0 0;
  color: var(--danger);
  font-size: 13px;
}
</style>
