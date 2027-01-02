<script setup lang="ts">
import { createFallbackUuid } from "@mistyberry/desktop-sdk";
import {
  Binary,
  Check,
  Clock,
  Code2,
  Copy,
  Download,
  FileText,
  Globe,
  Hash,
  Image as ImageIcon,
  PanelBottom,
  PanelRight,
  RefreshCw,
  Upload,
  Wand2,
  X,
} from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import {
  buildHexInspectorSlice,
  bytesToBase64,
  type CellTextSyntax,
  detectCellImagePayload,
  detectCellTextSyntax,
  formatAndValidateCellText,
  formatByteLengthHuman,
  isCellLikelyTruncated,
  MAX_RAW_CELL_UPLOAD_BYTES,
  textToUtf8Bytes,
  triggerBinaryDownload,
  tryParseBase64ToBytes,
  tryParseHexLiteralToBytes,
  utf8ByteLength,
} from "./cellCodecAndMagic";
import type { DataWorkbenchApi } from "./dataApi";
import { dt } from "./dataLocale";
import type {
  CellEditorActiveTab,
  CellEditorDockPlacement,
  CellEditorSelection,
  DesktopDbCellValue,
  DesktopDbTarget,
} from "./dataTypes";

const props = defineProps<{
  selection: CellEditorSelection | null;
  placement: CellEditorDockPlacement;
  dataApi: DataWorkbenchApi;
  target: DesktopDbTarget;
  database?: string | null;
  schema?: string | null;
  table: string;
  transactionId?: string | null;
  readOnly?: boolean;
}>();

