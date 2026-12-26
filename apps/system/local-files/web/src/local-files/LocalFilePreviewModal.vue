<script setup lang="ts">
import type {
  DesktopLocalFileContent,
  DesktopLocalFileEntry,
  DesktopLocalFileMediaTicket,
  DesktopMatchedFileHandler,
  DesktopSudoStatus,
  DesktopWriteLocalFileContentInput,
  DesktopWriteLocalFileContentResult,
} from "@harbor/desktop-sdk";
import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import {
  AlertTriangle,
  Check,
  CheckCircle2,
  Code2,
  Columns2,
  Copy,
  Download,
  Edit3,
  Eye,
  FileArchive,
  FileWarning,
  FolderOutput,
  Image as ImageIcon,
  Minimize2,
  RefreshCw,
  RotateCcw,
  Save,
  Shield,
  ShieldCheck,
  Sparkles,
  TreePine,
  WrapText,
} from "lucide-vue-next";
import { computed, nextTick, ref, watch } from "vue";
import { resolveFileVisual } from "./fileIcons";
import { errorMessage, formatBytes } from "./format";
import { isSupportedArchiveEntry, resolveSudoBulkGuard } from "./bulkOperations";
import LocalFileCodeViewer from "./LocalFileCodeViewer.vue";
import LocalFileMarkdownView from "./LocalFileMarkdownView.vue";
import LocalFileMediaPreview from "./LocalFileMediaPreview.vue";
import LocalFileStructuredTreeView from "./LocalFileStructuredTreeView.vue";
import {
  formatPreviewModalTitle,
  isMediaPreviewKind,
  isPureMediaVisual,
  type MediaPreviewKind,
} from "./mediaPreview";
import {
  formatAndValidateJson,
  formatAndValidateXml,
  type JsonFormatResult,
  type XmlFormatResult,
} from "./structuredTree";
import {
  buildSafeSvgDataUri,
  countTextLines,
  detectLineEnding,
  isLocalFileConflictError,
  isPreviewSudoRetryableError,
  isSudoElevationRequiredError,
  isUserCancelledError,
} from "./sudoHelpers";
import { normalizeHighlightLanguage, type HighlightLanguage } from "./syntaxHighlight";

type PreviewViewTab = "code" | "tree" | "md-source" | "md-split" | "md-render" | "svg-graphic";

const props = defineProps<{
  open: boolean;
  entry?: DesktopLocalFileEntry;
  sudoMode: boolean;
  allowSudo?: boolean;
  canEditPermission: boolean;
  canCreatePermission?: boolean;
  fileHandlers?: DesktopMatchedFileHandler[];
  readContent: (path: string, sudo: boolean) => Promise<DesktopLocalFileContent>;
  writeContent: (
    input: DesktopWriteLocalFileContentInput,
  ) => Promise<DesktopWriteLocalFileContentResult>;
  createMediaTicket: (path: string, sudo: boolean) => Promise<DesktopLocalFileMediaTicket>;
  requestElevation: (reason: string) => Promise<DesktopSudoStatus>;
}>();

const emit = defineEmits<{
  close: [];
  saved: [result: DesktopWriteLocalFileContentResult];
  elevated: [status: DesktopSudoStatus];
  notify: [message: string, kind: "success" | "error"];
  "open-with": [handler: DesktopMatchedFileHandler];
  "browse-archive": [entry: DesktopLocalFileEntry];
  "extract-archive": [entry: DesktopLocalFileEntry];
  "download-entry": [entry: DesktopLocalFileEntry];
}>();

const loading = ref(false);
const saving = ref(false);
const loadError = ref("");
const conflictDetected = ref(false);
const fileData = ref<DesktopLocalFileContent>();
const mediaTicket = ref<DesktopLocalFileMediaTicket>();
const savedText = ref("");
const draftText = ref("");
const expectedSha256 = ref<string | null>(null);
const editing = ref(false);
const wordWrap = ref(false);
const viewTab = ref<PreviewViewTab>("code");
const copied = ref(false);
const elevatedForSave = ref(false);

const editorTextarea = ref<HTMLTextAreaElement>();
const editorGutter = ref<HTMLElement>();
let copyTimer: number | undefined;

const visual = computed(() => {
  const target = fileData.value ?? props.entry;
  if (!target) {
    return resolveFileVisual({ name: "unknown", entryKind: "file", extension: "" });
  }
  return resolveFileVisual({
    name: target.name,
    entryKind: props.entry?.entryKind ?? "file",
    extension: target.extension,
  });
});

const effectiveLanguage = computed<HighlightLanguage>(() => {
  const fromVisual = visual.value.language;
  if (fromVisual !== "plaintext") return fromVisual;
  return normalizeHighlightLanguage(fileData.value?.language);
});

