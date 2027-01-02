<script setup lang="ts">
import { computed, ref } from "vue";
import { CheckCircle2, XCircle, Download, ImagePlus, MessageSquarePlus } from "lucide-vue-next";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { tAgent as t } from "../agentLocale";
import {
  resultLabel,
  stepName,
  reportText,
  screenshotFile,
  type Report,
} from "../helpers/pageVerification";
import { saveDownload } from "../helpers/attachments";
import { agentFeedback } from "../agentFeedback";

const props = defineProps<{ report: Report; canShare: boolean }>();
const emit = defineEmits<{ summary: [text: string]; attach: [image: File] }>();
const first = ref(!props.report.after);
const image = computed(() => (first.value ? props.report.before : props.report.after));
function saveSummary() {
  saveDownload("page-check.txt", new TextEncoder().encode(reportText(props.report)));
}
async function picture(save: boolean) {
  try {
    const file = screenshotFile(image.value!);
    if (save) saveDownload(file.name, new Uint8Array(await file.arrayBuffer()));
    else emit("attach", file);
  } catch (error) {
    void agentFeedback.notifyError(error, t("图片不可用", "Image unavailable"));
  }
}
</script>
<template>
  <section class="report" data-testid="check-result">
    <div class="line">
      <strong :class="{ failed: report.code !== 'ok' }" role="status">
        <component :is="report.code === 'ok' ? CheckCircle2 : XCircle" :size="18" />
        {{ resultLabel(report.code) }}
      </strong>
      <span
        >{{ report.port }} ·
        {{ formatDesktopDateTime(report.createdAt, { includeZoneLabel: false }) }}</span
      >
      <span>{{ report.elapsedMs }} ms</span>
    </div>
    <div v-if="report.before || report.after" class="evidence">
      <div class="line">
        <button
          v-if="report.before"
          type="button"
          class="button"
          :aria-pressed="first"
          @click="first = true"
        >
          {{ t("操作前", "Before") }}
        </button>
        <button
          v-if="report.after"
          type="button"
          class="button"
          :aria-pressed="!first"
          @click="first = false"
        >
          {{ t("最终画面", "Final view") }}
        </button>
        <span class="spacer"></span>
        <button
          type="button"
          class="hw-icon"
          :aria-label="t('保存截图', 'Save screenshot')"
          @click="picture(true)"
        >
          <Download :size="16" />
        </button>
        <button v-if="canShare" type="button" class="button" @click="picture(false)">
          <ImagePlus :size="15" />{{ t("截图加入草稿", "Attach screenshot") }}
        </button>
      </div>
      <img
        v-if="image"
        :src="'data:image/jpeg;base64,' + image"
        :alt="first ? t('操作前截图', 'Before steps') : t('最终截图', 'Final screenshot')"
      />
    </div>
    <div class="metrics">
      <span>{{ t("请求", "Requests") }} {{ report.network.requests }}</span>
      <span>{{ t("拦截", "Blocked") }} {{ report.network.blocked }}</span>
      <span>{{ t("请求失败", "Request errors") }} {{ report.network.errors }}</span>
      <span>{{ t("控制台错误", "Console errors") }} {{ report.console.errors }}</span>
      <span>{{ t("警告", "Warnings") }} {{ report.console.warnings }}</span>
    </div>
    <div v-for="(row, i) in report.results" :key="i" class="line result-row">
      <span>{{ i + 1 }}. {{ stepName(row.kind) }}</span>
      <span class="spacer"></span>
      <span :class="{ failed: row.code !== 'ok' }">{{ resultLabel(row.code) }}</span>
      <span>{{ row.elapsedMs }} ms</span>
    </div>
    <span v-if="report.total > report.results.length"
      >{{ t("未执行步骤", "Steps skipped") }} · {{ report.total - report.results.length }}</span
    >
    <div class="line">
      <button
        v-if="canShare"
        type="button"
        class="button"
        @click="emit('summary', reportText(report))"
      >
        <MessageSquarePlus :size="15" />{{ t("摘要加入草稿", "Add summary to draft") }}
      </button>
      <button type="button" class="button" @click="saveSummary">
        <Download :size="15" />{{ t("保存摘要", "Save summary") }}
      </button>
    </div>
  </section>
</template>
<style scoped>
.report,
.evidence {
  display: grid;
  min-width: 0;
  gap: 9px;
}
.line,
.metrics,
.button,
strong {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.line {
  font-variant-numeric: tabular-nums;
}
.line > span:last-child {
  margin-inline-start: auto;
  color: var(--text-secondary);
}
strong {
  color: var(--success);
  font-size: 15px;
}
.failed {
  color: var(--danger);
}
.metrics {
  padding: 8px 12px;
  background: var(--surface-muted);
  border-radius: 6px;
  gap: 5px 16px;
  font-size: 12px;
}
.result-row {
  padding-block-end: 6px;
  border-bottom: 1px solid var(--border);
}
.result-row span:last-child {
  margin-inline-start: 8px;
  min-width: 62px;
  text-align: end;
}
.spacer {
  flex: 1;
}
img {
  width: 100%;
  max-height: 65vh;
  object-fit: contain;
  display: block;
  border-radius: 6px;
  border: 1px solid var(--border);
}
button[aria-pressed="true"] {
  border-color: var(--accent);
  color: var(--accent);
}
</style>
