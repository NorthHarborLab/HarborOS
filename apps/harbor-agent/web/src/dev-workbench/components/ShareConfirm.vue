<script setup lang="ts">
import type {
  DesktopDevQuotePreview,
  DesktopDevShareRequest,
  DesktopDevShare,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref, watch } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";
import { createShareSubmission, validShareAccount } from "../helpers/shares";
const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "createShare">;
  excerpt: DesktopDevQuotePreview;
}>();
const emit = defineEmits<{ cancel: []; created: [item: DesktopDevShare] }>();
const recipient = ref("");
const minutes = ref<DesktopDevShareRequest["minutes"]>(15);
const confirmed = ref(false);
const saving = ref(false);
const issue = ref("");
const prepare = createShareSubmission(props.excerpt.reference);
const ready = computed(
  () => validShareAccount(recipient.value) && confirmed.value && !saving.value,
);
const duration = computed(() =>
  minutes.value === 1440 ? "24 小时" : minutes.value === 60 ? "1 小时" : "15 分钟",
);
watch(
  [recipient, minutes],
  () => {
    confirmed.value = false;
    issue.value = "";
  },
  { flush: "sync" },
);
function reset() {
  if (saving.value) return;
  recipient.value = "";
  minutes.value = 15;
  confirmed.value = false;
  issue.value = "";
}
async function submit() {
  if (!ready.value) return;
  saving.value = true;
  issue.value = "";
  try {
    const item = await props.api.createShare(prepare(recipient.value, minutes.value));
    emit("created", item);
  } catch (error) {
    issue.value = formatErrorMessage(error, tFeedback("shareCreateFailed"));
    void agentFeedback.tip.error(issue.value);
  } finally {
    saving.value = false;
  }
}
</script>
<template>
  <FormModal
    :open="true"
    title="核对受限分享"
    confirm-text="确认分享"
    :busy="saving"
    :confirm-disabled="!ready"
    @confirm="submit"
    @reset="reset"
    @cancel="emit('cancel')"
  >
    <div class="dw-single-form-stack">
      <p class="dw-modal-lead">
        仅分享以下文字，不含原会话、文件和工具权限。对方可复制已读内容，撤销只会阻止后续打开。
      </p>
      <pre class="dw-source-preview" aria-label="分享原文" dir="auto">{{ excerpt.content }}</pre>
      <label class="dw-field">
        <span class="dw-field-label">接收人的后台账号编号</span>
        <input
          v-model="recipient"
          :disabled="saving"
          inputmode="numeric"
          autocomplete="off"
          aria-label="接收账号编号"
          placeholder="请与接收人核对完整数字编号"
        />
      </label>
      <span v-if="recipient && !validShareAccount(recipient)" class="dw-field-hint"
        >请填写有效的数字账号编号</span
      >
      <label class="dw-field">
        <span class="dw-field-label">有效期</span>
        <select v-model="minutes" :disabled="saving" aria-label="分享有效期">
          <option :value="15">15 分钟</option>
          <option :value="60">1 小时</option>
          <option :value="1440">24 小时</option>
        </select>
      </label>
      <label class="share-check">
        <input
          v-model="confirmed"
          type="checkbox"
          :disabled="saving || !validShareAccount(recipient)"
        />
        <span
          >已核对原文无敏感信息，允许账号
          <b class="dw-mono">{{ validShareAccount(recipient) ? recipient : "…" }}</b> 查看
          {{ duration }}</span
        >
      </label>
    </div>
  </FormModal>
</template>
<style scoped>
.share-check {
  display: flex;
  gap: 8px;
  align-items: flex-start;
  overflow-wrap: anywhere;
}
.share-check input {
  width: 18px;
  height: 18px;
  flex: none;
  margin: 0;
}
</style>
