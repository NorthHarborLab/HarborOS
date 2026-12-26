<script setup lang="ts">
import { copyTextToClipboard } from "@harbor/desktop-sdk";
import FileIcon from "../extensions/FileIcon.vue";
import {
  Check,
  Clock,
  Code2,
  Copy,
  CornerDownLeft,
  ExternalLink,
  FileCode2,
  FileDiff,
  GitCommitHorizontal,
  Layers,
  Loader2,
  RefreshCw,
  User,
  X,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, ref, shallowReactive, shallowRef, watch } from "vue";
import type {
  CodeVisionLocationItem,
  CodeVisionPeekCommitPayload,
  CodeVisionPeekLocationsPayload,
  CodeVisionPeekRequest,
} from "../helpers/codeVision";
import { commitWorkspacePaths, filePatch } from "../helpers/gitLog";
import { useEditorText } from "../workspace/layout";

export interface CodeVisionCommitDetail {
  hash: string;
  shortHash: string;
  parents?: string[];
  authorName: string;
  authorEmail?: string;
  committedAt: string;
  subject: string;
  body?: string;
  filesChanged: string[];
  workspacePrefix?: string;
  diff: string;
  truncated?: boolean;
}

export interface CodeVisionNavigateTarget {
  relativePath: string;
  line: number;
  column: number;
}

const props = defineProps<{
  request: CodeVisionPeekRequest | null;
  rootPath?: string;
  readFile?: (
    rootPath: string,
    relativePath: string,
  ) => Promise<{ content: string; isBinary?: boolean } | string>;
  loadCommitDetail?: (sha: string) => Promise<CodeVisionCommitDetail | null | undefined>;
}>();

const emit = defineEmits<{
  close: [];
  navigate: [target: CodeVisionNavigateTarget];
}>();

const tr = useEditorText();

const dialogRef = ref<HTMLElement>();
const occurrenceListRef = ref<HTMLElement>();
const codePreviewScrollRef = ref<HTMLElement>();

const isOpen = computed(() => props.request !== null);
const locationsRequest = computed<CodeVisionPeekLocationsPayload | null>(() =>
  props.request?.mode === "locations" ? props.request : null,
);
const commitRequest = computed<CodeVisionPeekCommitPayload | null>(() =>
  props.request?.mode === "commit" ? props.request : null,
);

// ==================== Locations Preview State ====================

interface LocationGroupEntry {
  flatIndex: number;
  item: CodeVisionLocationItem;
}

interface LocationFileGroup {
  relativePath: string;
  fileName: string;
  directory: string;
  entries: LocationGroupEntry[];
}

const selectedIndex = ref(0);
const fileLinesCache = shallowReactive(new Map<string, readonly string[]>());
const pendingReads = new Map<string, Promise<readonly string[] | null>>();
const previewLoading = ref(false);
const previewError = ref("");
let previewGeneration = 0;

function splitRelativePath(relPath: string): { fileName: string; directory: string } {
  const normalized = relPath.replace(/\\/g, "/");
  const idx = normalized.lastIndexOf("/");
  if (idx <= 0) {
    return { fileName: normalized, directory: "" };
  }
  return {
    fileName: normalized.slice(idx + 1),
    directory: normalized.slice(0, idx),
  };
}

const groupedLocations = computed<LocationFileGroup[]>(() => {
  const req = locationsRequest.value;
  if (!req) {
    return [];
  }
  const map = new Map<string, LocationFileGroup>();
  req.locations.forEach((item) => {
    let group = map.get(item.relativePath);
    if (!group) {
      const parts = splitRelativePath(item.relativePath);
      group = {
        relativePath: item.relativePath,
        fileName: parts.fileName,
        directory: parts.directory,
        entries: [],
      };
      map.set(item.relativePath, group);
    }
    group.entries.push({ flatIndex: 0, item });
  });
  let index = 0;
  for (const group of map.values()) {
    for (const entry of group.entries) entry.flatIndex = index++;
  }
  return Array.from(map.values());
});

// Keep keyboard order identical to the grouped display for unsorted results.
const orderedLocations = computed(() =>
  groupedLocations.value.flatMap((group) => group.entries.map((entry) => entry.item)),
);
const activeLocation = computed<CodeVisionLocationItem | null>(() => {
  return orderedLocations.value[selectedIndex.value] ?? null;
});

interface PreviewCodeRow {
  lineNumber: number;
  isTarget: boolean;
  prefix: string;
  highlight: string;
  suffix: string;
}

const previewCodeWindow = computed<PreviewCodeRow[]>(() => {
  const loc = activeLocation.value;
  if (!loc) {
    return [];
  }
  const lines = fileLinesCache.get(loc.relativePath);
  if (!lines || !lines.length || loc.line < 1 || loc.line > lines.length) {
    return [];
  }
  const total = lines.length;
  const targetLine = loc.line;
  let startLine = Math.max(1, targetLine - 7);
  const endLine = Math.min(total, startLine + 14);
  startLine = Math.max(1, endLine - 14);

  const rows: PreviewCodeRow[] = [];
  for (let lineNum = startLine; lineNum <= endLine; lineNum++) {
    const rawText = lines[lineNum - 1] ?? "";
    const isTarget = lineNum === targetLine;
    if (!isTarget) {
      rows.push({
        lineNumber: lineNum,
        isTarget: false,
        prefix: rawText,
        highlight: "",
        suffix: "",
      });
      continue;
    }
    const startIdx = Math.max(0, Math.min(rawText.length, loc.column - 1));
    const rawEndCol = loc.endLine === loc.line ? loc.endColumn - 1 : rawText.length;
    const endIdx = Math.max(startIdx, Math.min(rawText.length, rawEndCol));
    rows.push({
      lineNumber: lineNum,
      isTarget: true,
      prefix: rawText.slice(0, startIdx),
      highlight: rawText.slice(startIdx, endIdx),
      suffix: rawText.slice(endIdx),
    });
  }
  return rows;
});

