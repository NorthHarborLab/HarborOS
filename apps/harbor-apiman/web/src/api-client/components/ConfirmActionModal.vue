<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle } from "lucide-vue-next";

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
      <div class="ac-alert-banner" data-tone="danger" role="alert">
        <AlertTriangle :size="16" />
        <span>{{ t("此操作将立即提交至应用私有数据库并记录审计，执行后无法撤销。") }}</span>
      </div>
    </div>
  </FormModal>
</template>
