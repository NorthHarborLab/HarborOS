<script setup lang="ts">
import {
  clipboardMessage,
  copyTextToClipboard,
  type DesktopHostGateway,
  type DesktopHostGatewayConfigPreview,
} from "@mistyberry/desktop-sdk";
import AppIcon from "@mistyberry/desktop-sdk/ui/AppIcon.vue";
import AppLoadingState from "@mistyberry/desktop-sdk/ui/AppLoadingState.vue";
import EmptyState from "@mistyberry/desktop-sdk/ui/EmptyState.vue";
import { computed, ref, watch } from "vue";
import { gatewayError } from "../api";
import { engineKeys, engineLabel } from "../definitions/constants";
import type { Engine, Overview } from "../definitions/types";
import { t } from "../i18n";

const props = defineProps<{
  api: DesktopHostGateway;
  engine: Engine;
  overview: Overview;
  siteId?: string;
  busy: boolean;
}>();
const emit = defineEmits<{
  select: [engine: Engine];
  copied: [message: string];
  error: [message: string];
}>();

const preview = ref<DesktopHostGatewayConfigPreview>();
const failure = ref("");
const site = computed(() => props.overview.sites.find((item) => item.id === props.siteId));
let loadVersion = 0;

async function loadPreview(targetEngine: Engine = props.engine) {
  const version = ++loadVersion;
  preview.value = undefined;
  failure.value = "";
  try {
    const result = await props.api.renderConfig(targetEngine);
    if (version === loadVersion) {
      preview.value = result;
    }
  } catch (cause) {
    if (version === loadVersion) {
      const text = gatewayError(cause);
      failure.value = text;
      emit("error", text);
    }
  }
}

watch(
  [() => props.engine, () => props.overview],
  ([nextEngine]) => {
    void loadPreview(nextEngine);
  },
  { immediate: true },
);

async function copy(text: string, kind: "config" | "path") {
  if (await copyTextToClipboard(text)) {
    emit("copied", kind === "config" ? t("configCopied") : t("pathCopied"));
  } else {
    emit("error", clipboardMessage("copyFailed"));
  }
}
</script>

<template>
  <section class="preview">
    <div class="line">
      <div class="switcher" :aria-label="t('configEngineAria')">
        <button
          v-for="id in engineKeys"
          :key="id"
          class="button"
          type="button"
          :aria-pressed="engine === id"
          :disabled="busy"
          @click="emit('select', id)"
        >
          {{ engineLabel(id) }}
        </button>
      </div>
      <span v-if="preview">{{ t("activeSiteCount", { count: preview.activeSiteCount }) }}</span>
      <button
        v-if="preview"
        class="button push"
        type="button"
        @click="copy(preview.content, 'config')"
      >
        <AppIcon name="lucide:copy" :size="14" />{{ t("copyConfig") }}
      </button>
    </div>
    <div v-if="site" class="hint">
      {{ site.name }} · {{ site.domain }}:{{ site.listenPort }} ·
      {{ site.enabled ? t("siteHintEnabled") : t("siteHintDisabled") }}
    </div>
    <template v-if="preview">
      <div class="line">
        <span>{{ t("targetPath") }}</span>
        <code>{{ preview.configFileTarget }}</code>
        <button class="button push" type="button" @click="copy(preview.configFileTarget, 'path')">
          <AppIcon name="lucide:copy" :size="14" />{{ t("copyPath") }}
        </button>
      </div>
      <pre tabindex="0">{{ preview.content }}</pre>
    </template>
    <EmptyState
      v-else-if="failure"
      icon="lucide:file-code-2"
      :title="t('previewFailedTitle')"
      :description="failure"
      compact
    >
      <button type="button" class="button" :disabled="busy" @click="loadPreview()">
        {{ t("retry") }}
      </button>
    </EmptyState>
    <AppLoadingState v-else :text="t('generatingConfig')" />
  </section>
</template>