const activeText = computed(() => (editing.value ? draftText.value : savedText.value));
const isDirty = computed(() => editing.value && draftText.value !== savedText.value);
const lineEnding = computed(() => detectLineEnding(activeText.value));
const editorLineCount = computed(() => countTextLines(draftText.value));

const isSvgFile = computed(() => {
  const ext = (fileData.value?.extension ?? props.entry?.extension ?? "").toLowerCase();
  const name = (fileData.value?.name ?? props.entry?.name ?? "").toLowerCase();
  return ext === ".svg" || ext === "svg" || name.endsWith(".svg");
});

const isPureMedia = computed(() => isPureMediaVisual(visual.value, isSvgFile.value));

const isArchiveEntry = computed(() => (props.entry ? isSupportedArchiveEntry(props.entry) : false));
const registeredHandlers = computed(() => props.fileHandlers ?? []);
const previewExtractGuard = computed(() =>
  resolveSudoBulkGuard(props.sudoMode, "将当前归档文件解压到指定目录"),
);

const activeMediaKind = computed<MediaPreviewKind | null>(() => {
  if (mediaTicket.value) return mediaTicket.value.mediaKind;
  if (isMediaPreviewKind(visual.value.previewKind)) return visual.value.previewKind;
  return null;
});

const modalTitle = computed(() =>
  formatPreviewModalTitle({
    entryName: props.entry?.name,
    editing: editing.value,
    mediaKind:
      isPureMedia.value || (isSvgFile.value && viewTab.value === "svg-graphic")
        ? activeMediaKind.value
        : null,
  }),
);

const isJsonFamily = computed(() => {
  if (fileData.value?.isBinary) return false;
  return (
    visual.value.previewKind === "json" ||
    effectiveLanguage.value === "json" ||
    effectiveLanguage.value === "jsonc"
  );
});

const isJsoncAllowed = computed(() => {
  const ext = (fileData.value?.extension ?? props.entry?.extension ?? "").toLowerCase();
  const name = (fileData.value?.name ?? props.entry?.name ?? "").toLowerCase();
  return (
    effectiveLanguage.value === "jsonc" ||
    ext === ".jsonc" ||
    ext === "jsonc" ||
    name.endsWith(".jsonc") ||
    name === "tsconfig.json"
  );
});

const isXmlFamily = computed(() => {
  if (fileData.value?.isBinary) return false;
  return (
    isSvgFile.value ||
    visual.value.previewKind === "xml" ||
    effectiveLanguage.value === "xml" ||
    effectiveLanguage.value === "html"
  );
});

const isMarkdownFamily = computed(() => {
  if (fileData.value?.isBinary) return false;
  return visual.value.previewKind === "markdown" || effectiveLanguage.value === "markdown";
});

const jsonValidation = computed<JsonFormatResult | null>(() => {
  if (!isJsonFamily.value || !fileData.value || fileData.value.isBinary) return null;
  return formatAndValidateJson(activeText.value, isJsoncAllowed.value);
});

const xmlValidation = computed<XmlFormatResult | null>(() => {
  if (!isXmlFamily.value || !fileData.value || fileData.value.isBinary) return null;
  return formatAndValidateXml(activeText.value);
});

const svgDataUri = computed(() =>
  isSvgFile.value && !fileData.value?.isBinary ? buildSafeSvgDataUri(activeText.value) : "",
);

const canEnterEdit = computed(() => {
  if (isPureMedia.value) return false;
  const content = fileData.value;
  if (!content || content.isBinary || content.truncated) return false;
  if (!props.canEditPermission) return false;
  return content.writable || content.canSudoWrite || props.sudoMode || elevatedForSave.value;
});

const requiresSudoSaveButton = computed(() => {
  const content = fileData.value;
  if (!content) return false;
  return !content.writable && content.canSudoWrite && !props.sudoMode && !elevatedForSave.value;
});

function pickDefaultTab(): PreviewViewTab {
  if (isSvgFile.value) return "svg-graphic";
  if (isMarkdownFamily.value) return "md-render";
  return "code";
}

