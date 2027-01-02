<script setup lang="ts">
import type { DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import ReviewCenter from "./ReviewCenter.vue";
import ReviewCreate from "./ReviewCreate.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, onBeforeUnmount, watch } from "vue";
import type { SessionArtifact } from "../helpers/sessionArtifacts";
import {
  artifactLines,
  artifactReport,
  artifactVersion,
  feedbackText,
  reportMarkdown,
  reviewNote,
  saveReport,
  type ReviewNote,
} from "../helpers/artifactReview";
import { reportPdf } from "../helpers/artifactPdf";
import { useValidationFeedback, agentFeedback } from "../agentFeedback";

const props = defineProps<{
  reviewApi?: DesktopDevWorkbench;
  sessionId: string;
  item: SessionArtifact;
  others: SessionArtifact[];
  turn?: number;
  canReview: boolean;
  draft: string;
}>();
const emit = defineEmits<{ cancel: []; feedback: [draft: string] }>();
const panel = ref<"create" | "list">();
const saved = ref("");
const source = computed(() => ({
  sessionId: props.sessionId,
  startSequence: props.item.sequence,
  endSequence: props.item.endSequence,
  ordinal: props.item.ordinal,
}));
function created(id: string) {
  comment.value = "";
  saved.value = id;
  panel.value = "list";
}
function adopt(entry: ReviewNote) {
  if (!props.canReview || notes.value.length >= 12) return;
  notes.value.push(entry);
  panel.value = undefined;
}
watch(
  () => props.reviewApi,
  () => {
    panel.value = undefined;
  },
);
const baseline = ref("");
const first = ref(1);
const last = ref(1);
const comment = ref("");
const notes = ref<ReviewNote[]>([]);
const lines = computed(() => artifactLines(props.item));
const compare = computed(() => props.others.find((item) => item.id === baseline.value));
const old = computed(() => (compare.value ? artifactLines(compare.value) : []));
const page = ref(0);
const size = 60;
const total = computed(() => Math.max(lines.value.length, old.value.length));
const start = computed(() => page.value * size);
const rows = computed(() =>
  Array.from(
    { length: Math.max(0, Math.min(size, total.value - start.value)) },
    (_, i) => start.value + i,
  ),
);
const note = computed(() => reviewNote(lines.value, first.value, last.value, comment.value));
const report = computed(() => artifactReport(props.item, props.sessionId, props.turn, notes.value));
const feedback = computed(() => (notes.value.length ? feedbackText(report.value) : ""));
const combined = computed(() => [props.draft, feedback.value].filter(Boolean).join("\n\n"));
const issue = computed(() => {
  if (comment.value.trim()) return "请先添加或清空正在编辑的意见";
  if (combined.value.length > 64000) return "合并后超过 64000 字符，请减少反馈或缩小行范围";
  return "";
});
const busy = ref(false);
const result = ref("");
const controller = new AbortController();
onBeforeUnmount(() => controller.abort());
watch(baseline, () => {
  page.value = 0;
});
watch(
  [notes, comment],
  () => {
    result.value = "";
  },
  { deep: true },
);

function add() {
  if (!note.value || notes.value.length >= 12) return;
  notes.value.push(note.value);
  comment.value = "";
}
function choose(line: number, extend: boolean) {
  if (extend) {
    last.value = Math.max(first.value, line);
    first.value = Math.min(first.value, line);
  } else first.value = last.value = line;
}
function confirm() {
  if (!props.canReview || issue.value || !feedback.value || busy.value) return;
  emit("feedback", combined.value);
}

async function download(format: "md" | "json" | "pdf") {
  if (busy.value || comment.value.trim()) return;
  busy.value = true;
  result.value = "";
  const data = report.value;
  try {
    const blob =
      format === "pdf"
        ? await reportPdf(data, controller.signal)
        : format === "md"
          ? new Blob([reportMarkdown(data)], { type: "text/markdown;charset=utf-8" })
          : new Blob([JSON.stringify(data, null, 2)], { type: "application/json" });
    if (controller.signal.aborted) return;
    saveReport(data, format, blob);
    result.value = "已请求下载 " + format.toUpperCase();
    void agentFeedback.tip.success(result.value);
  } catch (e) {
    result.value = e instanceof Error ? e.message : "导出失败";
    void agentFeedback.tip.error(result.value);
  } finally {
    busy.value = false;
  }
}
useValidationFeedback(issue);
</script>
<template>
  <ReviewCreate
    v-if="panel === 'create' && reviewApi && canReview && note"
    :api="reviewApi"
    :source="source"
    :note="note"
    :lines="lines"
    @cancel="panel = undefined"
    @created="created"
  />
  <ReviewCenter
    v-else-if="panel === 'list' && reviewApi"
    :api="reviewApi"
    :source="source"
    :preferred="saved"
    :lines="lines"
    manage
    read-session
    :receive="false"
    :adopt="canReview && notes.length < 12"
    @adopt="adopt"
    @close="panel = undefined"
  />
  <FormModal
    v-else
    :open="true"
    title="审阅与导出产物"
    :show-reset="false"
    :busy="busy"
    busy-text="正在导出…"
    :confirm-disabled="!canReview || !!issue || !feedback"
    confirm-text="反馈加入草稿"
    @confirm="confirm"
    @cancel="emit('cancel')"
  >
    <div class="dw-single-form-stack review" data-testid="artifact-review">
      <p class="dw-modal-lead">
        {{ item.kind }} · {{ item.name }} · {{ artifactVersion(item) }}
        <span v-if="turn"> · 用户消息 #{{ turn }}</span>
      </p>
      <p>
        行号按产物快照计算。{{ item.truncated ? "此产物只含片段。" : "" }}点击行号选择，按住 Shift
        可连续选行。
      </p>
      <label v-if="others.length" class="dw-field"
        >对照版本
        <select v-model="baseline" aria-label="对照版本">
          <option value="">仅看当前快照</option>
          <option v-for="entry in others" :key="entry.id" :value="entry.id">
            {{ artifactVersion(entry) }} · {{ entry.name || entry.kind
            }}{{ entry.truncated ? " · 片段" : "" }}
          </option>
        </select>
      </label>
      <p v-if="compare">
        左侧为所选产物，右侧为当前快照。按行号对照，背景标记不同的行。请自行核对两份内容的关联。
      </p>
      <div class="sheet" tabindex="0" aria-label="逐行查看快照">
        <div
          v-for="i in rows"
          :key="i"
          class="line"
          :class="{
            dual: !!compare,
            changed: compare && old[i] !== lines[i],
            selected: i + 1 >= first && i + 1 <= last && i < lines.length,
          }"
        >
          <button
            type="button"
            :disabled="i >= lines.length"
            :aria-label="'选择第 ' + (i + 1) + ' 行'"
            @click="choose(i + 1, $event.shiftKey)"
          >
            {{ i + 1 }}
          </button>
          <code v-if="compare">{{ old[i] ?? "—" }}</code>
          <code>{{ lines[i] ?? "—" }}</code>
        </div>
      </div>
      <div class="actions">
        <button class="button" type="button" :disabled="!page" @click="page--">上一页</button>
        <span>{{ start + 1 }} - {{ start + rows.length }} / {{ total }} 行</span>
        <button class="button" type="button" :disabled="start + size >= total" @click="page++">
          下一页
        </button>
      </div>
      <div v-if="reviewApi" class="actions">
        <button
          type="button"
          class="button"
          :disabled="busy"
          @click="
            saved = '';
            panel = 'list';
          "
        >
          已保存的审阅
        </button>
        <button
          v-if="canReview"
          type="button"
          class="button"
          :disabled="!note || busy"
          @click="panel = 'create'"
        >
          保存审阅…
        </button>
      </div>
      <template v-if="canReview">
        <div class="actions">
          <label class="dw-field"
            >起始行<input v-model.number="first" type="number" :max="lines.length" min="1"
          /></label>
          <label class="dw-field"
            >结束行<input v-model.number="last" type="number" :max="lines.length" min="1"
          /></label>
          <button
            class="button"
            type="button"
            :disabled="!note || notes.length >= 12 || busy"
            @click="add"
          >
            添加意见 {{ notes.length }} / 12
          </button>
        </div>
        <label class="dw-field"
          >审阅意见<textarea
            v-model="comment"
            rows="2"
            maxlength="2000"
            placeholder="描述建议或需修正的问题"
          />
        </label>
        <p v-if="!note && comment.trim()" class="dw-field-hint">
          请核对起止行，范围为 1 至 {{ lines.length }}。
        </p>
        <div v-for="(entry, i) in notes" :key="i" class="actions">
          <button type="button" class="button" :disabled="busy" @click="notes.splice(i, 1)">
            移除
          </button>
          <span>第 {{ entry.first }}-{{ entry.last }} 行 · {{ entry.comment }}</span>
        </div>
        <details v-if="feedback" open>
          <summary>追加到现有草稿的内容 · 不自动发送</summary>
          <pre>{{ feedback }}</pre>
        </details>
      </template>
      <p>
        导出含会话编号、当前快照全文和已添加的意见。对照版本不导出。关闭即清除未加入草稿的意见。图片版
        PDF 最多 24 页，文字不可搜索。
      </p>
      <div class="actions">
        <button
          v-for="format in ['md', 'json', 'pdf'] as const"
          :key="format"
          type="button"
          class="button"
          :disabled="busy || !!comment.trim()"
          @click="download(format)"
        >
          导出 {{ format === "md" ? "Markdown" : format.toUpperCase() }}
        </button>
      </div>
    </div>
  </FormModal>
