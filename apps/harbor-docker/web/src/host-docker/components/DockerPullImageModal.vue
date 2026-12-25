<script setup lang="ts">
import { t } from "../i18n";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle } from "lucide-vue-next";
import { ref, watch } from "vue";
import { validateImageReferenceInput } from "../helpers";

const props = defineProps<{
  open: boolean;
  busy?: boolean;
  initialReference: string;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [reference: string];
}>();

const PRESET_IMAGES = [
  "nginx:stable-alpine",
  "redis:7-alpine",
  "postgres:17-alpine",
  "alpine:3.20",
] as const;

const reference = ref("");
const errorText = ref<string | null>(null);

watch(
  () => props.open,
  (open) => {
    if (open) {
      reference.value = props.initialReference;
      errorText.value = null;
    }
  },
);

function handleReset(): void {
  reference.value = props.initialReference;
  errorText.value = null;
}

function selectPreset(preset: string): void {
  reference.value = preset;
  errorText.value = null;
}

function handleSubmit(): void {
  const err = validateImageReferenceInput(reference.value);
  if (err) {
    errorText.value = err;
    return;
  }
  errorText.value = null;
  emit("confirm", reference.value.trim());
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('拉取镜像')"
    :busy="busy"
    :maximizable="false"
    :show-reset="true"
    :confirm-text="t('开始拉取')"
    :busy-text="t('正在启动拉取…')"
    @cancel="emit('cancel')"
    @reset="handleReset"
    @confirm="handleSubmit"
  >
    <div class="hd-form-stack">
      <div v-if="errorText" class="hd-alert danger" role="alert">
        <AlertTriangle :size="16" />
        <span>{{ errorText }}</span>
      </div>

      <div class="field">
        <label for="hd-pull-image-ref">{{ t("镜像地址（含标签或摘要）") }}</label>
        <input
          id="hd-pull-image-ref"
          v-model="reference"
          type="text"
          name="reference"
          maxlength="256"
          class="hd-mono"
          :placeholder="t('例如: nginx:stable-alpine 或 ghcr.io/org/app:1.2.0')"
          autocomplete="off"
        />
        <span class="hd-field-hint">
          {{ t("未指定标签或摘要时默认拉取") }}
          <code class="hd-inline-code">:latest</code>{{ t("。可在右侧查看下载和解压进度。") }}
        </span>
      </div>

      <div class="field">
        <span class="hd-field-label">{{ t("常用基础镜像快捷填入") }}</span>
        <div class="hd-preset-chips">
          <button
            v-for="preset in PRESET_IMAGES"
            :key="preset"
            type="button"
            class="hd-preset-chip"
            @click="selectPreset(preset)"
          >
            {{ preset }}
          </button>
        </div>
      </div>
    </div>
  </FormModal>
</template>
