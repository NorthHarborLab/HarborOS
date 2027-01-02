<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { buildAnswers, type InputGroup } from "../helpers/turnInteractions";

const props = defineProps<{ group: InputGroup; busy: boolean }>();
const emit = defineEmits<{ answer: [inputId: string, answers: string[][]]; cancel: [] }>();
const selected = ref<string[][]>(props.group.questions.map(() => []));
const text = ref<string[]>(props.group.questions.map(() => ""));
const error = ref("");
const sensitive = computed(() => props.group.questions.some((q) => q.isSecret));
function reset() {
  selected.value = props.group.questions.map(() => []);
  text.value = props.group.questions.map(() => "");
  error.value = "";
}
function submit(skip: boolean) {
  if (props.busy) return;
  try {
    const answers = skip ? [] : buildAnswers(props.group, selected.value, text.value);
    emit("answer", props.group.id, answers);
    if (!props.group.custom) reset();
  } catch (ex) {
    error.value = ex instanceof Error ? ex.message : tFeedback("questionsInvalid");
    void agentFeedback.tip.warning(error.value);
  }
}
function choose(index: number, label: string) {
  error.value = "";
  const active = selected.value[index] ?? [];
  const question = props.group.questions[index];
  const single = question?.isSecret || question?.single;
  selected.value[index] = single
    ? [label]
    : active.includes(label)
      ? active.filter((item) => item !== label)
      : [...active, label];
  if (single) text.value[index] = "";
}
function edit(index: number, event: Event) {
  error.value = "";
  text.value[index] = (event.target as HTMLInputElement).value;
  if (props.group.questions[index]?.isSecret) selected.value[index] = [];
}
</script>
<template>
  <FormModal
    class="dw-input-modal"
    :open="true"
    :title="group.custom ? '回答自定义 AI 的问题' : '回答 Codex 的问题'"
    :busy="busy"
    :confirm-text="group.custom ? '发送回答' : '提交回答'"
    busy-text="提交中…"
    @reset="reset"
    @cancel="emit('cancel')"
    @confirm="submit(false)"
  >
    <div class="dw-single-form-stack">
      <p v-if="group.custom" class="dw-modal-lead dw-question-recipient" role="note">
        第 {{ group.custom.step }} / 3 次工具请求。回答将发送给
        {{
          group.custom.recipient
        }}，继续推理可能计费。模型回复可能包含你的回答。请勿填写密码、密钥、验证码或其他敏感信息。
      </p>
      <p v-if="sensitive" class="dw-modal-lead" role="note">
        保密回答会交给
        Codex。工作台不保存答案，并隐藏本轮后续输出，后续需审批的操作将被拒绝。请勿输入密码、密钥或验证码。
      </p>
      <div class="dw-questions" :class="{ 'dw-questions-many': group.questions.length > 6 }">
        <fieldset
          v-for="(q, index) in group.questions"
          :key="index"
          :disabled="busy"
          class="dw-question"
        >
          <legend>{{ index + 1 }} · {{ q.header || "问题" }}</legend>
          <p>{{ q.question }}</p>
          <small v-if="q.options.length > 1 && !q.isSecret && !q.single" class="dw-field-hint"
            >可选择一项或多项</small
          >
          <label v-for="option in q.options" :key="option.label" class="dw-question-option">
            <input
              :type="q.isSecret || q.single ? 'radio' : 'checkbox'"
              :name="'option-' + index"
              :checked="selected[index]?.includes(option.label)"
              @change="choose(index, option.label)"
            />
            <span
              >{{ option.label
              }}<small v-if="option.description">{{ option.description }}</small></span
            >
          </label>
          <label v-if="q.allowOther" class="dw-field">
            <span class="dw-field-label">{{
              q.isSecret ? "保密回答" : q.options.length ? "其他回答" : "回答"
            }}</span>
            <input
              :type="q.isSecret ? 'password' : 'text'"
              :value="text[index]"
              :maxlength="group.custom ? 1000 : 4096"
              autocomplete="off"
              :spellcheck="false"
              :data-testid="'question-text-' + index"
              @input="edit(index, $event)"
            />
          </label>
        </fieldset>
      </div>
      <button type="button" class="button dw-skip-input" :disabled="busy" @click="submit(true)">
        {{ group.custom ? "跳过并停止本轮" : "跳过本组问题" }}
      </button>
    </div>
  </FormModal>
</template>
