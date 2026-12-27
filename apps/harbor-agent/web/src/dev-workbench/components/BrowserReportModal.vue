<script setup lang="ts">
import { desktopLocale } from "@harbor/desktop-sdk";
import type { DesktopDevBrowserReport } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { onBeforeUnmount, ref, watch } from "vue";
import { encodePreviewTrace, previewDuration, timingLabels } from "../helpers/browserTrace";
import { saveDownload } from "../helpers/attachments";
const props = defineProps<{ report: DesktopDevBrowserReport; replayable?: boolean }>();
const emit = defineEmits<{ close: []; replay: [] }>();
const image = ref("");
function bytes(data: string) {
  return Uint8Array.from(atob(data), (ch) => ch.charCodeAt(0));
}
function release() {
  if (image.value) URL.revokeObjectURL(image.value);
  image.value = "";
}
watch(
  () => props.report.screenshot,
  (data) => {
    release();
    if (data) image.value = URL.createObjectURL(new Blob([bytes(data)], { type: "image/png" }));
  },
  { immediate: true },
);
onBeforeUnmount(release);
function save(kind: "screenshot" | "download") {
  const data = props.report[kind];
  if (data !== null)
    saveDownload(kind === "screenshot" ? "preview.png" : "preview-download.bin", bytes(data));
}
</script>
<template>
  <FormModal
    :open="true"
    title="本次浏览器报告"
    :show-reset="false"
    confirm-text="关闭并清除"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div class="dw-single-form-stack" data-testid="browser-report">
      <p class="dw-modal-lead">
        此报告只在这里显示，关闭后清除。截图已遮盖输入控件，页面其他文字仍可能包含敏感信息。
      </p>
      <strong>已完成 {{ report.steps }} 步 · Chromium {{ report.version }}</strong>
      <div class="summary">
        <span
          >网络请求 {{ report.network.requests }} 次 ·
          {{ report.network.bytes.toLocaleString(desktopLocale) }} 字节</span
        >
        <span
          >已拦截 {{ report.network.blocked }} 次 · 网络错误 {{ report.network.errors }} 次</span
        >
        <span
          >控制台警告 {{ report.console.warnings }} 条 · 错误 {{ report.console.errors }} 条</span
        >
      </div>
      <details v-if="report.trace?.length" class="timings">
        <summary>
          运行耗时 · {{ previewDuration(report.trace.reduce((sum, item) => sum + item.micros, 0)) }}
        </summary>
        <p class="dw-modal-lead">
          仅记录阶段和耗时。实时交互包含等待时间，导出为 Chrome Trace Event JSON。
        </p>
        <ol>
          <li v-for="(part, i) in report.trace" :key="i">
            {{ timingLabels[part.name] }} · {{ previewDuration(part.micros) }}
          </li>
        </ol>
        <button
          type="button"
          class="button"
          @click="saveDownload('preview-trace.json', encodePreviewTrace(report.trace))"
        >
          导出耗时 Trace
        </button>
      </details>
      <img v-if="image" :src="image" alt="预览最终页面截图" />
      <p v-if="report.download !== null" class="dw-modal-lead">
        下载以 .bin 保存。请核实文件来源和格式后再打开。
      </p>
    </div>
    <template #footer-actions>
      <div class="downloads">
        <button v-if="replayable" class="button" type="button" @click="emit('replay')">
          编辑并重放
        </button>
        <button v-if="image" type="button" class="button" @click="save('screenshot')">
          保存截图
        </button>
        <button
          v-if="report.download !== null"
          type="button"
          class="button"
          @click="save('download')"
        >
          保存下载文件
        </button>
      </div>
    </template>
  </FormModal>
</template>
<style scoped>
.timings {
  font-variant-numeric: tabular-nums;
}
.timings summary {
  cursor: pointer;
}
.timings ol {
  padding-inline-start: 24px;
  line-height: 1.7;
}
.summary {
  display: grid;
  gap: 8px;
  font-variant-numeric: tabular-nums;
  font-size: 13px;
}
.downloads {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
}
img {
  display: block;
  width: 100%;
  height: auto;
  border: 1px solid var(--border);
  border-radius: 6px;
  box-sizing: border-box;
}
</style>