function snippetForLocation(loc: CodeVisionLocationItem): string {
  const lines = fileLinesCache.get(loc.relativePath);
  if (!lines) {
    return "";
  }
  const line = (lines[loc.line - 1] ?? "").trim();
  return line.length > 72 ? `${line.slice(0, 72)}…` : line;
}

async function ensurePreviewFileLoaded(loc: CodeVisionLocationItem | null): Promise<void> {
  const token = ++previewGeneration;
  previewLoading.value = false;
  previewError.value = "";
  const req = locationsRequest.value;
  if (!loc || !req || fileLinesCache.has(loc.relativePath)) return;
  const read = props.readFile;
  if (!read) {
    previewError.value = tr("未配置源码读取接口", "File reader unavailable");
    return;
  }

  const path = loc.relativePath;
  const root = props.rootPath || req.rootPath;
  previewLoading.value = true;
  try {
    let pending = pendingReads.get(path);
    if (!pending) {
      pending = read(root, path)
        .then((result) => {
          if (typeof result !== "string" && result.isBinary) return null;
          const lines = (typeof result === "string" ? result : result.content).split(/\r\n?|\n/);
          if (pendingReads.get(path) === pending) fileLinesCache.set(path, lines);
          return lines;
        })
        .finally(() => {
          if (pendingReads.get(path) === pending) pendingReads.delete(path);
        });
      pendingReads.set(path, pending);
    }
    const lines = await pending;
    if (token === previewGeneration && !lines) {
      previewError.value = tr("二进制文件不支持源码预览", "Binary file cannot be previewed");
    }
  } catch (err) {
    if (token === previewGeneration) {
      previewError.value =
        err instanceof Error ? err.message : tr("读取文件源码失败", "Failed to read file preview");
    }
  } finally {
    if (token === previewGeneration) previewLoading.value = false;
  }
}

async function scrollPreviewIntoView(): Promise<void> {
  await nextTick();
  const targetLineEl =
    codePreviewScrollRef.value?.querySelector<HTMLElement>(".cv-code-row.is-target");
  const match = targetLineEl?.querySelector(".cv-match-highlight");
  (match ?? targetLineEl)?.scrollIntoView({ block: "nearest", inline: "nearest" });
}

function selectOccurrence(index: number): void {
  const req = locationsRequest.value;
  if (!req || req.locations.length === 0) {
    return;
  }
  const count = req.locations.length;
  selectedIndex.value = ((index % count) + count) % count;
  void nextTick(() =>
    occurrenceListRef.value?.querySelector<HTMLElement>('[aria-selected="true"]')?.focus(),
  );
}

function jumpToLocation(loc: CodeVisionLocationItem | null): void {
  if (!loc) {
    return;
  }
  emit("navigate", {
    relativePath: loc.relativePath,
    line: loc.line,
    column: loc.column,
  });
  emit("close");
}

// ==================== Git Commit Preview State ====================

const ALL_FILES_KEY = "";

const commitDetail = shallowRef<CodeVisionCommitDetail | null>(null);
const commitPaths = computed(() => {
  const detail = commitDetail.value;
  const req = commitRequest.value;
  if (!detail || !req) return null;
  return commitWorkspacePaths(
    detail.filesChanged,
    props.rootPath || req.rootPath,
    req.relativePath,
    detail.workspacePrefix,
  );
});
const commitLoading = ref(false);
const commitError = ref("");
const selectedCommitFile = ref<string>(ALL_FILES_KEY);
const copiedSha = ref(false);
let commitGeneration = 0;
let copiedTimer: ReturnType<typeof setTimeout> | undefined;

async function fetchCommitDetailForActive(): Promise<void> {
  const token = ++commitGeneration;
  const req = commitRequest.value;
  selectedCommitFile.value = ALL_FILES_KEY;
  clearTimeout(copiedTimer);
  commitDetail.value = null;
  commitError.value = "";
  copiedSha.value = false;
  if (!req?.sha || !props.loadCommitDetail) {
    commitLoading.value = false;
    return;
  }

  commitLoading.value = true;
  try {
    const detail = await props.loadCommitDetail(req.sha);
    if (token !== commitGeneration) {
      return;
    }
    commitDetail.value = detail ?? null;
    selectedCommitFile.value = commitPaths.value?.selected ?? ALL_FILES_KEY;
  } catch (err) {
    if (token === commitGeneration) {
      commitError.value =
        err instanceof Error
          ? err.message
          : tr("加载 Git 提交详情失败", "Failed to load commit details");
    }
  } finally {
    if (token === commitGeneration) {
      commitLoading.value = false;
    }
  }
}

interface ParsedDiffRow {
  raw: string;
  tone: "add" | "del" | "hunk" | "meta" | "ctx";
  oldLine: number | null;
  newLine: number | null;
  filePath: string;
}

