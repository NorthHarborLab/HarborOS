<script setup lang="ts">
import { computed, ref, watch } from "vue";
import { FileText, RotateCw, X } from "lucide-vue-next";
import type { DesktopDevAttachmentTarget } from "@mistyberry/desktop-sdk";
import { tAgent } from "../agentLocale";
import { sizeLabel } from "../helpers/attachmentDraft";
import { type DraftAttachment, textDocumentTarget } from "../helpers/attachments";
import DocumentSelection from "./DocumentSelection.vue";

const props = defineProps<{ item: DraftAttachment; locked: boolean; expanded: boolean }>();
const emit = defineEmits<{
  remove: [];
  retry: [];
  invalidate: [];
  toggle: [];
  select: [target: DesktopDevAttachmentTarget];
}>();
const image = ref("");
const start = ref("");
const end = ref("");
const zoom = ref(false);
watch(
  () => props.item.image,
  (blob, _, cleanup) => {
    image.value = "";
    if (!blob) return;
    const url = URL.createObjectURL(blob);
    image.value = url;
    cleanup(() => URL.revokeObjectURL(url));
  },
  { immediate: true },
);
watch(
  () => props.item.target,
  (range) => {
    start.value = range?.startLine?.toString() ?? "";
    end.value = range?.endLine?.toString() ?? "";
  },
  { immediate: true },
);
const textTarget = computed(() =>
  textDocumentTarget(props.item.row?.attachmentId ?? "", start.value, end.value),
);
const status = computed(() => {
  const item = props.item;
  switch (item.phase) {
    case "upload":
      return tAgent("上传中 ", "Uploading ") + item.progress + "%";
    case "prepare":
      return tAgent("处理中…", "Preparing…");
    case "select":
      return tAgent("选择范围", "Select excerpt");
    case "failed":
      return tAgent("未能添加", "Failed");
    default: {
      const ref = item.preview?.reference;
      if (ref?.cells) return ref.section + " · " + ref.cells;
      if (ref?.startLine) {
        const unit =
          ref.kind === "pdf"
            ? tAgent("页 ", "Pages ")
            : ref.kind === "word"
              ? tAgent("段 ", "Paragraphs ")
              : "L";
        return unit + ref.startLine + "–" + ref.endLine;
      }
      return ref?.section || sizeLabel(item.size);
    }
  }
});
const expandable = computed(() => ["ready", "select"].includes(props.item.phase));
</script>

<template>
  <div class="attachment" :class="{ expanded }" :data-state="item.phase">
    <div class="card-head">
      <button
        class="file"
        :title="item.name"
        type="button"
        :disabled="!expandable"
        :aria-expanded="expanded"
        @click="emit('toggle')"
      >
        <img v-if="image" :src="image" alt="" class="thumb" />
        <span v-else class="thumb"><FileText :size="19" /></span>
        <span class="info">
          <span class="name dw-truncate">{{ item.name }}</span>
          <span class="detail dw-truncate" role="status">{{ status }}</span>
        </span>
      </button>
      <button
        v-if="item.phase === 'failed'"
        type="button"
        class="hw-icon"
        :aria-label="tAgent('重试 ', 'Retry ') + item.name"
        :disabled="locked"
        @click="emit('retry')"
      >
        <RotateCw :size="14" />
      </button>
      <button
        type="button"
        class="hw-icon"
        :aria-label="tAgent('移除 ', 'Remove ') + item.name"
        :disabled="locked"
        @click="emit('remove')"
      >
        <X :size="14" />
      </button>
      <span
        v-if="item.phase === 'upload'"
        class="meter"
        :style="{ width: item.progress + '%' }"
      ></span>
    </div>
    <div v-if="item.issue" class="issue" role="status">{{ item.issue }}</div>
    <div v-if="expanded && expandable && item.row" class="details">
      <button
        v-if="image"
        class="image"
        :class="{ zoom }"
        type="button"
        :aria-label="tAgent('切换原始尺寸', 'Toggle original size')"
        @click="zoom = !zoom"
      >
        <img :src="image" :alt="item.name" />
      </button>
      <template v-else>
        <DocumentSelection
          v-if="item.index"
          :index="item.index"
          :attachment-id="item.row.attachmentId"
          :busy="locked"
          :initial="item.target"
          :action="tAgent('应用范围', 'Apply range')"
          @invalidate="emit('invalidate')"
          @preview="emit('select', $event)"
        />
        <div v-else class="lines" @input="emit('invalidate')">
          <input
            v-model="start"
            :aria-label="tAgent('起始行', 'First line')"
            :placeholder="tAgent('起始行', 'First line')"
            inputmode="numeric"
            maxlength="7"
            :disabled="locked"
          />
          <input
            v-model="end"
            :aria-label="tAgent('结束行', 'Last line')"
            :placeholder="tAgent('结束行', 'Last line')"
            inputmode="numeric"
            maxlength="7"
            :disabled="locked"
          />
          <button
            type="button"
            class="button"
            :disabled="locked || !textTarget"
            @click="textTarget && emit('select', textTarget)"
          >
            {{ tAgent("应用范围", "Apply range") }}
          </button>
        </div>
        <pre v-if="item.preview" class="excerpt">{{ item.preview.content }}</pre>
      </template>
    </div>
  </div>
</template>
<style scoped>
.attachment {
  min-width: 0;
  max-width: 100%;
  width: 198px;
  border: 1px solid var(--border);
  border-radius: 10px;
  background: var(--surface);
  color: var(--text);
  overflow: hidden;
}
.attachment.expanded {
  width: 100%;
}
.attachment[data-state="failed"] {
  border-color: var(--danger);
}
.card-head,
.file,
.thumb,
.lines {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}
.card-head {
  position: relative;
  gap: 0;
  padding-right: 4px;
}
.file,
.image {
  padding: 6px;
  color: inherit;
  font: inherit;
  background: transparent;
  border: 0;
  text-align: left;
  border-radius: 8px;
  cursor: pointer;
}
.file {
  flex: 1;
  gap: 8px;
}
.file:hover:enabled,
.image:hover {
  background: var(--control-hover);
}
.file:disabled {
  opacity: 1;
  cursor: default;
}
.file:focus-visible,
.image:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.thumb {
  width: 36px;
  height: 36px;
  object-fit: cover;
  border-radius: 6px;
  flex: none;
  justify-content: center;
  background: var(--surface-muted);
  color: var(--accent-text);
}
.info {
  display: grid;
  min-width: 0;
  gap: 2px;
}
.name {
  font-weight: 500;
  font-size: 13px;
}
.detail {
  font-size: 12px;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}
.card-head .hw-icon {
  width: 24px;
  height: 26px;
  padding: 0;
  flex: none;
}
.meter {
  height: 2px;
  position: absolute;
  bottom: 0;
  left: 0;
  background: var(--accent);
}
.issue,
.details {
  padding: 0 8px 8px;
  font-size: 12px;
  overflow-wrap: anywhere;
}
.issue {
  color: var(--danger);
}
.lines {
  flex-wrap: wrap;
}
.lines input {
  flex: 1;
  width: 90px;
  min-width: 65px;
}
.excerpt {
  max-height: 140px;
  white-space: pre-wrap;
  font: 12px/1.5 var(--font-mono);
}
.image,
.excerpt {
  overflow: auto;
  width: 100%;
}
.image {
  max-height: 200px;
}
.image img {
  max-width: 100%;
  max-height: 180px;
  margin: auto;
  display: block;
  object-fit: contain;
}
.image.zoom img {
  max-height: none;
  max-width: none;
}
</style>
