<script setup lang="ts">
import { t } from "../i18n";
import type {
  DesktopHostDockerContainerAction,
  DesktopHostDockerContainerActionInput,
  DesktopHostDockerContainerItem,
} from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { getContainerActionMeta, isContainerRunning } from "../helpers";

const props = defineProps<{
  open: boolean;
  container?: DesktopHostDockerContainerItem;
  action?: DesktopHostDockerContainerAction;
  busy?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [input: DesktopHostDockerContainerActionInput];
}>();

const forceRemove = ref(false);
const removeVolumes = ref(false);

watch(
  () => [props.open, props.container, props.action] as const,
  ([open, container, action]) => {
    if (!open) return;
    forceRemove.value = Boolean(action === "remove" && container && isContainerRunning(container));
    removeVolumes.value = false;
  },
  { immediate: true },
);

const meta = computed(() => (props.action ? getContainerActionMeta(props.action) : undefined));

const modalTitle = computed(() => {
  if (!meta.value || !props.container) return t("确认容器操作");
  return t("确认{0}容器", meta.value.label);
});

function handleConfirm(): void {
  if (!props.action) return;
  const payload: DesktopHostDockerContainerActionInput = { action: props.action };
  if (props.action === "remove") {
    payload.force = forceRemove.value;
    payload.removeVolumes = removeVolumes.value;
  }
  emit("confirm", payload);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="modalTitle"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="meta ? t('确认{0}', meta.label) : t('确认')"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="handleConfirm"
  >
    <div v-if="container && meta" class="hd-form-stack">
      <p style="margin: 0; font-size: 14px; line-height: 20px; color: var(--text-strong)">
        {{ t("即将对容器") }}
        <code class="hd-inline-code">{{ container.name }}</code>
        <span class="hd-muted hd-mono">({{ container.shortId }})</span>
        {{ t("执行") }}<strong>{{ meta.label }}</strong
        >{{ t("操作。") }}
      </p>

      <div v-if="container.protected" class="hd-alert danger" role="alert">
        <AlertTriangle :size="16" />
        <span>
          {{ t("检测到受保护的平台关联容器（") }}{{ container.name
          }}{{ t("）。停止或删除该容器可能导致当前工作台网关、认证或边车服务中断！") }}
        </span>
      </div>
      <div v-else-if="meta.danger" class="hd-alert warning">
        <AlertTriangle :size="16" />
        <span>
          {{
            meta.action === "remove"
              ? t("删除容器后其内部未挂载至宿主机或数据卷的可写层数据将永久丢失。")
              : t("停止容器将立即中断该容器对外提供的网络与进程服务。")
          }}
        </span>
      </div>

      <template v-if="meta.action === 'remove'">
        <label class="square-switch-row">
          <input v-model="forceRemove" type="checkbox" class="square-switch-input" />
          <strong>{{ t("强制移除运行中容器 (force / SIGKILL)") }}</strong>
        </label>
        <label class="square-switch-row">
          <input v-model="removeVolumes" type="checkbox" class="square-switch-input" />
          <strong>{{ t("同步清理关联匿名数据卷 (removeVolumes)") }}</strong>
        </label>
      </template>
    </div>
  </FormModal>
</template>