const activeCommitPatchRows = computed<ParsedDiffRow[]>(() => {
  const detail = commitDetail.value;
  if (!detail || !detail.diff) {
    return [];
  }
  const diff = detail.diff.replace(/\r\n/g, "\n");
  const patchText =
    selectedCommitFile.value === ALL_FILES_KEY
      ? diff
      : filePatch(diff, selectedCommitFile.value) ||
        (detail.filesChanged.length === 1 && !diff.includes("diff --git ") ? diff : "");
  if (!patchText) {
    return [];
  }

  const lines = patchText.split("\n");
  const rows: ParsedDiffRow[] = [];
  let currentFile = selectedCommitFile.value;
  const changedPaths = new Set(detail.filesChanged);
  let oldLineNum = 0;
  let newLineNum = 0;
  let inHunk = false;

  const hunkHeaderRegex = /^@@\s+-(\d+)(?:,\d+)?\s+\+(\d+)(?:,\d+)?\s+@@/;

  for (const raw of lines) {
    if (!raw) continue;
    if (raw.startsWith("diff --git ")) {
      inHunk = false;
      // A following +++ header identifies the post-commit path, including
      // renames and filenames containing spaces.
      currentFile = selectedCommitFile.value;
      rows.push({ raw, tone: "meta", oldLine: null, newLine: null, filePath: currentFile });
      continue;
    }
    if (
      !inHunk &&
      (raw.startsWith("index ") ||
        raw.startsWith("--- ") ||
        raw.startsWith("+++ ") ||
        raw.startsWith("new file ") ||
        raw.startsWith("deleted file ") ||
        raw.startsWith("similarity index ") ||
        raw.startsWith("rename "))
    ) {
      if (raw.startsWith("+++ ")) {
        const path = raw.slice(4).replace(/\t.*$/, "").replace(/^"|"$/g, "").replace(/^b\//, "");
        if (path === "/dev/null") currentFile = "";
        else if (changedPaths.has(path)) currentFile = path;
      }
      rows.push({ raw, tone: "meta", oldLine: null, newLine: null, filePath: currentFile });
      continue;
    }

    const hunkMatch = hunkHeaderRegex.exec(raw);
    if (hunkMatch) {
      inHunk = true;
      oldLineNum = Number.parseInt(hunkMatch[1] ?? "1", 10);
      newLineNum = Number.parseInt(hunkMatch[2] ?? "1", 10);
      rows.push({
        raw,
        tone: "hunk",
        oldLine: null,
        newLine: newLineNum,
        filePath: currentFile,
      });
      continue;
    }

    if (inHunk && raw.startsWith("+")) {
      const lineNo = newLineNum++;
      rows.push({
        raw,
        tone: "add",
        oldLine: null,
        newLine: lineNo,
        filePath: currentFile,
      });
      continue;
    }

    if (inHunk && raw.startsWith("-")) {
      const lineNo = oldLineNum++;
      rows.push({
        raw,
        tone: "del",
        oldLine: lineNo,
        newLine: null,
        filePath: currentFile,
      });
      continue;
    }

    if (inHunk && raw.startsWith(" ")) {
      const oNo = oldLineNum++;
      const nNo = newLineNum++;
      rows.push({
        raw,
        tone: "ctx",
        oldLine: oNo,
        newLine: nNo,
        filePath: currentFile,
      });
      continue;
    }

    rows.push({ raw, tone: "meta", oldLine: null, newLine: null, filePath: currentFile });
  }

  return rows;
});

function formatCommitTimestamp(commitReq: CodeVisionPeekCommitPayload): string {
  const iso = commitDetail.value?.committedAt;
  const date = iso ? new Date(iso) : new Date(commitReq.authorTimeUnix * 1000);
  if (Number.isNaN(date.getTime())) {
    return "";
  }
  const locale = tr("zh-CN", "en-US");
  try {
    return new Intl.DateTimeFormat(locale, {
      year: "numeric",
      month: "2-digit",
      day: "2-digit",
      hour: "2-digit",
      minute: "2-digit",
      hour12: false,
    }).format(date);
  } catch {
    return date.toISOString().slice(0, 16).replace("T", " ");
  }
}

async function copyCommitHash(sha: string): Promise<void> {
  if (!sha) {
    return;
  }
  const generation = commitGeneration;
  const ok = await copyTextToClipboard(sha).catch(() => false);
  if (generation !== commitGeneration) return;
  if (document.activeElement === document.body) dialogRef.value?.focus();
  if (ok) {
    copiedSha.value = true;
    if (copiedTimer) {
      clearTimeout(copiedTimer);
    }
    copiedTimer = setTimeout(() => {
      copiedSha.value = false;
    }, 1800);
  }
}

function jumpToCommitFile(repoPath: string, line?: number): void {
  const relativePath = commitPaths.value?.toWorkspace(repoPath);
  if (relativePath) jumpToWorkspaceFile(relativePath, line);
}

function jumpToWorkspaceFile(relPath: string, line?: number): void {
  if (!relPath) {
    return;
  }
  const req = commitRequest.value;
  const targetLine = Math.max(1, line ?? (req?.relativePath === relPath ? req.line : 1));
  emit("navigate", {
    relativePath: relPath,
    line: targetLine,
    column: 1,
  });
  emit("close");
}

function firstNewLineForActiveCommitFile(): number {
  const rows = activeCommitPatchRows.value;
  return (
    rows.find((r) => r.tone === "add")?.newLine ?? rows.find((r) => r.tone === "hunk")?.newLine ?? 1
  );
}

// ==================== Lifecycle & Keyboard Handling ====================

function clearPreview() {
  previewGeneration++;
  pendingReads.clear();
  fileLinesCache.clear();
  previewLoading.value = false;
  previewError.value = "";
}

watch(
  [() => props.request, () => props.rootPath, () => props.readFile],
  () => {
    clearPreview();
    selectedIndex.value = 0;
    if (props.request) void nextTick(() => dialogRef.value?.focus());
  },
  { immediate: true },
);

watch(
  [commitRequest, () => props.loadCommitDetail, () => props.rootPath],
  fetchCommitDetailForActive,
  { immediate: true },
);

watch(
  [activeLocation, locationsRequest, () => props.rootPath, () => props.readFile],
  async ([loc]) => {
    await ensurePreviewFileLoaded(loc);
    if (loc && loc === activeLocation.value) await scrollPreviewIntoView();
  },
  { immediate: true },
);

function onDialogKeydown(event: KeyboardEvent): void {
  if (event.isComposing || event.altKey || event.metaKey || event.ctrlKey) return;
  const key = event.key;
  const button = event.target instanceof Element ? event.target.closest("button") : null;
  if (key === "Escape") {
    emit("close");
  } else if (key === "Enter") {
    // Let actual buttons handle Enter, including Close, Copy and Retry.
    if (
      button &&
      !button.matches(
        '[role="option"], .cv-commit-file-entry.is-selected .cv-commit-file-select, .cv-all-files.is-selected',
      )
    )
      return;
    if (locationsRequest.value) jumpToLocation(activeLocation.value);
    else if (selectedCommitFile.value)
      jumpToCommitFile(selectedCommitFile.value, firstNewLineForActiveCommitFile());
    else if (commitRequest.value) jumpToWorkspaceFile(commitRequest.value.relativePath);
  } else if (["ArrowDown", "ArrowUp", "Home", "End"].includes(key)) {
    const files = [ALL_FILES_KEY, ...(commitDetail.value?.filesChanged ?? [])];
    const count = locationsRequest.value?.locations.length ?? files.length;
    if (!count) return;
    const current = locationsRequest.value
      ? selectedIndex.value
      : files.indexOf(selectedCommitFile.value);
    const index =
      key === "Home"
        ? 0
        : key === "End"
          ? count - 1
          : (current + (key === "ArrowDown" ? 1 : -1) + count) % count;
    if (locationsRequest.value) selectOccurrence(index);
    else {
      selectedCommitFile.value = files[index] ?? ALL_FILES_KEY;
      void nextTick(() =>
        dialogRef.value
          ?.querySelector<HTMLElement>(
            ".cv-commit-file-entry.is-selected .cv-commit-file-select, .cv-all-files.is-selected",
          )
          ?.focus(),
      );
    }
  } else return;
  event.preventDefault();
  event.stopPropagation();
}

onBeforeUnmount(() => {
  clearPreview();
  commitGeneration++;
  if (copiedTimer) {
    clearTimeout(copiedTimer);
  }
});
</script>

<template>
  <Teleport to="body">
    <div v-if="isOpen" class="cv-backdrop" role="presentation" @mousedown.self="emit('close')">
      <section
        ref="dialogRef"
        class="cv-modal"
        role="dialog"
        aria-modal="true"
        :aria-label="
          locationsRequest
            ? locationsRequest.title
            : tr('Code Vision Git 提交详情', 'Code Vision Git Commit Detail')
        "
        tabindex="-1"
        @keydown="onDialogKeydown"
      >
        <!-- ==================== MODE 1: LOCATIONS PREVIEW ==================== -->
        <template v-if="locationsRequest">
          <header class="cv-header">
            <div class="cv-header-title">
              <span class="cv-kind-badge">
                <Layers v-if="locationsRequest.kind === 'implementations'" :size="13" />
                <Code2 v-else :size="13" />
                {{
                  locationsRequest.kind === "implementations"
                    ? tr("实现预览", "Implementations")
                    : tr("引用预览", "References")
                }}
              </span>
              <code class="cv-symbol-pill">{{ locationsRequest.symbolName }}</code>
              <span class="cv-meta-count">
                {{
                  tr(
                    `${locationsRequest.locations.length} 处 · ${groupedLocations.length} 个文件`,
                    `${locationsRequest.locations.length} matches · ${groupedLocations.length} files`,
                  )
                }}
              </span>
            </div>

            <div class="cv-header-actions">
              <span class="cv-shortcut-hint">
                <kbd class="cv-kbd">↑↓</kbd>
                {{ tr("切换", "Navigate") }}
                <kbd class="cv-kbd">Enter</kbd>
                {{ tr("跳转", "Open") }}
                <kbd class="cv-kbd">Esc</kbd>
                {{ tr("关闭", "Close") }}
              </span>
              <button
                type="button"
                class="cv-btn cv-btn-primary"
                :disabled="!activeLocation"
                @click="jumpToLocation(activeLocation)"
              >
                <CornerDownLeft :size="14" />
                <span>{{ tr("跳转至此处", "Jump to Source") }}</span>
              </button>
              <button
                type="button"
                class="cv-icon-btn"
                :title="tr('关闭 (Esc)', 'Close (Esc)')"
                :aria-label="tr('关闭预览窗口', 'Close preview popup')"
                @click="emit('close')"
              >
                <X :size="16" />
              </button>
            </div>
          </header>

          <div class="cv-split-body">
            <!-- Left Pane: Grouped Occurrences -->
            <aside
              ref="occurrenceListRef"
              class="cv-left-pane"
              role="listbox"
              :aria-label="tr('位置列表', 'Locations list')"
            >
              <div v-if="groupedLocations.length === 0" class="cv-empty-state">
                {{ tr("未找到匹配位置", "No matching locations found") }}
              </div>

              <div
                v-for="group in groupedLocations"
                :key="group.relativePath"
                class="cv-file-group"
              >
                <div class="cv-file-group-header" :title="group.relativePath">
                  <FileIcon :path="group.relativePath">
                    <FileCode2 :size="14" class="cv-file-icon" />
                  </FileIcon>
                  <span class="cv-file-name">{{ group.fileName }}</span>
                  <span v-if="group.directory" class="cv-file-dir">{{ group.directory }}</span>
                  <span class="cv-count-badge">{{ group.entries.length }}</span>
                </div>

                <button
                  v-for="entry in group.entries"
                  :key="entry.flatIndex"
                  type="button"
                  role="option"
                  :tabindex="entry.flatIndex === selectedIndex ? 0 : -1"
                  :data-flat-idx="entry.flatIndex"
                  :aria-selected="entry.flatIndex === selectedIndex"
                  class="cv-occurrence-row"
                  :class="{ 'is-selected': entry.flatIndex === selectedIndex }"
                  @click="selectOccurrence(entry.flatIndex)"
                  @dblclick="jumpToLocation(entry.item)"
                >
                  <span class="cv-line-col-badge">
                    {{ entry.item.line }}:{{ entry.item.column }}
                  </span>
                  <span class="cv-occurrence-snippet">
                    {{
                      snippetForLocation(entry.item) ||
                      tr(`第 ${entry.item.line} 行`, `Line ${entry.item.line}`)
                    }}
                  </span>
                </button>
              </div>
            </aside>

            <!-- Right Pane: ~15 Lines Source Context Preview -->
            <div class="cv-right-pane">
              <div v-if="activeLocation" class="cv-preview-subheader">
                <div class="cv-preview-path" :title="activeLocation.relativePath">
                  <FileIcon :path="activeLocation.relativePath">
                    <FileCode2 :size="14" class="cv-file-icon" />
                  </FileIcon>
                  <code>{{ activeLocation.relativePath }}</code>
                  <span class="cv-preview-pos">
                    {{
                      tr(
                        `第 ${activeLocation.line} 行，第 ${activeLocation.column} 列`,
                        `Ln ${activeLocation.line}, Col ${activeLocation.column}`,
                      )
                    }}
                  </span>
                </div>
                <button
                  type="button"
                  class="cv-btn cv-btn-ghost"
                  @click="jumpToLocation(activeLocation)"
                >
                  <ExternalLink :size="13" />
                  <span>{{ tr("在编辑器中打开", "Open in Editor") }}</span>
                </button>
              </div>

              <div ref="codePreviewScrollRef" class="cv-code-scroll">
                <div v-if="previewLoading" class="cv-loading-state">
                  <Loader2 :size="16" class="cv-spin" />
                  <span>{{ tr("正在加载源码片段…", "Loading source context…") }}</span>
                </div>
                <div v-else-if="previewError" class="cv-error-state">
                  <span>{{ previewError }}</span>
                </div>
                <div v-else-if="previewCodeWindow.length === 0" class="cv-empty-state">
                  {{ tr("暂无可预览源码内容", "No source preview available") }}
                </div>
                <div v-else class="cv-code-table">
                  <div
                    v-for="row in previewCodeWindow"
                    :key="row.lineNumber"
                    class="cv-code-row"
                    :class="{ 'is-target': row.isTarget }"
                    @dblclick="
                      activeLocation &&
                      jumpToLocation({
                        ...activeLocation,
                        line: row.lineNumber,
                        column: row.isTarget ? activeLocation.column : 1,
                      })
                    "
                  >
                    <span class="cv-code-gutter">{{ row.lineNumber }}</span>
                    <span class="cv-code-content">
                      <template v-if="row.isTarget && row.highlight">
                        <span>{{ row.prefix }}</span
                        ><mark class="cv-match-highlight">{{ row.highlight }}</mark
                        ><span>{{ row.suffix }}</span>
                      </template>
                      <template v-else>{{ row.prefix + row.suffix || " " }}</template>
                    </span>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </template>

        <!-- ==================== MODE 2: GIT COMMIT PREVIEW ==================== -->
        <template v-else-if="commitRequest">
          <header class="cv-header">
            <div class="cv-header-title">
              <span class="cv-kind-badge">
                <GitCommitHorizontal :size="13" />
                {{ tr("提交详情", "Commit Detail") }}
              </span>
              <code class="cv-symbol-pill">{{ commitRequest.shortSha }}</code>
              <button
                type="button"
                class="cv-icon-btn cv-icon-btn-sm"
                :title="
                  copiedSha
                    ? tr('已复制完整 SHA', 'Copied full SHA')
                    : tr('复制完整提交哈希', 'Copy full commit SHA')
                "
                :aria-label="tr('复制提交哈希', 'Copy commit SHA')"
                @click="copyCommitHash(commitDetail?.hash || commitRequest.sha)"
              >
                <Check v-if="copiedSha" :size="13" class="cv-copy-ok" />
                <Copy v-else :size="13" />
              </button>
              <span class="cv-meta-count">
                {{ tr("符号", "Symbol") }}: <code>{{ commitRequest.symbolName }}</code>
              </span>
              <span v-if="commitRequest.hasUncommitted" class="cv-uncommitted-pill">
                {{ tr("含未提交修改", "Includes uncommitted edits") }}
              </span>
            </div>

            <div class="cv-header-actions">
              <button
                type="button"
                class="cv-btn cv-btn-primary"
                @click="jumpToWorkspaceFile(commitRequest.relativePath, commitRequest.line)"
              >
                <CornerDownLeft :size="14" />
                <span>{{ tr("跳转至符号位置", "Jump to Symbol") }}</span>
              </button>
              <button
                type="button"
                class="cv-icon-btn"
                :title="tr('关闭 (Esc)', 'Close (Esc)')"
                :aria-label="tr('关闭提交详情窗口', 'Close commit detail popup')"
                @click="emit('close')"
              >
                <X :size="16" />
              </button>
            </div>
          </header>

          <!-- Commit Summary Banner -->
          <div class="cv-commit-summary-card">
            <div class="cv-commit-subject">
              {{
                commitDetail?.subject ||
                commitRequest.summary ||
                tr("(无提交说明)", "(No commit message)")
              }}
            </div>
            <pre v-if="commitDetail?.body?.trim()" class="cv-commit-body">{{
              commitDetail.body.trim()
            }}</pre>
            <div class="cv-commit-meta-row">
              <span class="cv-commit-meta-item">
                <User :size="13" />
                <strong>{{ commitDetail?.authorName || commitRequest.author }}</strong>
                <span v-if="commitDetail?.authorEmail" class="cv-muted-inline">
                  &lt;{{ commitDetail.authorEmail }}&gt;
                </span>
                <span v-if="commitRequest.extraAuthorCount > 0" class="cv-count-badge">
                  {{
                    tr(
                      `+${commitRequest.extraAuthorCount} 人协作`,
                      `+${commitRequest.extraAuthorCount} co-authors`,
                    )
                  }}
                </span>
              </span>
              <span class="cv-commit-meta-item">
                <Clock :size="13" />
                <span>{{ formatCommitTimestamp(commitRequest) }}</span>
              </span>
              <span v-if="commitDetail" class="cv-commit-meta-item">
                <FileDiff :size="13" />
                <span>
                  {{
                    tr(
                      `${commitDetail.filesChanged.length} 个变更文件`,
                      `${commitDetail.filesChanged.length} files changed`,
                    )
                  }}
                </span>
              </span>
            </div>
          </div>

          <!-- Commit Changed Files & Unified Diff Split -->
          <div class="cv-split-body">
            <aside
              v-if="commitDetail && commitDetail.filesChanged.length > 0"
              class="cv-left-pane cv-commit-files-pane"
            >
              <button
                type="button"
                class="cv-occurrence-row cv-all-files"
                :class="{ 'is-selected': selectedCommitFile === ALL_FILES_KEY }"
                @click="selectedCommitFile = ALL_FILES_KEY"
              >
                <FileDiff :size="14" class="cv-file-icon" />
                <span class="cv-file-name">
                  {{ tr("全部文件补丁", "All Changed Files") }}
                </span>
                <span class="cv-count-badge">{{ commitDetail.filesChanged.length }}</span>
              </button>

              <div
                v-for="changedPath in commitDetail.filesChanged"
                :key="changedPath"
                class="cv-commit-file-entry"
                :class="{ 'is-selected': selectedCommitFile === changedPath }"
              >
                <button
                  type="button"
                  class="cv-commit-file-select"
                  :title="changedPath"
                  @click="selectedCommitFile = changedPath"
                  @dblclick="jumpToCommitFile(changedPath)"
                >
                  <FileIcon :path="changedPath">
                    <FileCode2 :size="14" class="cv-file-icon" />
                  </FileIcon>
                  <span class="cv-file-name">{{ splitRelativePath(changedPath).fileName }}</span>
                  <span v-if="splitRelativePath(changedPath).directory" class="cv-file-dir">
                    {{ splitRelativePath(changedPath).directory }}
                  </span>
                </button>
                <button
                  type="button"
                  class="cv-icon-btn cv-icon-btn-sm"
                  :title="tr('在编辑器中打开该文件', 'Open file in editor')"
                  :aria-label="tr('打开文件', 'Open file')"
                  :disabled="!commitPaths?.toWorkspace(changedPath)"
                  @click.stop="jumpToCommitFile(changedPath)"
                >
                  <ExternalLink :size="13" />
                </button>
              </div>
            </aside>

            <div class="cv-right-pane">
              <div
                v-if="commitDetail && selectedCommitFile !== ALL_FILES_KEY"
                class="cv-preview-subheader"
              >
                <div class="cv-preview-path" :title="selectedCommitFile">
                  <FileIcon :path="selectedCommitFile">
                    <FileCode2 :size="14" class="cv-file-icon" />
                  </FileIcon>
                  <code>{{ selectedCommitFile }}</code>
                </div>
                <button
                  type="button"
                  class="cv-btn cv-btn-ghost"
                  :disabled="!commitPaths?.toWorkspace(selectedCommitFile)"
                  @click="jumpToCommitFile(selectedCommitFile, firstNewLineForActiveCommitFile())"
                >
                  <ExternalLink :size="13" />
                  <span>{{ tr("打开此变更处", "Open Changed Line") }}</span>
                </button>
              </div>

              <div class="cv-code-scroll">
                <div v-if="commitLoading" class="cv-loading-state">
                  <Loader2 :size="16" class="cv-spin" />
                  <span>{{ tr("正在加载提交补丁详情…", "Loading commit diff…") }}</span>
                </div>
                <div v-else-if="commitError" class="cv-error-state">
                  <span>{{ commitError }}</span>
                  <button
                    type="button"
                    class="cv-btn cv-btn-ghost"
                    @click="fetchCommitDetailForActive"
                  >
                    <RefreshCw :size="13" />
                    <span>{{ tr("重试", "Retry") }}</span>
                  </button>
                </div>
                <div v-else-if="!props.loadCommitDetail" class="cv-empty-state">
                  {{
                    tr(
                      "当前目录未绑定登记工作区，已展示 Git Blame 提交摘要。",
                      "Workspace commit detail loader is unavailable; showing Git blame summary.",
                    )
                  }}
                </div>
                <div v-else-if="activeCommitPatchRows.length === 0" class="cv-empty-state">
                  {{
                    tr("此提交暂无可显示的文本差异补丁", "No text diff available for this commit")
                  }}
                </div>
                <div v-else class="cv-diff-container">
                  <p v-if="commitDetail?.truncated" class="cv-truncated-banner">
                    {{
                      tr(
                        "提交补丁体积较大，服务端仅返回前段差异内容。",
                        "Commit diff was truncated by the server due to size limits.",
                      )
                    }}
                  </p>
                  <div class="cv-code-table">
                    <div
                      v-for="(row, idx) in activeCommitPatchRows"
                      :key="idx"
                      class="cv-code-row cv-diff-row"
                      :data-tone="row.tone"
                      :class="{
                        'is-jumpable':
                          row.filePath &&
                          commitPaths?.toWorkspace(row.filePath) &&
                          row.newLine !== null,
                      }"
                      @click="
                        row.filePath &&
                        row.newLine !== null &&
                        jumpToCommitFile(row.filePath, row.newLine)
                      "
                    >
                      <span class="cv-code-gutter cv-diff-gutter">
                        {{ row.oldLine ?? "" }}
                      </span>
                      <span class="cv-code-gutter cv-diff-gutter">
                        {{ row.newLine ?? "" }}
                      </span>
                      <span class="cv-code-content">{{ row.raw }}</span>
                    </div>
                  </div>
                </div>
              </div>
            </div>
          </div>
        </template>
      </section>
    </div>
  </Teleport>
