<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from "vue";
import { X } from "lucide-vue-next";
import type {
  DesktopDevAttachment,
  DesktopDevAttachmentTarget,
  DesktopDevEngineKind,
} from "@mistyberry/desktop-sdk";
import { tAgent } from "../agentLocale";
import {
  attachmentTransfer,
  checkAttachments,
  type AttachmentApi,
  type DraftAttachment,
} from "../helpers/attachments";
import { newAttachment, prepareAttachment } from "../helpers/attachmentDraft";
import AttachmentCard from "./AttachmentCard.vue";
import AttachmentLibrary from "./AttachmentLibrary.vue";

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
const emit = defineEmits<{
  draft: [text: string];
  change: [items: DraftAttachment[]];
  focus: [];
}>();
const local = ref<HTMLInputElement>();
const library = ref(false);
const expanded = ref<number>();
const notice = ref("");
const jobs = new Map<DraftAttachment, AbortController>();
const issue = computed(() =>
  checkAttachments(props.existing, props.destination, props.model, props.inputs, props.characters),
);
const summary = computed(() =>
  props.existing.every((item) => item.phase === "ready") ? issue.value : "",
);

function stop(item: DraftAttachment) {
  const job = jobs.get(item);
  if (!job) return;
  job.abort();
  jobs.delete(item);
  if (item.phase === "upload" || item.phase === "prepare") {
    item.phase = "failed";
    item.issue = tAgent("已暂停，可续传", "Paused. Retry to resume.");
  }
}
function reset() {
  for (const item of jobs.keys()) stop(item);
  library.value = false;
  notice.value = "";
  expanded.value = undefined;
}
watch([() => props.workspaceId, () => props.api], reset, { flush: "sync" });
watch(
  () => props.existing,
  (items) => {
    for (const item of jobs.keys()) if (!items.includes(item)) stop(item);
    if (!items.length) reset();
  },
);
watch(
  () => props.model,
  (model) => {
    if (!model) return;
    for (const item of props.existing)
      if (!item.model && item.destination === props.destination) item.model = model;
  },
  { immediate: true },
);
onBeforeUnmount(reset);

async function run(item: DraftAttachment, target?: DesktopDevAttachmentTarget) {
  if (props.locked || jobs.has(item)) return;
  const controller = new AbortController();
  jobs.set(item, controller);
  try {
    await prepareAttachment(item, props.api, props.workspaceId, controller.signal, target);
    if (controller.signal.aborted) return;
    if (item.phase === "select" && expanded.value === undefined) expanded.value = item.key;
    if (item.phase === "ready" && expanded.value === item.key) expanded.value = undefined;
  } finally {
    if (jobs.get(item) === controller) jobs.delete(item);
  }
}

function add(files: (File | DesktopDevAttachment)[]) {
  if (!files.length || props.locked) return;
  if (files.length + props.existing.length > 4) {
    notice.value = tAgent(
      "每轮最多 4 项附件，本次选择未添加",
      "Limit of 4 per turn. No new files were added.",
    );
    return;
  }
  notice.value = "";
  library.value = false;
  const items = files.map((file) => newAttachment(file, props.destination, props.model ?? ""));
  emit("change", [...props.existing, ...items]);
  for (const item of items) void run(item);
  void nextTick(() => emit("focus"));
}
function pick(event: Event) {
  const node = event.target as HTMLInputElement;
  add(Array.from(node.files ?? []));
  node.value = "";
}
function receive(event: ClipboardEvent | DragEvent) {
  const transfer = attachmentTransfer(event);
  if (!transfer || props.locked) return;
  if (Array.from(transfer.items ?? []).some((item) => item.webkitGetAsEntry?.()?.isDirectory)) {
    notice.value = tAgent("请在附件管理中选择文件夹", "Choose a folder in Manage attachments");
    return;
  }
  add(Array.from(transfer.files));
}
function remove(items: DraftAttachment[]) {
  if (props.locked) return;
  for (const item of items) {
    stop(item);
    if (expanded.value === item.key) expanded.value = undefined;
  }
  notice.value = "";
  emit(
    "change",
    props.existing.filter((item) => !items.includes(item)),
  );
}
function invalidate(item: DraftAttachment) {
  if (item.phase !== "ready") return;
  item.preview = undefined;
  item.phase = "select";
}
function choose() {
  if (!props.locked) local.value?.click();
}
function toggleLibrary() {
  if (!props.locked) library.value = !library.value;
}
defineExpose({ add, receive, choose, toggleLibrary, library, issue });
</script>

<template>
  <input
    ref="local"
    type="file"
    hidden
    multiple
    :aria-label="tAgent('本地文件', 'Local files')"
    @change="pick"
  />
  <section
    v-if="existing.length || notice || library"
    class="dw-attachment-tray"
    :aria-label="tAgent('本轮附件', 'Attachments for this turn')"
  >
    <AttachmentLibrary
      v-if="library"
      :api="api"
      :workspace-id="workspaceId"
      :locked="locked"
      :can-media="canMedia"
      :draft-text="draftText"
      :count="existing.length"
      @draft="emit('draft', $event)"
      @add="add([$event])"
      @close="library = false"
      @revoked="remove(existing.filter((entry) => entry.row?.attachmentId === $event))"
    />
    <div v-if="existing.length" class="attachment-list">
      <AttachmentCard
        v-for="item in existing"
        :key="item.key"
        :item="item"
        :locked="locked"
        :expanded="expanded === item.key"
        @toggle="expanded = expanded === item.key ? undefined : item.key"
        @remove="remove([item])"
        @retry="run(item, item.target)"
        @select="run(item, $event)"
        @invalidate="invalidate(item)"
      />
    </div>
    <div v-if="notice || summary" role="status" class="attachment-notice">
      {{ notice || summary }}
      <button
        v-if="notice"
        class="hw-icon"
        type="button"
        :aria-label="tAgent('关闭提示', 'Dismiss')"
        @click="notice = ''"
      >
        <X :size="14" />
      </button>
    </div>
  </section>
</template>

<style scoped>
.dw-attachment-tray {
  padding: 3px;
  max-height: min(38vh, 310px);
  overflow: auto;
  flex: none;
  min-width: 0;
  scrollbar-width: thin;
}
.attachment-list {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
  align-items: flex-start;
}
.attachment-notice {
  display: flex;
  align-items: center;
  gap: 4px;
  font-size: 12px;
  color: var(--danger);
  overflow-wrap: anywhere;
}
</style>
