<script setup lang="ts">
import type {
  DesktopDevForgeKind,
  DesktopDevForgeRepository,
  DesktopDevForgeResult,
  DesktopDevForgeIntent,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, onBeforeUnmount, ref, shallowRef } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { confirmForge, emptyForgeDraft, forgeIntent, forgeKinds } from "../helpers/forge";
import { formatErrorMessage } from "../helpers/validationAndState";
const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "writeForge">;
  workspaceId: string;
  repo: DesktopDevForgeRepository;
  branch: string;
  kind: DesktopDevForgeKind;
  runId?: string;
}>();
const emit = defineEmits<{ cancel: []; published: [number: string] }>();
const initial = emptyForgeDraft(props.branch);
const fields = ref({ ...initial });
const review = shallowRef<{ intent: DesktopDevForgeIntent; result: DesktopDevForgeResult }>();
const intent = computed(() => review.value?.intent);
const busy = ref(false);
const error = ref("");
let closed = false;
onBeforeUnmount(() => {
  closed = true;
});
const heading = computed(() =>
  props.kind === "run" ? "重跑 CI #" + props.runId : "创建 " + forgeKinds[props.kind],
);
function reset() {
  if (busy.value) return;
  fields.value = { ...initial };
  error.value = "";
  review.value = undefined;
}
async function submit() {
  if (busy.value) return;
  const approved = review.value;
  busy.value = true;
  error.value = "";
  try {
    if (!approved) {
      const item = forgeIntent(props.repo, props.kind, fields.value, props.runId);
      const result = await props.api.writeForge(props.workspaceId, { ...item, action: "preview" });
      if (!closed) review.value = { intent: item, result };
      return;
    }
    const command = confirmForge(approved.intent, approved.result, Date.now());
    review.value = undefined;
    const result = await props.api.writeForge(props.workspaceId, command);
    if (!closed && result.number) emit("published", result.number);
  } catch (reason) {
    review.value = undefined;
    error.value =
      formatErrorMessage(reason, tFeedback("forgeWriteFailed")) +
      (approved ? "。请先在托管平台核对结果，再决定是否重新提交。" : "");
    void agentFeedback.tip.error(error.value);
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <FormModal
    open
    :title="heading"
    :busy="busy"
    :confirm-text="intent ? '确认发送到平台' : '预览操作'"
    @reset="reset"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="dw-single-form-stack" data-testid="forge-write">
      <strong class="dw-mono">{{ repo.repository }}</strong>
      <p v-if="kind === 'run'" class="dw-modal-lead">
        将使用原运行的远程配置。重跑可能消耗额度、读取 CI 密钥或触发部署。
      </p>
      <p v-if="kind === 'pull'" class="dw-modal-lead">
        只使用已推送到同一仓库的分支。{{
          repo.provider === "gitea"
            ? "将添加 WIP: 标记，是否阻止合并由平台设置决定。"
            : "将创建草稿。"
        }}
      </p>
      <template v-if="intent">
        <p v-if="intent.kind === 'pull'" class="dw-mono">
          {{ intent.source }} → {{ intent.destination }}
        </p>
        <pre v-if="intent.kind !== 'run'" class="dw-mono"
          >{{ intent.title }}

{{ intent.body }}</pre>
        <p v-else>重新执行流水线 #{{ intent.runId }}</p>
        <p class="dw-modal-lead">
          确认后立即向上述仓库提交，可能触发通知和自动化。请移除秘密。五分钟内有效，其他窗口重新预览会使本次确认失效。
        </p>
      </template>
      <template v-else-if="kind !== 'run'">
        <template v-if="kind === 'pull'">
          <label class="dw-field"
            ><span class="dw-field-label">源分支</span
            ><input v-model="fields.source" :disabled="busy" autocomplete="off"
          /></label>
          <label class="dw-field"
            ><span class="dw-field-label">目标分支</span
            ><input v-model="fields.destination" :disabled="busy" autocomplete="off"
          /></label>
        </template>
        <label class="dw-field"
          ><span class="dw-field-label">标题</span
          ><input v-model="fields.title" :disabled="busy" autocomplete="off"
        /></label>
        <label class="dw-field"
          ><span class="dw-field-label">正文</span
          ><textarea v-model="fields.body" :disabled="busy" class="dw-textarea" rows="6" />
        </label>
      </template>
    </div>
    <template #footer-actions
      ><button
        v-if="review"
        type="button"
        class="button"
        :disabled="busy"
        @click="review = undefined"
      >
        返回修改
      </button></template
    >
  </FormModal>
</template>
<style scoped>
.dw-mono {
  overflow-wrap: anywhere;
  font-size: 13px;
  white-space: pre-wrap;
  margin: 0;
}
pre {
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 4px;
  padding: 10px;
  user-select: text;
}
</style>
