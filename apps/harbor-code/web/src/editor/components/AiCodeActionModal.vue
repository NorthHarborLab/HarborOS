<script setup lang="ts">
import { copyTextToClipboard } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import {
  AlertCircle,
  Check,
  Copy,
  FileCode2,
  GitCompareArrows,
  Loader2,
  RefreshCw,
  Search,
  Sparkles,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, ref, useId, watch } from "vue";
import FileIcon from "../extensions/FileIcon.vue";
import MarkdownPreview from "../extensions/MarkdownPreview.vue";
import {
  t,
  assembleDocCommentReplacement,
  buildAiActionPrompts,
  computeUnifiedDiffLines,
  extractAllCodeBlocksFromMarkdown,
  extractCodeFromAiReply,
  type AiCodeActionDescriptor,
  type AiModalSession,
  type IdeAiInvokeFn,
  type ImplementationLocationItem,
  type UnifiedDiffLine,
} from "../helpers/ideActionsAndAi";
import { useEditorText } from "../workspace/layout";

const tr = useEditorText();
const refactorPresets = computed(() => [
  tr("简化分支结构并提升可读性", "Simplify branching for readability"),
  tr("提取独立辅助函数并消除重复逻辑", "Extract helpers and remove duplication"),
  tr("补充边界条件与空值防护", "Handle edge cases and nulls"),
  tr("优化循环与集合内存分配", "Optimize loops and collection allocations"),
]);

const props = defineProps<{
  open: boolean;
  session: AiModalSession | null;
  invokeAi?: IdeAiInvokeFn;
}>();

const emit = defineEmits<{
  close: [];
  "select-implementation": [item: ImplementationLocationItem];
  applied: [action: AiCodeActionDescriptor];
  notify: [payload: { kind: "success" | "error" | "info" | "warning"; message: string }];
}>();

const customInstruction = ref("");
const loading = ref(false);
const errorMessage = ref("");
const proposedText = ref("");
const explanationMarkdown = ref("");
const hasResult = ref(false);
const copiedBadge = ref<"all" | "code" | null>(null);

const listId = useId();
const instructionId = useId();
const implSearch = ref<HTMLInputElement>();
const implQuery = ref("");
const implHighlightedIndex = ref(0);
const implListRef = ref<HTMLElement>();
const instructionInputRef = ref<HTMLTextAreaElement>();

let activeAbortController: AbortController | null = null;
let generationSeq = 0;
let copiedTimer: ReturnType<typeof setTimeout> | null = null;

function cancelInFlight(): void {
  generationSeq++;
  if (activeAbortController) {
    activeAbortController.abort();
    activeAbortController = null;
  }
  loading.value = false;
}

const modalTitle = computed(() => {
  const s = props.session;
  if (!s) {
    return t("Harbor AI 智能动作", "Harbor AI actions");
  }
  if (s.kind === "implementations") {
    return t(
      `选择具体实现 — ${s.symbolName} (${s.items.length} 处)`,
      `Choose implementation — ${s.symbolName} (${s.items.length})`,
    );
  }
  return s.action.title;
});

const aiAction = computed<AiCodeActionDescriptor | null>(() =>
  props.session?.kind === "ai" ? props.session.action : null,
);

const isPatchMode = computed(() => {
  const action = aiAction.value;
  return Boolean(action && (action.mode === "replace" || action.mode === "insert"));
});

const diffLines = computed<UnifiedDiffLine[]>(() => {
  const action = aiAction.value;
  if (!action || !isPatchMode.value || !hasResult.value) {
    return [];
  }
  return computeUnifiedDiffLines(action.beforeText, proposedText.value);
});

const diffStats = computed(() => {
  let added = 0;
  let removed = 0;
  for (const row of diffLines.value) {
    if (row.kind === "add") added++;
    else if (row.kind === "remove") removed++;
  }
  return { added, removed, unchanged: added === 0 && removed === 0 };
});

const hasFencedCodeInExplanation = computed(() =>
  /```[\s\S]+?```/u.test(explanationMarkdown.value),
);