</template>

<style scoped>
.cv-backdrop {
  position: fixed;
  inset: 0;
  z-index: 1200;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 20px;
  background: var(--backdrop);
}

.cv-modal {
  display: flex;
  flex-direction: column;
  width: min(1040px, calc(100vw - 32px));
  height: min(640px, calc(100dvh - 48px));
  overflow: hidden;
  color: var(--text);
  background: var(--surface);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  box-shadow: var(--shadow-elevated);
  outline: none;
}

.cv-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  min-height: 44px;
  padding: 6px 12px;
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
  flex: none;
}

.cv-header-title {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  overflow: hidden;
}

.cv-header-actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
}

.cv-kind-badge {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  height: 22px;
  padding: 0 8px;
  font-size: 12px;
  font-weight: 600;
  color: var(--accent-text);
  background: var(--accent-soft);
  border: 1px solid var(--accent-border);
  border-radius: 999px;
  white-space: nowrap;
  flex: none;
}

.cv-symbol-pill {
  padding: 2px 7px;
  font-family: var(--font-mono);
  font-size: 12px;
  font-weight: 600;
  color: var(--text-strong);
  background: var(--surface-subtle);
  border: 1px solid var(--border);
  border-radius: 4px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cv-meta-count {
  font-size: 12px;
  color: var(--text-muted);
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}

.cv-meta-count code {
  font-family: var(--font-mono);
  color: var(--text-strong);
}

.cv-uncommitted-pill {
  display: inline-flex;
  align-items: center;
  height: 20px;
  padding: 0 7px;
  font-size: 11px;
  font-weight: 600;
  color: var(--warning);
  background: var(--warning-soft);
  border: 1px solid color-mix(in srgb, var(--warning) 30%, transparent);
  border-radius: 999px;
  white-space: nowrap;
}

.cv-shortcut-hint {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 11px;
  color: var(--text-muted);
  white-space: nowrap;
}

.cv-kbd {
  display: inline-flex;
  align-items: center;
  padding: 2px 5px;
  font-family: var(--font-mono);
  font-size: 10px;
  line-height: 1;
  color: var(--text-muted);
  background: var(--surface-subtle);
  border: 1px solid var(--border);
  border-radius: 4px;
}

.cv-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  height: 28px;
  padding: 0 10px;
  font-family: var(--font-sans);
  font-size: 12px;
  font-weight: 500;
  line-height: 1;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 5px;
  cursor: pointer;
  white-space: nowrap;
}

