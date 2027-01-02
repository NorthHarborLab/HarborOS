<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ENGINE_META } from "../definitions/constants";
import type { DesktopDbConnection } from "../definitions/types";

defineProps<{
  open: boolean;
  busy: boolean;
  target: DesktopDbConnection | null;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();
</script>

<template>
  <FormModal
    :open="open"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    initial-focus="cancel"
    :title="t('删除数据库连接档案')"
    :confirm-text="t('确认删除')"
    :busy-text="t('删除中…')"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div v-if="target" class="db-compact-modal-stack">
      <p class="db-confirm-text">
        {{ t("确定要永久删除连接档案") }} <strong>{{ target.name }}</strong
        >({{ ENGINE_META[target.engine].label
        }}{{ t(") 吗？这只会移除连接配置，数据库文件将保留。") }}
      </p>
    </div>
  </FormModal>
</template>
