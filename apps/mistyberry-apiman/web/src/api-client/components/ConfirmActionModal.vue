<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";

defineProps<{
  open: boolean;
  title: string;
  description: string;
  detailCode?: string | null;
  confirmText?: string;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();
</script>

<template>
  <FormModal
    class="ac-compact-modal"
    :open="open"
    :title="title"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="confirmText || t('确认删除')"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div class="ac-modal-stack">
      <p class="ac-modal-lead">{{ description }}</p>
      <div v-if="detailCode" class="ac-code-box ac-mono">{{ detailCode }}</div>
      <p class="ac-field-help">
        {{ t("此操作将立即提交至应用私有数据库并记录审计，执行后无法撤销。") }}
      </p>
    </div>
  </FormModal>
</template>
