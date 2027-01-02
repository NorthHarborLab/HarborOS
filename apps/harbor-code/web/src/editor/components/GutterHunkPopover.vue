<script setup lang="ts">
import { copyTextToClipboard } from "@mistyberry/desktop-sdk/ui/clipboard";
import { Check, ChevronDown, ChevronUp, Copy, RotateCcw, X } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import {
  computeHunkPopoverPosition,
  hunkPopoverKeyAction,
  type GitDiffHunk,
} from "../helpers/editorEnhancements";
import { useEditorText } from "../workspace/layout";

const props = withDefaults(
  defineProps<{
    visible: boolean;
    hunk: GitDiffHunk | null;
    hunkIndex?: number;
    totalHunks?: number;
    anchor?: { x: number; y: number; lineNumber?: number } | null;
    readOnly?: boolean;
  }>(),
  {
    hunkIndex: 0,
    totalHunks: 1,
    anchor: null,
    readOnly: false,
  },
);

const emit = defineEmits<{
  close: [];
  rollback: [hunk: GitDiffHunk];
  navigate: [direction: "prev" | "next"];
  error: [message: string];
}>();

const t = useEditorText();
const popoverRef = ref<HTMLElement | null>(null);
const copied = ref(false);
const posLeft = ref(24);
const posTop = ref(24);
let copyResetTimer: ReturnType<typeof setTimeout> | null = null;

const badgeLabel = computed(() => {
  const hunk = props.hunk;
  if (!hunk) {
    return "";
  }
  if (hunk.kind === "added") {
    return t(`新增 ${hunk.newLines.length} 行`, `Added ${hunk.newLines.length} lines`);
  }
  if (hunk.kind === "deleted") {
    return t(`删除 ${hunk.oldLines.length} 行`, `Deleted ${hunk.oldLines.length} lines`);
  }
  return t("修改", "Modified");
});

const rangeSummary = computed(() => {
  const hunk = props.hunk;
  if (!hunk) {
    return "";
  }
  if (hunk.kind === "added") {
    return hunk.newStartLine === hunk.newEndLine
      ? t(`第 ${hunk.newStartLine} 行`, `Line ${hunk.newStartLine}`)
      : t(
          `第 ${hunk.newStartLine}–${hunk.newEndLine} 行`,
          `Lines ${hunk.newStartLine}–${hunk.newEndLine}`,
        );
  }
  if (hunk.kind === "deleted") {
    const anchor = Math.max(1, hunk.newEndLine);
    return hunk.newEndLine <= 0
      ? t("文件顶部", "Top of file")
      : t(`第 ${anchor} 行后`, `After line ${anchor}`);
  }
  return `-${hunk.oldLines.length} / +${hunk.newLines.length}`;
});

const canCopyOriginal = computed(() => Boolean(props.hunk && props.hunk.oldLines.length > 0));
const canNavigate = computed(() => (props.totalHunks ?? 0) > 1);

const diffRef = ref<HTMLElement | null>(null);
let previousFocus: HTMLElement | null = null;
let copySequence = 0;
let observer: ResizeObserver | undefined;

function updatePosition(): void {
  const el = popoverRef.value;
  if (!el) return;
  const position = computeHunkPopoverPosition(
    props.anchor,
    { width: el.offsetWidth, height: el.offsetHeight },
    { width: window.innerWidth, height: window.innerHeight },
  );
  posLeft.value = position.left;
  posTop.value = position.top;
}

function resetCopy(): void {
  copySequence++;
  copied.value = false;
  if (copyResetTimer !== null) clearTimeout(copyResetTimer);
  copyResetTimer = null;
}

function restoreFocus(): void {
  const active = document.activeElement;
  if (
    previousFocus?.isConnected &&
    (active === document.body || popoverRef.value?.contains(active))
  ) {
    previousFocus.focus({ preventScroll: true });
  }
  previousFocus = null;
}

watch(
  popoverRef,
  (el) => {
    observer?.disconnect();
    resetCopy();
    if (!el) {
      restoreFocus();
      return;
    }
    previousFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    el.focus({ preventScroll: true });
    if (typeof ResizeObserver !== "undefined") {
      observer = new ResizeObserver(updatePosition);
      observer.observe(el);
    }
    updatePosition();
  },
  { flush: "post" },
);