.cv-btn:hover:not(:disabled) {
  background: var(--control-hover);
}

.cv-btn:active:not(:disabled) {
  background: var(--control-active);
}

.cv-btn:disabled {
  opacity: 0.5;
  cursor: not-allowed;
}

.cv-btn-primary {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}

.cv-btn-primary:hover:not(:disabled) {
  background: var(--accent-hover);
  border-color: var(--accent-hover);
}

.cv-btn-ghost {
  height: 25px;
  padding: 0 8px;
  background: transparent;
  border-color: var(--border);
}

.cv-icon-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  padding: 0;
  color: var(--text-muted);
  background: transparent;
  border: 1px solid transparent;
  border-radius: 5px;
  cursor: pointer;
  flex: none;
}

.cv-icon-btn:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}

.cv-icon-btn-sm {
  width: 24px;
  height: 24px;
}

.cv-copy-ok {
  color: var(--success);
}

.cv-commit-summary-card {
  display: flex;
  flex-direction: column;
  gap: 6px;
  padding: 10px 14px;
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
  flex: none;
}

.cv-commit-subject {
  font-size: 14px;
  font-weight: 600;
  line-height: 1.4;
  color: var(--text-strong);
}

.cv-commit-body {
  margin: 0;
  max-height: 76px;
  overflow-y: auto;
  font-family: var(--font-sans);
  font-size: 12px;
  line-height: 1.5;
  color: var(--text-muted);
  white-space: pre-wrap;
}

