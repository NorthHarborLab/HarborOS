<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopDevSourceTarget, DesktopDevSourcePreview } from "@mistyberry/desktop-sdk";
import { computed, ref, shallowRef, watch } from "vue";
import { useValidationFeedback, tFeedback } from "../agentFeedback";
import { checkSourceLimit, type DraftSource, type SourceApi } from "../helpers/composerSources";
import { formatErrorMessage } from "../helpers/validationAndState";
const props = defineProps<{
  api: SourceApi;
  workspaceId: string;
  target: DesktopDevSourceTarget;
  existing: DraftSource[];
  quoteSize?: number;
}>();
const emit = defineEmits<{ cancel: []; confirm: [source: DraftSource] }>();
const from = ref(String(props.target.startLine ?? ""));
const to = ref(String(props.target.endLine ?? ""));
const preview = shallowRef<DesktopDevSourcePreview>();
const issue = ref("");
const busy = ref(false);
const range = computed(() => {
  if (!from.value && !to.value) return {};
  const startLine = Number(from.value),
    endLine = Number(to.value);
  if (
    !Number.isInteger(startLine) ||
    startLine < 1 ||
    !Number.isInteger(endLine) ||
    endLine < startLine ||
    endLine > 2000000
  )
    return;
  return { startLine, endLine };
});
function reset() {
  from.value = String(props.target.startLine ?? "");
  to.value = String(props.target.endLine ?? "");
  reload();
}
const refresh = ref(0);
function reload() {
  refresh.value++;
}
watch(
  [range, refresh],
  ([lines], _, cleanup) => {
    preview.value = undefined;
    issue.value = "";
    busy.value = false;
    if (!lines) {
      issue.value = "请填写有效的起止行号，或同时留空以引用全文";
      return;
    }
    busy.value = true;
    let current = true;
    const timer = setTimeout(async () => {
      try {
        const data = await props.api.previewSource(props.workspaceId, {
          path: props.target.path,
          kind: props.target.kind,
          ...lines,
        });
        if (!current) return;
        preview.value = data;
        issue.value = checkSourceLimit(props.existing, {
          reference: data.reference,
          size: data.content.length + (props.quoteSize ?? 0),
        });
      } catch (error) {
        if (current) {
          issue.value = formatErrorMessage(error, tFeedback("sourcePreviewFailed"));
        }
      } finally {
        if (current) busy.value = false;
      }
    }, 220);
    cleanup(() => {
      current = false;
      clearTimeout(timer);
    });
  },
  { immediate: true, flush: "sync" },
);
function confirm() {
  const data = preview.value;
  if (!data || busy.value || issue.value) return;
  emit("confirm", { reference: data.reference, size: data.content.length });
}
useValidationFeedback(issue);
</script>
<template>
  <FormModal
    :open="true"
    title="预览工作区引用"
    confirm-text="加入指令"
    :confirm-disabled="busy || !!issue || !preview"
    @confirm="confirm"
    @cancel="emit('cancel')"
    @reset="reset"
  >
    <div class="dw-single-form-stack">
      <strong class="dw-source-path dw-mono">{{ target.path }}</strong>
      <p class="dw-modal-lead">
        发送时会把下方内容交给所选引擎，请先检查隐私与密钥。{{
          target.kind === "directory" ? "目录仅列出直接子项名称。" : "行号从 1 开始，留空引用全文。"
        }}
      </p>
      <div v-if="target.kind === 'file'" class="dw-source-range">
        <label class="dw-field"
          ><span class="dw-field-label">起始行</span
          ><input v-model="from" type="text" inputmode="numeric" maxlength="7" placeholder="全文"
        /></label>
        <label class="dw-field"
          ><span class="dw-field-label">结束行</span
          ><input v-model="to" type="text" inputmode="numeric" maxlength="7" placeholder="全文"
        /></label>
      </div>
      <span v-if="busy" role="status">正在读取…</span>
      <div v-if="issue" class="dw-field-hint">
        <button type="button" class="button" @click="reload">{{ tFeedback("retryLabel") }}</button>
      </div>
      <template v-if="preview">
        <span class="dw-field-hint"
          >共 {{ preview.lineCount }} {{ target.kind === "directory" ? "项" : "行" }} · 选中
          {{ preview.content.length }} / 16000 个字符</span
        >
        <pre class="dw-source-preview dw-mono" dir="ltr">{{ preview.content }}</pre>
      </template>
    </div>
  </FormModal>
</template>
