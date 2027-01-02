<script setup lang="ts">
import { formatDesktopTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { onMounted, watch } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { agentFeedback } from "../agentFeedback";
import { useTeamMerge, type MergeOptions } from "../useTeamMerge";

const props = defineProps<MergeOptions>();
const emit = defineEmits<{ close: []; merged: [workspaceId: string] }>();
const {
  source,
  sources,
  target,
  targets,
  preview,
  approved,
  finished,
  busy,
  error,
  disabled,
  reset,
  refreshPreview,
  submit,
  load,
} = useTeamMerge(props, (id) => emit("merged", id));
watch(error, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const labels = {
  current: "目标分支已包含来源提交，无需合并。",
  conflict: "存在冲突。请在本机处理后重新预览，当前不会写入工作树。",
  "fast-forward": "可快进到来源提交",
  merge: "将创建包含两个父提交的合并提交",
  merged: "本机合并完成",
};
onMounted(load);
</script>

<template>
  <FormModal
    open
    title="合并分支"
    :busy="busy"
    :show-reset="!finished"
    :confirm-disabled="!finished && disabled"
    :confirm-text="finished ? '返回团队' : preview?.ticket ? '确认合并' : '预览合并'"
    @reset="reset"
    @cancel="emit('close')"
    @confirm="finished ? emit('close') : submit()"
  >
    <div class="dw-single-form-stack merge" data-testid="team-merge">
      <p v-if="!finished">
        仅更新本机目标分支，不推送远端。请先保存编辑器内容，提交或收起两端的修改，并暂停相关任务。
      </p>
      <template v-if="!finished">
        <label class="dw-field"
          >来源工作树
          <select v-model="source" :disabled="busy || !sources.length">
            <option v-for="row in sources" :key="row.id" :value="row.id">
              {{ row.name }} · {{ row.branchName }}
            </option>
          </select></label
        >
        <label class="dw-field"
          >目标工作树
          <select v-model="target" :disabled="busy || !targets.length">
            <option v-for="row in targets" :key="row.id" :value="row.id">
              {{ row.name }} · {{ row.branchName
              }}{{ row.isPrimary && row.name !== "主工作区" ? "（主工作树）" : "" }}
            </option>
          </select></label
        >
      </template>
      <section v-if="preview" aria-live="polite">
        <strong>{{ labels[preview.outcome] }}</strong>
        <p>
          来源 <bdi>{{ preview.sourceBranch }}</bdi> ·
          <code>{{ preview.sourceHead.slice(0, 12) }}</code>
        </p>
        <p>
          目标 <bdi>{{ preview.targetBranch }}</bdi> ·
          <code>{{ preview.targetHead.slice(0, 12) }}</code>
        </p>
        <p v-if="preview.commit">
          目标分支当前提交 <code>{{ preview.commit }}</code
          >，请刷新已打开的文件。
        </p>
        <details v-if="preview.paths.length" open>
          <summary>
            {{ preview.outcome === "conflict" ? "冲突路径" : "变更路径" }}（{{
              preview.paths.length
            }}）
          </summary>
          <ul tabindex="0">
            <li v-for="path in preview.paths" :key="path">
              <bdi>{{ path }}</bdi>
            </li>
          </ul>
        </details>
        <template v-if="preview.ticket && preview.expiresAt">
          <p class="dw-muted">
            预览有效至
            {{ formatDesktopTime(preview.expiresAt) }}。团队中的新预览会使本次确认失效。
          </p>
          <label class="approval"
            ><input
              type="checkbox"
              v-model="approved"
              :disabled="busy"
            />我已核对提交和路径，同意更新目标分支</label
          >
        </template>
      </section>
      <button
        type="button"
        class="button"
        v-if="preview && !finished"
        :disabled="busy"
        @click="refreshPreview"
      >
        重新预览
      </button>
    </div>
  </FormModal>
</template>
<style scoped>
.merge {
  overflow-wrap: anywhere;
}
.merge p,
.merge ul {
  margin: 0;
  line-height: 1.5;
}
.merge section {
  display: grid;
  gap: 8px;
  min-width: 0;
  padding: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.merge ul {
  max-height: 10rem;
  overflow: auto;
  padding-inline-start: 22px;
  white-space: pre-wrap;
}
.approval {
  display: flex;
  align-items: center;
  gap: 8px;
}
.approval input {
  width: 18px;
  height: 18px;
  flex: none;
}
</style>
