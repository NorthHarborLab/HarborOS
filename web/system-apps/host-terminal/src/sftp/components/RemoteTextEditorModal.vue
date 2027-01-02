<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { AlertTriangle, RefreshCw } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { MAX_INLINE_TEXT_BYTES } from "../definitions/constants";
import { formatBytes } from "../helpers";

const props = defineProps<{
  open: boolean;
  filePath: string;
  loading: boolean;
  saving: boolean;
  canWrite: boolean;
  initialContent: string;
  etag: string | null;
  sizeBytes: number;
  isBinary: boolean;
  isTooLarge: boolean;
  conflictDetected: boolean;
  loadError: string;
}>();

const emit = defineEmits<{
  cancel: [];
  reload: [];
  save: [payload: { content: string; expectedEtag: string | null }];
}>();

const draftContent = ref("");

watch(
  () => [props.open, props.initialContent, props.etag] as const,
  ([isOpen, content]) => {
    if (isOpen) {
      draftContent.value = content;
    }
  },
  { immediate: true },
);

const utf8ByteLength = computed(() => new TextEncoder().encode(draftContent.value).byteLength);

const exceedsSizeLimit = computed(() => utf8ByteLength.value > MAX_INLINE_TEXT_BYTES);

const readOnlyBlocked = computed(
  () =>
    !props.canWrite ||
    props.loading ||
    Boolean(props.loadError) ||
    props.isBinary ||
    props.isTooLarge,
);

const isDirty = computed(() => draftContent.value !== props.initialContent);

function resetDraft(): void {
  draftContent.value = props.initialContent;
}

function handleSave(): void {
  if (readOnlyBlocked.value || exceedsSizeLimit.value || props.saving) return;
  emit("save", {
    content: draftContent.value,
    expectedEtag: props.etag,
  });
}

function handleForceOverwrite(): void {
  if (readOnlyBlocked.value || exceedsSizeLimit.value || props.saving) return;
  emit("save", {
    content: draftContent.value,
    expectedEtag: null,
  });
}
</script>

<template>
  <FormModal
    :open="open"
    :title="canWrite ? '在线编辑远程文本文件' : '查看远程文本文件（只读）'"
    :busy="saving"
    :maximizable="true"
    :show-reset="canWrite && !readOnlyBlocked"
    :confirm-disabled="readOnlyBlocked || exceedsSizeLimit"
    :confirm-text="canWrite ? '保存至远程主机' : '只读模式'"
    busy-text="正在写入并校验 ETag…"
    @cancel="emit('cancel')"
    @reset="resetDraft"
    @confirm="handleSave"
  >
    <div class="rf-editor-modal">
      <div class="rf-editor-meta">
        <code class="rf-editor-path rf-mono">{{ filePath }}</code>
        <div class="rf-editor-badges">
          <span class="rf-pill rf-num" :data-tone="exceedsSizeLimit ? 'danger' : 'neutral'">
            {{ formatBytes(utf8ByteLength) }} / 2.00 MiB
          </span>
          <span v-if="etag" class="rf-pill rf-mono" data-tone="info">
            ETag {{ etag.slice(0, 12) }}
          </span>
          <span v-if="isDirty" class="rf-pill" data-tone="warning">未保存修改</span>
          <button
            type="button"
            class="button rf-compact-btn"
            :disabled="loading || saving"
            @click="emit('reload')"
          >
            <RefreshCw :size="14" />
            <span>重新读取</span>
          </button>
        </div>
      </div>

      <div v-if="conflictDetected" class="rf-alert-banner" data-tone="danger" role="alert">
        <AlertTriangle :size="16" />
        <div class="rf-conflict-body">
          <span>
            检测到并发修改冲突（409 ETag
            不匹配）：远程文件已被其他会话更新。您可以重新读取远端最新内容，或强制覆盖远端文件。
          </span>
          <div class="rf-conflict-actions">
            <button
              type="button"
              class="button rf-compact-btn"
              :disabled="loading || saving"
              @click="emit('reload')"
            >
              重新读取远端版本
            </button>
            <button
              type="button"
              class="button rf-compact-btn rf-danger-soft-btn"
              :disabled="loading || saving || exceedsSizeLimit"
              @click="handleForceOverwrite"
            >
              忽略 ETag 强制覆盖
            </button>
          </div>
        </div>
      </div>

      <div v-if="loadError" class="rf-alert-banner" data-tone="danger" role="alert">
        <AlertTriangle :size="16" />
        <span>{{ loadError }}</span>
      </div>
      <div v-else-if="isBinary" class="rf-alert-banner" data-tone="warning" role="alert">
        <AlertTriangle :size="16" />
        <span>检测到二进制文件内容，为防止编码损坏已禁止在线文本编辑，请下载至本机处理。</span>
      </div>
      <div v-else-if="isTooLarge" class="rf-alert-banner" data-tone="warning" role="alert">
        <AlertTriangle :size="16" />
        <span>
          远程文件大小（{{ formatBytes(sizeBytes) }}）超过 2 MiB
          在线编辑限制，请使用“传回本机”断点续传后在本地编辑器打开。
        </span>
      </div>
      <div v-else-if="exceedsSizeLimit" class="rf-alert-banner" data-tone="danger" role="alert">
        <AlertTriangle :size="16" />
        <span>当前编辑内容已超过 2 MiB 在线写入上限，请精简内容后再保存。</span>
      </div>

      <div v-if="loading" class="rf-editor-loading" role="status">
        正在通过 SSH.NET SFTP 读取远程文件内容…
      </div>
      <textarea
        v-else-if="!loadError && !isBinary && !isTooLarge"
        v-model="draftContent"
        class="rf-editor-textarea rf-mono"
        spellcheck="false"
        :readonly="!canWrite || saving"
        aria-label="远程文本文件编辑器"
      />
    </div>
  </FormModal>
</template>
