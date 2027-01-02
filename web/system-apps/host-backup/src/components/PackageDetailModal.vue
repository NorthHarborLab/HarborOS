<script setup lang="ts">
import type { DesktopHostBackupItem } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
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
    title="备份包详情"
    confirm-text="关闭"
    :maximizable="false"
    :show-reset="false"
    @cancel="emit('cancel')"
    @confirm="emit('cancel')"
  >
    <dl v-if="item" class="detail-dl">
      <div>
        <dt>备份包标识</dt>
        <dd class="mono">{{ item.id }}</dd>
      </div>
      <div>
        <dt>文件名</dt>
        <dd class="mono">{{ item.fileName }}</dd>
      </div>
      <div>
        <dt>外层大小 / 内部归档</dt>
        <dd>
          {{ formatBytes(item.sizeBytes) }}
          <template v-if="item.innerArchiveBytes">
            / {{ formatBytes(item.innerArchiveBytes) }}</template
          >
        </dd>
      </div>
      <div>
        <dt>目标介质</dt>
        <dd>{{ destinationLabel(item.destinationKind) }}</dd>
      </div>
      <div class="span-2">
        <dt>目标位置</dt>
        <dd class="mono">{{ item.destinationTarget || "—" }}</dd>
      </div>
      <div>
        <dt>加密方式</dt>
        <dd>{{ encryptionLabel(item.encryptionMode) }}</dd>
      </div>
      <div>
        <dt>触发来源 / 方案 ID</dt>
        <dd>
          {{ triggerLabel(item.triggerKind)
          }}<template v-if="item.planId"> · {{ item.planId }}</template>
        </dd>
      </div>
      <div class="span-2">
        <dt>SHA-256 摘要</dt>
        <dd class="mono">{{ item.sha256 }}</dd>
      </div>
      <div>
        <dt>操作人</dt>
        <dd>{{ item.createdBy }}</dd>
      </div>
      <div>
        <dt>创建时间</dt>
        <dd>{{ formatBackupDateTime(item.createdAt) }}</dd>
      </div>
      <div class="span-2">
        <dt>包含数据库 ({{ item.includedDatabases.length }})</dt>
        <dd class="mono">{{ item.includedDatabases.join("\n") || "—" }}</dd>
      </div>
      <div class="span-2">
        <dt>自定义源路径 ({{ item.includedPaths.length }})</dt>
        <dd class="mono">{{ item.includedPaths.join("\n") || "—" }}</dd>
      </div>
      <div class="span-2">
        <dt>排除规则 ({{ item.excludePatterns?.length ?? 0 }})</dt>
        <dd class="mono">{{ item.excludePatterns?.join("\n") || "—" }}</dd>
      </div>
    </dl>
  </FormModal>
</template>
