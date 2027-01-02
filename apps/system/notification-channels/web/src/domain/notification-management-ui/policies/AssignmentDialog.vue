<script setup lang="ts">
import type {
  AppFeedbackController,
  DesktopNotificationLevelPolicy,
  DesktopNotificationsAdmin,
  DesktopNotificationTargetAccountOption,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, ref } from "vue";
import { notifyAdminError } from "../api";
import { t } from "../i18n";
import { matchesAccount, policyDraft } from "./targets";

const props = defineProps<{
  admin: DesktopNotificationsAdmin;
  feedback: AppFeedbackController;
  policy: DesktopNotificationLevelPolicy;
  accounts: DesktopNotificationTargetAccountOption[];
}>();

const emit = defineEmits<{ cancel: []; saved: [] }>();
const draft = ref(policyDraft(props.policy));
const keyword = ref(""),
  busy = ref(false);

const visible = computed(() =>
  props.accounts.filter((account) => matchesAccount(account, keyword.value)),
);
const activeIds = computed(() => new Set(props.accounts.map((item) => item.accountId)));
const unavailable = computed(() =>
  draft.value.targetAccountIds.filter((id) => !activeIds.value.has(id)),
);
const validation = computed(() => {
  if (unavailable.value.length) return t("errUncheckInactive");
  if (draft.value.targetAccountIds.length > 1000) return t("errMaxTargets");
  return "";
});

function reset() {
  draft.value = policyDraft(props.policy);
  keyword.value = "";
}

async function submit() {
  if (busy.value) return;
  if (validation.value) {
    await props.feedback.tip.warning(validation.value).catch(() => undefined);
    return;
  }
  busy.value = true;
  try {
    await props.admin.updateLevelPolicy(
      props.policy.level,
      policyDraft({ ...props.policy, ...draft.value }),
    );
    emit("saved");
  } catch (caught) {
    await notifyAdminError(props.feedback, caught).catch(() => undefined);
  } finally {
    busy.value = false;
  }
}
</script>

<template>
  <FormModal
    open
    :title="t('assignDialogTitle', { name: policy.name })"
    :busy="busy"
    :confirm-text="t('save')"
    :busy-text="t('saving')"
    :confirm-disabled="Boolean(validation)"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="channel-form-grid">
      <div class="field">
        <span class="field-label">{{ t("fieldPolicyStatus") }}</span>
        <label class="toggle-box">
          <input v-model="draft.isEnabled" name="isEnabled" type="checkbox" :disabled="busy" />
          <span>{{ t("enablePolicyToggle") }}</span>
        </label>
      </div>
      <label class="field">
        <span class="field-label">{{ t("fieldSearchUsers") }}</span>
        <input
          v-model="keyword"
          type="search"
          name="keyword"
          :placeholder="t('searchUsersPlaceholder')"
          :disabled="busy"
        />
      </label>
    </div>

    <div class="assignment-meta">
      <strong>{{ t("selectedUsersCount", { count: draft.targetAccountIds.length }) }}</strong>
      <span class="field-hint">{{ t("policyDisableHint") }}</span>
    </div>

    <div class="recipient-grid">
      <label v-for="id in unavailable" :key="id" class="recipient warning field-span-2">
        <input
          v-model="draft.targetAccountIds"
          type="checkbox"
          name="targetAccountIds"
          :value="id"
          :disabled="busy"
        />
        <span>{{ t("inactiveAccount", { id }) }}</span>
      </label>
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
          <span class="tag" :class="{ ready: account.hasEmail }">
            {{ account.hasEmail ? t("emailReady") : t("emailMissing") }}
          </span>
          <span class="tag" :class="{ ready: account.hasTelegram }">
            <template v-if="account.telegramLabel?.trim()">
              {{ t("telegramWithLabel", { label: account.telegramLabel }) }}
            </template>
            <template v-else>
              {{ account.hasTelegram ? t("telegramBound") : t("telegramUnbound") }}
            </template>
          </span>
        </span>
      </label>
      <span v-if="!visible.length" class="field-hint">{{ t("noMatchingUsers") }}</span>
    </div>
  </FormModal>
</template>

<style scoped>
.assignment-meta {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 4px 12px;
  margin: 12px 0 10px;
}

.assignment-meta strong {
  color: var(--text-strong);
  font-size: 13px;
  font-weight: 600;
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
