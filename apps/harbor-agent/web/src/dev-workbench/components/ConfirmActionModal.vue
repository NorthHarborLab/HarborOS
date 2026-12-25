<script setup lang="ts">
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle } from "lucide-vue-next";

defineProps<{
  open: boolean;
  title: string;
  description: string;
  confirmText: string;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();
</script>

<template>
  <FormModal
    class="dw-compact-modal"
    :open="open"
    :title="title"
    :busy="busy"
    :show-reset="false"
    :maximizable="false"
    :confirm-text="confirmText"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div class="dw-confirm-body">
      <div class="dw-alert-box danger">
        <AlertTriangle :size="16" />
        <p>{{ description }}</p>
      </div>
    </div>
  </FormModal>
</template>
