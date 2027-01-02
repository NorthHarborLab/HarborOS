<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { governance, type GovernanceKind } from "../definitions/governance";
defineProps<{ kind: GovernanceKind; userName: string; busy: boolean; error: string }>();
defineEmits<{ cancel: []; confirm: [] }>();
</script>
<template>
  <FormModal
    open
    :title="'撤销' + governance[kind].title"
    :show-reset="false"
    :maximizable="false"
    :busy="busy"
    initial-focus="cancel"
    confirm-text="确认撤销"
    @cancel="$emit('cancel')"
    @confirm="$emit('confirm')"
  >
    <p>确认撤销 {{ userName }} 的这条{{ governance[kind].noun }}记录吗？</p>
    <p>
      {{
        kind === "sessions"
          ? "该会话将失效，用户需要重新登录。"
          : "下次登录时，该设备需要重新验证身份。"
      }}
    </p>
    <p v-if="error" class="form-error" role="alert">{{ error }}</p>
  </FormModal>
</template>
