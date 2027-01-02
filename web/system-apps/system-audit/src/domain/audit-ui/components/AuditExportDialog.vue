<script setup lang="ts">
import type { DesktopAuditFieldName } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ref, watch } from "vue";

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
    class="audit-export-dialog"
    title="选择导出字段"
    confirm-text="生成导出"
    :busy="busy"
    :confirm-disabled="draft.length === 0"
    @cancel="emit('cancel')"
    @reset="draft = [...initial]"
    @confirm="emit('generate', [...draft])"
  >
    <p class="modal-note">导出只包含当前授权范围。发布和下载时会再次核对权限。</p>
    <div class="export-fields" data-testid="audit-export-fields">
      <label v-for="field in fields" :key="field.name" class="export-field">
        <input v-model="draft" type="checkbox" :value="field.name" />
        <span>{{ field.label }}</span>
      </label>
    </div>
  </FormModal>
</template>