const filteredImplementations = computed<ImplementationLocationItem[]>(() => {
  if (props.session?.kind !== "implementations") {
    return [];
  }
  const q = implQuery.value.trim().toLowerCase();
  if (!q) {
    return props.session.items;
  }
  return props.session.items.filter(
    (item) =>
      item.relativePath.toLowerCase().includes(q) || (item.preview ?? "").toLowerCase().includes(q),
  );
});

function splitPathDisplay(relativePath: string): { fileName: string; directory: string } {
  const normalized = relativePath.replace(/\\/gu, "/");
  const idx = normalized.lastIndexOf("/");
  if (idx < 0) {
    return { fileName: normalized, directory: "" };
  }
  return {
    fileName: normalized.slice(idx + 1),
    directory: normalized.slice(0, idx),
  };
}

watch(
  [implHighlightedIndex, implQuery],
  ([idx]) => {
    implListRef.value?.children[idx]?.scrollIntoView?.({ block: "nearest" });
  },
  { flush: "post" },
);

watch(implQuery, () => {
  implHighlightedIndex.value = 0;
});

function handlePickerKey(event: KeyboardEvent) {
  if (event.isComposing || event.keyCode === 229) return;
  if (!["ArrowUp", "ArrowDown", "Enter"].includes(event.key)) return;
  event.preventDefault();
  event.stopPropagation();
  if (event.key === "Enter") {
    if (!event.repeat) confirmSelectedImplementation();
  } else {
    moveImplSelection(event.key === "ArrowDown" ? 1 : -1);
  }
}

function handleInstructionKey(event: KeyboardEvent) {
  if (event.isComposing || event.keyCode === 229 || !(event.ctrlKey || event.metaKey)) return;
  event.preventDefault();
  event.stopPropagation();
  if (!event.repeat) void startAiGeneration();
}

watch(customInstruction, () => {
  hasResult.value = false;
  errorMessage.value = "";
  copiedBadge.value = null;
});

async function startAiGeneration(): Promise<void> {
  const action = aiAction.value;
  if (!action || loading.value || !props.open) {
    return;
  }
  if (!props.invokeAi) {
    errorMessage.value = t(
      "当前宿主未注入 Harbor AI 推理执行器",
      "Harbor AI is unavailable in this editor",
    );
    return;
  }
  if (action.requiresInstruction && !customInstruction.value.trim()) {
    errorMessage.value = t("请输入重构指令后再开始生成", "Enter refactoring instructions first");
    return;
  }

  cancelInFlight();
  const seq = generationSeq;
  copiedBadge.value = null;
  const controller = new AbortController();
  activeAbortController = controller;

  loading.value = true;
  errorMessage.value = "";
  hasResult.value = false;
  proposedText.value = "";
  explanationMarkdown.value = "";

  const prompts = buildAiActionPrompts(action, customInstruction.value);
  try {
    const rawReply = await props.invokeAi({
      actionKind: action.actionKind,
      mode: action.mode,
      systemPrompt: prompts.systemPrompt,
      userPrompt: prompts.userPrompt,
      combinedPrompt: prompts.combinedPrompt,
      languageId: action.languageId,
      relativePath: action.relativePath,
      customInstruction: customInstruction.value.trim() || undefined,
      signal: controller.signal,
    });

    if (seq !== generationSeq || controller.signal.aborted) {
      return;
    }

    if (!rawReply.trim()) throw new Error(t("AI 未返回有效内容", "AI returned an empty response"));
    if (action.mode === "explain") {
      explanationMarkdown.value = rawReply.trim();
    } else if (action.actionKind === "generate-doc-comment") {
      proposedText.value = assembleDocCommentReplacement(action, rawReply);
    } else {
      proposedText.value = extractCodeFromAiReply(rawReply, action.beforeText);
    }
    if (isPatchMode.value && !proposedText.value.trim()) {
      throw new Error(t("AI 未返回有效代码", "AI returned no usable code"));
    }
    hasResult.value = true;
  } catch (err) {
    if (seq !== generationSeq || controller.signal.aborted) {
      return;
    }
    errorMessage.value =
      err instanceof Error
        ? err.message
        : t("Harbor AI 生成失败，请稍后重试", "Harbor AI generation failed. Try again.");
  } finally {
    if (seq === generationSeq) {
      loading.value = false;
      activeAbortController = null;
    }
  }
}

