<script setup lang="ts">
import type {
  DesktopNotificationsAdmin,
  DesktopNotificationLevelPolicy,
  DesktopNotificationTargetAccountOption,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref } from "vue";
import { errorMessage } from "../api";
import { policyDraft, matchesAccount } from "./targets";
const props = defineProps<{
  admin: DesktopNotificationsAdmin;
  policy: DesktopNotificationLevelPolicy;
  accounts: DesktopNotificationTargetAccountOption[];
}>();
const emit = defineEmits<{ cancel: []; saved: [] }>();
const draft = ref(policyDraft(props.policy));
const keyword = ref(""),
  busy = ref(false),
  error = ref("");
const visible = computed(() =>
  props.accounts.filter((account) => matchesAccount(account, keyword.value)),
);
const activeIds = computed(() => new Set(props.accounts.map((item) => item.accountId)));
const unavailable = computed(() =>
  draft.value.targetAccountIds.filter((id) => !activeIds.value.has(id)),
);
const validation = computed(() => {
  if (unavailable.value.length) return "请取消勾选已失效的账号后保存";
  if (draft.value.targetAccountIds.length > 1000) return "每级最多分配 1000 个目标用户";
  return "";
});
function reset() {
  draft.value = policyDraft(props.policy);
  keyword.value = "";
  error.value = "";
}
async function submit() {
  if (busy.value || validation.value) return;
  busy.value = true;
  try {
    await props.admin.updateLevelPolicy(
      props.policy.level,
      policyDraft({ ...props.policy, ...draft.value }),
    );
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
    :title="'分配目标 · ' + policy.name"
    :busy="busy"
    :draft-error="validation || error"
    :confirm-disabled="Boolean(validation)"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="channel-form-grid">
      <div class="field">
        <span class="field-label">策略状态</span>
        <label class="toggle-box">
          <input v-model="draft.isEnabled" name="isEnabled" type="checkbox" :disabled="busy" />
          <span>启用此级别默认分配</span>
        </label>
      </div>
      <label class="field">
        <span class="field-label">搜索活跃用户</span>
        <input
          v-model="keyword"
          type="search"
          name="keyword"
          placeholder="显示名称、用户名或账号 ID"
          :disabled="busy"
      /></label>
    </div>
    <p class="assignment-summary">
      <strong>已选择 {{ draft.targetAccountIds.length }} 人</strong>
      <span>关闭策略或清空分配后，此级别不再自动分配接收人。</span>
    </p>
    <div class="recipient-grid">
      <label v-for="id in unavailable" :key="id" class="recipient warning field-span-2"
        ><input
          v-model="draft.targetAccountIds"
          type="checkbox"
          name="targetAccountIds"
          :value="id"
          :disabled="busy"
        /><span>已失效 · {{ id }}</span></label
      >
      <label v-for="account in visible" :key="account.accountId" class="recipient">
        <input
          v-model="draft.targetAccountIds"
          name="targetAccountIds"
          type="checkbox"
          :value="account.accountId"
          :disabled="busy"
        />
        <span>{{ account.displayName }} (@{{ account.username }})</span>
        <span class="contacts">
          <span class="tag" :class="{ ready: account.hasEmail }"
            >邮箱{{ account.hasEmail ? "就绪" : "未填写" }}</span
          >
          <span class="tag" :class="{ ready: account.hasTelegram }">
            <template v-if="account.telegramLabel?.trim()"
              >Telegram · {{ account.telegramLabel }}</template
            >
            <template v-else>Telegram {{ account.hasTelegram ? "已绑定" : "未绑定" }}</template>
          </span>
        </span>
      </label>
      <span v-if="!visible.length" class="field-hint">没有匹配的活跃用户</span>
    </div>
  </FormModal>
</template>
<style scoped>
.assignment-summary {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 4px 12px;
  margin: 12px 0;
  padding: 8px 10px;
  background: var(--surface-muted);
  color: var(--text-muted);
  font-size: 12px;
  border-radius: 4px;
}
.assignment-summary strong {
  color: var(--text-strong);
  white-space: nowrap;
}
.contacts .tag {
  max-width: 100%;
  white-space: normal;
}
.recipient {
  overflow-wrap: anywhere;
  display: grid;
  grid-template-columns: 18px minmax(0, 1fr);
  align-items: center;
  gap: 8px;
  padding: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
  cursor: pointer;
}
.recipient:hover {
  background: var(--control-hover);
}
.recipient:has(:checked) {
  border-color: var(--accent-border);
  background: var(--accent-subtle);
}
.contacts {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  grid-column: 2;
}
</style>