const emit = defineEmits<{
  "update:placement": [placement: CellEditorDockPlacement];
  "apply-value": [payload: { rowKey: string; columnName: string; value: DesktopDbCellValue }];
  close: [];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const activeTab = ref<CellEditorActiveTab>("text");
const isNullDraft = ref(false);
const textDraft = ref("");
const binaryOverrideBytes = ref<Uint8Array | null>(null);
const syntaxOverride = ref<"auto" | CellTextSyntax>("auto");
const syntaxStatus = ref<{ ok: boolean; message: string } | null>(null);

const loadingRaw = ref(false);
const loadedFullRaw = ref(false);

const hexViewportRef = ref<HTMLElement>();
const hexScrollTop = ref(0);
const HEX_ROW_HEIGHT = 20;
const HEX_VISIBLE_ROWS = 28;

const hexFileInputRef = ref<HTMLInputElement>();
const imgFileInputRef = ref<HTMLInputElement>();
const naturalImageSize = ref<{ width: number; height: number } | null>(null);

function syncFromSelection(sel: CellEditorSelection | null): void {
  syntaxStatus.value = null;
  binaryOverrideBytes.value = null;
  loadedFullRaw.value = false;
  naturalImageSize.value = null;
  hexScrollTop.value = 0;

  if (!sel) {
    isNullDraft.value = true;
    textDraft.value = "";
    return;
  }

  if (sel.value === null || sel.value === undefined) {
    isNullDraft.value = true;
    textDraft.value = "";
  } else {
    isNullDraft.value = false;
    const strVal = String(sel.value);
    if (/^base64:/i.test(strVal)) {
      binaryOverrideBytes.value = tryParseBase64ToBytes(strVal);
      textDraft.value = strVal.slice(7);
    } else {
      textDraft.value = strVal;
    }
  }

  if (!sel.isInsertedRow && isCellLikelyTruncated(sel.value)) {
    void fetchFullRawCell(sel);
  }
}

watch(
  () => [props.selection?.rowKey, props.selection?.column.name, props.selection?.value] as const,
  () => {
    syncFromSelection(props.selection);
  },
  { immediate: true },
);

async function fetchFullRawCell(sel: CellEditorSelection): Promise<void> {
  if (loadingRaw.value || sel.isInsertedRow) return;
  loadingRaw.value = true;
  try {
    const raw = await props.dataApi.readRawCell({
      ...props.target,
      database: props.database ?? null,
      schema: props.schema ?? null,
      table: props.table,
      transactionId: props.transactionId ?? null,
      column: sel.column.name,
      primaryKey: sel.primaryKeyValues,
      rowLocator: sel.rowLocator,
    });

    loadedFullRaw.value = true;
    if (raw.isNull) {
      isNullDraft.value = true;
      textDraft.value = "";
      binaryOverrideBytes.value = null;
    } else if (raw.isBinary && raw.base64Value) {
      isNullDraft.value = false;
      binaryOverrideBytes.value = tryParseBase64ToBytes(raw.base64Value);
      textDraft.value = raw.base64Value;
    } else {
      isNullDraft.value = false;
      textDraft.value = raw.textValue ?? raw.base64Value ?? "";
      if (raw.base64Value && !raw.textValue) {
        binaryOverrideBytes.value = tryParseBase64ToBytes(raw.base64Value);
      }
    }
  } catch (err) {
    emit("notify", extractErrorMessage(err, dt("读取原始大字段失败")), "error");
  } finally {
    loadingRaw.value = false;
  }
}

const effectiveSyntax = computed<CellTextSyntax>(() => {
  if (syntaxOverride.value !== "auto") return syntaxOverride.value;
  return detectCellTextSyntax(textDraft.value, props.selection?.column.dataType);
});

const effectiveBytes = computed<Uint8Array>(() => {
  if (isNullDraft.value) return new Uint8Array(0);
  if (binaryOverrideBytes.value) return binaryOverrideBytes.value;
  const hexParsed = tryParseHexLiteralToBytes(textDraft.value);
  if (hexParsed) return hexParsed;
  const b64Parsed = tryParseBase64ToBytes(textDraft.value);
  if (b64Parsed && detectCellImagePayload(null, b64Parsed)) {
    return b64Parsed;
  }
  return textToUtf8Bytes(textDraft.value);
});

const charCount = computed(() => (isNullDraft.value ? 0 : textDraft.value.length));
const byteCount = computed(() =>
  isNullDraft.value
    ? 0
    : binaryOverrideBytes.value
      ? binaryOverrideBytes.value.byteLength
      : utf8ByteLength(textDraft.value),
);

const totalHexRows = computed(() => Math.ceil(effectiveBytes.value.byteLength / 16));
const hexStartRow = computed(() =>
  Math.max(0, Math.floor(hexScrollTop.value / HEX_ROW_HEIGHT) - 4),
);
const hexEndRow = computed(() =>
  Math.min(totalHexRows.value, hexStartRow.value + HEX_VISIBLE_ROWS + 8),
);
const visibleHexLines = computed(() =>
  buildHexInspectorSlice(effectiveBytes.value, hexStartRow.value, hexEndRow.value),
);

const detectedImage = computed(() => {
  if (isNullDraft.value) return null;
  return detectCellImagePayload(textDraft.value, binaryOverrideBytes.value);
});

const safeWebSrcDoc = computed(() => {
  if (isNullDraft.value || !textDraft.value.trim()) return "";
  return textDraft.value;
});

function handleTextInput(next: string): void {
  isNullDraft.value = false;
  binaryOverrideBytes.value = null;
  syntaxStatus.value = null;
  textDraft.value = next;
}

function handleSetNull(): void {
  if (props.readOnly) return;
  isNullDraft.value = true;
  textDraft.value = "";
  binaryOverrideBytes.value = null;
  syntaxStatus.value = null;
}

function handleSetEmptyString(): void {
  if (props.readOnly) return;
  isNullDraft.value = false;
  textDraft.value = "";
  binaryOverrideBytes.value = null;
  syntaxStatus.value = null;
}

function handleInsertCurrentTime(): void {
  if (props.readOnly) return;
  isNullDraft.value = false;
  binaryOverrideBytes.value = null;
  const now = new Date();
  const colType = (props.selection?.column.dataType ?? "").toLowerCase();
  if (colType === "date") {
    textDraft.value = now.toISOString().slice(0, 10);
  } else if (colType === "time") {
    textDraft.value = now.toISOString().slice(11, 19);
  } else {
    textDraft.value = now.toISOString().replace("T", " ").replace("Z", "");
  }
}

function handleGenerateUuid(): void {
  if (props.readOnly) return;
  isNullDraft.value = false;
  binaryOverrideBytes.value = null;
  textDraft.value = createFallbackUuid();
}

function handleFormatAndValidate(): void {
  if (isNullDraft.value) return;
  const res = formatAndValidateCellText(textDraft.value, effectiveSyntax.value);
  if (res.ok) {
    if (!props.readOnly) {
      textDraft.value = res.formatted;
    }
    syntaxStatus.value = { ok: true, message: dt("语法校验通过") };
  } else {
    syntaxStatus.value = { ok: false, message: `${dt("格式化失败")}: ${res.error}` };
  }
}

async function handleCopyText(): Promise<void> {
  const ok = await props.dataApi.copyText(isNullDraft.value ? "NULL" : textDraft.value);
  emit("notify", ok ? dt("已复制到剪贴板") : dt("剪贴板不可用"), ok ? "success" : "warning");
}

function handleApplyToRow(): void {
  if (!props.selection || props.readOnly) return;
  let finalVal: DesktopDbCellValue;
  if (isNullDraft.value) {
    finalVal = null;
  } else if (binaryOverrideBytes.value) {
    finalVal = `base64:${bytesToBase64(binaryOverrideBytes.value)}`;
  } else {
    finalVal = textDraft.value;
  }

  emit("apply-value", {
    rowKey: props.selection.rowKey,
    columnName: props.selection.column.name,
    value: finalVal,
  });
  emit("notify", dt("已将单元格修改写回当前行"), "success");
}

async function handleBinaryFileSelected(event: Event): Promise<void> {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file || props.readOnly) return;

  if (file.size > MAX_RAW_CELL_UPLOAD_BYTES) {
    emit("notify", dt("文件体积超过8MiB上限"), "warning");
    return;
  }

  const buf = await file.arrayBuffer();
  const bytes = new Uint8Array(buf);
  isNullDraft.value = false;
  binaryOverrideBytes.value = bytes;
  textDraft.value = bytesToBase64(bytes);
  naturalImageSize.value = null;
  emit("notify", dt("已加载二进制文件至编辑器"), "success");
}

