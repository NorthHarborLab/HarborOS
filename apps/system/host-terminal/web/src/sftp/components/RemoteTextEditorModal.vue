<script setup lang="ts">
import { EmptyState, useAppFeedback } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { RefreshCw } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { client } from "../../api";
import { operationMessage } from "../../operationMessages";
import { MAX_INLINE_TEXT_BYTES } from "../definitions/constants";
import { formatBytes } from "../helpers";

const feedback = useAppFeedback(client);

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

watch(exceedsSizeLimit, (exceeded, previous) => {
  if (exceeded && !previous && props.open) {
    void feedback.tip.warning(operationMessage("editorExceedsLimit"));
  }
});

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
  if (exceedsSizeLimit.value) {
    void feedback.tip.warning(operationMessage("editorExceedsLimit"));
    return;
  }
  if (readOnlyBlocked.value || props.saving) return;
  emit("save", {
    content: draftContent.value,
    expectedEtag: props.etag,
  });
}

function handleForceOverwrite(): void {
  if (exceedsSizeLimit.value) {
    void feedback.tip.warning(operationMessage("editorExceedsLimit"));
    return;
  }
  if (readOnlyBlocked.value || props.saving) return;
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

      <div v-if="conflictDetected" class="rf-conflict-card">
        <div class="rf-conflict-body">
          <span>{{ operationMessage("editorConflictDesc") }}</span>
          <div class="rf-conflict-actions">
            <button
              type="button"
              class="button rf-compact-btn"
              :disabled="loading || saving"
              @click="emit('reload')"
            >
              {{ operationMessage("editorReloadRemoteAction") }}
            </button>
            <button
              type="button"
              class="button rf-compact-btn rf-danger-soft-btn"
              :disabled="loading || saving || exceedsSizeLimit"
              @click="handleForceOverwrite"
            >
              {{ operationMessage("editorForceOverwriteAction") }}
            </button>
          </div>
        </div>
      </div>

      <div v-if="loading" class="rf-editor-loading" role="status">
        正在通过 SSH.NET SFTP 读取远程文件内容…
      </div>
      <div v-else-if="loadError" class="rf-editor-state">
        <EmptyState
          compact
          icon="lucide:file-warning"
          :title="operationMessage('editorLoadErrorTitle')"
          :description="loadError"
        >
          <template #action>
            <button type="button" class="button rf-compact-btn" @click="emit('reload')">
              <RefreshCw :size="14" />
              <span>{{ operationMessage("sftpRetryAction") }}</span>
            </button>
          </template>
        </EmptyState>
      </div>
      <div v-else-if="isBinary" class="rf-editor-state">
        <EmptyState
          compact
          icon="lucide:file-code"
          :title="operationMessage('editorBinaryTitle')"
          :description="operationMessage('editorBinaryDesc')"
        />
      </div>
      <div v-else-if="isTooLarge" class="rf-editor-state">
        <EmptyState
          compact
          icon="lucide:file-archive"
          :title="operationMessage('editorTooLargeTitle')"
          :description="operationMessage('editorTooLargeDesc', formatBytes(sizeBytes))"
        />
      </div>
      <textarea
        v-else
        v-model="draftContent"
        class="rf-editor-textarea rf-mono"
        spellcheck="false"
        :readonly="!canWrite || saving"
        aria-label="远程文本文件编辑器"
      />
    </div>
  </FormModal>
</template>