async function loadFromDisk(forceSudo?: boolean): Promise<void> {
  const target = props.entry;
  if (!target) return;
  loading.value = true;
  loadError.value = "";
  conflictDetected.value = false;
  try {
    const useSudo = forceSudo ?? (props.sudoMode || elevatedForSave.value);

    // Pure raster image / audio / video files stream via short-lived HTTP Range media tickets
    if (isPureMedia.value) {
      let ticket: DesktopLocalFileMediaTicket;
      try {
        ticket = await props.createMediaTicket(target.path, useSudo);
      } catch (err) {
        if (isPreviewSudoRetryableError(err, Boolean(props.allowSudo), useSudo)) {
          const status = await props.requestElevation(`预览受保护媒体文件 ${target.name}`);
          elevatedForSave.value = true;
          emit("elevated", status);
          ticket = await props.createMediaTicket(target.path, true);
        } else {
          throw err;
        }
      }
      mediaTicket.value = ticket;
      fileData.value = undefined;
      editing.value = false;
      return;
    }

    let data: DesktopLocalFileContent;
    try {
      data = await props.readContent(target.path, useSudo);
    } catch (err) {
      if (isPreviewSudoRetryableError(err, Boolean(props.allowSudo), useSudo)) {
        const status = await props.requestElevation(`读取受保护文件 ${target.name}`);
        elevatedForSave.value = true;
        emit("elevated", status);
        data = await props.readContent(target.path, true);
      } else {
        throw err;
      }
    }
    fileData.value = data;
    savedText.value = data.content;
    draftText.value = data.content;
    expectedSha256.value = data.sha256;
    editing.value = false;
    viewTab.value = pickDefaultTab();

    // Obtain signed media ticket for SVG graphic rendering as well
    if (isSvgFile.value && !data.isBinary) {
      try {
        mediaTicket.value = await props.createMediaTicket(
          target.path,
          props.sudoMode || elevatedForSave.value,
        );
      } catch {
        mediaTicket.value = undefined;
      }
    } else {
      mediaTicket.value = undefined;
    }
  } catch (error) {
    if (isUserCancelledError(error)) {
      emit("close");
      return;
    }
    loadError.value = errorMessage(error, "读取文件内容失败");
  } finally {
    loading.value = false;
  }
}

watch(
  () => [props.open, props.entry?.path] as const,
  ([open]) => {
    if (!open || !props.entry) {
      mediaTicket.value = undefined;
      editing.value = false;
      return;
    }
    fileData.value = undefined;
    mediaTicket.value = undefined;
    savedText.value = "";
    draftText.value = "";
    expectedSha256.value = null;
    editing.value = false;
    elevatedForSave.value = false;
    conflictDetected.value = false;
    copied.value = false;
    void loadFromDisk();
  },
  { immediate: true },
);

function toggleEditing(): void {
  if (!canEnterEdit.value) return;
  editing.value = !editing.value;
  if (editing.value) {
    if (viewTab.value === "tree" || viewTab.value === "svg-graphic") {
      viewTab.value = "code";
    } else if (viewTab.value === "md-render") {
      viewTab.value = "md-split";
    }
    void nextTick(() => {
      editorTextarea.value?.focus();
    });
  }
}

function revertDraft(): void {
  draftText.value = savedText.value;
  conflictDetected.value = false;
}

function formatJsonDraft(minify = false): void {
  const res = formatAndValidateJson(draftText.value, isJsoncAllowed.value);
  if (!res.ok) {
    emit(
      "notify",
      res.line
        ? `JSON 第 ${res.line} 行 第 ${res.column ?? 1} 列语法错误：${res.error}`
        : `JSON 语法错误：${res.error}`,
      "error",
    );
    return;
  }
  draftText.value = minify ? res.minified : `${res.formatted}\n`;
}

function formatXmlDraft(): void {
  const res = formatAndValidateXml(draftText.value);
  if (!res.ok) {
    emit(
      "notify",
      res.line ? `XML 第 ${res.line} 行语法错误：${res.error}` : `XML 语法错误：${res.error}`,
      "error",
    );
    return;
  }
  draftText.value = `${res.formatted}\n`;
}

function syncEditorScroll(): void {
  if (!editorTextarea.value || !editorGutter.value) return;
  editorGutter.value.scrollTop = editorTextarea.value.scrollTop;
}

function onEditorKeydown(event: KeyboardEvent): void {
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "s") {
    event.preventDefault();
    if (requiresSudoSaveButton.value) {
      void saveFile(true);
    } else {
      void saveFile(false);
    }
    return;
  }

  if (event.key === "Tab") {
    event.preventDefault();
    const el = editorTextarea.value;
    if (!el) return;
    const start = el.selectionStart;
    const end = el.selectionEnd;
    draftText.value = `${draftText.value.slice(0, start)}  ${draftText.value.slice(end)}`;
    void nextTick(() => {
      el.selectionStart = start + 2;
      el.selectionEnd = start + 2;
    });
  }
}