watch(
  () => props.hunk,
  () => {
    resetCopy();
    if (diffRef.value) {
      diffRef.value.scrollTop = 0;
      diffRef.value.scrollLeft = 0;
    }
  },
  { flush: "post" },
);

watch(() => [props.anchor?.x, props.anchor?.y, props.hunk], updatePosition, { flush: "post" });

async function copyOriginalCode(): Promise<void> {
  const hunk = props.hunk;
  if (!hunk || !canCopyOriginal.value) return;
  resetCopy();
  const sequence = copySequence;
  const button = document.activeElement;
  const ok = await copyTextToClipboard(hunk.oldLines.join("\n")).catch(() => false);
  if (sequence !== copySequence) return;
  if (button instanceof HTMLElement && document.activeElement === document.body) {
    button.focus({ preventScroll: true });
  }
  if (!ok) {
    emit("error", t("无法复制原代码，请检查浏览器剪贴板权限。", "Failed to copy original lines."));
    return;
  }
  copied.value = true;
  copyResetTimer = setTimeout(resetCopy, 1500);
}

function handleRollback(): void {
  if (props.visible && props.hunk && !props.readOnly) emit("rollback", props.hunk);
}

function handleKeydown(event: KeyboardEvent): void {
  const action = hunkPopoverKeyAction(event, canNavigate.value && event.target !== diffRef.value);
  if (!action) return;
  event.preventDefault();
  event.stopPropagation();
  if (action === "close") emit("close");
  else emit("navigate", action);
}

function handleWindowPointerDown(event: PointerEvent): void {
  const el = popoverRef.value;
  if (!el || event.composedPath().includes(el)) return;
  if (
    event.target instanceof Element &&
    event.target.closest(".cs-gutter-diff-added, .cs-gutter-diff-modified, .cs-gutter-diff-deleted")
  )
    return;
  emit("close");
}

onMounted(() => {
  window.addEventListener("pointerdown", handleWindowPointerDown, true);
  window.addEventListener("resize", updatePosition);
});

onBeforeUnmount(() => {
  observer?.disconnect();
  resetCopy();
  restoreFocus();
  window.removeEventListener("pointerdown", handleWindowPointerDown, true);
  window.removeEventListener("resize", updatePosition);
});
</script>