</template>
<style scoped>
.review {
  min-width: 0;
  color: var(--text);
  overflow-wrap: anywhere;
}
.review p {
  margin: 0;
}
.actions {
  display: flex;
  gap: 8px;
  align-items: center;
  flex-wrap: wrap;
}
.actions input {
  width: 105px;
}
.sheet,
pre {
  overflow: auto;
  max-height: 32vh;
  border: 1px solid var(--border);
  background: var(--surface-muted);
  border-radius: 6px;
}
pre {
  padding: 10px;
}
.line {
  display: grid;
  grid-template-columns: 64px minmax(0, 1fr);
  align-items: start;
}
.dual {
  grid-template-columns: 64px repeat(2, minmax(0, 1fr));
}
.line button {
  border: 0;
  background: var(--control);
  color: var(--text);
  cursor: pointer;
  text-align: right;
}
code,
pre,
.line button {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  font: 13px/1.6 monospace;
  padding: 3px 8px;
}
code {
  border-left: 1px solid var(--border);
}
.changed {
  background: color-mix(in srgb, var(--text) 9%, transparent);
}
.selected button,
.line button:hover:not(:disabled) {
  font-weight: bold;
  text-decoration: underline;
}
.selected {
  box-shadow: inset 4px 0 var(--text);
}
.selected code:last-child {
  border-left: 3px solid var(--text);
}
</style>
