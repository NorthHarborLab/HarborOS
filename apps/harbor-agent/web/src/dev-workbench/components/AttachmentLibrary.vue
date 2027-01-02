<script setup lang="ts">
import { computed, defineAsyncComponent, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import type { DesktopDevAttachment } from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { FolderOpen, X } from "lucide-vue-next";
import { tAgent } from "../agentLocale";
import { type AttachmentApi, downloadFile, uploadFile, saveDownload } from "../helpers/attachments";
import { sizeLabel } from "../helpers/attachmentDraft";
import { mediaType } from "../helpers/media";

const props = defineProps<{
  api: AttachmentApi;
  workspaceId: string;
  locked: boolean;
  canMedia?: boolean;
  draftText?: string;
  count: number;
}>();
const emit = defineEmits<{
  add: [file: DesktopDevAttachment | File];
  close: [];
  revoked: [id: string];
  draft: [text: string];
}>();
const MediaExcerpt = defineAsyncComponent(() => import("./MediaExcerpt.vue"));
const rows = shallowRef<DesktopDevAttachment[]>([]);
const selected = ref("");
const row = computed(() => rows.value.find((f) => f.attachmentId === selected.value));
const message = ref("");
const confirm = ref(false);
const folder = ref<HTMLInputElement>();
const media = ref(false);
const initial = shallowRef<File>();
const job = shallowRef<AbortController>();
const busy = computed(() => !!job.value || props.locked);
function stop() {
  job.value?.abort();
  job.value = undefined;
  message.value = "";
}
onBeforeUnmount(stop);
async function run(action: (signal: AbortSignal) => Promise<void>) {
  if (busy.value) return;
  const controller = new AbortController();
  job.value = controller;
  message.value = "";
  confirm.value = false;
  try {
    await action(controller.signal);
  } catch (error) {
    if (!controller.signal.aborted)
      message.value =
        error instanceof Error
          ? error.message
          : tAgent("附件操作失败", "Attachment operation failed");
  } finally {
    if (job.value === controller) job.value = undefined;
  }
}
async function refresh(signal: AbortSignal) {
  const list = await props.api.listAttachments(props.workspaceId);
  signal.throwIfAborted();
  rows.value = list;
  if (!row.value) selected.value = list[0]?.attachmentId ?? "";
}
onMounted(() => run(refresh));
function transfer(signal: AbortSignal, name: string) {
  return {
    api: props.api,
    workspaceId: props.workspaceId,
    signal,
    progress(i: number, total: number) {
      if (!signal.aborted) message.value = name + " · " + Math.round((i * 100) / total) + "%";
    },
  };
}
function read(item: DesktopDevAttachment, play: boolean) {
  void run(async (signal) => {
    const bytes = await downloadFile(item, transfer(signal, item.relativePath));
    signal.throwIfAborted();
    message.value = "";
    if (play) {
      initial.value = new File([bytes], item.relativePath);
      media.value = true;
    } else saveDownload(item.relativePath, bytes);
  });
}
function revoke(id: string) {
  void run(async (signal) => {
    await props.api.cancelAttachment(props.workspaceId, id);
    signal.throwIfAborted();
    emit("revoked", id);
    await refresh(signal);
  });
}
function saveFiles(files: File[]) {
  if (files.length > 64) {
    message.value = tAgent("一次最多保存 64 个文件", "Save up to 64 files at once");
    return;
  }
  void run(async (signal) => {
    for (const file of files) {
      const saved = await uploadFile(file, transfer(signal, file.name));
      signal.throwIfAborted();
      selected.value = saved.attachmentId;
      rows.value = [
        saved,
        ...rows.value.filter((entry) => entry.attachmentId !== saved.attachmentId),
      ];
    }
    message.value = tAgent("已保存到私有存储", "Saved privately");
  });
}
function directory(event: Event) {
  const node = event.target as HTMLInputElement;
  if (node.files?.length) saveFiles(Array.from(node.files));
  node.value = "";
}
function fromMedia(file: File) {
  media.value = false;
  if (mediaType(file.name)) saveFiles([file]);
  else emit("add", file);
}
</script>
<template>
  <div class="library">
    <div class="tools">
      <strong>{{ tAgent("私有附件", "Private attachments") }}</strong>
      <button
        type="button"
        class="hw-icon"
        :aria-label="tAgent('关闭附件管理', 'Close attachment manager')"
        @click="emit('close')"
      >
        <X :size="15" />
      </button>
    </div>
    <div>
      {{
        tAgent(
          "当前账号与工作区可用 24 小时。选择文件夹只会保存文件。发送时模型才会收到草稿中的选区与文件名。",
          "Private to this account and workspace for 24 hours. Folders are stored only. Only the attached content and filenames go to the model on send.",
        )
      }}
    </div>
    <div class="tools">
      <input
        ref="folder"
        type="file"
        webkitdirectory
        multiple
        hidden
        :aria-label="tAgent('本地目录', 'Local folder')"
        @change="directory"
      />
      <button class="button" type="button" :disabled="busy" @click="folder?.click()">
        <FolderOpen :size="14" />{{ tAgent("保存文件夹", "Save folder") }}
      </button>
      <button
        v-if="canMedia"
        class="button"
        type="button"
        :disabled="busy"
        @click="
          initial = undefined;
          media = true;
        "
      >
        {{ tAgent("音视频与语音", "Media and voice") }}
      </button>
      <button v-if="job" class="button" type="button" @click="stop">
        {{ tAgent("停止", "Stop") }}
      </button>
      <button v-else class="button" type="button" :disabled="locked" @click="run(refresh)">
        {{ tAgent("刷新", "Refresh") }}
      </button>
    </div>
    <div v-if="message" role="status">{{ message }}</div>
    <select
      v-model="selected"
      :disabled="busy || !rows.length"
      :aria-label="tAgent('私有附件列表', 'Private attachments')"
      @change="confirm = false"
    >
      <option v-if="!rows.length" value="">{{ tAgent("暂无附件", "No attachments") }}</option>
      <option v-for="file in rows" :key="file.attachmentId" :value="file.attachmentId">
        {{ file.relativePath }} · {{ sizeLabel(file.size)
        }}{{ file.ready ? "" : tAgent(" · 未完成", " · Incomplete") }}
      </option>
    </select>
    <template v-if="row">
      <div>
        {{ tAgent("到期 ", "Expires ")
        }}{{ formatDesktopDateTime(row.expiresAt, { includeZoneLabel: false }) }}
      </div>
      <div v-if="confirm" class="tools">
        {{
          tAgent(
            "未发送的引用将失效，已发送内容无法收回。",
            "Unsent references will expire. Sent content cannot be recalled.",
          )
        }}
        <button class="button" type="button" :disabled="busy" @click="revoke(row.attachmentId)">
          {{ tAgent("确认撤销", "Revoke") }}
        </button>
        <button class="button" type="button" :disabled="busy" @click="confirm = false">
          {{ tAgent("保留", "Keep") }}
        </button>
      </div>
      <div v-else class="tools">
        <button
          v-if="canMedia && mediaType(row.relativePath)"
          class="button"
          type="button"
          :disabled="busy || !row.ready"
          @click="read(row, true)"
        >
          {{ tAgent("播放与选区", "Play and select") }}
        </button>
        <button
          v-else
          class="button"
          type="button"
          :disabled="busy || !row.ready || row.size > 4194304 || count >= 4"
          @click="emit('add', row)"
        >
          {{ tAgent("添加到草稿", "Attach to draft") }}
        </button>
        <button
          class="button"
          type="button"
          :disabled="busy || !row.ready"
          @click="read(row, false)"
        >
          {{ tAgent("下载原件", "Download original") }}
        </button>
        <button class="button" type="button" :disabled="busy" @click="confirm = true">
          {{ tAgent("撤销附件", "Revoke attachment") }}
        </button>
      </div>
    </template>
    <MediaExcerpt
      v-if="canMedia && media"
      :initial="initial"
      :draft="draftText ?? ''"
      :can-stage="count < 4"
      @cancel="media = false"
      @stage="fromMedia"
      @append="
        emit('draft', $event);
        emit('close');
      "
    />
  </div>
</template>
<style scoped>
.library {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 7px;
  padding: 6px;
  font-size: 12px;
  color: var(--text-muted);
  overflow-wrap: anywhere;
}
.library strong {
  color: var(--text-strong);
  margin-right: auto;
}
.library select {
  min-width: 0;
  width: 100%;
}
.tools {
  display: flex;
  flex-wrap: wrap;
  gap: 5px;
  align-items: center;
}
</style>