<template>
  <Teleport to="body">
    <div
      v-if="props.visible && props.hunk"
      ref="popoverRef"
      class="cs-hunk-popover"
      role="dialog"
      tabindex="-1"
      @keydown="handleKeydown"
      :aria-label="t('Git 变更块预览与回滚', 'Git Hunk Preview and Rollback')"
      :style="{ left: `${posLeft}px`, top: `${posTop}px` }"
    >
      <header class="cs-hunk-popover-header">
        <div class="cs-hunk-popover-meta">
          <span class="cs-hunk-badge" :data-kind="props.hunk.kind">
            {{ badgeLabel }}
          </span>
          <span class="cs-hunk-range cs-tabular">{{ rangeSummary }}</span>
          <span v-if="props.totalHunks > 0" class="cs-hunk-counter cs-tabular">
            {{ props.hunkIndex + 1 }} / {{ props.totalHunks }}
          </span>
        </div>

        <div class="cs-hunk-popover-nav">
          <button
            type="button"
            class="cs-hunk-icon-btn"
            :disabled="!canNavigate"
            :title="t('上一处变更', 'Previous change')"
            :aria-label="t('上一处变更', 'Previous change')"
            @click="emit('navigate', 'prev')"
          >
            <ChevronUp :size="14" />
            <span>{{ t("上一处", "Prev") }}</span>
          </button>
          <button
            type="button"
            class="cs-hunk-icon-btn"
            :disabled="!canNavigate"
            :title="t('下一处变更', 'Next change')"
            :aria-label="t('下一处变更', 'Next change')"
            @click="emit('navigate', 'next')"
          >
            <ChevronDown :size="14" />
            <span>{{ t("下一处", "Next") }}</span>
          </button>
          <button
            type="button"
            class="cs-hunk-close-btn"
            :title="t('关闭 (Esc)', 'Close (Esc)')"
            :aria-label="t('关闭', 'Close')"
            @click="emit('close')"
          >
            <X :size="14" />
          </button>
        </div>
      </header>

      <div
        ref="diffRef"
        tabindex="0"
        class="cs-hunk-diff-body"
        role="region"
        :aria-label="t('变更行对比', 'Changed lines diff')"
      >
        <div
          v-for="(line, idx) in props.hunk.oldLines"
          :key="`old-${idx}`"
          class="cs-hunk-diff-row is-old"
        >
          <span class="cs-hunk-lineno cs-tabular">{{ props.hunk.oldStartLine + idx }}</span>
          <span class="cs-hunk-sign" aria-hidden="true">-</span>
          <code class="cs-hunk-code">{{ line || "\u200b" }}</code>
        </div>
        <div
          v-if="
            props.hunk.newHasTrailingNewline &&
            props.hunk.oldHasTrailingNewline === false &&
            props.hunk.oldLines.length
          "
          class="cs-hunk-eof"
        >
          {{ t("文件末尾无换行符", "No newline at end of file") }}
        </div>
        <div
          v-for="(line, idx) in props.hunk.newLines"
          :key="`new-${idx}`"
          class="cs-hunk-diff-row is-new"
        >
          <span class="cs-hunk-lineno cs-tabular">{{ props.hunk.newStartLine + idx }}</span>
          <span class="cs-hunk-sign" aria-hidden="true">+</span>
          <code class="cs-hunk-code">{{ line || "\u200b" }}</code>
        </div>
        <div
          v-if="
            props.hunk.newHasTrailingNewline === false &&
            props.hunk.oldHasTrailingNewline &&
            props.hunk.newLines.length
          "
          class="cs-hunk-eof"
        >
          {{ t("文件末尾无换行符", "No newline at end of file") }}
        </div>
      </div>

      <footer class="cs-hunk-popover-footer">
        <button
          type="button"
          class="cs-hunk-btn is-rollback"
          :disabled="props.readOnly"
          :title="
            props.readOnly
              ? t('当前文件为只读，无法回滚', 'File is read-only')
              : t(
                  '将此变更块恢复为 HEAD 版本（支持 Ctrl+Z 撤销）',
                  'Restore hunk to HEAD (Ctrl+Z to undo)',
                )
          "
          @click="handleRollback"
        >
          <RotateCcw :size="13" />
          <span>{{ t("一键回滚此块", "Rollback Hunk") }}</span>
        </button>

        <button
          type="button"
          class="cs-hunk-btn"
          :disabled="!canCopyOriginal"
          :title="
            canCopyOriginal
              ? t('复制变更前的原始代码', 'Copy original code')
              : t('新增代码块没有可复制的原代码', 'Added hunk has no original lines')
          "
          @click="copyOriginalCode"
        >
          <Check v-if="copied" :size="13" />
          <Copy v-else :size="13" />
          <span>{{ copied ? t("已复制", "Copied") : t("复制原代码", "Copy Original") }}</span>
        </button>
      </footer>
    </div>
  </Teleport>
</template>

<style scoped>
.cs-hunk-popover {
  position: fixed;
  z-index: 10040;
  display: flex;
  flex-direction: column;
  width: min(520px, calc(100vw - 20px));
  box-sizing: border-box;
  max-height: min(380px, calc(100dvh - 24px));
  color: var(--text);
  background: var(--surface-elevated);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  overflow: auto;
  font-family: var(--font-sans);
  font-size: 12px;
}

.cs-hunk-eof {
  padding-left: 12px;
  color: var(--text-muted);
  font-style: italic;
}

.cs-hunk-popover :focus-visible,
.cs-hunk-popover:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}

.cs-hunk-popover-header,
.cs-hunk-popover-meta,
.cs-hunk-popover-footer {
  flex-wrap: wrap;
  flex-shrink: 0;
}

.cs-hunk-popover-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 7px 10px;
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.cs-hunk-popover-meta {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}

