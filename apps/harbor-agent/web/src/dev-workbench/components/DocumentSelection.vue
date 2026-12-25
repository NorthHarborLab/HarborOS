<script setup lang="ts">
import { computed, ref, watch } from "vue";
import type { DesktopDevAttachmentIndex, DesktopDevAttachmentTarget } from "@harbor/desktop-sdk";
import { sheetDocumentTarget } from "../helpers/attachments";

const props = defineProps<{
  attachmentId: string;
  index: DesktopDevAttachmentIndex;
  limit?: number;
  busy: boolean;
}>();
const emit = defineEmits<{ invalidate: []; preview: [target: DesktopDevAttachmentTarget] }>();
const section = ref(props.index.sections[0] ?? "");
const cells = ref("");
const first = ref(props.index.kind === "pdf" ? "1" : "");
const last = ref(first.value);
const kind = props.index.kind;
const unit = kind === "pdf" ? "页" : kind === "word" ? "段" : "行";
const rangeHint = kind === "pdf" ? "必填" : "可选";
const hint = computed(
  () =>
    ({
      sheet:
        "按原始单元格值预览，跳过隐藏行列。公式显示已有缓存值，日期可能显示为数值。最多 200 行、50 列，共 1000 个单元格。",
      word: "正文共 " + props.index.count + " 段，包含表格中的段落。留空可预览全文。",
      pdf:
        "共 " +
        props.index.count +
        " 页。每次选择连续 1 至 10 页，仅提取文本层，扫描件可改用截图。",
      archive: "共 " + props.index.count + " 个文件。只读取所选的 UTF-8 文本，留空可预览全文。",
    })[kind],
);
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
  <p class="dw-modal-lead">{{ hint }} 选区最多 {{ limit ?? 16000 }} 个字符。</p>
  <div class="dw-source-range">
    <label v-if="index.sections.length" class="dw-field">
      <span class="dw-field-label">{{ kind === "sheet" ? "工作表" : "ZIP 内文件" }}</span>
      <select
        v-model="section"
        :aria-label="kind === 'sheet' ? '工作表' : 'ZIP 内文件'"
        :disabled="busy"
      >
        <option v-for="name in index.sections" :key="name" :value="name">{{ name }}</option>
      </select>
    </label>
    <label v-if="kind === 'sheet'" class="dw-field"
      ><span class="dw-field-label">单元格范围</span>
      <input v-model="cells" class="dw-mono" :disabled="busy" placeholder="例如 B2 或 A1:D20"
    /></label>
  </div>
  <div v-if="kind !== 'sheet'" class="dw-source-range">
    <label class="dw-field"
      ><span class="dw-field-label">起始{{ unit }}</span
      ><input
        v-model="first"
        inputmode="numeric"
        maxlength="7"
        :disabled="busy"
        :placeholder="rangeHint"
    /></label>
    <label class="dw-field"
      ><span class="dw-field-label">结束{{ unit }}</span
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
      预览选区
    </button>
    <span v-if="!target" class="dw-modal-lead" role="status">{{
      kind === "sheet" ? "请填写有效的单元格范围" : "请核对起止" + unit + "号"
    }}</span>
  </div>
</template>
