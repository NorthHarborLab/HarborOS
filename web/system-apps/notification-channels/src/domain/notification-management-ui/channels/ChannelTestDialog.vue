<script setup lang="ts">
import type { DesktopNotificationsAdmin, DesktopNotificationChannel } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { reactive, ref } from "vue";
import { channelKind, testTarget } from "./channelSettings";
import { errorMessage } from "../api";
const props = defineProps<{
  admin: DesktopNotificationsAdmin;
  channel: DesktopNotificationChannel;
}>();
const emit = defineEmits<{ cancel: []; tested: [message: string] }>();
const initial = { target: "", dryRun: true };
const draft = reactive({ ...initial });
const error = ref(""),
  busy = ref(false);
const kind = channelKind(props.channel);
const email = kind === "email";
const webhook = kind === "webhook";
function reset() {
  Object.assign(draft, initial);
  error.value = "";
}
async function submit() {
  if (busy.value) return;
  error.value = testTarget(kind || props.channel.id, draft.target);
  if (error.value) return;
  busy.value = true;
  try {
    const result = await props.admin.testChannel(props.channel.id, {
      target: draft.target.trim(),
      dryRun: draft.dryRun,
    });
    if (!result.succeeded) {
      error.value = result.errorMessage || result.errorCode || "渠道测试失败";
      return;
    }
    emit("tested", result.dryRun ? "渠道校验通过，未发送消息" : "测试消息已发送");
  } catch (caught) {
    error.value = errorMessage(caught);
  } finally {
    busy.value = false;
  }
}
</script>
<template>
  <FormModal
    open
    class="compact"
    :maximizable="false"
    :title="'测试渠道 · ' + (channel.name ?? channel.id)"
    :busy="busy"
    :confirm-text="draft.dryRun ? '校验配置' : '发送测试消息'"
    :draft-error="error"
    @confirm="submit"
    @reset="reset"
    @cancel="emit('cancel')"
  >
    <div class="channel-form-grid">
      <label class="field">
        <span class="field-label">{{
          email ? "收件邮箱" : webhook ? "Webhook 测试目标" : "Telegram Chat ID"
        }}</span>
        <input
          v-model="draft.target"
          name="target"
          :type="email ? 'email' : webhook ? 'url' : 'text'"
          :maxlength="email ? 320 : webhook ? 500 : 64"
          required
          :disabled="busy"
      /></label>
      <div class="field">
        <span class="field-label">测试模式</span>
        <label class="toggle-box">
          <input v-model="draft.dryRun" name="dryRun" type="checkbox" :disabled="busy" />
          <span>仅校验配置（干跑）</span>
        </label>
      </div>
      <span v-if="!draft.dryRun" class="warning field-span-2" role="alert"
        >将向上述目标实际发送一条测试消息。</span
      >
    </div>
  </FormModal>
</template>