watch(
  () => [props.open, props.session] as const,
  async ([isOpen, session]) => {
    cancelInFlight();
    errorMessage.value = "";
    proposedText.value = "";
    explanationMarkdown.value = "";
    hasResult.value = false;
    copiedBadge.value = null;
    customInstruction.value = "";
    implQuery.value = "";
    implHighlightedIndex.value = 0;

    if (!isOpen || !session) {
      return;
    }
    if (session.kind === "ai" && !session.action.requiresInstruction) {
      void startAiGeneration();
      return;
    }
    await nextTick();
    if (!props.open || props.session !== session) return;
    const field = session.kind === "ai" ? instructionInputRef.value : implSearch.value;
    field?.focus({ preventScroll: true });
  },
  { immediate: true },
);

function handleCancelOrClose(): void {
  cancelInFlight();
  emit("close");
}

function applyProposedChanges(): void {
  if (props.session?.kind !== "ai" || !isPatchMode.value || !hasResult.value) {
    return;
  }
  const outcome = props.session.applyEdit(proposedText.value);
  if (!outcome.ok) {
    const msg = outcome.reason ?? t("无法应用更改", "Could not apply changes");
    errorMessage.value = msg;
    emit("notify", { kind: "error", message: msg });
    return;
  }
  emit("applied", props.session.action);
  emit("notify", {
    kind: "success",
    message: t(
      `已应用「${props.session.action.title}」（可按 Ctrl+Z 撤销）`,
      "Changes applied. Press Ctrl+Z to undo.",
    ),
  });
  emit("close");
}

async function copyContent(target: "all" | "code"): Promise<void> {
  let text = "";
  if (isPatchMode.value) {
    text = proposedText.value;
  } else if (target === "code") {
    text = extractAllCodeBlocksFromMarkdown(explanationMarkdown.value);
  } else {
    text = explanationMarkdown.value;
  }
  if (!text) {
    return;
  }
  const seq = generationSeq;
  const ok = await copyTextToClipboard(text).catch(() => false);
  if (seq !== generationSeq || !props.open || !hasResult.value) return;
  if (ok) {
    copiedBadge.value = target;
    if (copiedTimer) clearTimeout(copiedTimer);
    copiedTimer = setTimeout(() => {
      copiedBadge.value = null;
    }, 1800);
    emit("notify", { kind: "success", message: t("已复制到剪贴板", "Copied to clipboard") });
  } else {
    emit("notify", {
      kind: "error",
      message: t(
        "复制失败，当前浏览器上下文限制访问剪贴板",
        "Clipboard unavailable. Select and copy the text manually.",
      ),
    });
  }
}

function moveImplSelection(delta: number): void {
  const list = filteredImplementations.value;
  if (list.length === 0) return;
  implHighlightedIndex.value = (implHighlightedIndex.value + delta + list.length) % list.length;
}

function confirmSelectedImplementation(): void {
  const item = filteredImplementations.value[implHighlightedIndex.value];
  if (!item) return;
  emit("select-implementation", item);
  emit("close");
}

const confirmButtonText = computed(() => {
  if (props.session?.kind === "implementations") {
    return t("跳转实现", "Go to implementation");
  }
  if (isPatchMode.value) {
    if (!hasResult.value && aiAction.value?.requiresInstruction) {
      return t("开始生成", "Generate");
    }
    return t("应用修改", "Apply changes");
  }
  return t("关闭", "Close");
});

const isConfirmDisabled = computed(() => {
  if (!props.session) return true;
  if (props.session.kind === "implementations") {
    return filteredImplementations.value.length === 0;
  }
  if (loading.value) return true;
  if (isPatchMode.value) {
    if (!hasResult.value && props.session.action.requiresInstruction) {
      return !customInstruction.value.trim();
    }
    return !hasResult.value || diffStats.value.unchanged;
  }
  return false;
});

