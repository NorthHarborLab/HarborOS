<script setup lang="ts">
import type { DesktopMfaEnrollment } from "@desktop/contracts";
import FormModal from "@desktop/ui/FormModal.vue";
import QRCode from "qrcode";
import { computed, onBeforeUnmount, reactive, ref, watch } from "vue";
import type { SupportedLocale } from "../settings/types";

type Action = "disable" | "enable" | "replace";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  enabled: boolean;
  required: boolean;
  enrollment?: DesktopMfaEnrollment;
  locale: SupportedLocale;
  error?: string;
}>();

const emit = defineEmits<{
  cancel: [];
  begin: [password: string, code: string | undefined, purpose: "enable" | "replace"];
  confirm: [code: string];
  disable: [password: string, code: string];
}>();

const en = computed(() => props.locale === "en-US");
const draft = reactive({ password: "", code: "", confirmCode: "" });
const localError = ref("");
const action = ref<Action>("enable");
const qr = ref("");

const defaultAction = computed<Action>(() => (props.enabled ? "replace" : "enable"));

watch(
  () => props.open,
  (open) => {
    if (open) {
      action.value = defaultAction.value;
      reset();
    } else {
      clear();
    }
  },
);

watch(
  () => props.enrollment?.otpAuthUri,
  async (uri) => {
    qr.value = uri ? await QRCode.toDataURL(uri, { margin: 1, width: 192 }) : "";
  },
);

function reset() {
  if (props.busy) return;
  Object.assign(draft, { password: "", code: "", confirmCode: "" });
  localError.value = "";
}

function clear() {
  reset();
  qr.value = "";
}

onBeforeUnmount(clear);

function submit() {
  localError.value = "";
  if (props.enrollment) {
    if (!/^\d{6}$/.test(draft.confirmCode.trim())) {
      localError.value = en.value ? "Enter the 6-digit code." : "请输入 6 位动态验证码";
      return;
    }
    emit("confirm", draft.confirmCode.trim());
    return;
  }
  if (!draft.password) {
    localError.value = en.value ? "Enter your current password." : "请输入当前密码";
    return;
  }
  if (action.value === "disable") {
    emit("disable", draft.password, draft.code.trim());
    return;
  }
  emit("begin", draft.password, draft.code.trim() || undefined, action.value);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="en ? 'Manage Multi-Factor Authentication' : '管理多因素认证'"
    :maximizable="false"
    :busy="busy"
    :confirm-text="
      enrollment ? (en ? 'Confirm & Bind' : '确认绑定') : en ? 'Continue' : '继续'
    "
    :draft-error="localError || error || ''"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <template v-if="enrollment">
      <img
        v-if="qr"
        class="mfa-qr"
        :src="qr"
        :alt="en ? 'Authenticator QR code' : '身份验证器绑定二维码'"
      />
      <p class="mfa-secret" :aria-label="en ? 'Authenticator secret' : '身份验证器密钥'">
        {{ enrollment.secret }}
      </p>
      <label class="form-field">
        <span>{{ en ? "6-digit Authenticator Code" : "新身份验证器动态码" }}</span>
        <input
          v-model="draft.confirmCode"
          inputmode="numeric"
          maxlength="6"
          autocomplete="one-time-code"
          placeholder="000000"
          :disabled="busy"
        />
      </label>
    </template>
    <template v-else>
      <div class="action-switch">
        <button
          v-if="!enabled"
          type="button"
          :class="{ active: action === 'enable' }"
          @click="action = 'enable'"
        >
          {{ en ? "Enable" : "启用" }}
        </button>
        <button
          v-if="enabled"
          type="button"
          :class="{ active: action === 'replace' }"
          @click="action = 'replace'"
        >
          {{ en ? "Replace" : "更换" }}
        </button>
        <button
          v-if="enabled && !required"
          type="button"
          :class="{ active: action === 'disable' }"
          @click="action = 'disable'"
        >
          {{ en ? "Disable" : "关闭" }}
        </button>
      </div>
      <p v-if="action === 'replace'" class="mfa-hint">
        {{
          en
            ? "Replacing will unbind the current authenticator and immediately issue a new QR code."
            : "更换会先解除当前动态口令，并立即生成新的绑定二维码。"
        }}
      </p>
      <label class="form-field">
        <span>{{ en ? "Current Password" : "当前密码" }}</span>
        <input
          v-model="draft.password"
          type="password"
          autocomplete="current-password"
          :disabled="busy"
        />
      </label>
    </template>
  </FormModal>
</template>

<style scoped>
.mfa-qr {
  display: block;
  width: 192px;
  height: 192px;
  margin: 0 auto 12px;
  border-radius: 6px;
  border: 1px solid var(--border);
}
.mfa-secret {
  font-family: var(--font-mono);
  overflow-wrap: anywhere;
  padding: 10px;
  margin: 0 0 12px;
  color: var(--text-strong);
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 4px;
  font-size: 13px;
  user-select: all;
}
.mfa-hint {
  margin: 0 0 12px;
  font-size: 12px;
  line-height: 18px;
  color: var(--text-muted);
}
.action-switch {
  display: flex;
  gap: 6px;
  margin-bottom: 14px;
}
.action-switch button {
  min-height: 30px;
  padding: 0 12px;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  background: var(--control);
  color: var(--text);
  font-size: 13px;
  cursor: pointer;
}
.action-switch button.active {
  background: var(--accent-soft);
  color: var(--accent-text);
  border-color: var(--accent-border);
  font-weight: 600;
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
