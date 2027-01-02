<script setup lang="ts">
import { FormModal, type DesktopAuditFieldName } from "@mistyberry/desktop-sdk";
import { ref, watch } from "vue";
import { t } from "../i18n";

const props = defineProps<{
  busy: boolean;
  fields: { label: string; name: DesktopAuditFieldName }[];
  open: boolean;
  selected: DesktopAuditFieldName[];
}>();
const emit = defineEmits<{
  cancel: [];
  generate: [fields: DesktopAuditFieldName[]];
}>();
const draft = ref<DesktopAuditFieldName[]>([]);
const initial = ref<DesktopAuditFieldName[]>([]);

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    initial.value = [...props.selected];
    draft.value = [...props.selected];
  },
);
</script>

<template>
  <FormModal
    :open="open"
    :maximizable="false"
    class="audit-export-dialog"
    :title="t('exportDialog.title')"
    :confirm-text="t('exportDialog.confirm')"
    :busy="busy"
    :confirm-disabled="draft.length === 0"
    @cancel="emit('cancel')"
    @reset="draft = [...initial]"
    @confirm="emit('generate', [...draft])"
  >
    <p class="modal-note">{{ t("exportDialog.note") }}</p>
    <div class="export-fields" data-testid="audit-export-fields">
      <label v-for="field in fields" :key="field.name" class="export-field">
        <input v-model="draft" type="checkbox" :value="field.name" />
        <span>{{ field.label }}</span>
      </label>
    </div>
  </FormModal>
</template>