function handleModalConfirm(): void {
  if (!props.open || !props.session || isConfirmDisabled.value) return;
  if (props.session.kind === "implementations") {
    confirmSelectedImplementation();
    return;
  }
  if (isPatchMode.value) {
    if (!hasResult.value && props.session.action.requiresInstruction) {
      void startAiGeneration();
      return;
    }
    applyProposedChanges();
    return;
  }
  emit("close");
}

onBeforeUnmount(() => {
  cancelInFlight();
  if (copiedTimer) {
    clearTimeout(copiedTimer);
  }
});
</script>

<template>
  <FormModal
    class="hw-compact-modal cs-ai-action-modal"
    :open="props.open"
    :title="modalTitle"
    :confirm-text="confirmButtonText"
    :confirm-disabled="isConfirmDisabled"
    :show-reset="false"
    :maximizable="true"
    @cancel="handleCancelOrClose"
    @confirm="handleModalConfirm"
  >
    <!-- Mode E: Ctrl+Alt+B Multi-Implementation Picker -->
    <div v-if="props.session?.kind === 'implementations'" class="cs-ai-impl-container">
      <div class="cs-ai-search-box">
        <Search :size="14" class="cs-ai-search-icon" />
        <input
          ref="implSearch"
          v-model="implQuery"
          role="combobox"
          aria-autocomplete="list"
          :aria-controls="listId"
          :aria-expanded="filteredImplementations.length > 0"
          :aria-activedescendant="
            filteredImplementations.length ? listId + '-' + implHighlightedIndex : undefined
          "
          autocomplete="off"
          type="text"
          class="cs-ai-search-input"
          data-modal-title-field
          :placeholder="t('筛选实现文件路径或代码行…', 'Filter by path or code…')"
          :aria-label="t('筛选具体实现位置', 'Filter implementations')"
          @keydown="handlePickerKey"
        />
      </div>

      <div v-if="filteredImplementations.length === 0" class="cs-ai-empty-state" role="status">
        {{ t("未找到匹配筛选条件的具体实现位置。", "No matching implementations.") }}
      </div>

      <div
        v-show="filteredImplementations.length"
        :id="listId"
        ref="implListRef"
        class="cs-ai-impl-list"
        role="listbox"
        :aria-label="t('具体实现位置列表', 'Implementations')"
      >
        <button
          v-for="(item, index) in filteredImplementations"
          :key="`${item.relativePath}:${item.lineNumber}:${item.column}`"
          type="button"
          :id="listId + '-' + index"
          role="option"
          tabindex="-1"
          :title="item.relativePath"
          @mousedown.prevent
          :aria-selected="index === implHighlightedIndex"
          class="cs-ai-impl-row"
          :class="{ 'is-highlighted': index === implHighlightedIndex }"
          @click="
            implHighlightedIndex = index;
            confirmSelectedImplementation();
          "
        >
          <div class="cs-ai-impl-header">
            <FileIcon :path="item.relativePath">
              <FileCode2 :size="14" class="cs-ai-file-icon" />
            </FileIcon>
            <span class="cs-ai-impl-filename">{{
              splitPathDisplay(item.relativePath).fileName
            }}</span>
            <span v-if="splitPathDisplay(item.relativePath).directory" class="cs-ai-impl-dir">
              {{ splitPathDisplay(item.relativePath).directory }}
            </span>
            <span class="cs-ai-line-pill"> :{{ item.lineNumber }}:{{ item.column }} </span>
          </div>
          <code v-if="item.preview" class="cs-ai-impl-preview">{{ item.preview }}</code>
        </button>
      </div>
    </div>

    <!-- Modes A-D: Harbor AI Smart Code Actions -->
    <div v-else-if="aiAction" class="cs-ai-body">
      <!-- Context metadata bar -->
      <div class="cs-ai-meta-bar">
        <div class="cs-ai-meta-target">
          <Sparkles :size="14" class="cs-ai-sparkle-icon" />
          <code>{{ aiAction.relativePath }}</code>
          <span class="cs-ai-range-badge">
            {{ t("第", "L") }}{{ aiAction.targetRange.startLineNumber
            }}{{
              aiAction.targetRange.endLineNumber !== aiAction.targetRange.startLineNumber
                ? `–${aiAction.targetRange.endLineNumber}`
                : ""
            }}
            {{ t("行", "") }}
          </span>
        </div>

        <div class="cs-ai-meta-actions">
          <button
            v-if="!loading && (hasResult || !aiAction.requiresInstruction)"
            type="button"
            class="button cs-ai-mini-btn"
            :title="t('重新调用 AI 生成', 'Generate again')"
            @click="startAiGeneration"
          >
            <RefreshCw :size="13" />
            <span>{{ t("重新生成", "Retry") }}</span>
          </button>
          <button
            v-if="hasResult && !loading && !isPatchMode && hasFencedCodeInExplanation"
            type="button"
            class="button cs-ai-mini-btn"
            @click="copyContent('code')"
          >
            <Check v-if="copiedBadge === 'code'" :size="13" />
            <Copy v-else :size="13" />
            <span>{{
              copiedBadge === "code" ? t("已复制代码", "Code copied") : t("复制代码", "Copy code")
            }}</span>
          </button>
          <button
            v-if="hasResult && !loading"
            type="button"
            class="button cs-ai-mini-btn"
            @click="copyContent('all')"
          >
            <Check v-if="copiedBadge === 'all'" :size="13" />
            <Copy v-else :size="13" />
            <span>{{ copiedBadge === "all" ? t("已复制", "Copied") : t("复制", "Copy") }}</span>
          </button>
        </div>
      </div>

      <!-- Diagnostic summary pills when triggered on compiler/LSP diagnostics -->
      <div v-if="aiAction.diagnostics.length > 0" class="cs-ai-diag-list">
        <div
          v-for="(diag, idx) in aiAction.diagnostics"
          :key="idx"
          class="cs-ai-diag-item"
          :data-severity="diag.severity"
        >
          <AlertCircle :size="14" class="cs-ai-diag-icon" />
          <span v-if="diag.code" class="cs-ai-diag-code">{{ diag.code }}</span>
          <span class="cs-ai-diag-msg">{{ diag.message }}</span>
        </div>
      </div>

      <!-- (a) Custom instruction input for refactor-selection -->
      <div v-if="aiAction.requiresInstruction" class="cs-ai-instruction-panel">
        <label class="cs-ai-field-label" :for="instructionId">
          {{
            t(
              "重构指令（支持 Ctrl+Enter 立即生成）",
              "Refactoring instructions (Ctrl/⌘ + Enter to generate)",
            )
          }}
        </label>
        <div class="cs-ai-preset-row">
          <button
            v-for="preset in refactorPresets"
            :key="preset"
            type="button"
            class="cs-ai-preset-chip"
            :disabled="loading"
            @click="customInstruction = preset"
          >
            {{ preset }}
          </button>
        </div>
        <div class="cs-ai-instruction-row">
          <textarea
            :id="instructionId"
            ref="instructionInputRef"
            v-model="customInstruction"
            rows="2"
            class="cs-ai-instruction-input"
            data-modal-title-field
            :disabled="loading"
            :placeholder="
              t(
                '例如：提取公共校验函数、消除嵌套 if/else、改为异步流处理…',
                'For example, extract a validation helper or simplify nested branches…',
              )
            "
            @keydown.enter="handleInstructionKey"
          />
          <button
            type="button"
            class="button primary cs-ai-generate-btn"
            :disabled="loading || !customInstruction.trim()"
            @click="startAiGeneration"
          >
            <Sparkles :size="14" />
            <span>{{ hasResult ? t("更新生成", "Regenerate") : t("生成预览", "Preview") }}</span>
          </button>
        </div>
      </div>

      <!-- (b) Loading state with cancel -->
      <div v-if="loading" class="cs-ai-loading-box" role="status" aria-live="polite">
        <Loader2 :size="18" class="cs-ai-spinner" />
        <div class="cs-ai-loading-text">
          <strong>{{
            t("Harbor AI 正在分析代码上下文并生成结果…", "Harbor AI is generating a response…")
          }}</strong>
          <span>{{
            t(
              "仅发送当前目标区域与邻近只读上下文，不直接改动磁盘文件。",
              "The request includes the target and nearby context. Files stay unchanged.",
            )
          }}</span>
        </div>
        <button type="button" class="button cs-ai-mini-btn" @click="cancelInFlight">
          <X :size="14" />
          <span>{{ t("取消生成", "Cancel generation") }}</span>
        </button>
      </div>

      <!-- Error alert -->
      <div v-if="errorMessage" class="cs-ai-error-box" role="alert">
        <AlertCircle :size="15" />
        <span>{{ errorMessage }}</span>
      </div>

      <!-- (c) Unified Before/After Diff Preview -->
      <div v-if="hasResult && !loading && isPatchMode" class="cs-ai-diff-section">
        <div class="cs-ai-diff-header">
          <div class="cs-ai-diff-title">
            <GitCompareArrows :size="14" />
            <span>{{
              t(
                "差异预览 · 应用后可按 Ctrl+Z 撤销",
                "Review changes · Ctrl+Z to undo after applying",
              )
            }}</span>
          </div>
          <div class="cs-ai-diff-badges">
            <span v-if="diffStats.unchanged" class="cs-ai-stat-neutral">{{
              t("无文本差异", "No changes")
            }}</span>
            <template v-else>
              <span class="cs-ai-stat-add">+{{ diffStats.added }}</span>
              <span class="cs-ai-stat-del">-{{ diffStats.removed }}</span>
            </template>
          </div>
        </div>

        <div
          class="cs-ai-diff-viewport"
          tabindex="0"
          role="region"
          :aria-label="t('代码修改前后差异对比', 'Proposed changes')"
        >
          <div
            v-for="(row, idx) in diffLines"
            :key="idx"
            class="cs-ai-diff-line"
            :data-kind="row.kind"
          >
            <span class="cs-ai-diff-num">{{
              row.oldLineNumber === null
                ? ""
                : aiAction.targetRange.startLineNumber + row.oldLineNumber - 1
            }}</span>
            <span class="cs-ai-diff-num">{{
              row.newLineNumber === null
                ? ""
                : aiAction.targetRange.startLineNumber + row.newLineNumber - 1
            }}</span>
            <span class="cs-ai-diff-sign">{{
              row.kind === "add" ? "+" : row.kind === "remove" ? "-" : " "
            }}</span>
            <span class="cs-ai-diff-code">{{ row.text || " " }}</span>
          </div>
        </div>
      </div>

      <!-- (d) Explanation Markdown / Unit Test Code View -->
      <MarkdownPreview
        v-else-if="hasResult && !loading && !isPatchMode"
        class="cs-ai-explain-viewport"
        :source="explanationMarkdown"
        :aria-label="t('Harbor AI 分析结果', 'Harbor AI response')"
      />

      <!-- Initial preview of selected code before refactor instruction is submitted -->
      <div
        v-else-if="!loading && !hasResult && aiAction.requiresInstruction"
        class="cs-ai-source-preview"
      >
        <div class="cs-ai-source-caption">{{ t("待重构选中代码预览", "Selected code") }}</div>
        <pre class="cs-ai-source-pre" tabindex="0"><code>{{ aiAction.beforeText }}</code></pre>
      </div>
    </div>
  </FormModal>
