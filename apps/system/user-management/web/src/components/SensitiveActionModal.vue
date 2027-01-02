<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, watch } from "vue";
import type { SensitivePersonAction, SensitivePersonInput } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  action: SensitivePersonAction;
  targetName: string;
}>();
const emit = defineEmits<{ cancel: []; confirm: [value: SensitivePersonInput] }>();
const values = reactive<SensitivePersonInput>({ reason: "", verificationNote: "" });
const actionLabel = computed(() => {
  switch (props.action) {
    case "archive":
      return t("sensitiveArchiveTitle");
    case "reset-password":
      return t("sensitiveResetPwdTitle");
    case "reset-mfa":
      return t("sensitiveResetMfaTitle");
    case "unlock":
    default:
      return t("sensitiveUnlockTitle");
  }
});
const title = computed(() => `${actionLabel.value} · ${props.targetName}`);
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
    :confirm-text="actionLabel"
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
        {{ t("sensitiveResetPwdDesc") }}
      </p>
      <p v-else>{{ t("sensitiveGenericDesc") }}</p>
      <label class="field"
        ><span>{{ t("operationReasonLabel") }}</span
        ><textarea v-model="values.reason" maxlength="1000" rows="3" />
      </label>
      <label class="field"
        ><span>{{ t("verificationNoteLabel") }}</span
        ><textarea v-model="values.verificationNote" maxlength="1000" rows="3" />
      </label>
    </div>
  </FormModal>
</template>
