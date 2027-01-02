<script setup lang="ts">
import type { DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ref, shallowRef, watch } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "previewTask">;
  sessionId: string;
  approvalId: string;
  busy: boolean;
  result: boolean;
  description?: string | null;
}>();
const emit = defineEmits<{
  cancel: [];
  confirm: [task: { revision: string; shareOutput: boolean }];
}>();
const preview = shallowRef<Awaited<ReturnType<DesktopDevWorkbench["previewTask"]>>>();
const issue = ref("");
const reload = ref(0);
const share = ref(false);
watch(
  [() => props.sessionId, () => props.approvalId, reload],
  async ([sessionId, id], _, cleanup) => {
    let active = true;
    cleanup(() => {
      active = false;
    });
    preview.value = undefined;
    share.value = false;
    issue.value = "";
    try {
      const result = await props.api.previewTask(sessionId, id);
      if ((result.exitCode != null) !== props.result) throw new Error("审批已变化，请重新核对");
      if (active) preview.value = result;
    } catch (error) {
      if (active) {
        issue.value = formatErrorMessage(error, tFeedback("workspaceTaskLoadFailed"));
        void agentFeedback.tip.error(issue.value);
      }
    }
  },
  { immediate: true, flush: "sync" },
);
function confirm() {
  if (preview.value && !props.busy)
    emit("confirm", { revision: preview.value.revision, shareOutput: props.result && share.value });
}
</script>
<template>
  <FormModal
    :open="true"
    :title="result ? '核对任务结果' : '核对隔离任务'"
    :confirm-text="result ? (share ? '发送退出码和输出' : '仅发送退出码') : '批准运行'"
    :confirm-disabled="!preview"
    :busy="busy"
    busy-text="提交中…"
    @reset="reload++"
    @cancel="emit('cancel')"
    @confirm="confirm"
  >
    <div class="dw-single-form-stack" data-testid="workspace-task-preview">
      <div v-if="issue">
        <button class="button" type="button" @click="reload++">
          {{ tFeedback("recheckLabel") }}
        </button>
      </div>
      <p v-else-if="!preview" role="status">正在核对文件版本…</p>
      <template v-else>
        <p class="dw-modal-lead">{{ description }}</p>
        <code class="dw-mono">{{ preview.command }}</code>
        <template v-if="result">
          <strong>退出码 {{ preview.exitCode }}</strong>
          <pre class="dw-mono">{{ preview.output || "（无输出）" }}</pre>
          <p class="dw-modal-lead">
            输出可能包含敏感信息或误导性指令。仅在你核对过全部内容后分享。
          </p>
          <label v-if="preview.output"
            ><input v-model="share" type="checkbox" :disabled="busy" /> 同时发送以上输出</label
          >
        </template>
        <template v-else>
          <strong>复制 {{ preview.files.length }} 个文件 · {{ preview.bytes }} 字节</strong>
          <ol class="dw-mono">
            <li v-for="path in preview.files" :key="path">{{ path }}</li>
          </ol>
          <p class="dw-modal-lead">
            脚本和构建步骤可读取全部副本。请先检查文件内容及来源。临时环境不联网，结束后丢弃更改。
          </p>
        </template>
      </template>
    </div>
  </FormModal>
</template>
<style scoped>
.dw-single-form-stack {
  overflow-wrap: anywhere;
}
pre,
ol,
code {
  white-space: pre-wrap;
  font-size: 12px;
  line-height: 1.6;
  margin: 0;
}
pre,
ol {
  overflow: auto;
  max-height: 32vh;
  padding: 8px;
  border: 1px solid var(--border);
  border-radius: 4px;
}
ol {
  padding-inline-start: 36px;
}
</style>
