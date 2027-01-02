<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { t } from "../../locale";
import type { LocalWritePromptState } from "./useSchemaWriteConfirm";

defineProps<{
  state: LocalWritePromptState;
  busy?: boolean;
}>();

const emit = defineEmits<{
  approve: [];
  cancel: [];
}>();
</script>

<template>
  <FormModal
    :open="state.open"
    :busy="Boolean(busy)"
    :maximizable="false"
    :show-reset="false"
    initial-focus="cancel"
    :title="state.title || t('高风险写入 / DDL 二次确认')"
    :confirm-text="t('确认执行写入')"
    :busy-text="t('执行写入中…')"
    @cancel="emit('cancel')"
    @confirm="emit('approve')"
  >
    <div class="db-compact-modal-stack">
      <div class="db-confirm-note">
        <p class="db-confirm-text">
          <strong>{{ state.serverMessage }}</strong>
        </p>
        <p class="db-confirm-subtext">
          {{ t("确认后，系统会记录本次写入授权，再执行以下操作。") }}
        </p>
      </div>

      <div class="db-confirm-meta-grid">
        <div class="db-confirm-meta-card">
          <span>{{ t("目标连接") }}</span>
          <strong>{{ state.targetLabel }}</strong>
        </div>
        <div class="db-confirm-meta-card">
          <span>{{ t("引擎与操作类别") }}</span>
          <strong>{{ state.engineLabel }} · {{ state.operationKindLabel }}</strong>
        </div>
      </div>

      <div class="db-field">
        <span>{{ t("即将执行的语句 / 变更内容预览") }}</span>
        <pre class="db-confirm-preview db-mono">{{ state.previewText }}</pre>
      </div>
    </div>
  </FormModal>
</template>
