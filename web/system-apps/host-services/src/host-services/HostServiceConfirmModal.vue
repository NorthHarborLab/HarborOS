<script setup lang="ts">
import type { DesktopHostServiceControlAction, DesktopHostServiceItem } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle } from "lucide-vue-next";
import { computed } from "vue";
import { getControlActionMeta, isCriticalSystemService } from "./helpers";

const props = defineProps<{
  open: boolean;
  service?: DesktopHostServiceItem;
  action?: DesktopHostServiceControlAction;
  busy?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();

const meta = computed(() => (props.action ? getControlActionMeta(props.action) : undefined));
const isCritical = computed(() =>
  props.service ? isCriticalSystemService(props.service.unitName) : false,
);
const modalTitle = computed(() => {
  if (!meta.value || !props.service) return "确认服务操作";
  return `确认${meta.value.label}服务`;
});
</script>

<template>
  <FormModal
    :open="open"
    :title="modalTitle"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="meta ? `确认${meta.label}` : '确认'"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  >
    <div v-if="service && meta" class="hs-confirm-stack">
      <p class="hs-confirm-lead">
        即将对宿主机 systemd 服务单元
        <code class="hs-inline-code">{{ service.unitName }}</code>
        执行<strong>{{ meta.label }}</strong
        >操作。
      </p>
      <p v-if="service.description" class="hs-confirm-desc">服务描述：{{ service.description }}</p>
      <div v-if="isCritical" class="hs-alert-banner danger" role="alert">
        <AlertTriangle :size="16" />
        <span>
          检测到关键系统或远程连接服务（{{
            service.unitName
          }}）。停止或禁用可能导致当前会话中断或宿主机服务不可达，请确认您具备备用控制台访问途径。
        </span>
      </div>
      <div
        v-else-if="meta.action === 'stop' || meta.action === 'disable'"
        class="hs-alert-banner warning"
      >
        <AlertTriangle :size="16" />
        <span>此操作会立即变更宿主机服务运行或开机自启状态，并将记录到审计日志。</span>
      </div>
    </div>
  </FormModal>
</template>
