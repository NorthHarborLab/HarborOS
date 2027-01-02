<script setup lang="ts">
import type { DesktopAuditRecord } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed } from "vue";
import { auditDetailEntries } from "../definitions/presentation";

const props = defineProps<{ loading: boolean; open: boolean; row?: DesktopAuditRecord }>();
const emit = defineEmits<{ close: [] }>();
const entries = computed(() => auditDetailEntries(props.row));
</script>

<template>
  <FormModal
    :open="open"
    class="audit-detail-modal"
    title="审计详情"
    confirm-text="关闭"
    :show-reset="false"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div v-if="loading" class="detail-loading" role="status">正在读取事件详情…</div>
    <dl v-else class="detail-list">
      <template v-for="entry in entries" :key="entry.key">
        <dt>{{ entry.label }}</dt>
        <dd>
          <pre v-if="entry.value.includes('\n')">{{ entry.value }}</pre>
          <span v-else>{{ entry.value }}</span>
        </dd>
      </template>
    </dl>
  </FormModal>
</template>
