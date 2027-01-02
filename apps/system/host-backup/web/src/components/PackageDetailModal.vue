<script setup lang="ts">
import { FormModal, type DesktopHostBackupItem } from "@mistyberry/desktop-sdk";
import { t } from "../backupMessages";
import {
  destinationLabel,
  encryptionLabel,
  formatBackupDateTime,
  formatBytes,
  triggerLabel,
} from "../definitions/columns";

defineProps<{
  open: boolean;
  item?: DesktopHostBackupItem;
}>();
const emit = defineEmits<{
  cancel: [];
}>();
</script>

<template>
  <FormModal
    :open="open"
    :title="t('detailModalTitle')"
    :confirm-text="t('closeAction')"
    :maximizable="false"
    :show-reset="false"
    @cancel="emit('cancel')"
    @confirm="emit('cancel')"
  >
    <dl v-if="item" class="detail-dl">
      <div>
        <dt>{{ t("detailId") }}</dt>
        <dd class="mono">{{ item.id }}</dd>
      </div>
      <div>
        <dt>{{ t("detailFileName") }}</dt>
        <dd class="mono">{{ item.fileName }}</dd>
      </div>
      <div>
        <dt>{{ t("detailSize") }}</dt>
        <dd>
          {{ formatBytes(item.sizeBytes) }}
          <template v-if="item.innerArchiveBytes">
            / {{ formatBytes(item.innerArchiveBytes) }}</template
          >
        </dd>
      </div>
      <div>
        <dt>{{ t("detailDestinationKind") }}</dt>
        <dd>{{ destinationLabel(item.destinationKind) }}</dd>
      </div>
      <div class="span-2">
        <dt>{{ t("detailDestinationTarget") }}</dt>
        <dd class="mono">{{ item.destinationTarget || "—" }}</dd>
      </div>
      <div>
        <dt>{{ t("detailEncryption") }}</dt>
        <dd>{{ encryptionLabel(item.encryptionMode) }}</dd>
      </div>
      <div>
        <dt>{{ t("detailTriggerPlan") }}</dt>
        <dd>
          {{ triggerLabel(item.triggerKind)
          }}<template v-if="item.planId"> · {{ item.planId }}</template>
        </dd>
      </div>
      <div class="span-2">
        <dt>{{ t("detailSha256") }}</dt>
        <dd class="mono">{{ item.sha256 }}</dd>
      </div>
      <div>
        <dt>{{ t("detailCreatedBy") }}</dt>
        <dd>{{ item.createdBy }}</dd>
      </div>
      <div>
        <dt>{{ t("detailCreatedAt") }}</dt>
        <dd>{{ formatBackupDateTime(item.createdAt) }}</dd>
      </div>
      <div class="span-2">
        <dt>{{ t("detailDatabases", { count: item.includedDatabases.length }) }}</dt>
        <dd class="mono">{{ item.includedDatabases.join("\n") || "—" }}</dd>
      </div>
      <div class="span-2">
        <dt>{{ t("detailPaths", { count: item.includedPaths.length }) }}</dt>
        <dd class="mono">{{ item.includedPaths.join("\n") || "—" }}</dd>
      </div>
      <div class="span-2">
        <dt>{{ t("detailExcludes", { count: item.excludePatterns?.length ?? 0 }) }}</dt>
        <dd class="mono">{{ item.excludePatterns?.join("\n") || "—" }}</dd>
      </div>
    </dl>
  </FormModal>
</template>
