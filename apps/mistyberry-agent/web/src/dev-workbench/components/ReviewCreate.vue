<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import { computed, ref } from "vue";
import { useValidationFeedback, agentFeedback, tFeedback } from "../agentFeedback";
import { validShareAccount } from "../helpers/shares";
import { formatErrorMessage } from "../helpers/validationAndState";
import { createRequestId } from "../helpers/turnSubmission";
import type { ReviewNote } from "../helpers/artifactReview";
type Input = Parameters<DesktopDevWorkbench["createReview"]>[0];
const props = defineProps<{
  api: DesktopDevWorkbench;
  source: Input["source"];
  lines: string[];
  note: ReviewNote;
}>();
const emit = defineEmits<{ cancel: []; created: [id: string] }>();
const invite = ref(false);
const account = ref("");
const minutes = ref<15 | 60 | 1440>(60);
const busy = ref(false);
const issue = ref("");
const excerpt = computed(() => props.lines.slice(props.note.first - 1, props.note.last).join("\n"));
const warning = computed(() => {
  if (!excerpt.value.trim() || excerpt.value.length > 16000 || excerpt.value.includes("\0"))
    return "请选择非空文本，最多 16000 个字符";
  if (invite.value && !validShareAccount(account.value)) return "请填写有效的后台账号编号";
  return "";
});
let pending: Input | undefined;
function reset() {
  invite.value = false;
  account.value = "";
  minutes.value = 60;
  issue.value = "";
}
async function save() {
  if (busy.value || warning.value) return;
  busy.value = true;
  issue.value = "";
  try {
    const recipientAccountId = invite.value ? account.value : undefined;
    const duration = invite.value ? minutes.value : undefined;
    if (
      !pending ||
      pending.recipientAccountId !== recipientAccountId ||
      pending.minutes !== duration ||
      pending.comment !== props.note.comment ||
      pending.excerpt !== excerpt.value ||
      pending.first !== props.note.first
    )
      pending = {
        source: props.source,
        requestId: createRequestId(),
        ...props.note,
        excerpt: excerpt.value,
        ...(invite.value ? { recipientAccountId, minutes: duration } : {}),
      };
    const result = await props.api.createReview(pending);
    emit("created", result.reviewId);
  } catch (e) {
    issue.value = formatErrorMessage(e, tFeedback("reviewSaveFailed"));
    void agentFeedback.tip.error(issue.value);
  } finally {
    busy.value = false;
  }
}
useValidationFeedback(warning);
</script>
<template>
  <FormModal
    :open="true"
    title="保存审阅"
    :busy="busy"
    :confirm-text="invite ? '保存并邀请' : '仅自己保存'"
    :confirm-disabled="!!warning"
    @confirm="save"
    @reset="reset"
    @cancel="emit('cancel')"
  >
    <div class="dw-single-form-stack">
      <p class="dw-modal-lead">
        第 {{ note.first }}–{{ note.last }} 行 · 审阅保存在此会话中，不会发送给 AI。
      </p>
      <pre class="dw-mono">{{ excerpt }}</pre>
      <p class="opinion">{{ note.comment }}</p>
      <label
        ><input type="checkbox" v-model="invite" :disabled="busy" /> 邀请一个后台账号参与讨论</label
      >
      <template v-if="invite">
        <label class="dw-field"
          >受邀账号编号<input
            v-model.trim="account"
            maxlength="19"
            inputmode="numeric"
            :disabled="busy"
        /></label>
        <label class="dw-field"
          >邀请有效期<select v-model="minutes" :disabled="busy">
            <option :value="15">15 分钟</option>
            <option :value="60">1 小时</option>
            <option :value="1440">24 小时</option>
          </select></label
        >
        <p>
          对方可读取以上选区和讨论、参与回复。到期或撤销后无法再次打开，已查看或复制的内容无法收回。
        </p>
      </template>
    </div>
  </FormModal>
</template>
<style scoped>
pre,
.opinion {
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  max-height: 25vh;
  overflow: auto;
  margin: 0;
}
</style>
