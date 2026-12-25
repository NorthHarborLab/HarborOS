<script setup lang="ts">
import type {
  DesktopPersonalNotificationPolicyItem as Item,
  DesktopSelfService,
  DesktopSelfState,
} from "@harbor/desktop-sdk";
import { Inbox, Mail, Send, Smartphone } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { levels, channels, policySnapshot } from "../definitions/policy";
import { profileError } from "../definitions/profile";
import TelegramAccount from "./TelegramAccount.vue";
const props = defineProps<{ self: DesktopSelfService; state: DesktopSelfState; busy: boolean }>();
const emit = defineEmits<{
  bind: [];
  unbind: [];
  dirty: [value: boolean];
  busy: [value: boolean];
}>();
const contacts = computed(() => [
  { icon: Inbox, name: "桌面站内信", detail: "已内置启用" },
  {
    icon: Send,
    name: "Telegram",
    telegram: true,
  },
  { icon: Mail, name: "邮件", detail: props.state.email || "未填写邮箱" },
  {
    icon: Smartphone,
    name: "短信",
    detail: (props.state.phoneNumber || "未填写手机号") + " · Android 短信通道待接入",
  },
]);
const snapshot = ref<Item[]>([]),
  draft = ref<Item[]>([]);
const dirty = computed(() => JSON.stringify(draft.value) !== JSON.stringify(snapshot.value));
const pending = ref(true),
  saving = ref(false),
  error = ref(""),
  status = ref("");
let disposed = false;
watch(dirty, (value) => emit("dirty", value));
onBeforeUnmount(() => {
  disposed = true;
  emit("dirty", false);
  emit("busy", false);
});
onMounted(async () => {
  try {
    snapshot.value = policySnapshot(await props.self.notificationPolicy());
    draft.value = policySnapshot(snapshot.value);
  } catch (reason) {
    error.value = profileError(reason);
  } finally {
    pending.value = false;
  }
});
function reset() {
  if (saving.value || !snapshot.value.length) return;
  draft.value = policySnapshot(snapshot.value);
  error.value = "";
  status.value = "已恢复上次保存的策略";
}
async function save() {
  if (props.busy || saving.value || !dirty.value) return;
  saving.value = true;
  emit("busy", true);
  error.value = "";
  status.value = "";
  try {
    const updated = await props.self.updateNotificationPolicy(policySnapshot(draft.value));
    if (disposed) return;
    snapshot.value = policySnapshot(updated);
    draft.value = policySnapshot(snapshot.value);
    status.value = "通知策略已保存";
  } catch (reason) {
    error.value = profileError(reason);
  } finally {
    saving.value = false;
    if (!disposed) emit("busy", false);
  }
}
</script>
<template>
  <section aria-labelledby="policy-heading">
    <header class="profile-heading">
      <div>
        <h2 id="policy-heading">通知策略</h2>
        <p>外部通知需绑定 Telegram 或填写邮箱，并由管理员启用对应的发送渠道。</p>
      </div>
    </header>
    <dl class="contacts">
      <div v-for="contact in contacts" :key="contact.name">
        <dt><component :is="contact.icon" :size="16" />{{ contact.name }}</dt>
        <dd v-if="contact.telegram">
          <TelegramAccount
            compact
            :state="state"
            :busy="busy"
            @bind="emit('bind')"
            @unbind="emit('unbind')"
          />
        </dd>
        <dd v-else>{{ contact.detail }}</dd>
      </div>
    </dl>
    <p v-if="pending" role="status">正在读取通知策略…</p>
    <form
      v-if="draft.length"
      @submit.prevent="save"
      @change="
        status = '';
        error = '';
      "
    >
      <div class="matrix">
        <div class="policy-row headings">
          <span>级别</span
          ><span v-for="channel in channels" :key="channel.key">{{ channel.label }}</span>
        </div>
        <div v-for="item in draft" :key="item.level" class="policy-row">
          <strong>{{ levels[item.level] }}</strong>
          <label v-for="channel in channels" :key="channel.key" class="switch">
            <input
              v-model="item[channel.key]"
              type="checkbox"
              :name="item.level + '.' + channel.key"
              :aria-label="levels[item.level] + ' ' + channel.label"
              :disabled="saving"
            />
            <span>{{ item[channel.key] ? "已开启" : "已关闭" }}</span>
          </label>
        </div>
      </div>
      <footer>
        <button
          class="button secondary"
          type="button"
          :disabled="busy || saving || !dirty"
          @click="reset"
        >
          重置
        </button>
        <span role="status">{{ status }}</span>
        <button type="submit" class="button primary" :disabled="busy || saving || !dirty">
          {{ saving ? "保存中…" : "保存" }}
        </button>
      </footer>
    </form>
    <p v-if="error" role="alert">{{ error }}</p>
  </section>
</template>
<style scoped>
section {
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}
.contacts {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(210px, 100%), 1fr));
  gap: 8px;
  margin: 0 0 16px;
}
.contacts div {
  padding: 10px 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}
dt {
  display: flex;
  align-items: center;
  gap: 8px;
  font-weight: 600;
  color: var(--text-strong);
}
dt svg {
  color: var(--accent-text);
  flex: none;
}
dd {
  margin: 6px 0 0;
  color: var(--text-muted);
  overflow-wrap: anywhere;
  line-height: 18px;
}
.matrix {
  overflow: auto;
  border-radius: 6px;
  border: 1px solid var(--border);
}
.policy-row {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 8px;
  align-items: center;
  padding: 12px;
  border-bottom: 1px solid var(--border);
}
.policy-row:last-child {
  border: 0;
}
.headings {
  background: var(--surface-muted);
  color: var(--text-muted);
}
.switch {
  display: inline-flex;
  align-items: center;
  justify-content: flex-start;
  gap: 8px;
  white-space: nowrap;
  cursor: pointer;
}
.switch span {
  white-space: nowrap;
  flex: none;
}
.switch input[type="checkbox"] {
  width: 18px;
  height: 18px;
  min-height: 18px;
  min-width: 18px;
  flex: none;
  border-radius: 4px;
  padding: 0;
  margin: 0;
  accent-color: var(--accent);
}
footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-top: 16px;
  color: var(--success);
}
[role="alert"] {
  margin-top: 12px;
  color: var(--danger);
}
@media (max-width: 640px) {
  .policy-row {
    padding: 10px 6px;
    gap: 4px;
    font-size: 12px;
  }
  .switch {
    gap: 4px;
  }
}
</style>
