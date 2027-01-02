<script setup lang="ts">
import { computed, ref, shallowRef, watch } from "vue";
import type { DesktopDevWorkbench, DesktopDevKnowledgeSnapshot } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";
import {
  findRequestedKnowledge,
  knowledgeDecision,
  knowledgeSize,
  type KnowledgeDecision,
} from "../helpers/knowledge";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "projectKnowledge">;
  projectId: string;
  workspaceId: string;
  model: string;
  approvalId: string;
  query: string;
  description?: string | null;
  busy: boolean;
}>();
const emit = defineEmits<{ cancel: []; confirm: [decision: KnowledgeDecision] }>();
const snapshot = shallowRef<DesktopDevKnowledgeSnapshot>();
const issue = ref("");
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const ids = ref<string[]>([]);
const reload = ref(0);
watch(
  [
    () => props.api,
    () => props.workspaceId,
    () => props.projectId,
    () => props.model,
    () => props.approvalId,
    () => props.query,
    reload,
  ],
  async ([api, workspaceId, projectId], _, cleanup) => {
    let current = true;
    cleanup(() => {
      current = false;
    });
    snapshot.value = undefined;
    ids.value = [];
    issue.value = "";
    try {
      const data = await api.projectKnowledge(workspaceId, projectId, { action: "read" });
      if (data.projectId !== projectId || data.workspaceId !== workspaceId)
        throw new Error("工作区已变化，请重新核对");
      if (current) snapshot.value = data;
    } catch (e) {
      if (current) issue.value = formatErrorMessage(e, "无法加载项目知识，请检查权限");
    }
  },
  { immediate: true, flush: "sync" },
);
const matches = computed(() => findRequestedKnowledge(snapshot.value?.items ?? [], props.query));
const selected = computed(() => matches.value.filter((item) => ids.value.includes(item.id)));
const characters = computed(() => knowledgeSize(selected.value));
const decision = computed(
  () => snapshot.value && knowledgeDecision(snapshot.value, props.query, props.model, ids.value),
);
const action = computed(() =>
  ids.value.length ? "发送所选 " + ids.value.length + " 条" : "不发条目并继续",
);
function confirm() {
  if (!props.busy && decision.value) emit("confirm", decision.value);
}
</script>
<template>
  <FormModal
    :open="true"
    title="核对项目知识"
    :busy="busy"
    busy-text="提交中…"
    :confirm-disabled="!decision"
    :confirm-text="action"
    @confirm="confirm"
    @cancel="emit('cancel')"
    @reset="reload++"
  >
    <div class="dw-single-form-stack dw-knowledge-review" data-testid="knowledge-review">
      <p class="dw-modal-lead">{{ description }}</p>
      <strong>检索词「{{ query }}」</strong>
      <div v-if="issue">
        <button type="button" class="button" @click="reload++">
          {{ tFeedback("reloadLabel") }}
        </button>
      </div>
      <p v-else-if="!snapshot" role="status">正在读取当前项目的知识…</p>
      <template v-else>
        <p v-if="!matches.length" role="status">没有匹配的规则或记忆。继续时只回复未提供条目。</p>
        <template v-else>
          <p class="dw-modal-lead">
            匹配
            {{ matches.length }}
            条。仅分享已勾选的标题、类别和全文，请先检查敏感内容。固定条目也需要勾选。
          </p>
          <div class="dw-knowledge-results" role="group" aria-label="选择要发送的知识条目">
            <section v-for="item in matches" :key="item.id">
              <label
                ><input
                  v-model="ids"
                  :value="item.id"
                  type="checkbox"
                  :disabled="busy || (!ids.includes(item.id) && ids.length >= 4)"
                />
                <span>{{ item.kind === "rule" ? "规则" : "记忆" }} · {{ item.title }}</span>
              </label>
              <pre>{{ item.text }}</pre>
            </section>
          </div>
          <span class="dw-num" role="status"
            >已选 {{ ids.length }} / 4 条 · {{ characters }} / 8000 字符</span
          >
          <span v-if="characters > 8000" class="dw-field-hint">超出回传上限，请减少所选内容。</span>
        </template>
      </template>
    </div>
  </FormModal>
</template>
<style scoped>
.dw-knowledge-review {
  overflow-wrap: anywhere;
  min-width: 0;
}
.dw-knowledge-results {
  min-width: 0;
  overflow: auto;
  max-height: 36vh;
  border: 1px solid var(--border);
  border-radius: 4px;
}
section {
  padding: 10px;
}
section + section {
  border-block-start: 1px solid var(--border);
}
label {
  display: flex;
  gap: 8px;
  align-items: baseline;
  font-weight: 600;
  cursor: pointer;
}
input {
  flex-shrink: 0;
}
pre {
  white-space: pre-wrap;
  margin: 6px 0 0 22px;
  font: inherit;
  line-height: 1.55;
}
</style>