.cv-commit-meta-row {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 14px;
  font-size: 12px;
  color: var(--text-muted);
}

.cv-commit-meta-item {
  display: inline-flex;
  align-items: center;
  gap: 5px;
}

.cv-commit-meta-item strong {
  font-weight: 600;
  color: var(--text);
}

.cv-muted-inline {
  color: var(--text-muted);
}

.cv-split-body {
  display: flex;
  flex: 1;
  min-height: 0;
  overflow: hidden;
}

.cv-left-pane {
  display: flex;
  flex-direction: column;
  width: 310px;
  min-width: 230px;
  max-width: 42%;
  overflow-y: auto;
  background: var(--surface-muted);
  border-right: 1px solid var(--border);
  flex: none;
}

.cv-file-group {
  display: flex;
  flex-direction: column;
  border-bottom: 1px solid var(--border);
}

.cv-file-group-header {
  display: flex;
  align-items: center;
  gap: 6px;
  min-height: 28px;
  padding: 4px 10px;
  font-size: 12px;
  background: var(--surface-subtle);
  border-bottom: 1px solid var(--border);
}

.cv-file-icon {
  color: var(--text-muted);
  flex: none;
}

.cv-file-name {
  font-weight: 600;
  color: var(--text-strong);
  white-space: nowrap;
}