async function copyContent(): Promise<void> {
  const text = activeText.value;
  let ok = false;
  try {
    if (navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
      ok = true;
    }
  } catch {
    ok = false;
  }
  if (!ok) {
    const host = document.querySelector("dialog[open]") ?? document.body;
    const textarea = document.createElement("textarea");
    try {
      textarea.value = text;
      textarea.setAttribute("readonly", "");
      textarea.style.position = "fixed";
      textarea.style.top = "-9999px";
      textarea.style.left = "-9999px";
      host.appendChild(textarea);
      textarea.focus();
      textarea.select();
      ok = document.execCommand("copy");
    } catch {
      ok = false;
    } finally {
      textarea.remove();
    }
  }
  copied.value = ok;
  if (copyTimer !== undefined) window.clearTimeout(copyTimer);
  if (ok) {
    copyTimer = window.setTimeout(() => {
      copied.value = false;
    }, 1600);
  }
}

async function saveFile(withExplicitSudoElevation: boolean): Promise<void> {
  const content = fileData.value;
  if (!content || saving.value || content.isBinary || content.truncated) return;

  saving.value = true;
  try {
    let useSudo = props.sudoMode || elevatedForSave.value;

    if (withExplicitSudoElevation && !useSudo) {
      const status = await props.requestElevation(`以管理员权限保存 ${content.name}`);
      elevatedForSave.value = true;
      useSudo = true;
      emit("elevated", status);
    }

    let result: DesktopWriteLocalFileContentResult;
    try {
      result = await props.writeContent({
        path: content.path,
        content: draftText.value,
        expectedSha256: expectedSha256.value,
        sudo: useSudo,
      });
    } catch (err) {
      if (isSudoElevationRequiredError(err)) {
        const status = await props.requestElevation(`以管理员权限保存 ${content.name}`);
        elevatedForSave.value = true;
        emit("elevated", status);
        result = await props.writeContent({
          path: content.path,
          content: draftText.value,
          expectedSha256: expectedSha256.value,
          sudo: true,
        });
      } else {
        throw err;
      }
    }

    expectedSha256.value = result.sha256;
    savedText.value = draftText.value;
    conflictDetected.value = false;
    fileData.value = {
      ...content,
      sizeBytes: result.sizeBytes,
      modifiedAt: result.modifiedAt,
      sha256: result.sha256,
    };
    emit("saved", result);
    emit("notify", `已保存 ${content.name}`, "success");
  } catch (error) {
    if (isUserCancelledError(error)) return;
    if (isLocalFileConflictError(error)) {
      conflictDetected.value = true;
      emit("notify", "保存失败：磁盘文件已被并发修改，请重新加载最新内容", "error");
      return;
    }
    emit("notify", errorMessage(error, "保存文件失败"), "error");
  } finally {
    saving.value = false;
  }
}

async function retryWithExplicitSudo(): Promise<void> {
  const target = props.entry;
  if (!target) return;
  try {
    const status = await props.requestElevation(`以 Sudo 权限预览 ${target.name}`);
    elevatedForSave.value = true;
    emit("elevated", status);
    await loadFromDisk(true);
  } catch (error) {
    if (!isUserCancelledError(error)) {
      loadError.value = errorMessage(error, "Sudo 提权预览失败");
    }
  }
}

async function reloadAfterConflict(): Promise<void> {
  await loadFromDisk(props.sudoMode || elevatedForSave.value);
  emit("notify", "已重新加载磁盘最新文件内容", "success");
}

function handleModalConfirm(): void {
  if (editing.value && isDirty.value) {
    void saveFile(requiresSudoSaveButton.value);
    return;
  }
  emit("close");
}
</script>

