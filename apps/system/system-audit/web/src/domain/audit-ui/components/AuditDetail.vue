<script setup lang="ts">
import { AppLoadingState, FormModal, type DesktopAuditRecord } from "@mistyberry/desktop-sdk";
import { computed } from "vue";
import { auditDetailEntries } from "../definitions/presentation";
import { t } from "../i18n";

const props = defineProps<{ loading: boolean; open: boolean; row?: DesktopAuditRecord }>();
const emit = defineEmits<{ close: [] }>();
const entries = computed(() => auditDetailEntries(props.row));
</script>

<template>
  <FormModal
    :open="open"
    class="audit-detail-modal"
    :title="t('detail.title')"
    :confirm-text="t('common.close')"
    :show-reset="false"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <AppLoadingState v-if="loading" :text="t('detail.loading')" :min-height="200" />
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