function handleDownloadBinary(): void {
  const colName = props.selection?.column.name ?? "cell";
  const img = detectedImage.value;
  if (img) {
    triggerBinaryDownload(img.bytes, `${props.table}_${colName}.${img.extension}`, img.mimeType);
    return;
  }
  triggerBinaryDownload(effectiveBytes.value, `${props.table}_${colName}.bin`);
}

function handleImageLoaded(event: Event): void {
  const img = event.target as HTMLImageElement;
  naturalImageSize.value = {
    width: img.naturalWidth,
    height: img.naturalHeight,
  };
}
</script>

<template>
  <aside
    class="dw-cell-dock"
    :class="props.placement === 'right' ? 'is-right' : 'is-bottom'"
    :aria-label="dt('四合一单元格编辑器')"
    data-testid="cell-editor-dock"
  >
    <div class="dw-dock-header">
      <div class="dw-toolbar-group">
        <div class="db-segmented" role="tablist" :aria-label="dt('四合一单元格编辑器')">
          <button
            type="button"
            role="tab"
            class="db-segment-btn"
            :class="{ 'is-active': activeTab === 'text' }"
            :aria-selected="activeTab === 'text'"
            @click="activeTab = 'text'"
          >
            <FileText :size="14" />
            <span>{{ dt("文本") }}</span>
          </button>

          <button
            type="button"
            role="tab"
            class="db-segment-btn"
            :class="{ 'is-active': activeTab === 'hex' }"
            :aria-selected="activeTab === 'hex'"
            @click="activeTab = 'hex'"
          >
            <Binary :size="14" />
            <span>{{ dt("十六进制") }}</span>
          </button>

          <button
            type="button"
            role="tab"
            class="db-segment-btn"
            :class="{ 'is-active': activeTab === 'image' }"
            :aria-selected="activeTab === 'image'"
            @click="activeTab = 'image'"
          >
            <ImageIcon :size="14" />
            <span>{{ dt("图像") }}</span>
          </button>

          <button
            type="button"
            role="tab"
            class="db-segment-btn"
            :class="{ 'is-active': activeTab === 'web' }"
            :aria-selected="activeTab === 'web'"
            @click="activeTab = 'web'"
          >
            <Globe :size="14" />
            <span>{{ dt("网页") }}</span>
          </button>
        </div>

        <template v-if="props.selection">
          <span class="db-pill dw-mono" data-tone="info">
            {{ props.selection.column.name }} · {{ props.selection.column.dataType }}
          </span>
          <span class="db-stat-chip dw-tabular">
            {{ charCount }} {{ dt("字符") }} · {{ formatByteLengthHuman(byteCount) }}
          </span>
          <span v-if="loadedFullRaw" class="db-pill" data-tone="success">
            {{ dt("完整原始值已加载") }}
          </span>
        </template>
      </div>

      <div class="dw-toolbar-group">
        <button
          v-if="props.selection && !props.selection.isInsertedRow"
          type="button"
          class="db-icon-btn"
          :disabled="loadingRaw"
          :aria-label="dt('重新拉取原始单元格')"
          :title="dt('重新拉取原始单元格')"
          @click="fetchFullRawCell(props.selection)"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loadingRaw }" />
        </button>

        <button
          type="button"
          class="db-icon-btn"
          :aria-label="props.placement === 'bottom' ? dt('右侧停靠') : dt('底部停靠')"
          :title="props.placement === 'bottom' ? dt('右侧停靠') : dt('底部停靠')"
          @click="emit('update:placement', props.placement === 'bottom' ? 'right' : 'bottom')"
        >
          <PanelRight v-if="props.placement === 'bottom'" :size="14" />
          <PanelBottom v-else :size="14" />
        </button>

        <button
          type="button"
          class="db-icon-btn"
          :aria-label="dt('关闭单元格编辑器')"
          :title="dt('关闭单元格编辑器')"
          @click="emit('close')"
        >
          <X :size="14" />
        </button>
      </div>
    </div>

    <template v-if="props.selection">
      <!-- Quick Action Strip -->
      <div class="dw-dock-quickbar">
        <div class="dw-toolbar-group">
          <button
            type="button"
            class="button db-toolbar-btn"
            :class="{ 'dw-toggle-btn is-active': isNullDraft }"
            :disabled="props.readOnly"
            data-testid="btn-cell-set-null"
            @click="handleSetNull"
          >
            <span>{{ dt("设为 NULL") }}</span>
          </button>

          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="props.readOnly"
            @click="handleSetEmptyString"
          >
            <span>{{ dt("设为空串 ''") }}</span>
          </button>

          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="props.readOnly"
            @click="handleInsertCurrentTime"
          >
            <Clock :size="14" />
            <span>{{ dt("填入当前时间") }}</span>
          </button>

          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="props.readOnly"
            data-testid="btn-cell-gen-uuid"
            @click="handleGenerateUuid"
          >
            <Hash :size="14" />
            <span>{{ dt("生成 UUID") }}</span>
          </button>
        </div>

        <div class="dw-toolbar-group">
          <button
            type="button"
            class="button db-toolbar-btn primary"
            :disabled="props.readOnly"
            data-testid="btn-cell-apply"
            @click="handleApplyToRow"
          >
            <Check :size="14" />
            <span>{{ dt("写回当前行") }}</span>
          </button>
        </div>
      </div>

      <div v-if="loadingRaw" class="db-pane-placeholder">
        {{ dt("正在拉取完整未截断原始字段数据…") }}
      </div>

      <!-- Tab 1: Text (JSON / XML / SQL Syntax & Format/Validate) -->
      <div v-else-if="activeTab === 'text'" class="dw-dock-body">
        <div class="dw-hex-toolbar">
          <div class="dw-toolbar-group">
            <label class="db-inline-control">
              <Code2 :size="14" />
              <span>{{ dt("语法格式") }}</span>
              <select
                v-model="syntaxOverride"
                class="db-compact-select"
                :aria-label="dt('语法格式')"
              >
                <option value="auto">
                  {{ dt("自动识别") }} ({{ effectiveSyntax.toUpperCase() }})
                </option>
                <option value="json">JSON</option>
                <option value="xml">XML</option>
                <option value="sql">SQL</option>
                <option value="html">HTML</option>
                <option value="plain">{{ dt("纯文本") }}</option>
              </select>
            </label>

            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="isNullDraft || effectiveSyntax === 'plain'"
              @click="handleFormatAndValidate"
            >
              <Wand2 :size="14" />
              <span>{{ dt("格式化 & 校验") }}</span>
            </button>

            <span
              v-if="syntaxStatus"
              class="db-pill"
              :data-tone="syntaxStatus.ok ? 'success' : 'danger'"
            >
              {{ syntaxStatus.message }}
            </span>
          </div>

          <button type="button" class="button db-toolbar-btn" @click="handleCopyText">
            <Copy :size="14" />
            <span>{{ dt("复制文本") }}</span>
          </button>
        </div>

        <textarea
          class="dw-text-editor-area"
          :value="isNullDraft ? '' : textDraft"
          :readonly="props.readOnly"
          :placeholder="
            isNullDraft ? dt('当前单元格为 NULL。可输入内容或使用上方快捷操作赋值。') : ''
          "
          :aria-label="dt('文本')"
          spellcheck="false"
          @input="handleTextInput(($event.target as HTMLTextAreaElement).value)"
        />
      </div>

      <!-- Tab 2: Virtualized Hexadecimal Inspector (Offset | Hex | ASCII) -->
      <div v-else-if="activeTab === 'hex'" class="dw-dock-body">
        <div class="dw-hex-toolbar">
          <span class="db-stat-chip dw-tabular">
            {{ effectiveBytes.byteLength }} {{ dt("字节") }} ({{
              formatByteLengthHuman(effectiveBytes.byteLength)
            }})
          </span>

          <div class="dw-toolbar-group">
            <input ref="hexFileInputRef" type="file" hidden @change="handleBinaryFileSelected" />
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="props.readOnly"
              @click="hexFileInputRef?.click()"
            >
              <Upload :size="14" />
              <span>{{ dt("上传二进制文件替换") }}</span>
            </button>
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="effectiveBytes.byteLength === 0"
              @click="handleDownloadBinary"
            >
              <Download :size="14" />
              <span>{{ dt("下载二进制数据") }}</span>
            </button>
          </div>
        </div>

        <div class="dw-hex-head">
          <span>{{ dt("偏移量") }}</span>
          <span>{{ dt("十六进制字节") }}</span>
          <span>{{ dt("ASCII预览") }}</span>
        </div>

        <div
          v-if="effectiveBytes.byteLength > 0"
          ref="hexViewportRef"
          class="dw-hex-viewport dw-tabular"
          @scroll="hexScrollTop = ($event.target as HTMLElement).scrollTop"
        >
          <div :style="{ height: `${totalHexRows * HEX_ROW_HEIGHT}px`, position: 'relative' }">
            <div
              :style="{
                transform: `translateY(${hexStartRow * HEX_ROW_HEIGHT}px)`,
              }"
            >
              <div v-for="line in visibleHexLines" :key="line.rowIndex" class="dw-hex-row">
                <span class="dw-hex-offset">{{ line.offsetHex }}</span>
                <span class="dw-hex-bytes">{{ line.hexLeft }} {{ line.hexRight }}</span>
                <span class="dw-hex-ascii">{{ line.ascii }}</span>
              </div>
            </div>
          </div>
        </div>

        <div v-else class="db-pane-placeholder">
          {{ dt("空数据（0 字节）") }}
        </div>
      </div>

      <!-- Tab 3: Magic-Byte Image Preview, Upload & Download -->
      <div v-else-if="activeTab === 'image'" class="dw-dock-body">
        <div class="dw-img-toolbar">
          <div class="dw-toolbar-group">
            <template v-if="detectedImage">
              <span class="db-pill" data-tone="success">
                {{ dt("图像类型") }}: {{ detectedImage.mimeType }}
              </span>
              <span v-if="naturalImageSize" class="db-stat-chip dw-tabular">
                {{ dt("图像尺寸") }}: {{ naturalImageSize.width }} ×
                {{ naturalImageSize.height }} px
              </span>
              <span class="db-stat-chip dw-tabular">
                {{ formatByteLengthHuman(detectedImage.bytes.byteLength) }}
              </span>
            </template>
          </div>

          <div class="dw-toolbar-group">
            <input
              ref="imgFileInputRef"
              type="file"
              accept="image/png,image/jpeg,image/webp,image/gif,image/svg+xml,image/bmp"
              hidden
              @change="handleBinaryFileSelected"
            />
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="props.readOnly"
              @click="imgFileInputRef?.click()"
            >
              <Upload :size="14" />
              <span>{{ dt("上传图片替换") }}</span>
            </button>
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="!detectedImage"
              @click="handleDownloadBinary"
            >
              <Download :size="14" />
              <span>{{ dt("下载图片") }}</span>
            </button>
          </div>
        </div>

        <div v-if="detectedImage" class="dw-image-stage">
          <img
            class="dw-preview-img"
            :src="detectedImage.dataUrl"
            :alt="props.selection.column.name"
            @load="handleImageLoaded"
          />
        </div>
        <div v-else class="db-pane-placeholder">
          {{
            dt(
              "未检测到受支持的图像魔数（支持 PNG / JPEG / WebP / GIF / SVG / BMP）。您仍可上传图片写入该单元格。",
            )
          }}
        </div>
      </div>

      <!-- Tab 4: Zero-Privilege Sandboxed Web Preview (sandbox="") -->
      <div v-else class="dw-dock-body">
        <div class="dw-web-sandbox-note">
          {{ dt('零特权沙箱安全预览（sandbox="" 禁用全部脚本、表单与网络请求）') }}
        </div>
        <iframe
          v-if="safeWebSrcDoc"
          class="dw-sandbox-iframe"
          sandbox=""
          referrerpolicy="no-referrer"
          :title="dt('网页')"
          :srcdoc="safeWebSrcDoc"
          data-testid="cell-web-sandbox-iframe"
        />
        <div v-else class="db-pane-placeholder">
          {{ dt("当前单元格暂无可预览的 HTML 内容") }}
        </div>
      </div>
    </template>

    <div v-else class="db-pane-placeholder">
      {{ dt("请先在数据网格或表单视图中点击任意单元格") }}
    </div>
  </aside>
</template>