</template>

<style scoped>
.cs-ai-action-modal.form-modal {
  width: min(860px, calc(100vw - 32px));
}
.cs-ai-action-modal.expanded {
  width: calc(100vw - 32px);
  height: calc(100dvh - 32px);
}
.cs-ai-action-modal :deep(.modal-title-content h2) {
  flex: 1;
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
}
.cs-ai-action-modal :deep(:focus-visible:not(.cs-ai-search-input)) {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.cs-ai-action-modal .cs-ai-explain-viewport {
  height: auto;
  padding: 14px 18px;
}
@media (prefers-reduced-motion: reduce) {
  .cs-ai-body .cs-ai-spinner {
    animation: none;
  }
}

.cs-ai-body,
.cs-ai-impl-container {
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-width: 0;
  font: 13px/1.5 var(--font-sans);
  color: var(--text);
}

.cs-ai-meta-bar {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 6px 10px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.cs-ai-meta-target {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.cs-ai-meta-target code {
  font: 12px/1.4 var(--font-mono);
  color: var(--text-strong);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cs-ai-sparkle-icon {
  color: var(--accent);
  flex: none;
}

.cs-ai-range-badge,
.cs-ai-line-pill {
  padding: 1px 7px;
  font: 11px/1.5 var(--font-mono);
  font-variant-numeric: tabular-nums;
  color: var(--accent-text);
  background: var(--accent-soft);
  border: 1px solid var(--accent-border);
  border-radius: 999px;
  white-space: nowrap;
}

.cs-ai-meta-actions {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 6px;
}

.cs-ai-mini-btn {
  min-height: 26px;
  height: 26px;
  padding: 0 9px;
  font-size: 12px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}

.cs-ai-mini-btn:hover:not(:disabled) {
  background: var(--control-hover);
}

.cs-ai-diag-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.cs-ai-diag-item {
  display: flex;
  align-items: flex-start;
  gap: 6px;
  padding: 6px 10px;
  font-size: 12px;
  background: var(--warning-soft);
  color: var(--text-strong);
  border: 1px solid color-mix(in srgb, var(--warning) 35%, var(--border));
  border-radius: 6px;
}

.cs-ai-diag-item[data-severity="error"] {
  background: var(--danger-soft);
  border-color: color-mix(in srgb, var(--danger) 36%, var(--border));
}

.cs-ai-diag-item[data-severity="error"] .cs-ai-diag-icon {
  color: var(--danger);
}

.cs-ai-diag-icon {
  flex: none;
  margin-top: 2px;
  color: var(--warning);
}

.cs-ai-diag-code {
  font: 600 11px/1.5 var(--font-mono);
  padding: 0 5px;
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 4px;
}

.cs-ai-diag-msg {
  word-break: break-word;
}

.cs-ai-instruction-panel {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.cs-ai-field-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-strong);
}

.cs-ai-preset-row {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.cs-ai-preset-chip {
  padding: 3px 9px;
  font: 12px/1.4 var(--font-sans);
  color: var(--text-muted);
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 999px;
  cursor: pointer;
}

.cs-ai-preset-chip:hover:not(:disabled) {
  color: var(--accent-text);
  background: var(--accent-soft);
  border-color: var(--accent-border);
}

.cs-ai-instruction-row {
  display: flex;
  align-items: stretch;
  gap: 8px;
}

.cs-ai-instruction-input {
  flex: 1;
  min-width: 0;
  padding: 7px 10px;
  font: 13px/1.45 var(--font-sans);
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  resize: vertical;
}

.cs-ai-generate-btn {
  background: var(--accent);
  color: var(--on-accent);
  flex: none;
  align-self: flex-end;
  height: 34px;
  padding: 0 14px;
  border: 1px solid var(--accent);
  border-radius: 6px;
}

.cs-ai-loading-box {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 12px 14px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.cs-ai-spinner {
  flex: none;
  color: var(--accent);
  animation: cs-ai-spin 0.9s linear infinite;
}

@keyframes cs-ai-spin {
  to {
    transform: rotate(360deg);
  }
}

.cs-ai-loading-text {
  display: flex;
  flex-direction: column;
  gap: 2px;
  margin-right: auto;
  min-width: 0;
}

.cs-ai-loading-text strong {
  font-size: 13px;
  color: var(--text-strong);
}

.cs-ai-loading-text span {
  font-size: 12px;
  color: var(--text-muted);
}

.cs-ai-error-box {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 12px;
  color: var(--danger);
  background: var(--danger-soft);
  border: 1px solid color-mix(in srgb, var(--danger) 36%, var(--border));
  border-radius: 6px;
}

.cs-ai-diff-section {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow: hidden;
  background: var(--surface);
}

.cs-ai-diff-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 7px 10px;
  font-size: 12px;
  color: var(--text-muted);
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.cs-ai-diff-title {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}

.cs-ai-diff-badges {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font: 600 12px/1.4 var(--font-mono);
  font-variant-numeric: tabular-nums;
}

.cs-ai-stat-add {
  color: var(--success);
}

.cs-ai-stat-del {
  color: var(--danger);
}

.cs-ai-stat-neutral {
  color: var(--text-muted);
}

.cs-ai-diff-viewport {
  max-height: min(440px, 52vh);
  user-select: text;
  tab-size: 4;
  overflow: auto;
  font: 12.5px/1.55 var(--font-mono);
  font-variant-numeric: tabular-nums;
}

.cs-ai-diff-line {
  display: grid;
  grid-template-columns: 7ch 7ch 3ch 1fr;
  align-items: baseline;
  min-width: max-content;
  padding: 0 8px 0 0;
}

.cs-ai-diff-line[data-kind="add"] {
  background: var(--success-soft);
}

.cs-ai-diff-line[data-kind="remove"] {
  background: var(--danger-soft);
}

.cs-ai-diff-num {
  padding: 0 6px;
  text-align: right;
  color: var(--text-subtle);
  user-select: none;
}

.cs-ai-diff-sign {
  text-align: center;
  font-weight: 700;
  user-select: none;
}

.cs-ai-diff-line[data-kind="add"] .cs-ai-diff-sign {
  color: var(--success);
}

.cs-ai-diff-line[data-kind="remove"] .cs-ai-diff-sign {
  color: var(--danger);
}

.cs-ai-diff-code {
  white-space: pre;
  color: var(--text-strong);
}

.cs-ai-explain-viewport {
  max-height: min(460px, 56vh);
  overflow: auto;
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.cs-ai-source-preview {
  display: flex;
  flex-direction: column;
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow: hidden;
}

.cs-ai-source-caption {
  padding: 5px 10px;
  font-size: 12px;
  color: var(--text-muted);
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.cs-ai-source-pre {
  margin: 0;
  padding: 10px 12px;
  max-height: 220px;
  overflow: auto;
  font: 12.5px/1.5 var(--font-mono);
  background: var(--surface);
  color: var(--text);
}

/* Implementation picker styles */
.cs-ai-search-box {
  display: flex;
  align-items: center;
  gap: 8px;
  height: 34px;
  padding: 0 10px;
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 6px;
}

.cs-ai-search-box:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}

.cs-ai-search-icon {
  flex: none;
  color: var(--text-muted);
}

.cs-ai-search-input {
  flex: 1;
  min-width: 0;
  border: none;
  outline: none;
  background: transparent;
  font: 13px/1.4 var(--font-sans);
  color: var(--text);
}

.cs-ai-empty-state {
  padding: 24px 12px;
  text-align: center;
  color: var(--text-muted);
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.cs-ai-impl-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
  max-height: min(400px, 52vh);
  overflow: auto;
}

.cs-ai-impl-row {
  flex: none;
  display: flex;
  flex-direction: column;
  align-items: stretch;
  gap: 4px;
  padding: 8px 10px;
  text-align: left;
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
}

.cs-ai-impl-row.is-highlighted,
.cs-ai-impl-row:hover {
  background: var(--accent-soft);
  border-color: var(--accent-border);
}

.cs-ai-impl-header {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}

.cs-ai-file-icon {
  flex: none;
  color: var(--accent);
}

.cs-ai-impl-filename {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-weight: 600;
  color: var(--text-strong);
  white-space: nowrap;
}

.cs-ai-impl-dir {
  margin-right: auto;
  font-size: 12px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cs-ai-impl-preview {
  margin-left: 20px;
  font: 12px/1.45 var(--font-mono);
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
</style>