<template>
  <FormModal
    :open="open"
    :title="modalTitle"
    :busy="saving"
    :maximizable="true"
    :show-reset="false"
    :confirm-text="
      editing && isDirty ? (requiresSudoSaveButton ? '以 Sudo 提权保存' : '保存') : '关闭'
    "
    busy-text="保存中…"
    class="lf-preview-modal"
    @cancel="emit('close')"
    @confirm="handleModalConfirm"
  >
    <template v-if="isDirty" #title-extra>
      <span class="lf-meta-pill warning">未保存更改</span>
    </template>

    <template #footer-actions>
      <template v-if="entry && !editing">
        <button
          v-if="isArchiveEntry"
          type="button"
          class="button"
          data-testid="local-file-preview-browse-archive"
          @click="emit('browse-archive', entry)"
        >
          <FileArchive :size="14" />
          浏览归档
        </button>
        <button
          v-if="isArchiveEntry && canCreatePermission"
          type="button"
          class="button"
          :disabled="previewExtractGuard.disabled"
          :aria-description="previewExtractGuard.title"
          data-testid="local-file-preview-extract-archive"
          @click="emit('extract-archive', entry)"
        >
          <FolderOutput :size="14" />
          解压到…
        </button>
        <button
          v-for="handler in registeredHandlers"
          :key="`${handler.appId}:${handler.handlerId}`"
          type="button"
          class="button"
          :data-testid="`local-file-preview-handler-${handler.appId}-${handler.handlerId}`"
          @click="emit('open-with', handler)"
        >
          <Sparkles :size="14" />
          {{ handler.handlerName }}
        </button>
        <button
          type="button"
          class="button"
          data-testid="local-file-preview-download"
          @click="emit('download-entry', entry)"
        >
          <Download :size="14" />
          下载
        </button>
      </template>
      <template v-if="editing">
        <button
          type="button"
          class="button secondary"
          :disabled="!isDirty || saving"
          @click="revertDraft"
        >
          <RotateCcw :size="14" />
          还原
        </button>
        <button
          v-if="requiresSudoSaveButton"
          type="button"
          class="button"
          :disabled="saving"
          data-testid="local-file-sudo-save"
          @click="saveFile(true)"
        >
          <ShieldCheck :size="14" />
          以 Sudo 提权保存
        </button>
        <button
          v-else
          type="button"
          class="button"
          :disabled="!isDirty || saving"
          data-testid="local-file-save"
          @click="saveFile(false)"
        >
          <Save :size="14" />
          保存 (Ctrl+S)
        </button>
      </template>
    </template>

    <div class="lf-preview-shell">
      <div v-if="loading" class="lf-preview-empty">
        {{ isPureMedia ? "正在建立安全流式媒体通道…" : "正在读取宿主机文件内容…" }}
      </div>

      <div v-else-if="loadError" class="lf-preview-empty">
        <p style="margin: 0 0 10px; color: var(--danger)">{{ loadError }}</p>
        <div class="lf-inline-row">
          <button
            v-if="allowSudo && !sudoMode && !elevatedForSave"
            type="button"
            class="lf-btn primary"
            data-testid="local-file-preview-sudo-retry"
            @click="retryWithExplicitSudo"
          >
            <Shield :size="14" />
            以 Sudo 提权预览
          </button>
          <button type="button" class="lf-btn" @click="loadFromDisk()">
            <RefreshCw :size="14" />
            重试
          </button>
        </div>
      </div>

      <!-- Pure Image / Audio / Video Streaming Preview -->
      <template v-else-if="isPureMedia && mediaTicket && entry">
        <div class="lf-preview-meta-strip">
          <div class="lf-preview-file-head">
            <span class="lf-icon-badge" :style="{ '--lf-icon-accent': visual.colorVar }">
              <component :is="visual.icon" :size="16" />
            </span>
            <div class="lf-preview-title-col">
              <strong class="lf-preview-filename">{{ mediaTicket.name || entry.name }}</strong>
              <span class="lf-mono lf-muted lf-preview-path">
                {{ entry.path }}
              </span>
            </div>
          </div>

          <div class="lf-preview-badges">
            <span class="lf-meta-pill">{{ visual.label }}</span>
            <span v-if="mediaTicket.contentType" class="lf-meta-pill mono">
              {{ mediaTicket.contentType }}
            </span>
            <span class="lf-meta-pill num">{{ formatBytes(mediaTicket.sizeBytes) }}</span>
            <span v-if="entry.modeOctal" class="lf-meta-pill mono">
              {{ entry.modeOctal }}
              <template v-if="entry.ownerName">
                · {{ entry.ownerName }}:{{ entry.groupName }}
              </template>
            </span>
            <span v-if="sudoMode || elevatedForSave" class="lf-meta-pill warning">
              <ShieldCheck :size="12" />
              Sudo 提权
            </span>
          </div>
        </div>

        <div class="lf-preview-stage">
          <LocalFileMediaPreview
            :active="open"
            :media-kind="mediaTicket.mediaKind"
            :src="mediaTicket.url"
            :name="mediaTicket.name || entry.name"
            :format-label="visual.label"
            :content-type="mediaTicket.contentType"
            :size-bytes="mediaTicket.sizeBytes"
            @reload="loadFromDisk()"
          />
        </div>
      </template>

      <template v-else-if="fileData">
        <!-- Header Metadata Strip -->
        <div class="lf-preview-meta-strip">
          <div class="lf-preview-file-head">
            <span class="lf-icon-badge" :style="{ '--lf-icon-accent': visual.colorVar }">
              <component :is="visual.icon" :size="16" />
            </span>
            <div class="lf-preview-title-col">
              <strong class="lf-preview-filename">{{ fileData.name }}</strong>
              <span class="lf-mono lf-muted lf-preview-path">
                {{ fileData.path }}
              </span>
            </div>
          </div>

          <div class="lf-preview-badges">
            <span class="lf-meta-pill">{{ visual.label }}</span>
            <span v-if="!fileData.isBinary" class="lf-meta-pill mono">UTF-8</span>
            <span v-if="!fileData.isBinary" class="lf-meta-pill mono">{{ lineEnding }}</span>
            <span class="lf-meta-pill num">{{ formatBytes(fileData.sizeBytes) }}</span>
            <span v-if="fileData.modeOctal" class="lf-meta-pill mono">
              {{ fileData.modeOctal }}
              <template v-if="fileData.ownerName">
                · {{ fileData.ownerName }}:{{ fileData.groupName }}
              </template>
            </span>
            <span v-if="sudoMode || elevatedForSave" class="lf-meta-pill warning">
              <ShieldCheck :size="12" />
              Sudo 提权
            </span>
            <span v-else-if="fileData.writable" class="lf-meta-pill success">可读写</span>
            <span v-else-if="fileData.canSudoWrite" class="lf-meta-pill info">
              <Shield :size="12" />
              只读（支持 Sudo 保存）
            </span>
            <span v-else class="lf-meta-pill">只读</span>
          </div>
        </div>

        <!-- 409 Concurrent Conflict Banner -->
        <div v-if="conflictDetected" class="lf-banner danger" role="alert">
          <AlertTriangle :size="14" />
          <span>
            保存冲突 (409)：该文件在磁盘上已被其他进程更新，系统已阻止覆盖以保护磁盘数据。
          </span>
          <button type="button" class="lf-btn" @click="reloadAfterConflict">
            <RefreshCw :size="13" />
            重新加载磁盘最新内容
          </button>
        </div>

        <!-- Truncated Large File Protection Banner -->
        <div v-if="fileData.truncated" class="lf-banner info" role="status">
          <AlertTriangle :size="14" />
          <span>文件较大，仅预览前 1 MB 内容，在线编辑已禁用以保护原文件完整性</span>
        </div>

        <!-- Binary File Summary Card -->
        <div v-if="fileData.isBinary" class="lf-binary-card">
          <div class="lf-binary-icon" :style="{ '--lf-icon-accent': visual.colorVar }">
            <FileWarning v-if="visual.previewKind === 'binary'" :size="28" />
            <component :is="visual.icon" v-else :size="28" />
          </div>
          <h3 class="lf-binary-title">二进制文件暂不支持文本编辑</h3>
          <p class="lf-binary-sub">
            已识别为「{{ visual.label }}」，为防止破坏原始二进制字节流，仅展示元数据与校验摘要。
          </p>
          <div v-if="entry" class="lf-inline-row lf-binary-actions">
            <button
              v-if="isArchiveEntry"
              type="button"
              class="lf-btn primary"
              @click="emit('browse-archive', entry)"
            >
              <FileArchive :size="14" />
              浏览归档
            </button>
            <button
              v-if="isArchiveEntry && canCreatePermission"
              type="button"
              class="lf-btn"
              :disabled="previewExtractGuard.disabled"
              :aria-description="previewExtractGuard.title"
              @click="emit('extract-archive', entry)"
            >
              <FolderOutput :size="14" />
              解压到…
            </button>
            <button
              v-for="handler in registeredHandlers"
              :key="`${handler.appId}:${handler.handlerId}`"
              type="button"
              class="lf-btn primary"
              @click="emit('open-with', handler)"
            >
              <Sparkles :size="14" />
              {{ handler.handlerName }}
            </button>
            <button type="button" class="lf-btn" @click="emit('download-entry', entry)">
              <Download :size="14" />
              下载文件
            </button>
          </div>
          <dl class="lf-binary-dl">
            <dt>MIME / 类型</dt>
            <dd>{{ entry?.contentType || visual.label }}</dd>
            <dt>文件大小</dt>
            <dd class="lf-num">
              {{ formatBytes(fileData.sizeBytes) }}（{{ fileData.sizeBytes.toLocaleString() }}
              字节）
            </dd>
            <dt>POSIX 权限</dt>
            <dd class="lf-mono">
              {{ fileData.modeOctal || "—" }}
              <template v-if="fileData.ownerName">
                ({{ fileData.ownerName }}:{{ fileData.groupName }})
              </template>
            </dd>
            <dt>最后修改</dt>
            <dd class="lf-num">
              {{ formatDesktopDateTime(fileData.modifiedAt, { includeZoneLabel: false }) }}
            </dd>
            <dt>SHA-256</dt>
            <dd class="lf-mono">{{ fileData.sha256 || "—" }}</dd>
          </dl>
        </div>

        <!-- Text / Code / Structured / SVG / Markdown Workspace -->
        <template v-else>
          <div class="lf-preview-toolbar">
            <!-- View Mode Switcher -->
            <div class="lf-seg-group" role="tablist" aria-label="预览视图模式">
              <template v-if="isSvgFile">
                <button
                  type="button"
                  role="tab"
                  class="lf-seg-btn"
                  :class="{ active: viewTab === 'svg-graphic' }"
                  @click="viewTab = 'svg-graphic'"
                >
                  <ImageIcon :size="13" />
                  图形预览
                </button>
                <button
                  type="button"
                  role="tab"
                  class="lf-seg-btn"
                  :class="{ active: viewTab === 'code' }"
                  @click="viewTab = 'code'"
                >
                  <Code2 :size="13" />
                  XML 源码
                </button>
                <button
                  type="button"
                  role="tab"
                  class="lf-seg-btn"
                  :class="{ active: viewTab === 'tree' }"
                  @click="viewTab = 'tree'"
                >
                  <TreePine :size="13" />
                  结构树
                </button>
              </template>

              <template v-else-if="isJsonFamily || isXmlFamily">
                <button
                  type="button"
                  role="tab"
                  class="lf-seg-btn"
                  :class="{ active: viewTab === 'code' }"
                  @click="viewTab = 'code'"
                >
                  <Code2 :size="13" />
                  代码高亮
                </button>
                <button
                  type="button"
                  role="tab"
                  class="lf-seg-btn"
                  :class="{ active: viewTab === 'tree' }"
                  @click="viewTab = 'tree'"
                >
                  <TreePine :size="13" />
                  结构树
                </button>
              </template>

              <template v-else-if="isMarkdownFamily">
                <button
                  type="button"
                  role="tab"
                  class="lf-seg-btn"
                  :class="{ active: viewTab === 'md-source' }"
                  @click="viewTab = 'md-source'"
                >
                  <Code2 :size="13" />
                  源码
                </button>
                <button
                  type="button"
                  role="tab"
                  class="lf-seg-btn"
                  :class="{ active: viewTab === 'md-split' }"
                  @click="viewTab = 'md-split'"
                >
                  <Columns2 :size="13" />
                  分栏
                </button>
                <button
                  type="button"
                  role="tab"
                  class="lf-seg-btn"
                  :class="{ active: viewTab === 'md-render' }"
                  @click="viewTab = 'md-render'"
                >
                  <Eye :size="13" />
                  渲染预览
                </button>
              </template>

              <template v-else>
                <button type="button" role="tab" class="lf-seg-btn active">
                  <Code2 :size="13" />
                  代码高亮 ({{ effectiveLanguage }})
                </button>
              </template>
            </div>

            <!-- JSON / XML Validation Status Badge -->
            <template v-if="jsonValidation">
              <span v-if="jsonValidation.ok" class="lf-valid-badge ok">
                <CheckCircle2 :size="13" />
                JSON 语法有效
              </span>
              <span v-else class="lf-valid-badge err lf-num">
                <AlertTriangle :size="13" />
                <template v-if="jsonValidation.line">
                  第 {{ jsonValidation.line }} 行 第 {{ jsonValidation.column ?? 1 }} 列语法错误
                </template>
                <template v-else>JSON 语法错误</template>
              </span>
            </template>

            <template v-else-if="xmlValidation">
              <span v-if="xmlValidation.ok" class="lf-valid-badge ok">
                <CheckCircle2 :size="13" />
                XML 结构有效
              </span>
              <span v-else class="lf-valid-badge err lf-num">
                <AlertTriangle :size="13" />
                <template v-if="xmlValidation.line">
                  第 {{ xmlValidation.line }} 行语法错误
                </template>
                <template v-else>XML 语法错误</template>
              </span>
            </template>

            <span class="lf-preview-spacer" />

            <!-- Formatters & Utility Controls -->
            <div class="lf-inline-row">
              <template v-if="editing && isJsonFamily">
                <button
                  type="button"
                  class="lf-btn"
                  :disabled="!jsonValidation?.ok"
                  @click="formatJsonDraft(false)"
                >
                  <Sparkles :size="13" />
                  格式化
                </button>
                <button
                  type="button"
                  class="lf-btn"
                  :disabled="!jsonValidation?.ok"
                  @click="formatJsonDraft(true)"
                >
                  <Minimize2 :size="13" />
                  压缩
                </button>
              </template>

              <template v-else-if="editing && isXmlFamily">
                <button
                  type="button"
                  class="lf-btn"
                  :disabled="!xmlValidation?.ok"
                  @click="formatXmlDraft"
                >
                  <Sparkles :size="13" />
                  格式化
                </button>
              </template>

              <button
                type="button"
                class="lf-btn"
                :class="{ active: wordWrap }"
                @click="wordWrap = !wordWrap"
              >
                <WrapText :size="13" />
                自动换行
              </button>

              <button
                v-for="handler in entry ? registeredHandlers : []"
                :key="`${handler.appId}:${handler.handlerId}`"
                type="button"
                class="lf-btn"
                @click="emit('open-with', handler)"
              >
                <Sparkles :size="14" />
                {{ handler.handlerName }}
              </button>

              <button type="button" class="lf-btn" @click="copyContent">
                <Check v-if="copied" :size="13" />
                <Copy v-else :size="13" />
                {{ copied ? "已复制" : "复制" }}
              </button>

              <button
                v-if="canEnterEdit"
                type="button"
                class="lf-btn"
                :class="{ primary: !editing, active: editing }"
                data-testid="local-file-toggle-edit"
                @click="toggleEditing"
              >
                <Eye v-if="editing" :size="13" />
                <Edit3 v-else :size="13" />
                {{ editing ? "退出编辑" : "编辑" }}
              </button>
            </div>
          </div>

          <!-- Content Viewport -->
          <div class="lf-preview-stage">
            <!-- SVG Rich Graphic Preview (Zoom / 1:1 / Checkerboard / Resolution) -->
            <LocalFileMediaPreview
              v-if="isSvgFile && viewTab === 'svg-graphic'"
              :active="open"
              media-kind="image"
              :src="(!editing && mediaTicket?.url) || svgDataUri"
              :name="fileData.name"
              :format-label="visual.label"
              content-type="image/svg+xml"
              :size-bytes="fileData.sizeBytes"
              @reload="loadFromDisk()"
            />

            <!-- JSON / XML Structured Tree View -->
            <template v-else-if="(isJsonFamily || isXmlFamily) && viewTab === 'tree'">
              <LocalFileStructuredTreeView v-if="jsonValidation?.ok" :root="jsonValidation.root" />
              <LocalFileStructuredTreeView
                v-else-if="xmlValidation?.ok"
                :root="xmlValidation.root"
              />
              <div v-else class="lf-preview-empty">
                <p style="margin: 0; color: var(--danger)">
                  {{
                    jsonValidation && !jsonValidation.ok
                      ? `JSON 解析失败：${jsonValidation.error}`
                      : xmlValidation && !xmlValidation.ok
                        ? `XML 解析失败：${xmlValidation.error}`
                        : "无法生成结构树，请先修复语法错误"
                  }}
                </p>
              </div>
            </template>

            <!-- Markdown Rendered Only -->
            <div v-else-if="isMarkdownFamily && viewTab === 'md-render'" class="lf-md-scroll">
              <LocalFileMarkdownView :markdown="activeText" />
            </div>

            <!-- Markdown Side-by-Side Split View -->
            <div v-else-if="isMarkdownFamily && viewTab === 'md-split'" class="lf-md-split-grid">
              <div class="lf-md-split-left">
                <div v-if="editing" class="lf-editor-pane">
                  <div ref="editorGutter" class="lf-editor-gutter lf-num" aria-hidden="true">
                    <div v-for="n in editorLineCount" :key="n" class="lf-editor-ln">{{ n }}</div>
                  </div>
                  <textarea
                    ref="editorTextarea"
                    v-model="draftText"
                    class="lf-editor-textarea"
                    :class="{ 'wrap-lines': wordWrap }"
                    spellcheck="false"
                    aria-label="Markdown 源码编辑器"
                    @scroll="syncEditorScroll"
                    @keydown="onEditorKeydown"
                  />
                </div>
                <div v-else class="lf-code-scroll">
                  <LocalFileCodeViewer
                    :code="activeText"
                    language="markdown"
                    :word-wrap="wordWrap"
                  />
                </div>
              </div>
              <div class="lf-md-split-right lf-md-scroll">
                <LocalFileMarkdownView :markdown="activeText" />
              </div>
            </div>

            <!-- Online Monospace Editor (for Code / Markdown source / JSON / XML) -->
            <div v-else-if="editing" class="lf-editor-pane">
              <div ref="editorGutter" class="lf-editor-gutter lf-num" aria-hidden="true">
                <div v-for="n in editorLineCount" :key="n" class="lf-editor-ln">{{ n }}</div>
              </div>
              <textarea
                ref="editorTextarea"
                v-model="draftText"
                class="lf-editor-textarea"
                :class="{ 'wrap-lines': wordWrap }"
                spellcheck="false"
                aria-label="文件在线编辑器"
                data-testid="local-file-editor-textarea"
                @scroll="syncEditorScroll"
                @keydown="onEditorKeydown"
              />
            </div>

            <!-- Default Read-Only Syntax Highlighted Code View -->
            <div v-else class="lf-code-scroll">
              <LocalFileCodeViewer
                :code="activeText"
                :language="effectiveLanguage"
                :word-wrap="wordWrap"
              />
            </div>
          </div>
        </template>
      </template>
    </div>
  </FormModal>
</template>