.cv-file-dir {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--text-muted);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cv-count-badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 18px;
  height: 18px;
  padding: 0 5px;
  font-size: 11px;
  font-weight: 600;
  color: var(--accent-text);
  background: var(--accent-soft);
  border-radius: 999px;
  font-variant-numeric: tabular-nums;
  flex: none;
}

.cv-occurrence-row {
  display: flex;
  align-items: center;
  gap: 8px;
  width: 100%;
  min-height: 30px;
  padding: 4px 10px 4px 16px;
  font-family: var(--font-sans);
  font-size: 12px;
  text-align: left;
  color: var(--text);
  background: transparent;
  border: 0;
  cursor: pointer;
}

.cv-occurrence-row:hover {
  background: var(--control-hover);
}

.cv-occurrence-row.is-selected {
  color: var(--text-strong);
  background: var(--accent-soft);
  box-shadow: inset 3px 0 0 var(--accent);
}

.cv-line-col-badge {
  padding: 1px 5px;
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--accent-text);
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 4px;
  font-variant-numeric: tabular-nums;
  flex: none;
}

.cv-occurrence-snippet {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  font-family: var(--font-mono);
  font-size: 11.5px;
  color: var(--text-muted);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cv-occurrence-row.is-selected .cv-occurrence-snippet {
  color: var(--text);
}

.cv-commit-file-entry {
  display: flex;
  align-items: center;
  gap: 2px;
  padding-right: 6px;
  border-bottom: 1px solid var(--border);
}

.cv-commit-file-entry:hover {
  background: var(--control-hover);
}

.cv-commit-file-entry.is-selected {
  background: var(--accent-soft);
  box-shadow: inset 3px 0 0 var(--accent);
}

.cv-commit-file-select {
  display: flex;
  align-items: center;
  gap: 6px;
  flex: 1;
  min-width: 0;
  min-height: 31px;
  padding: 4px 8px 4px 10px;
  font-family: var(--font-sans);
  font-size: 12px;
  text-align: left;
  color: var(--text);
  background: transparent;
  border: 0;
  cursor: pointer;
}

.cv-right-pane {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-width: 0;
  min-height: 0;
  background: var(--surface);
}

.cv-preview-subheader {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  min-height: 34px;
  padding: 4px 12px;
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
  flex: none;
}

.cv-preview-path {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
  overflow: hidden;
  font-size: 12px;
}

.cv-preview-path code {
  overflow: hidden;
  font-family: var(--font-mono);
  font-size: 12px;
  color: var(--text-strong);
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cv-preview-pos {
  font-size: 11px;
  color: var(--text-muted);
  white-space: nowrap;
  font-variant-numeric: tabular-nums;
}

.cv-code-scroll {
  flex: 1;
  overflow: auto;
  background: var(--surface);
}

.cv-code-table {
  display: flex;
  flex-direction: column;
  width: max-content;
  min-width: 100%;
  padding: 6px 0;
  font: 12.5px/1.6 var(--font-mono);
  tab-size: 4;
}

.cv-code-row {
  display: flex;
  align-items: stretch;
  min-height: 20px;
  padding-right: 16px;
}

.cv-code-row.is-target {
  background: var(--accent-soft);
  box-shadow: inset 3px 0 0 var(--accent);
}

.cv-code-gutter {
  display: inline-block;
  width: 48px;
  padding-right: 12px;
  color: var(--text-muted);
  text-align: right;
  user-select: none;
  font-variant-numeric: tabular-nums;
  flex: none;
}

.cv-diff-gutter {
  width: 42px;
  padding-right: 8px;
  border-right: 1px solid var(--border);
}

.cv-code-row.is-target .cv-code-gutter {
  font-weight: 700;
  color: var(--accent-text);
}

.cv-code-content {
  padding-left: 10px;
  white-space: pre;
  color: var(--text);
}

.cv-match-highlight {
  padding: 1px 2px;
  font-weight: 600;
  color: var(--text-strong);
  background: color-mix(in srgb, var(--accent) 28%, transparent);
  border-bottom: 2px solid var(--accent);
  border-radius: 2px;
}

.cv-diff-row.is-jumpable {
  cursor: pointer;
}

.cv-diff-row.is-jumpable:hover {
  box-shadow: inset 3px 0 var(--accent);
}

.cv-diff-row .cv-code-content {
  color: inherit;
}

.cv-diff-row[data-tone="add"] {
  background: color-mix(in srgb, var(--success) 16%, transparent);
}

.cv-diff-row[data-tone="del"] {
  background: color-mix(in srgb, var(--danger) 14%, transparent);
}

.cv-diff-row[data-tone="hunk"] {
  color: var(--accent-text);
  background: var(--accent-soft);
}

.cv-diff-row[data-tone="meta"] {
  color: var(--text-muted);
  background: var(--surface-muted);
}

.cv-truncated-banner {
  margin: 0;
  padding: 6px 12px;
  font-size: 12px;
  color: var(--warning);
  background: var(--warning-soft);
  border-bottom: 1px solid var(--border);
}

.cv-loading-state,
.cv-error-state,
.cv-empty-state {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 28px 16px;
  font-size: 12.5px;
  color: var(--text-muted);
}

.cv-error-state {
  color: var(--danger);
}

@keyframes cv-spin-keyframes {
  to {
    transform: rotate(360deg);
  }
}

.cv-spin {
  animation: cv-spin-keyframes 800ms linear infinite;
}

@media (max-width: 760px) {
  .cv-shortcut-hint {
    display: none;
  }

  .cv-split-body {
    flex-direction: column;
  }

  .cv-left-pane {
    width: 100%;
    max-width: 100%;
    max-height: 40%;
    border-right: 0;
    border-bottom: 1px solid var(--border);
  }
}
</style>
