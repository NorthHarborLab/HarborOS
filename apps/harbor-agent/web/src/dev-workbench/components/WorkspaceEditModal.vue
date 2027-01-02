<script setup lang="ts">
import type { DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, shallowRef, watch } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "previewEdit">;
  sessionId: string;
  approvalId: string;
  busy: boolean;
}>();
const emit = defineEmits<{ cancel: []; confirm: [revision: string] }>();
const preview = shallowRef<Awaited<ReturnType<DesktopDevWorkbench["previewEdit"]>>>();
const issue = ref("");
const reload = ref(0);
const lines = computed(() => {
  const change = preview.value;
  if (!change) return [];
  return (["before", "after"] as const).flatMap((side) =>
    change[side].split(/\r?\n/).map((text, i) => ({ side, text, number: change.startLine + i })),
  );
});
watch(
  [() => props.sessionId, () => props.approvalId, reload],
  async ([sessionId, id], _, cleanup) => {
    let active = true;
    cleanup(() => {
      active = false;
    });
    preview.value = undefined;
    issue.value = "";
    try {
      const result = await props.api.previewEdit(sessionId, id);
      if (active) preview.value = result;
    } catch (error) {
      if (active) {
        issue.value = formatErrorMessage(error, tFeedback("workspaceEditLoadFailed"));
        void agentFeedback.tip.error(issue.value);
      }
    }
  },
  { immediate: true, flush: "sync" },
);
function confirm() {
  if (preview.value && !props.busy) emit("confirm", preview.value.revision);
}
</script>
<template>
  <FormModal
    :open="true"
    title="审阅文件修改"
    confirm-text="批准写入"
    :confirm-disabled="!preview"
    :busy="busy"
    busy-text="提交中…"
    @reset="reload++"
    @cancel="emit('cancel')"
    @confirm="confirm"
  >
    <div class="dw-single-form-stack" data-testid="workspace-edit-preview">
      <div v-if="issue">
        <button class="button" type="button" @click="reload++">
          {{ tFeedback("recheckLabel") }}
        </button>
      </div>
      <p v-else-if="!preview" role="status">正在核对文件版本…</p>
      <template v-else>
        <strong class="path dw-mono"
          >{{ preview.path }} · 第 {{ preview.startLine }}–{{ preview.endLine }} 行</strong
        >
        <p class="dw-modal-lead">
          批准后将替换磁盘上的这些行，并把执行结果发送给模型。下一次推理可能计费。取消仅关闭预览。
        </p>
        <div class="changes dw-mono" aria-label="修改前后对比">
          <div v-for="line in lines" :key="line.side + line.number" :class="line.side">
            <span>{{ line.side === "before" ? "−" : "+" }} {{ line.number }}</span
            ><code>{{ line.text }}</code>
          </div>
        </div>
      </template>
    </div>
  </FormModal>
</template>
<style scoped>
.path {
  overflow-wrap: anywhere;
}
.changes {
  border: 1px solid var(--border);
  border-radius: 4px;
  overflow: hidden;
  font-size: 12px;
  line-height: 1.6;
  font-variant-numeric: tabular-nums;
}
.changes > div {
  display: grid;
  grid-template-columns: 9ch minmax(0, 1fr);
  padding: 2px 8px;
  gap: 8px;
}
.before {
  background: var(--danger-soft);
}
.after {
  background: var(--success-soft);
}
.before span {
  color: var(--danger);
}
.after span {
  color: var(--success);
}
.changes span {
  user-select: none;
  text-align: right;
}
.changes code {
  white-space: break-spaces;
  overflow-wrap: anywhere;
  tab-size: 4;
  font: inherit;
  color: var(--text-strong);
}
</style>
