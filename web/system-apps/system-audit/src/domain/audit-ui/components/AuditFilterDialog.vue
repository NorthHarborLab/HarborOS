<script setup lang="ts">
import DateRangePicker from "@mistyberry/desktop-sdk/ui/DateRangePicker.vue";
import type { DesktopAuditFieldName } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ref, watch } from "vue";
import { categoryLabels, outcomeLabels } from "../definitions/constants";
import { cloneAuditFilters } from "../definitions/filters";
import type { AuditFilterDraft } from "../definitions/types";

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
    class="audit-filter-dialog"
    title="筛选审计记录"
    confirm-text="查询"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="emit('apply', cloneAuditFilters(draft))"
  >
    <div class="audit-form-grid desktop-form-grid">
      <div v-if="readable('occurredAtUtc')" class="field span-two desktop-form-field-full">
        <span>时间范围（北京时间）</span>
        <DateRangePicker
          v-model:start="draft.from"
          v-model:end="draft.to"
          mode="datetime"
          aria-label="时间范围（北京时间）"
          placeholder-start="开始时间"
          placeholder-end="结束时间"
        />
      </div>
      <label v-if="readable('category')" class="field">
        <span>类别</span>
        <select v-model="draft.category" aria-label="类别">
          <option value="">全部类别</option>
          <option v-for="(label, value) in categoryLabels" :key="value" :value="value">
            {{ label }}
          </option>
        </select>
      </label>
      <label v-if="readable('outcome')" class="field">
        <span>结果</span>
        <select v-model="draft.outcome" aria-label="结果">
          <option value="">全部结果</option>
          <option v-for="(label, value) in outcomeLabels" :key="value" :value="value">
            {{ label }}
          </option>
        </select>
      </label>
      <label v-if="readable('sourceService')" class="field">
        <span>来源服务</span>
        <input v-model="draft.sourceService" aria-label="来源服务" autocomplete="off" />
      </label>
      <label v-if="readable('operation')" class="field">
        <span>操作</span>
        <input v-model="draft.operation" aria-label="操作" autocomplete="off" />
      </label>
      <label v-if="readable('actorId')" class="field">
        <span>操作人 ID</span>
        <input v-model="draft.actorId" aria-label="操作人 ID" autocomplete="off" />
      </label>
      <label v-if="readable('targetResource')" class="field">
        <span>目标资源</span>
        <input v-model="draft.targetResource" aria-label="目标资源" autocomplete="off" />
      </label>
      <label v-if="readable('targetId')" class="field span-two desktop-form-field-full">
        <span>目标 ID</span>
        <input v-model="draft.targetId" aria-label="目标 ID" autocomplete="off" />
      </label>
    </div>
  </FormModal>
</template>
