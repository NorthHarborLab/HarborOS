<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { WriteConfirmationRequest } from "../definitions/types";
import { t } from "../locale";

defineProps<{
  open: boolean;
  busy: boolean;
  request: WriteConfirmationRequest | null;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();
</script>

<template>
  <FormModal
    :open="open"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    initial-focus="cancel"
    :title="request?.title || t('高风险写入 / DDL 二次确认')"
    :confirm-text="t('确认执行写入')"
    :busy-text="t('执行写入中…')"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div v-if="request" class="db-compact-modal-stack" data-testid="write-confirm-modal">
      <div class="db-confirm-note">
        <p class="db-confirm-text">
          <strong>{{ request.serverMessage }}</strong>
        </p>
        <p class="db-confirm-subtext">
          {{ t("确认后，系统会记录本次写入授权，再执行以下操作。") }}
        </p>
      </div>

      <div class="db-confirm-meta-grid">
        <div class="db-confirm-meta-card">
          <span>{{ t("目标连接") }}</span>
          <strong>{{ request.targetLabel }}</strong>
        </div>
        <div class="db-confirm-meta-card">
          <span>{{ t("引擎与操作类别") }}</span>
          <strong>{{ request.engineLabel }} · {{ request.operationKindLabel }}</strong>
        </div>
      </div>

      <div class="db-field">
        <span>{{ t("即将执行的语句 / 变更内容预览") }}</span>
        <pre class="db-confirm-preview db-mono">{{ request.previewText }}</pre>
      </div>
    </div>
  </FormModal>
</template>
