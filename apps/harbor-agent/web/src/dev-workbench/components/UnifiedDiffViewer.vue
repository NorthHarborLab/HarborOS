<script setup lang="ts">
import { Copy, Maximize2 } from "lucide-vue-next";
import type {
  DesktopDevGitDiff,
  ParsedUnifiedDiff,
  SelectedDiffTarget,
} from "../definitions/types";

defineProps<{
  target: SelectedDiffTarget | null;
  diff: DesktopDevGitDiff | null;
  parsed: ParsedUnifiedDiff;
  loading: boolean;
  allowExpand?: boolean;
}>();

const emit = defineEmits<{
  expand: [];
  "copy-diff": [content: string];
}>();
</script>

<template>
  <div class="dw-diff-viewer" data-testid="unified-diff-viewer">
    <header class="dw-diff-header">
      <div class="dw-diff-title-group">
        <strong class="dw-mono dw-truncate">
          {{ target?.path ?? diff?.path ?? "未选择变更文件" }}
        </strong>
        <span v-if="target" class="dw-tag" :data-tone="target.staged ? 'success' : 'warning'">
          {{
            target.staged
              ? "已暂存 Staged"
              : target.section === "untracked"
                ? "新文件"
                : "工作树修改"
          }}
        </span>
      </div>
      <div class="dw-diff-toolbar">
        <span v-if="!parsed.isEmpty" class="dw-diff-stats dw-mono dw-num">
          <em class="dw-stat-add">+{{ parsed.additions }}</em>
          <em class="dw-stat-del">-{{ parsed.deletions }}</em>
        </span>
        <button
          v-if="diff?.diff"
          type="button"
          class="dw-icon-action"
          aria-label="复制 Unified Diff 补丁"
          @click="emit('copy-diff', diff.diff)"
        >
          <Copy :size="14" />
        </button>
        <button
          v-if="allowExpand && diff?.diff"
          type="button"
          class="dw-icon-action"
          aria-label="弹窗放大审阅 Diff"
          data-testid="expand-diff-modal-btn"
          @click="emit('expand')"
        >
          <Maximize2 :size="14" />
        </button>
      </div>
    </header>

    <div v-if="loading" class="dw-diff-placeholder" role="status">正在加载 Unified Diff…</div>
    <div v-else-if="!target" class="dw-diff-placeholder">
      点击上方任意变更文件查看行级 Unified Diff 审阅视图
    </div>
    <div v-else-if="parsed.isEmpty" class="dw-diff-placeholder">
      该文件暂无可展示的文本差异（可能为二进制文件或空文件）
    </div>
    <div v-else class="dw-diff-scroll">
      <div v-if="diff?.truncated" class="dw-diff-truncated-banner">
        差异内容较大，服务端已按安全阈值截断预览。
      </div>
      <table class="dw-diff-table dw-mono" aria-label="Unified Diff 代码行对比">
        <tbody>
          <tr
            v-for="line in parsed.lines"
            :key="line.index"
            class="dw-diff-row"
            :data-kind="line.kind"
          >
            <td class="dw-diff-ln dw-num">{{ line.oldLine ?? "" }}</td>
            <td class="dw-diff-ln dw-num">{{ line.newLine ?? "" }}</td>
            <td class="dw-diff-prefix">{{ line.prefix }}</td>
            <td class="dw-diff-code">{{ line.content }}</td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>
