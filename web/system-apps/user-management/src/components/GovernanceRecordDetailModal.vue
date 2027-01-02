<script setup lang="ts">
import { computed } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { detailFields, type GovernanceRecord } from "../definitions/governance";
const props = defineProps<{ title: string; record: GovernanceRecord; fields: readonly string[] }>();
defineEmits<{ close: [] }>();
const details = computed(() => detailFields(props.record, props.fields));
</script>
<template>
  <FormModal
    open
    :title="title + '详情'"
    :show-reset="false"
    confirm-text="关闭"
    @cancel="$emit('close')"
    @confirm="$emit('close')"
  >
    <dl v-if="details.length">
      <div v-for="field in details" :key="field.key">
        <dt>{{ field.label }}</dt>
        <dd :class="{ identifier: field.key === 'id' || field.key === 'accountId' }">
          <EnumTag
            v-if="field.key === 'step'"
            dictionary="enum.identity-authentication-step"
            :value="record.step"
          />
          <template v-else>{{ field.value }}</template>
        </dd>
      </div>
    </dl>
    <p v-else>暂无可查看的字段</p>
  </FormModal>
</template>
<style scoped>
dl,
dd {
  margin: 0;
}
dl > div {
  display: grid;
  grid-template-columns: 100px minmax(0, 1fr);
  gap: 12px;
  min-height: 44px;
  padding: 10px 0;
  border-bottom: 1px solid var(--border);
}
dt {
  color: var(--text-muted);
}
dd {
  overflow-wrap: anywhere;
  font-variant-numeric: tabular-nums;
}
.identifier {
  font-family: var(--font-mono);
}
</style>
