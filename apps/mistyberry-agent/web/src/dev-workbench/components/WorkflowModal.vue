<script setup lang="ts">
import { chatEngineName } from "../definitions/constants";
import type { DesktopDevSession } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, onMounted, toRef, watch } from "vue";
import { agentFeedback } from "../agentFeedback";
import { useWorkflow, type WorkflowApi } from "../useWorkflow";
const props = defineProps<{ api: WorkflowApi; sessionId: string; locked: boolean }>();
const emit = defineEmits<{ cancel: []; sent: [session: DesktopDevSession] }>();
const { names, selected, preview, restart, busy, loading, issue, step, load, submit } = useWorkflow(
  props.api,
  props.sessionId,
  toRef(props, "locked"),
  (s) => emit("sent", s),
);
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const target = computed(() => {
  const row = preview.value;
  if (!row) return "";
  const engine = chatEngineName(row.engine);
  return engine + " · " + (row.model || "默认模型") + " · 计划模式";
});
const divider = "<!-- mistyberry:step -->";
function stepLabel(index: number) {
  if (index + 1 === step.value) return "本次发送";
  return !restart.value && index < (preview.value?.completed ?? 0) ? "已完成" : "待执行";
}
function select(event: Event) {
  if (event.target instanceof HTMLSelectElement) void load(event.target.value);
}
onMounted(() => load());
</script>
<template>
  <FormModal
    :open="true"
    title="项目工作流"
    :busy="busy"
    :confirm-disabled="locked || loading || !step"
    :confirm-text="step ? '确认发送第 ' + step + ' 步' : '发送一步'"
    @confirm="submit"
    @cancel="!busy && emit('cancel')"
    @reset="load()"
  >
    <div class="dw-single-form-stack">
      <label class="dw-field">
        <span class="dw-field-label">工作流</span>
        <select
          :value="selected"
          aria-label="选择工作流"
          :disabled="busy || !names.length"
          @change="select"
        >
          <option value="">请选择要预览的工作流</option>
          <option v-for="name in names" :key="name" :value="name">{{ name }}</option>
        </select>
      </label>
      <p v-if="loading" role="status">正在读取工作区…</p>
      <p v-else-if="!names.length && !issue" class="dw-muted">
        当前工作区没有可用的工作流。可在 .agents/workflows 下创建 Markdown 文件，用独占一行的
        <code>{{ divider }}</code> 分隔步骤。
      </p>
      <template v-if="preview">
        <p class="dw-modal-lead">{{ target }}</p>
        <p class="dw-muted">
          每次只发送一步，不附带草稿、附件和已选工具。请核对项目中的指令和接收模型，模型调用可能产生费用。
        </p>
        <p role="status">已完成 {{ preview.completed }} / {{ preview.steps.length }} 步</p>
        <label v-if="preview.completed" class="workflow-check"
          ><input v-model="restart" type="checkbox" :disabled="busy" />从第 1 步重新运行</label
        >
        <ol class="workflow-steps">
          <li
            v-for="(text, index) in preview.steps"
            :key="index"
            :aria-current="index + 1 === step ? 'step' : undefined"
          >
            <strong>第 {{ index + 1 }} 步 · {{ stepLabel(index) }}</strong>
            <pre class="dw-source-preview" dir="auto">{{ text }}</pre>
          </li>
        </ol>
        <p v-if="locked" role="status">请先结束当前轮次、自动推进或待发任务，再确认发送。</p>
      </template>
      <button type="button" class="button" :disabled="busy || loading" @click="load(selected)">
        {{ selected ? "重新预览" : "刷新列表" }}
      </button>
    </div>
  </FormModal>
</template>
<style scoped>
.workflow-steps {
  display: grid;
  gap: 12px;
  list-style: none;
  padding: 0;
  margin: 0;
}
.workflow-steps li {
  min-width: 0;
  overflow-wrap: anywhere;
}
.workflow-steps [aria-current="step"] {
  border-inline-start: 3px solid var(--accent);
  padding-inline-start: 10px;
}
.workflow-check {
  display: flex;
  align-items: center;
  gap: 8px;
}
</style>
