<script setup lang="ts">
import { tAgent } from "../agentLocale";
import { computed, ref, watch } from "vue";
import type { DesktopDevAttachmentIndex, DesktopDevAttachmentTarget } from "@mistyberry/desktop-sdk";
import { sheetDocumentTarget } from "../helpers/attachments";

const props = defineProps<{
  attachmentId: string;
  index: DesktopDevAttachmentIndex;
  limit?: number;
  initial?: DesktopDevAttachmentTarget;
  action?: string;
  busy: boolean;
}>();
const emit = defineEmits<{ invalidate: []; preview: [target: DesktopDevAttachmentTarget] }>();
const section = ref(props.initial?.section ?? props.index.sections[0] ?? "");
const cells = ref(props.initial?.cells ?? "");
const first = ref(props.initial?.startLine?.toString() ?? (props.index.kind === "pdf" ? "1" : ""));
const last = ref(props.initial?.endLine?.toString() ?? first.value);
const kind = props.index.kind;
const unit = computed(() =>
  kind === "pdf"
    ? tAgent("页", "page")
    : kind === "word"
      ? tAgent("段", "paragraph")
      : tAgent("行", "line"),
);
const rangeHint = computed(() =>
  kind === "pdf" ? tAgent("必填", "Required") : tAgent("可选", "Optional"),
);
const sectionLabel = computed(() =>
  kind === "sheet" ? tAgent("工作表", "Sheet") : tAgent("ZIP 内文件", "File in ZIP"),
);
const hint = computed(() => {
  const count = props.index.count;
  switch (kind) {
    case "sheet":
      return tAgent(
        "使用缓存值，跳过隐藏行列，日期可能为数值。最多 200 行、50 列，共 1000 个单元格。",
        "Cached values only. Hidden rows and columns are skipped. Dates may appear as numbers. Up to 200 rows, 50 columns and 1,000 cells.",
      );
    case "word":
      return tAgent(
        "共 " + count + " 段，包含表格。留空选择全文。",
        count + " paragraphs, including tables. Leave blank for all.",
      );
    case "pdf":
      return tAgent(
        "共 " + count + " 页。选择连续 1 至 10 页。仅读取文本层，扫描件可改用截图。",
        count + " pages. Select 1–10 consecutive pages. Text only. For scans, attach a screenshot.",
      );
    default:
      return tAgent(
        "共 " + count + " 个文件。仅选择一个 UTF-8 文本，行号留空选择全文。",
        count + " files. Select one UTF-8 file. Leave lines blank for all.",
      );
  }
});
const target = computed<DesktopDevAttachmentTarget | undefined>(() => {
  const base = { attachmentId: props.attachmentId, kind };
  if (kind === "sheet") return sheetDocumentTarget(props.attachmentId, section.value, cells.value);
  const selected = kind === "archive" ? { ...base, section: section.value } : base;
  if (!first.value && !last.value && kind !== "pdf") return selected;
  const startLine = Number(first.value),
    endLine = Number(last.value);
  if (
    !/^[1-9]\d{0,6}$/u.test(first.value) ||
    !/^[1-9]\d{0,6}$/u.test(last.value) ||
    endLine < startLine ||
    endLine > (kind === "archive" ? 4194305 : props.index.count) ||
    (kind === "pdf" && endLine - startLine >= 10)
  )
    return;
  return { ...selected, startLine, endLine };
});
watch([section, cells, first, last], () => emit("invalidate"), { flush: "sync" });
</script>
<template>
  <p class="dw-modal-lead">
    {{ hint }}
    {{
      tAgent(
        "选区最多 " + (limit ?? 16000) + " 个字符。",
        "Limit of " + (limit ?? 16000) + " characters.",
      )
    }}
  </p>
  <div class="dw-source-range">
    <label v-if="index.sections.length" class="dw-field">
      <span class="dw-field-label">{{ sectionLabel }}</span>
      <select v-model="section" :aria-label="sectionLabel" :disabled="busy">
        <option v-for="name in index.sections" :key="name" :value="name">{{ name }}</option>
      </select>
    </label>
    <label v-if="kind === 'sheet'" class="dw-field"
      ><span class="dw-field-label">{{ tAgent("单元格范围", "Cell range") }}</span>
      <input
        v-model="cells"
        class="dw-mono"
        :disabled="busy"
        :placeholder="tAgent('例如 B2 或 A1:D20', 'e.g. B2 or A1:D20')"
    /></label>
  </div>
  <div v-if="kind !== 'sheet'" class="dw-source-range">
    <label class="dw-field"
      ><span class="dw-field-label">{{ tAgent("起始" + unit, "First " + unit) }}</span
      ><input
        v-model="first"
        inputmode="numeric"
        maxlength="7"
        :disabled="busy"
        :placeholder="rangeHint"
    /></label>
    <label class="dw-field"
      ><span class="dw-field-label">{{ tAgent("结束" + unit, "Last " + unit) }}</span
      ><input
        v-model="last"
        inputmode="numeric"
        maxlength="7"
        :disabled="busy"
        :placeholder="rangeHint"
    /></label>
  </div>
  <div class="dw-source-range">
    <button
      type="button"
      class="button"
      :disabled="!target || busy"
      @click="target && emit('preview', target)"
    >
      {{ action ?? tAgent("预览选区", "Preview selection") }}
    </button>
    <span v-if="!target" class="dw-modal-lead" role="status">{{
      kind === "sheet"
        ? tAgent("请填写有效的单元格范围", "Enter a valid cell range")
        : tAgent("请核对起止" + unit + "号", "Check the range")
    }}</span>
  </div>
</template>
