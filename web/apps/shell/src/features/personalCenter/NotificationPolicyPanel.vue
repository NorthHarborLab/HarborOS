<script setup lang="ts">
import type {
  DesktopPersonalNotificationPolicyItem as Item,
  DesktopSelfService,
  DesktopSelfState,
} from "@desktop/contracts";
import { Inbox, Mail, Send, Smartphone } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { SupportedLocale } from "../settings/types";
import {
  policyChannels,
  policyLevelLabel,
  policySnapshot,
  profileError,
} from "./definitions";
import TelegramAccount from "./TelegramAccount.vue";

const props = defineProps<{
  self: DesktopSelfService;
  state: DesktopSelfState;
  busy: boolean;
  locale: SupportedLocale;
}>();

const emit = defineEmits<{
  dirty: [value: boolean];
  busy: [value: boolean];
  bindTelegram: [];
  unbindTelegram: [];
}>();

const en = computed(() => props.locale === "en-US");
const contacts = computed(() => [
  {
    icon: Inbox,
    name: en.value ? "Desktop Inbox" : "桌面站内信",
    detail: en.value ? "Built-in & enabled" : "已内置启用",
    telegram: false,
  },
  {
    icon: Send,
    name: "Telegram",
    detail: "",
    telegram: true,
  },
  {
    icon: Mail,
    name: en.value ? "Email" : "邮件",
    detail: props.state.email || (en.value ? "No email set" : "未填写邮箱"),
    telegram: false,
  },
  {
    icon: Smartphone,
    name: en.value ? "SMS" : "短信",
    detail:
      (props.state.phoneNumber || (en.value ? "No phone set" : "未填写手机号")) +
      (en.value ? " · SMS gateway pending" : " · 短信通道待接入"),
    telegram: false,
  },
]);

const snapshot = ref<Item[]>([]);
const draft = ref<Item[]>([]);
const dirty = computed(() => JSON.stringify(draft.value) !== JSON.stringify(snapshot.value));
const pending = ref(true);
const saving = ref(false);
const error = ref("");
const status = ref("");
let disposed = false;

watch(dirty, (value) => emit("dirty", value));

onBeforeUnmount(() => {
  disposed = true;
  emit("dirty", false);
  emit("busy", false);
});

onMounted(async () => {
  try {
    const loaded = policySnapshot(await props.self.notificationPolicy());
    if (disposed) return;
    snapshot.value = loaded;
    draft.value = policySnapshot(loaded);
  } catch (reason) {
    if (!disposed) error.value = profileError(reason, props.locale);
  } finally {
    if (!disposed) pending.value = false;
  }
});

function reset() {
  if (saving.value || !snapshot.value.length) return;
  draft.value = policySnapshot(snapshot.value);
  error.value = "";
  status.value = en.value ? "Restored last saved policy" : "已恢复上次保存的策略";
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
    status.value = en.value ? "Notification policy saved" : "通知策略已保存";
  } catch (reason) {
    if (!disposed) error.value = profileError(reason, props.locale);
  } finally {
    saving.value = false;
    if (!disposed) emit("busy", false);
  }
}
</script>

<template>
  <section class="policy-panel" aria-labelledby="pc-policy-heading">
    <header class="profile-heading">
      <div>
        <h2 id="pc-policy-heading">{{ en ? "Notification Policy" : "通知策略" }}</h2>
        <p>
          {{
            en
              ? "External alerts require email/Telegram configuration and an enabled system channel."
              : "外部通知需填写邮箱或配置系统通知渠道，并由管理员启用对应的发送渠道。"
          }}
        </p>
      </div>
    </header>

    <dl class="contacts">
      <div v-for="contact in contacts" :key="contact.name">
        <dt>
          <component :is="contact.icon" :size="16" />
          <span>{{ contact.name }}</span>
        </dt>
        <dd v-if="contact.telegram">
          <TelegramAccount
            compact
            :state="state"
            :busy="busy"
            :locale="locale"
            @bind="emit('bindTelegram')"
            @unbind="emit('unbindTelegram')"
          />
        </dd>
        <dd v-else>{{ contact.detail }}</dd>
      </div>
    </dl>

    <p v-if="pending" role="status" class="policy-status">
      {{ en ? "Loading notification policy…" : "正在读取通知策略…" }}
    </p>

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
          <span>{{ en ? "Severity" : "级别" }}</span>
          <span v-for="channel in policyChannels" :key="channel.key">
            {{ en ? channel.enLabel : channel.zhLabel }}
          </span>
        </div>
        <div v-for="item in draft" :key="item.level" class="policy-row">
          <strong>{{ policyLevelLabel(item.level, locale) }}</strong>
          <label v-for="channel in policyChannels" :key="channel.key" class="switch">
            <input
              v-model="item[channel.key]"
              type="checkbox"
              :name="`${item.level}.${channel.key}`"
              :aria-label="`${policyLevelLabel(item.level, locale)} ${en ? channel.enLabel : channel.zhLabel}`"
              :disabled="saving"
            />
            <span>
              {{
                item[channel.key] ? (en ? "On" : "已开启") : en ? "Off" : "已关闭"
              }}
            </span>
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
          {{ en ? "Reset" : "重置" }}
        </button>
        <span role="status">{{ status }}</span>
        <button type="submit" class="button primary" :disabled="busy || saving || !dirty">
          {{
            saving ? (en ? "Saving…" : "保存中…") : en ? "Save" : "保存"
          }}
        </button>
      </footer>
    </form>
    <p v-if="error" role="alert" class="policy-error">{{ error }}</p>
  </section>
</template>

<style scoped>
.policy-panel {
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
  font-size: 12px;
}
.policy-status {
  color: var(--text-muted);
  padding: 12px 0;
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
  font-weight: 500;
}
.switch {
  display: inline-flex;
  align-items: center;
  justify-content: flex-start;
  gap: 8px;
  white-space: nowrap;
  cursor: pointer;
}
.switch input[type="checkbox"] {
  width: 16px;
  height: 16px;
  min-height: 16px;
  min-width: 16px;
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
.policy-error {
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
