<script setup lang="ts">
import { CopyButton, FormModal } from "@mistyberry/desktop-sdk";
import { Download } from "lucide-vue-next";
import { computed } from "vue";
import { triggerTextFileDownload } from "../api";
import { t } from "../i18n";
import { renderQrSvg } from "../qrcode";

const props = defineProps<{
  open: boolean;
  peerName: string;
  fileName: string;
  configText: string;
  canRenderQr?: boolean;
}>();

const emit = defineEmits<{
  close: [];
  copied: [];
  "copy-failed": [];
  downloaded: [fileName: string];
}>();

const qrResult = computed(() => {
  if (!props.open || !props.configText.trim() || props.canRenderQr === false) {
    return null;
  }
  try {
    return renderQrSvg(props.configText, {
      margin: 4,
      errorCorrectionLevel: "M",
      ariaLabel: t("qrSvgAriaLabel", { name: props.peerName }),
    });
  } catch {
    return null;
  }
});

const safeFileName = computed(() => props.fileName.trim() || "wg-client.conf");

function handleDownload(): void {
  triggerTextFileDownload(safeFileName.value, props.configText);
  emit("downloaded", safeFileName.value);
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('qrModalTitle', { name: peerName })"
    :maximizable="false"
    :show-reset="false"
    :confirm-text="t('close')"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div class="hn-qr-modal-stack">
      <div v-if="qrResult" class="hn-qr-stage">
        <div class="hn-qr-plate" data-testid="wg-qr-plate">
          <svg
            xmlns="http://www.w3.org/2000/svg"
            class="hn-qr-svg"
            :viewBox="`0 0 ${qrResult.viewBoxSize} ${qrResult.viewBoxSize}`"
            shape-rendering="crispEdges"
            role="img"
            :aria-label="t('qrSvgAriaLabel', { name: peerName })"
            data-testid="wg-qr-svg"
          >
            <rect width="100%" height="100%" fill="Canvas" />
            <path :d="qrResult.pathData" fill="currentColor" />
          </svg>
        </div>
        <p class="hn-qr-caption">{{ t("qrScanHint") }}</p>
      </div>

      <div class="hn-conf-toolbar">
        <code class="hn-mono-strong">{{ safeFileName }}</code>
        <span class="hn-spacer" />
        <CopyButton
          :value="configText"
          :label="t('qrCopyConfBtn')"
          :copied-label="t('copied')"
          size="default"
          @copied="emit('copied')"
          @failed="emit('copy-failed')"
        />
        <button
          type="button"
          class="button"
          data-testid="wg-download-conf-btn"
          @click="handleDownload"
        >
          <Download :size="14" aria-hidden="true" />
          <span>{{ t("qrDownloadConfBtn", { fileName: safeFileName }) }}</span>
        </button>
      </div>

      <pre class="hn-conf-pre" data-testid="wg-client-conf-preview">{{ configText }}</pre>
    </div>
  </FormModal>
</template>
