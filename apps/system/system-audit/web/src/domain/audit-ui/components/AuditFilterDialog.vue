<script setup lang="ts">
import { DateRangePicker, FormModal, type DesktopAuditFieldName } from "@mistyberry/desktop-sdk";
import { ref, watch } from "vue";
import { auditFieldLabels, categoryLabels, outcomeLabels } from "../definitions/constants";
import { cloneAuditFilters } from "../definitions/filters";
import type { AuditFilterDraft } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  open: boolean;
  value: AuditFilterDraft;
  readableFields?: DesktopAuditFieldName[];
}>();
const emit = defineEmits<{ apply: [value: AuditFilterDraft]; cancel: [] }>();
const draft = ref<AuditFilterDraft>(cloneAuditFilters(props.value));
const initial = ref<AuditFilterDraft>(cloneAuditFilters(props.value));

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    initial.value = cloneAuditFilters(props.value);
    draft.value = cloneAuditFilters(props.value);
  },
);

function readable(field: DesktopAuditFieldName) {
  return !props.readableFields || props.readableFields.includes(field);
}

function reset(): void {
  draft.value = cloneAuditFilters(initial.value);
}
</script>

<template>
  <FormModal
    :open="open"
    :maximizable="false"
    class="audit-filter-dialog"
    :title="t('filter.title')"
    :confirm-text="t('common.query')"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="emit('apply', cloneAuditFilters(draft))"
  >
    <div class="audit-form-grid desktop-form-grid">
      <div v-if="readable('occurredAtUtc')" class="field span-two desktop-form-field-full">
        <span>{{ t("filter.timeRange") }}</span>
        <DateRangePicker
          v-model:start="draft.from"
          v-model:end="draft.to"
          mode="datetime"
          :aria-label="t('filter.timeRange')"
          :placeholder-start="t('filter.startTime')"
          :placeholder-end="t('filter.endTime')"
        />
      </div>
      <label v-if="readable('category')" class="field">
        <span>{{ auditFieldLabels.category }}</span>
        <select v-model="draft.category" :aria-label="auditFieldLabels.category">
          <option value="">{{ t("filter.allCategories") }}</option>
          <option v-for="(label, key) in categoryLabels" :key="key" :value="key">
            {{ label }}
          </option>
        </select>
      </label>
      <label v-if="readable('outcome')" class="field">
        <span>{{ auditFieldLabels.outcome }}</span>
        <select v-model="draft.outcome" :aria-label="auditFieldLabels.outcome">
          <option value="">{{ t("filter.allOutcomes") }}</option>
          <option v-for="(label, key) in outcomeLabels" :key="key" :value="key">
            {{ label }}
          </option>
        </select>
      </label>
      <label v-if="readable('sourceService')" class="field">
        <span>{{ auditFieldLabels.sourceService }}</span>
        <input
          v-model="draft.sourceService"
          :aria-label="auditFieldLabels.sourceService"
          autocomplete="off"
        />
      </label>
      <label v-if="readable('operation')" class="field">
        <span>{{ auditFieldLabels.operation }}</span>
        <input
          v-model="draft.operation"
          :aria-label="auditFieldLabels.operation"
          autocomplete="off"
        />
      </label>
      <label v-if="readable('actorId')" class="field">
        <span>{{ auditFieldLabels.actorId }}</span>
        <input v-model="draft.actorId" :aria-label="auditFieldLabels.actorId" autocomplete="off" />
      </label>
      <label v-if="readable('targetResource')" class="field">
        <span>{{ auditFieldLabels.targetResource }}</span>
        <input
          v-model="draft.targetResource"
          :aria-label="auditFieldLabels.targetResource"
          autocomplete="off"
        />
      </label>
      <label v-if="readable('targetId')" class="field span-two desktop-form-field-full">
        <span>{{ auditFieldLabels.targetId }}</span>
        <input
          v-model="draft.targetId"
          :aria-label="auditFieldLabels.targetId"
          autocomplete="off"
        />
      </label>
    </div>
  </FormModal>
</template>
