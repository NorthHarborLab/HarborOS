<script setup lang="ts">
import type { DesktopNotificationsAdmin } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, reactive, ref } from "vue";
import { errorMessage } from "../api";
import { channelKind, channelUpdate, rules, type ChannelDraft } from "./channelSettings";
import { senderSecretReferenceView } from "./senderSecretReference";
const props = defineProps<{
  admin: DesktopNotificationsAdmin;
  code: string;
  kind?: string;
  initial: ChannelDraft;
  references: string[];
}>();
const emit = defineEmits<{ cancel: []; saved: [] }>();
const draft = reactive({ ...props.initial });
const busy = ref(false),
  error = ref("");
const resolvedKind = channelKind(props.kind ?? props.code);
const email = resolvedKind === "email";
const webhook = resolvedKind === "webhook";
const title = email
  ? "配置邮件 (SMTP)"
  : webhook
    ? "配置 Webhook 回调"
    : "配置 Telegram 机器人";
const options = computed(() =>
  [...new Set([...props.references, props.initial.secretReference])]
    .filter(Boolean)
    .map((value) => ({ value, label: senderSecretReferenceView(value).label })),
);
function reset() {
  Object.assign(draft, props.initial);
  error.value = "";
}
async function submit() {
  if (busy.value) return;
  busy.value = true;
  try {
    const input = channelUpdate(resolvedKind || props.code, draft);
    await props.admin.updateChannel(props.code, input);
    emit("saved");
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
    :class="{ compact: !email }"
    :title="title"
    :busy="busy"
    :maximizable="email"
    :draft-error="error"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="channel-form-grid">
      <label class="field">
        <span class="field-label">渠道名称</span>
        <input v-model="draft.name" name="name" required maxlength="100" :disabled="busy"
      /></label>
      <div class="field">
        <span class="field-label">渠道状态</span>
        <label class="toggle-box">
          <input v-model="draft.isEnabled" name="isEnabled" type="checkbox" :disabled="busy" />
          <span>启用该发送渠道</span>
        </label>
      </div>
      <template v-if="email">
        <label class="field">
          <span class="field-label">SMTP 主机</span>
          <input
            v-model="draft.host"
            name="host"
            maxlength="500"
            :required="draft.isEnabled"
            :disabled="busy"
        /></label>
        <label class="field">
          <span class="field-label">端口</span>
          <input
            v-model.number="draft.port"
            name="port"
            type="number"
            required
            v-bind="rules.port"
            :disabled="busy"
        /></label>
        <label class="field">
          <span class="field-label">发件地址</span>
          <input
            v-model="draft.fromAddress"
            type="email"
            name="fromAddress"
            maxlength="500"
            :required="draft.isEnabled"
            :disabled="busy"
        /></label>
        <label class="field">
          <span class="field-label">发件名称</span>
          <input v-model="draft.fromName" name="fromName" maxlength="500" :disabled="busy"
        /></label>
        <label class="field">
          <span class="field-label">SMTP 用户名</span>
          <input
            v-model="draft.username"
            name="username"
            maxlength="500"
            autocomplete="off"
            :disabled="busy"
        /></label>
        <div class="field">
          <span class="field-label">传输加密</span>
          <label class="toggle-box">
            <input v-model="draft.enableSsl" name="enableSsl" type="checkbox" :disabled="busy" />
            <span>启用 TLS 加密</span>
          </label>
        </div>
      </template>
      <label v-else-if="webhook" class="field field-span-2">
        <span class="field-label">Webhook 地址</span>
        <input
          v-model="draft.endpointOrTarget"
          name="endpointOrTarget"
          type="url"
          maxlength="500"
          :required="draft.isEnabled"
          :disabled="busy"
        />
      </label>
      <label v-else class="field"
        ><span class="field-label">请求超时（秒）</span>
        <input
          v-model.number="draft.timeoutSeconds"
          type="number"
          name="timeoutSeconds"
          v-bind="rules.timeout"
          required
          :disabled="busy"
      /></label>
      <label class="field" :class="{ 'field-span-2': email || webhook }">
        <span class="field-label">密钥库引用</span>
        <select
          v-model="draft.secretReference"
          aria-label="密钥库引用"
          name="secretReference"
          :disabled="busy"
        >
          <option value="">不绑定</option>
          <option v-for="option in options" :key="option.value" :value="option.value">
            {{ option.label }}
          </option>
        </select>
        <small class="field-hint">{{
          email
            ? "使用 SMTP 用户名时，请选择包含密码的密钥记录。"
            : webhook
              ? "可选：选择用于签名或鉴权请求头的密钥记录。"
              : "启用前请选择包含 Bot Token 的密钥记录。"
        }}</small>
        <small v-if="!options.length" class="field-hint"
          >暂无可用引用，请检查密钥库记录和目录查看权限。</small
        >
      </label>
    </div>
  </FormModal>
</template>
