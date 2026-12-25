<script setup lang="ts">
import { t } from "../i18n";
import type { DesktopHostDockerImageItem } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { formatBytes } from "../helpers";

const props = defineProps<{
  open: boolean;
  image?: DesktopHostDockerImageItem;
  busy?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [payload: { id: string; label: string; force: boolean }];
}>();

const forceRemove = ref(false);

watch(
  () => [props.open, props.image] as const,
  ([open, image]) => {
    if (!open) return;
    forceRemove.value = Boolean(image && image.containersCount > 0);
  },
  { immediate: true },
);

const displayLabel = computed(() => {
  const img = props.image;
  if (!img) return "";
  const firstTag = img.repoTags.find((tag) => tag && tag !== "<none>:<none>");
  return firstTag ?? img.shortId;
});

function handleConfirm(): void {
  if (!props.image) return;
  emit("confirm", {
    id: props.image.id,
    label: displayLabel.value,
    force: forceRemove.value,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('确认删除本地 Docker 镜像')"
    :busy="busy"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="t('确认删除')"
    :busy-text="t('正在删除…')"
    initial-focus="cancel"
    @cancel="emit('cancel')"
    @confirm="handleConfirm"
  >
    <div v-if="image" class="hd-form-stack">
      <p style="margin: 0; font-size: 14px; line-height: 20px; color: var(--text-strong)">
        {{ t("即将移除本地镜像") }}
        <code class="hd-inline-code">{{ displayLabel }}</code>
        <span class="hd-muted hd-num">（{{ formatBytes(image.sizeBytes) }}）</span>。
      </p>

      <div v-if="image.containersCount > 0" class="hd-alert warning" role="alert">
        <AlertTriangle :size="16" />
        <span class="hd-num">
          {{ t("当前仍有") }}
          <strong>{{ image.containersCount }}</strong>
          {{ t("个容器关联该镜像。若未勾选强制移除，Docker 守护进程可能会拒绝删除。") }}
        </span>
      </div>

      <label class="square-switch-row">
        <input v-model="forceRemove" type="checkbox" class="square-switch-input" />
        <strong>{{ t("强制移除镜像与多标签引用 (force)") }}</strong>
      </label>
    </div>
  </FormModal>
</template>