.cs-hunk-badge {
  display: inline-flex;
  align-items: center;
  height: 20px;
  padding: 0 7px;
  font-size: 11px;
  font-weight: 600;
  border-radius: 4px;
  white-space: nowrap;
}

.cs-hunk-badge[data-kind="added"] {
  color: var(--success);
  background: var(--success-soft);
  border: 1px solid color-mix(in srgb, var(--success) 32%, transparent);
}

.cs-hunk-badge[data-kind="modified"] {
  color: var(--info);
  background: var(--info-soft);
  border: 1px solid color-mix(in srgb, var(--info) 32%, transparent);
}

.cs-hunk-badge[data-kind="deleted"] {
  color: var(--danger);
  background: var(--danger-soft);
  border: 1px solid color-mix(in srgb, var(--danger) 32%, transparent);
}

.cs-hunk-range,
.cs-hunk-counter {
  color: var(--text-muted);
  font-size: 11px;
  white-space: nowrap;
}

.cs-hunk-popover-nav {
  display: flex;
  align-items: center;
  gap: 4px;
  flex: none;
}

.cs-hunk-icon-btn,
.cs-hunk-close-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 2px;
  height: 24px;
  padding: 0 6px;
  font-family: var(--font-sans);
  font-size: 11px;
  color: var(--text);
  background: transparent;
  border: 1px solid transparent;
  border-radius: 4px;
  cursor: pointer;
}

.cs-hunk-close-btn {
  width: 24px;
  padding: 0;
}

.cs-hunk-icon-btn:hover:not(:disabled),
.cs-hunk-close-btn:hover {
  background: var(--control-hover);
}

.cs-hunk-icon-btn:active:not(:disabled),
.cs-hunk-close-btn:active {
  background: var(--control-active);
}

.cs-hunk-icon-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.cs-hunk-diff-body {
  flex: 1 1 auto;
  min-height: 30px;
  max-height: 240px;
  overflow: auto;
  padding: 4px 0;
  background: var(--surface);
  font-family: var(--font-mono);
  font-size: 12px;
  line-height: 19px;
}

.cs-hunk-diff-row {
  display: flex;
  align-items: stretch;
  min-width: max-content;
  width: 100%;
  padding: 0 10px 0 0;
}

.cs-hunk-diff-row.is-old {
  background: var(--danger-soft);
}

.cs-hunk-diff-row.is-new {
  background: var(--success-soft);
}

.cs-hunk-lineno {
  flex: none;
  width: 40px;
  padding: 0 6px 0 8px;
  text-align: right;
  color: var(--text-muted);
  user-select: none;
}

.cs-hunk-sign {
  flex: none;
  width: 16px;
  font-weight: 700;
  text-align: center;
  user-select: none;
}

.cs-hunk-diff-row.is-old .cs-hunk-sign {
  color: var(--danger);
}

.cs-hunk-diff-row.is-new .cs-hunk-sign {
  color: var(--success);
}

.cs-hunk-code {
  flex: 1;
  font-family: inherit;
  white-space: pre;
  color: var(--text-strong);
}

.cs-hunk-popover-footer {
  display: flex;
  align-items: center;
  justify-content: flex-end;
  gap: 8px;
  padding: 7px 10px;
  background: var(--surface-muted);
  border-top: 1px solid var(--border);
}

.cs-hunk-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  height: 28px;
  padding: 0 10px;
  font-family: var(--font-sans);
  font-size: 12px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 5px;
  cursor: pointer;
  transition:
    background-color var(--motion-fast) var(--motion-ease-standard),
    border-color var(--motion-fast) var(--motion-ease-standard);
}

.cs-hunk-btn:hover:not(:disabled) {
  background: var(--control-hover);
}

.cs-hunk-btn:active:not(:disabled) {
  background: var(--control-active);
}

.cs-hunk-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.cs-hunk-btn.is-rollback {
  color: var(--danger);
  background: var(--danger-soft);
  border-color: color-mix(in srgb, var(--danger) 34%, var(--border));
}

.cs-hunk-btn.is-rollback:hover:not(:disabled) {
  color: var(--on-danger);
  background: var(--danger-solid);
  border-color: var(--danger-solid);
}
</style>
