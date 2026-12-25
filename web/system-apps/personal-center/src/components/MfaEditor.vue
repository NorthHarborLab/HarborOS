<script setup lang="ts">
import type { DesktopMfaEnrollment } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import QRCode from "qrcode";
import { computed, onBeforeUnmount, reactive, ref, watch } from "vue";
type Action = "disable" | "enable" | "replace" | "restore";
const props = defineProps<{
  open: boolean;
  busy: boolean;
  enabled: boolean;
  required: boolean;
  emergencyDisabled: boolean;
  enrollment?: DesktopMfaEnrollment;
}>();
const emit = defineEmits<{
  cancel: [];
  begin: [password: string, code: string | undefined, purpose: "enable" | "replace"];
  confirm: [code: string];
  disable: [password: string, code: string];
  restore: [password: string, code: string];
}>();
const draft = reactive({ password: "", code: "", confirmCode: "" });
const action = ref<Action>("enable");
const qr = ref("");
const defaultAction = computed<Action>(() =>
  props.emergencyDisabled ? "restore" : props.enabled ? "replace" : "enable",
);
watch(
  () => props.open,
  (open) => {
    if (open) {
      action.value = defaultAction.value;
      reset();
    } else clear();
  },
);
watch(
  () => props.enrollment?.otpAuthUri,
  async (uri) => {
    qr.value = uri ? await QRCode.toDataURL(uri, { margin: 1, width: 192 }) : "";
  },
);
function reset() {
  if (!props.busy) Object.assign(draft, { password: "", code: "", confirmCode: "" });
}
function clear() {
  reset();
  qr.value = "";
}
onBeforeUnmount(clear);
function submit() {
  if (props.enrollment) {
    if (/^\d{6}$/.test(draft.confirmCode)) emit("confirm", draft.confirmCode);
    return;
  }
  if (!draft.password) return;
  if ((props.enabled || props.emergencyDisabled) && !/^\d{6}$/.test(draft.code)) return;
  if (action.value === "disable") emit("disable", draft.password, draft.code);
  else if (action.value === "restore") emit("restore", draft.password, draft.code);
  else emit("begin", draft.password, draft.code || undefined, action.value);
}
</script>
<template>
  <FormModal
    :open="open"
    title="管理多因素认证"
    :busy="busy"
    :confirm-text="enrollment ? '确认绑定并退出' : '继续'"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <template v-if="enrollment"
      ><img v-if="qr" class="mfa-qr" :src="qr" alt="身份验证器绑定二维码" />
      <p class="secret" aria-label="身份验证器密钥">{{ enrollment.secret }}</p>
      <label class="form-field"
        >新身份验证器动态码<input
          v-model="draft.confirmCode"
          inputmode="numeric"
          maxlength="6"
          autocomplete="one-time-code" /></label
    ></template>
    <template v-else
      ><div class="action-switch">
        <button
          v-if="!enabled"
          type="button"
          :class="{ active: action === 'enable' }"
          @click="action = 'enable'"
        >
          启用</button
        ><button
          v-if="enabled"
          type="button"
          :class="{ active: action === 'replace' }"
          @click="action = 'replace'"
        >
          更换</button
        ><button
          v-if="enabled && !required && !emergencyDisabled"
          type="button"
          :class="{ active: action === 'disable' }"
          @click="action = 'disable'"
        >
          关闭</button
        ><button
          v-if="emergencyDisabled"
          type="button"
          :class="{ active: action === 'restore' }"
          @click="action = 'restore'"
        >
          恢复
        </button>
      </div>
      <label class="form-field"
        >当前密码<input
          v-model="draft.password"
          type="password"
          autocomplete="current-password" /></label
      ><label v-if="enabled || emergencyDisabled" class="form-field"
        >当前六位动态码<input
          v-model="draft.code"
          inputmode="numeric"
          maxlength="6"
          autocomplete="one-time-code" /></label
    ></template>
  </FormModal>
</template>
