<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type {
  DesktopDevAttachment,
  DesktopDevAttachmentIndex,
  DesktopDevAttachmentPreview,
  DesktopDevAttachmentTarget,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import { agentFeedback } from "../agentFeedback";
import {
  attachmentLabel,
  documentKind,
  matchesTarget,
  textDocumentTarget,
  uploadFile,
  type AttachmentApi,
  type DocumentDecision,
} from "../helpers/attachments";
import { formatErrorMessage } from "../helpers/validationAndState";
import DocumentSelection from "./DocumentSelection.vue";
const props = defineProps<{
  api: AttachmentApi;
  workspaceId: string;
  model: string;
  query: string;
  description?: string | null;
  busy: boolean;
}>();
const emit = defineEmits<{ cancel: []; confirm: [decision: DocumentDecision] }>();
const rows = shallowRef<DesktopDevAttachment[]>([]);
const selected = ref("");
const item = computed(() => rows.value.find((r) => r.attachmentId === selected.value));
const docType = computed(() => documentKind(item.value?.relativePath ?? ""));
const index = shallowRef<DesktopDevAttachmentIndex>();
const data = shallowRef<DesktopDevAttachmentPreview>();
const first = ref(""),
  last = ref("");
const picker = ref<HTMLInputElement>();
const withhold = ref(false);
const issue = ref("");
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const progress = ref("");
const operation = shallowRef<AbortController>();
const locked = computed(() => props.busy || !!operation.value);
const target = computed(() => textDocumentTarget(selected.value, first.value, last.value));
const choice = computed<DocumentDecision | undefined>(() => {
  const context = { workspaceId: props.workspaceId, model: props.model };
  if (withhold.value) return { ...context, withhold: true };
  if (!item.value || !data.value || !data.value.content.trim() || data.value.content.length > 8000)
    return;
  return { ...context, withhold: false, reference: data.value.reference };
});
function invalidate() {
  data.value = undefined;
  issue.value = "";
}
function clearSelection() {
  index.value = undefined;
  first.value = last.value = "";
  invalidate();
}
watch([first, last], invalidate, { flush: "sync" });
watch(selected, clearSelection, { flush: "sync" });
watch(
  withhold,
  () => {
    selected.value = "";
    clearSelection();
  },
  { flush: "sync" },
);
async function run(message: string, job: (signal: AbortSignal) => Promise<void>) {
  if (locked.value) return;
  const controller = new AbortController();
  operation.value = controller;
  progress.value = message;
  issue.value = "";
  try {
    await job(controller.signal);
  } catch (e) {
    if (!controller.signal.aborted)
      issue.value = formatErrorMessage(e, "无法读取文档，请核对权限和有效期");
  } finally {
    if (operation.value === controller) {
      operation.value = undefined;
      progress.value = "";
    }
  }
}
function stop() {
  operation.value?.abort();
  operation.value = undefined;
  progress.value = "";
}
function reset() {
  if (props.busy) return;
  stop();
  withhold.value = false;
  rows.value = [];
  selected.value = "";
  clearSelection();
  void run("读取私有附件…", async (signal) => {
    const list = await props.api.listAttachments(props.workspaceId);
    signal.throwIfAborted();
    rows.value = list.filter((r) => r.ready && r.size <= 4194304);
  });
}
watch([() => props.api, () => props.workspaceId, () => props.model, () => props.query], reset, {
  immediate: true,
});
onBeforeUnmount(stop);
function upload(event: Event) {
  const field = event.target as HTMLInputElement;
  const file = field.files?.[0];
  field.value = "";
  if (locked.value || !file) return;
  selected.value = "";
  if (!file.size || file.size > 4194304) {
    issue.value = "请选择不超过 4 MiB 的非空文档";
    return;
  }
  void run("上传至工作区私有附件…", async (signal) => {
    const receipt = await uploadFile(file, {
      api: props.api,
      workspaceId: props.workspaceId,
      signal,
      progress: (part, count) => {
        progress.value = "已上传 " + part + " / " + count + " 片";
      },
    });
    signal.throwIfAborted();
    rows.value = [receipt, ...rows.value.filter((r) => r.attachmentId !== receipt.attachmentId)];
    selected.value = receipt.attachmentId;
  });
}
function inspect() {
  const row = item.value;
  if (!row || !docType.value || locked.value) return;
  clearSelection();
  void run("检查文档…", async (signal) => {
    const result = await props.api.inspectAttachment(props.workspaceId, row.attachmentId);
    signal.throwIfAborted();
    if (result.kind !== docType.value || row !== item.value)
      throw new Error("文档类型或选择已变化");
    index.value = result;
  });
}
function preview(value: DesktopDevAttachmentTarget) {
  const row = item.value;
  if (locked.value || !row || row.attachmentId !== value.attachmentId || value.kind === "image")
    return;
  invalidate();
  void run("校验选区…", async (signal) => {
    const result = await props.api.previewAttachment(props.workspaceId, value);
    signal.throwIfAborted();
    if (row !== item.value || !matchesTarget(row, value, result))
      throw new Error("附件或范围已变化，请重新选择");
    if (!result.content.trim() || result.content.length > 8000)
      throw new Error("请选择包含正文且不超过 8000 个字符的范围");
    data.value = result;
  });
}
function confirm() {
  if (choice.value && !locked.value) emit("confirm", choice.value);
}
</script>
<template>
  <FormModal
    :open="true"
    title="核对文档选区"
    :busy="busy"
    busy-text="正在核对并提交…"
    :confirm-disabled="locked || !choice"
    :confirm-text="withhold ? '不提供文档并继续' : '发送预览正文'"
    @confirm="confirm"
    @cancel="emit('cancel')"
    @reset="reset"
  >
    <div class="dw-single-form-stack document-approval" data-testid="document-approval">
      <p class="dw-modal-lead">{{ description }}</p>
      <strong>模型请求 · {{ query }}</strong>
      <p>仅发送所选正文，最多 8000 个字符。请检查敏感信息。文件名、其他选区和原件不会发给模型。</p>
      <label class="withhold"
        ><input v-model="withhold" type="checkbox" :disabled="locked" />
        不提供文档，让模型根据已有资料回答</label
      >
      <template v-if="!withhold">
        <label class="dw-field"
          >工作区私有附件<select v-model="selected" :disabled="locked">
            <option value="">请选择已上传的文档</option>
            <option v-for="row in rows" :key="row.attachmentId" :value="row.attachmentId">
              {{ row.relativePath }} · {{ row.size }} 字节 · #{{ row.attachmentId }}
            </option>
          </select></label
        >
        <div class="dw-source-range">
          <input ref="picker" type="file" hidden :disabled="locked" @change="upload" />
          <button class="button" type="button" :disabled="locked" @click="picker?.click()">
            上传新文档
          </button>
          <span class="dw-modal-lead">最多 4 MiB，取消审批后仍保留在私有附件中</span>
        </div>
        <template v-if="item">
          <template v-if="docType">
            <DocumentSelection
              v-if="index"
              :index="index"
              :attachment-id="selected"
              :busy="locked"
              :limit="8000"
              @preview="preview"
              @invalidate="invalidate"
            />
            <div v-else>
              <button class="button" type="button" :disabled="locked" @click="inspect">
                检查文档
              </button>
            </div>
          </template>
          <div v-else class="dw-source-range">
            <label class="dw-field"
              >起始行<input
                v-model="first"
                :disabled="locked"
                inputmode="numeric"
                maxlength="7"
                placeholder="可选"
            /></label>
            <label class="dw-field"
              >结束行<input
                v-model="last"
                :disabled="locked"
                inputmode="numeric"
                maxlength="7"
                placeholder="可选"
            /></label>
            <button
              class="button"
              type="button"
              :disabled="locked || !target"
              @click="target && preview(target)"
            >
              预览文本选区
            </button>
            <span v-if="!target" class="dw-field-hint">请核对起止行号</span>
          </div>
        </template>
      </template>
      <p v-if="progress" role="status">{{ progress }}</p>
      <template v-if="data">
        <span
          >{{ attachmentLabel(data.relativePath, data.reference) }} ·
          {{ data.content.length }} 字符</span
        >
        <pre class="dw-mono" tabindex="0">{{ data.content }}</pre>
      </template>
    </div>
  </FormModal>
</template>
<style scoped>
.document-approval {
  font-size: 13px;
  line-height: 1.45;
  min-width: 0;
  overflow-wrap: anywhere;
}
.document-approval p {
  margin: 0;
}
.withhold {
  display: flex;
  align-items: center;
  gap: 6px;
}
.withhold input {
  width: 18px;
  height: 18px;
  flex-shrink: 0;
  margin: 0;
}
.document-approval input[hidden] {
  display: none;
}
.document-approval pre {
  white-space: pre-wrap;
  max-height: 25vh;
  overflow: auto;
  margin: 0;
}
</style>
