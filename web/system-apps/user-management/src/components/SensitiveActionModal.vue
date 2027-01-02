<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, watch } from "vue";
import type { SensitivePersonAction, SensitivePersonInput } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  action: SensitivePersonAction;
  targetName: string;
  error?: string;
}>();
const emit = defineEmits<{ cancel: []; confirm: [value: SensitivePersonInput] }>();
const values = reactive<SensitivePersonInput>({ reason: "", verificationNote: "" });
const labels: Record<SensitivePersonAction, string> = {
  archive: "归档用户",
  "reset-password": "重置密码",
  "reset-mfa": "重置 MFA",
  unlock: "解锁用户",
};
const title = computed(() => `${labels[props.action]} · ${props.targetName}`);
const invalid = computed(() => !values.reason.trim() || !values.verificationNote.trim());

watch(
  () => props.open,
  () => {
    values.reason = "";
    values.verificationNote = "";
  },
);
</script>

<template>
  <FormModal
    :open="open"
    :title="title"
    :busy="busy"
    :confirm-disabled="invalid"
    :confirm-text="labels[action]"
    @cancel="emit('cancel')"
    @reset="
      () => {
        values.reason = '';
        values.verificationNote = '';
      }
    "
    @confirm="
      emit('confirm', {
        reason: values.reason.trim(),
        verificationNote: values.verificationNote.trim(),
      })
    "
  >
    <div class="sensitive-form">
      <p v-if="action === 'reset-password'">
        重置密码将同步更新该账号在宿主机 Linux
        系统的真实登录密码，并使现有登录会话失效。该操作会写入安全审计，请记录真实原因和已经完成的身份核验。
      </p>
      <p v-else>该操作会写入安全审计，请记录真实原因和已经完成的身份核验。</p>
      <label class="field"
        ><span>操作原因</span><textarea v-model="values.reason" maxlength="1000" rows="3" />
      </label>
      <label class="field"
        ><span>核验说明</span
        ><textarea v-model="values.verificationNote" maxlength="1000" rows="3" />
      </label>
      <p v-if="error" class="form-error" role="alert">{{ error }}</p>
    </div>
  </FormModal>
</template>
