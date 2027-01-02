<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { HostProcessItem } from "../definitions/types";
import { processDisplayName } from "../helpers";
import { t } from "../i18n";

defineProps<{
  open: boolean;
  process?: HostProcessItem;
  force: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();
</script>

<template>
  <FormModal
    :open="open"
    :title="force ? t('confirmForceKillTitle') : t('confirmTerminateTitle')"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="force ? t('confirmForceKillBtn') : t('confirmTerminateBtn')"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div v-if="process" class="hm-modal-stack">
      <p class="hm-modal-lead">
        {{ t("terminateLeadPrefix") }}
        <code class="hm-inline-code">{{ processDisplayName(process) }}</code>
        (PID <strong class="hm-mono hm-num">{{ process.pid }}</strong> ·
        {{ t("terminateOwnerLabel") }} <code class="hm-inline-code">{{ process.username }}</code
        >) {{ t("terminateSignalVerb") }}
        <strong>{{ force ? "SIGKILL (9)" : "SIGTERM (15)" }}</strong>
        {{ t("terminateSignalSuffix") }}
      </p>

      <div v-if="process.commandLine" class="hm-cmd-preview hm-mono">
        {{ process.commandLine }}
      </div>

      <p class="hm-modal-desc">
        {{ force ? t("terminateForceHint") : t("terminateGracefulHint") }}
      </p>
    </div>
  </FormModal>
</template>
