<script setup lang="ts">
import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";
import { mediaType } from "../helpers/media";
import { computed, defineAsyncComponent, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import { Plus, X, Download, Trash2 } from "lucide-vue-next";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { useValidationFeedback, agentFeedback } from "../agentFeedback";
import type {
  DesktopDevAttachment,
  DesktopDevAttachmentIndex,
  DesktopDevAttachmentTarget,
  DesktopDevAttachmentPreview,
  DesktopDevEngineKind,
} from "@harbor/desktop-sdk";
import DocumentSelection from "./DocumentSelection.vue";
import { formatEngineLabel } from "../definitions/constants";
import { formatErrorMessage } from "../helpers/validationAndState";
import {
  attachmentTransfer,
  textDocumentTarget,
  documentKind,
  matchesTarget,
  uploadFile,
  downloadFile,
  saveDownload,
  checkAttachments,
  attachmentLabel,
  fileName,
  type AttachmentApi,
  type DraftAttachment,
} from "../helpers/attachments";

const props = defineProps<{
  canMedia?: boolean;
  draftText?: string;
  api: AttachmentApi;
  workspaceId: string;
  destination: DesktopDevEngineKind;
  inputs?: string[];
  model?: string;
  existing: DraftAttachment[];
  characters: number;
  locked: boolean;
}>();
const emit = defineEmits<{ draft: [text: string]; change: [items: DraftAttachment[]] }>();
const open = ref(false);
const rows = shallowRef<DesktopDevAttachment[]>([]);
const pending = shallowRef<File[]>([]);
const local = ref<HTMLInputElement>();
const folder = ref<HTMLInputElement>();
const selected = ref("");
const current = computed(() => rows.value.find((item) => item.attachmentId === selected.value));
const MediaExcerpt = defineAsyncComponent(() => import("./MediaExcerpt.vue"));
const mediaOpen = ref(false);
const sourceFile = shallowRef<File>();
const currentMedia = computed(
  () => props.canMedia && current.value?.ready && !!mediaType(current.value.relativePath),
);
function stopMedia() {
  mediaOpen.value = false;
  sourceFile.value = undefined;
}
watch(() => props.canMedia, stopMedia, { flush: "sync" });
function fromPrivateMedia() {
  const target = current.value;
  if (!currentMedia.value || !target || busy.value) return;
  resetPreview();
  void run(async (signal) => {
    const raw = await downloadFile(target, transfer(signal, "读取媒体"));
    signal.throwIfAborted();
    if (!props.canMedia || current.value !== target) return;
    sourceFile.value = new File([raw], target.relativePath);
    mediaOpen.value = true;
  });
}
function addMediaFile(file: File) {
  if (mediaOpen.value && props.canMedia && !props.locked && pending.value.length < 128)
    pending.value = [...pending.value, file];
}
function appendMediaNote(text: string) {
  if (!mediaOpen.value || !props.canMedia || props.locked) return;
  emit("draft", text);
  stopMedia();
  if (!pending.value.length) close();
}
const start = ref(""),
  end = ref("");
const doc = computed(() => documentKind(current.value?.relativePath ?? ""));
const index = shallowRef<DesktopDevAttachmentIndex>();
const data = shallowRef<DesktopDevAttachmentPreview>();
const image = ref("");
const imageReady = ref(false);
const zoom = ref(false);
const progress = ref(""),
  issue = ref(""),
  confirmDelete = ref(false);
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const job = shallowRef<AbortController>();
const busy = computed(() => !!job.value);
const draft = computed<DraftAttachment | undefined>(() => {
  const item = data.value;
  if (!item || !current.value || item.reference.attachmentId !== selected.value) return;
  return {
    reference: item.reference,
    destination: props.destination,
    model: props.model ?? "",
    label: attachmentLabel(item.relativePath, item.reference),
    characters: item.content.length,
    imageBytes: item.reference.kind === "image" ? item.size : 0,
  };
});
const warning = computed(() => {
  const next = draft.value;
  if (!next) return "";
  if (!props.model) return "请先选择目标模型";
  if (props.existing.some((x) => x.reference.revision === next.reference.revision))
    return "此选区已经加入";
  return checkAttachments(
    [...props.existing, next],
    props.destination,
    props.model,
    props.inputs,
    props.characters,
  );
});
const allowed = computed(
  () =>
    draft.value &&
    (!image.value || imageReady.value) &&
    !warning.value &&
    !busy.value &&
    !props.locked &&
    !confirmDelete.value,
);
function bytes(value: number) {
  return value < 1024
    ? value + " B"
    : value < 1048576
      ? Math.ceil(value / 1024) + " KiB"
      : (value / 1048576).toFixed(2) + " MiB";
}
function resetPreview() {
  data.value = undefined;
  if (image.value) URL.revokeObjectURL(image.value);
  image.value = "";
  imageReady.value = false;
  zoom.value = false;
  confirmDelete.value = false;
  issue.value = "";
}
function clearRange() {
  index.value = undefined;
  start.value = "";
  end.value = "";
  resetPreview();
}
watch(selected, clearRange, { flush: "sync" });
watch([start, end], resetPreview, { flush: "sync" });
function stop() {
  job.value?.abort();
  job.value = undefined;
  progress.value = "";
}
function close() {
  stopMedia();
  open.value = false;
  stop();
  pending.value = [];
  rows.value = [];
  selected.value = "";
  clearRange();
}
watch(
  [
    () => props.workspaceId,
    () => props.destination,
    () => props.model,
    () => props.locked,
    () => props.api,
  ],
  close,
  { flush: "sync" },
);
onBeforeUnmount(close);
async function run(action: (signal: AbortSignal) => Promise<void>) {
  if (busy.value || !open.value || props.locked) return;
  const handle = new AbortController();
  job.value = handle;
  issue.value = "";
  try {
    await action(handle.signal);
  } catch (error) {
    if (!handle.signal.aborted)
      issue.value = formatErrorMessage(error, "附件操作失败，可重新选择原件续传");
  } finally {
    if (job.value === handle) stop();
  }
}
function transfer(signal: AbortSignal, label: string) {
  return {
    api: props.api,
    workspaceId: props.workspaceId,
    signal,
    progress: (done: number, count: number) => {
      progress.value = label + " · " + done + " / " + count + " 片";
    },
  };
}
function refresh() {
  clearRange();
  void run(async (signal) => {
    progress.value = "正在读取私有附件…";
    const list = await props.api.listAttachments(props.workspaceId);
    signal.throwIfAborted();
    rows.value = list;
    if (!current.value) selected.value = list[0]?.attachmentId ?? "";
  });
}
function show() {
  if (props.locked) return;
  open.value = true;
  refresh();
}
function stage(files: FileList) {
  const list = Array.from(files);
  if (!list.length) return;
  if (list.length + pending.value.length > 128) {
    issue.value = "一次最多选择 128 个文件，请缩小目录范围";
    return;
  }
  pending.value = [...pending.value, ...list];
}
function pick(event: Event) {
  const node = event.target as HTMLInputElement;
  if (node.files) stage(node.files);
  node.value = "";
}
function receive(event: ClipboardEvent | DragEvent) {
  const transfer = attachmentTransfer(event);
  if (!transfer || props.locked || busy.value) return;
  if (!open.value) show();
  if (Array.from(transfer.items).some((item) => item.webkitGetAsEntry?.()?.isDirectory)) {
    issue.value = "请使用「选目录」保留子目录结构";
    return;
  }
  stage(transfer.files);
}
defineExpose({ receive });
function upload() {
  clearRange();
  void run(async (signal) => {
    while (pending.value.length) {
      const file = pending.value[0]!;
      const label = fileName(file);
      progress.value = label + " · 校验中";
      const row = await uploadFile(file, transfer(signal, label));
      signal.throwIfAborted();
      rows.value = [row, ...rows.value.filter((x) => x.attachmentId !== row.attachmentId)];
      selected.value = row.attachmentId;
      pending.value = pending.value.slice(1);
    }
  });
}
function inspectDocument() {
  const row = current.value;
  if (!row?.ready || busy.value || !doc.value) return;
  clearRange();
  void run(async (signal) => {
    progress.value = "正在检查文档…";
    const result = await props.api.inspectAttachment(props.workspaceId, row.attachmentId);
    signal.throwIfAborted();
    if (result.kind !== doc.value || row.attachmentId !== selected.value)
      throw new Error("文档类型与选择不一致");
    index.value = result;
  });
}
function preview(kind: "image" | "text") {
  const target =
    kind === "text"
      ? textDocumentTarget(selected.value, start.value, end.value)
      : { attachmentId: selected.value, kind };
  if (!target) {
    resetPreview();
    issue.value = "请同时指定有效的起始行和结束行";
    return;
  }
  requestPreview(target);
}
function requestPreview(target: DesktopDevAttachmentTarget) {
  const row = current.value;
  if (!row?.ready || busy.value || row.attachmentId !== target.attachmentId) return;
  resetPreview();
  void run(async (signal) => {
    progress.value = "校验并预览…";
    const result = await props.api.previewAttachment(props.workspaceId, target);
    signal.throwIfAborted();
    if (!matchesTarget(row, target, result)) throw new Error("附件或范围与选择不一致");
    if (target.kind === "image") {
      const raw = await downloadFile(row, transfer(signal, "图片"));
      signal.throwIfAborted();
      image.value = URL.createObjectURL(new Blob([raw], { type: result.mimeType }));
    }
    data.value = result;
  });
}
function download() {
  const row = current.value;
  if (!row?.ready) return;
  void run(async (signal) => {
    const raw = await downloadFile(row, transfer(signal, "下载"));
    signal.throwIfAborted();
    saveDownload(row.relativePath, raw);
  });
}
function remove() {
  const id = selected.value;
  if (!id || !confirmDelete.value) return;
  void run(async (signal) => {
    await props.api.cancelAttachment(props.workspaceId, id);
    signal.throwIfAborted();
    rows.value = rows.value.filter((row) => row.attachmentId !== id);
    selected.value = rows.value[0]?.attachmentId ?? "";
    emit(
      "change",
      props.existing.filter((item) => item.reference.attachmentId !== id),
    );
  });
}
function confirm() {
  if (!allowed.value || !draft.value) return;
  emit("change", [...props.existing, draft.value]);
  close();
}
useValidationFeedback(warning);
</script>
<template>
  <button type="button" class="hw-icon" aria-label="附件" :disabled="locked" @click="show">
    <Plus :size="16" />
  </button>
  <button
    v-for="(item, i) in existing"
    :key="item.reference.revision"
    class="button dw-attached"
    type="button"
    :aria-label="'移除 ' + item.label"
    :disabled="locked"
    @click="
      emit(
        'change',
        existing.filter((_, index) => index !== i),
      )
    "
  >
    <span class="dw-truncate">{{ item.label }}</span
    ><X :size="14" />
  </button>
  <FormModal
    v-if="open && !mediaOpen"
    :open="true"
    title="私有附件"
    confirm-text="加入指令"
    :confirm-disabled="!allowed"
    @cancel="close"
    @confirm="confirm"
    @reset="
      stop();
      pending = [];
      clearRange();
      refresh();
    "
  >
    <div class="dw-single-form-stack" @dragover.prevent @drop.prevent="receive" @paste="receive">
      <p class="dw-modal-lead">
        上传后仅在当前账号和工作区内可见，自开始上传起 24 小时有效。加入指令并发送后，{{
          formatEngineLabel(destination)
        }}
        {{ model || "（尚未选择模型）" }} 将收到所选内容和文件名。请先检查隐私、密钥和图片元数据。
      </p>
      <div class="dw-source-range">
        <input ref="local" type="file" hidden multiple aria-label="本地文件" @change="pick" />
        <input
          ref="folder"
          type="file"
          hidden
          webkitdirectory
          multiple
          aria-label="本地目录"
          @change="pick"
        />
        <button type="button" class="button" :disabled="busy" @click="local?.click()">
          选文件
        </button>
        <button type="button" class="button" :disabled="busy" @click="folder?.click()">
          选目录
        </button>
        <button
          v-if="canMedia"
          type="button"
          class="button"
          :disabled="busy"
          @click="mediaOpen = true"
        >
          音视频与语音
        </button>
        <button v-if="pending.length" type="button" class="button" :disabled="busy" @click="upload">
          上传或续传 {{ pending.length }} 项
        </button>
        <button v-if="busy" type="button" class="button" @click="stop">停止传输</button>
        <button v-else type="button" class="button" @click="refresh">刷新</button>
      </div>
      <p class="dw-modal-lead">
        可粘贴截图或拖入文件。单文件最多 32 MiB，账号共 64 项、128 MiB。24
        小时内重选同路径原件可续传。
      </p>
      <div v-if="pending.length" class="dw-attachment-pending">
        <button
          v-for="(file, i) in pending"
          :key="i"
          type="button"
          class="button"
          :disabled="busy"
          :aria-description="'移除 ' + fileName(file)"
          @click="pending = pending.filter((_, index) => index !== i)"
        >
          <span class="dw-truncate">{{ fileName(file) }}</span
          >{{ bytes(file.size) }}<X :size="14" />
        </button>
      </div>
      <div v-if="progress" role="status">{{ progress }}</div>
      <label class="dw-field"
        ><span class="dw-field-label">私有存储 · {{ rows.length }} 项</span>
        <select v-model="selected" :disabled="busy || !rows.length" aria-label="私有附件列表">
          <option v-if="!rows.length" value="">暂无附件</option>
          <option v-for="item in rows" :key="item.attachmentId" :value="item.attachmentId">
            {{ item.relativePath }} · {{ bytes(item.size) }} ·
            {{ item.ready ? "已校验" : "未完成 · " + item.uploaded.length + " 片" }}
          </option>
        </select></label
      >
      <template v-if="current">
        <p class="dw-modal-lead">
          {{ current.relativePath }} · 到期
          {{ formatDesktopDateTime(current.expiresAt, { includeZoneLabel: false }) }}
        </p>
        <div v-if="confirmDelete" class="dw-source-range">
          <span>将使尚未发送的引用失效，无法收回已发送内容。</span>
          <button class="button" type="button" :disabled="busy" @click="remove">确认撤销</button
          ><button class="button" type="button" :disabled="busy" @click="confirmDelete = false">
            保留
          </button>
        </div>
        <template v-else>
          <div class="dw-source-range">
            <button
              type="button"
              class="button"
              :disabled="busy || !current.ready"
              @click="download"
            >
              <Download :size="14" />下载原件
            </button>
            <button
              type="button"
              class="button"
              :disabled="busy"
              @click="
                resetPreview();
                confirmDelete = true;
              "
            >
              <Trash2 :size="14" />撤销附件
            </button>
          </div>
          <div v-if="currentMedia" class="dw-source-range">
            <button type="button" class="button" :disabled="busy" @click="fromPrivateMedia">
              播放与选区
            </button>
            <span class="dw-modal-lead">音视频原件不会直接发送给模型，可提取视频帧或字幕。</span>
          </div>
          <p v-else-if="current.ready && current.size > 4194304" class="dw-modal-lead">
            超过 4 MiB 的文件仅支持下载原件。
          </p>
          <template v-else-if="current.ready">
            <template v-if="doc">
              <DocumentSelection
                v-if="index"
                :key="current.attachmentId"
                :attachment-id="current.attachmentId"
                :index="index"
                :busy="busy"
                @invalidate="resetPreview"
                @preview="requestPreview"
              />
              <div v-else class="dw-source-range">
                <button type="button" class="button" :disabled="busy" @click="inspectDocument">
                  读取文档目录
                </button>
                <span class="dw-modal-lead">先查看可选范围，再预览要发送的内容。</span>
              </div>
            </template>
            <template v-else>
              <p class="dw-modal-lead">
                图片合计最多 3 MiB。可预览 PNG、JPEG、WebP、UTF-8 文本、XLSX、DOCX、PDF 和
                ZIP。文本留空行号可查看全文，每次最多 16000 个字符。
              </p>
              <div class="dw-source-range">
                <label class="dw-field"
                  ><span class="dw-field-label">起始行</span
                  ><input v-model="start" inputmode="numeric" :disabled="busy" placeholder="可选"
                /></label>
                <label class="dw-field"
                  ><span class="dw-field-label">结束行</span
                  ><input v-model="end" inputmode="numeric" :disabled="busy" placeholder="含本行"
                /></label>
              </div>
              <div class="dw-source-range">
                <button type="button" class="button" :disabled="busy" @click="preview('text')">
                  预览文本
                </button>
                <button type="button" class="button" :disabled="busy" @click="preview('image')">
                  预览图片
                </button>
              </div>
            </template>
            <template v-if="data">
              <div>
                {{ draft?.label }} ·
                {{
                  image
                    ? bytes(data.size)
                    : data.content.length +
                      " 字符" +
                      (doc ? "" : " / 原文件 " + data.lineCount + " 行")
                }}
              </div>
              <template v-if="image">
                <div>
                  <button type="button" class="button" :aria-pressed="zoom" @click="zoom = !zoom">
                    {{ zoom ? "适应窗口" : "原始尺寸" }}
                  </button>
                </div>
                <div class="dw-image-scroll">
                  <img
                    :class="{ 'dw-original': zoom }"
                    :src="image"
                    class="dw-attachment-image"
                    alt="待发送图片"
                    @load="imageReady = true"
                    @error="issue = '图片无法解码，请更换原件'"
                  />
                </div>
              </template>
              <pre v-else class="dw-source-preview">{{ data.content }}</pre>
            </template>
          </template>
        </template>
      </template>
    </div>
  </FormModal>
  <MediaExcerpt
    v-if="open && canMedia && mediaOpen"
    :initial="sourceFile"
    :draft="draftText ?? ''"
    :can-stage="pending.length < 128"
    :pending="pending.length"
    @cancel="stopMedia"
    @stage="addMediaFile"
    @append="appendMediaNote"
  />
</template>
<style scoped>
.dw-attachment-pending {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  max-height: 100px;
  overflow: auto;
}
.dw-attachment-pending .button,
.dw-attached {
  max-width: min(100%, 260px);
  gap: 6px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  line-height: 1;
}
.dw-image-scroll {
  max-width: 100%;
  overflow: auto;
  max-height: 320px;
}
.dw-attachment-image.dw-original {
  max-width: none;
  max-height: none;
}
.dw-attachment-image {
  display: block;
  margin-inline: auto;
  max-width: 100%;
  max-height: 240px;
  object-fit: contain;
}
.dw-single-form-stack :deep(.dw-field select) {
  min-height: 32px;
}
.dw-single-form-stack {
  overflow-wrap: anywhere;
}
</style>
