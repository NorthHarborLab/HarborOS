<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { governance, type GovernanceKind } from "../definitions/governance";
import { t } from "../i18n";

defineProps<{ kind: GovernanceKind; userName: string; busy: boolean }>();
defineEmits<{ cancel: []; confirm: [] }>();
</script>
<template>
  <FormModal
    open
    :title="t('revokeModalTitle', { title: governance[kind].title })"
    :show-reset="false"
    :maximizable="false"
    :busy="busy"
    initial-focus="cancel"
    :confirm-text="t('confirmRevokeBtn')"
    @cancel="$emit('cancel')"
    @confirm="$emit('confirm')"
  >
    <p>{{ t("confirmRevokePrompt", { user: userName, noun: governance[kind].noun }) }}</p>
    <p>
      {{ kind === "sessions" ? t("revokeSessionHint") : t("revokeDeviceHint") }}
    </p>
  </FormModal>
</template>
