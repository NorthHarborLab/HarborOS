<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Copy, FileCode2, GitCommitHorizontal, User } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type {
  DesktopDevGitCommitDetail,
  DesktopDevGitDiff,
  SelectedDiffTarget,
} from "../definitions/types";
import { parseUnifiedDiff } from "../helpers/diffParser";
import { filterParsedDiffByFile } from "../helpers/gitSyncAndIntent";
import { formatShortTime, shortSha } from "../helpers/validationAndState";
import UnifiedDiffViewer from "./UnifiedDiffViewer.vue";

const props = defineProps<{
  open: boolean;
  detail: DesktopDevGitCommitDetail | null;
  loading: boolean;
}>();

const emit = defineEmits<{
  close: [];
  "copy-hash": [hash: string];
  "copy-diff": [diff: string];
  "edit-file": [filePath: string];
}>();

const selectedFileFilter = ref<string | null>(null);

watch(
  () => props.detail?.hash,
  () => {
    selectedFileFilter.value = null;
  },
);

const fullParsedDiff = computed(() => parseUnifiedDiff(props.detail?.diff ?? ""));

const filteredParsedDiff = computed(() =>
  filterParsedDiffByFile(fullParsedDiff.value, selectedFileFilter.value),
);

const syntheticDiff = computed<DesktopDevGitDiff | null>(() => {
  if (!props.detail) return null;
  return {
    path:
      selectedFileFilter.value ??
      `${props.detail.shortHash} (${props.detail.filesChanged.length} 个文件)`,
    staged: true,
    diff: props.detail.diff,
    truncated: props.detail.truncated,
  };
});

const syntheticTarget = computed<SelectedDiffTarget | null>(() => {
  if (!props.detail) return null;
  return {
    path:
      selectedFileFilter.value ??
      `${props.detail.shortHash} · 全部变更文件 (${props.detail.filesChanged.length})`,
    staged: true,
    section: "staged",
  };
});
</script>

<template>
  <FormModal
    class="dw-diff-modal"
    :open="open"
    :title="detail ? `提交详情审阅 · ${detail.shortHash} · ${detail.subject}` : '提交详情审阅'"
    :show-reset="false"
    confirm-text="关闭"
    @cancel="emit('close')"
    @confirm="emit('close')"
  >
    <div v-if="loading && !detail" class="dw-pane-empty" role="status">
      正在加载该次提交的元数据与 Unified Diff…
    </div>
    <div v-else-if="detail" class="dw-commit-detail-layout">
      <!-- 顶部提交元信息卡片 -->
      <section class="dw-commit-detail-meta">
        <div class="dw-commit-detail-top">
          <span class="dw-git-branch-badge dw-mono">
            <GitCommitHorizontal :size="14" />
            <strong>{{ detail.hash }}</strong>
          </span>
          <button type="button" class="dw-mini-btn" @click="emit('copy-hash', detail.hash)">
            <Copy :size="14" />
            <span>复制 SHA</span>
          </button>
          <span v-if="detail.parents.length > 0" class="dw-muted dw-mono">
            父提交:
            {{ detail.parents.map((p) => shortSha(p)).join(", ") }}
          </span>
          <span class="dw-spacer" />
          <span class="dw-muted">
            <User :size="12" />
            {{ detail.authorName }} &lt;{{ detail.authorEmail }}&gt; ·
            <time class="dw-num">{{ formatShortTime(detail.committedAt) }}</time>
          </span>
        </div>

        <strong class="dw-commit-detail-subject">{{ detail.subject }}</strong>
        <pre v-if="detail.body?.trim()" class="dw-commit-detail-body">{{ detail.body.trim() }}</pre>
      </section>

      <!-- 下方左右分栏：左侧变更文件清单 + 右侧复用 UnifiedDiffViewer -->
      <div class="dw-commit-detail-split">
        <aside class="dw-commit-files-sidebar" aria-label="本次提交变更文件清单">
          <div class="dw-git-group-head">
            <span>变更文件</span>
            <em class="dw-count-badge dw-num">{{ detail.filesChanged.length }}</em>
          </div>
          <div class="dw-commit-files-list">
            <button
              type="button"
              class="dw-commit-file-filter"
              :class="{ active: selectedFileFilter === null }"
              @click="selectedFileFilter = null"
            >
              <FileCode2 :size="14" />
              <span>全部文件 ({{ detail.filesChanged.length }})</span>
            </button>
            <div
              v-for="filePath in detail.filesChanged"
              :key="filePath"
              class="dw-commit-file-row"
              :class="{ active: selectedFileFilter === filePath }"
            >
              <button
                type="button"
                class="dw-commit-file-btn dw-mono dw-truncate"
                :aria-description="filePath"
                @click="selectedFileFilter = filePath"
              >
                {{ filePath }}
              </button>
              <button
                type="button"
                class="table-row-action"
                :aria-description="`在 MistyBerry Code 中打开当前工作区的 ${filePath}`"
                @click.stop="emit('edit-file', filePath)"
              >
                编辑
              </button>
            </div>
          </div>
        </aside>

        <div class="dw-commit-diff-main">
          <UnifiedDiffViewer
            :target="syntheticTarget"
            :diff="syntheticDiff"
            :parsed="filteredParsedDiff"
            :loading="loading"
            :allow-expand="false"
            @copy-diff="emit('copy-diff', $event)"
          />
        </div>
      </div>
    </div>
  </FormModal>
</template>
