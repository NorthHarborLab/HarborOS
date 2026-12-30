<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import type { AppManifest } from "@desktop/core";
import FormModal from "@desktop/ui/FormModal.vue";
import { isBuiltin } from "../builtins/registry";
import { ApiError } from "../auth/api";
import { useDesktopFeedbackStore } from "../feedback/store";
import { useSudoStore } from "../sudo/store";
import {
  readBudgets,
  saveBudget,
  removeBudget,
  scopeKey,
  validLimit,
  type BudgetPolicy,
  type BudgetScope,
} from "./budgets";

const props = defineProps<{ apps: readonly AppManifest[]; locale?: string }>();
const emit = defineEmits<{ close: [] }>();
const sudo = useSudoStore();
const feedback = useDesktopFeedbackStore();
const t = (zh: string, en: string) => (props.locale === "en-US" ? en : zh);
const title = computed(() => t("AI 调用限额", "AI usage limits"));
const controller = new AbortController();
const policies = ref<BudgetPolicy[]>([]);
const loading = ref(false);
const busy = ref(false);
const error = ref("");
const deleting = ref(false);
const scope = ref<BudgetScope>("global");
const app = ref("");
const target = ref("");
const usd = ref("");
const tokens = ref(4096);
const concurrent = ref(4);
const key = computed(() => scopeKey(scope.value, app.value, target.value.trim()));
const existing = computed(() => policies.value.find((row) => row.scopeKey === key.value));
const apps = computed(() => {
  const names = new Map(
    props.apps.filter((item) => !isBuiltin(item.id)).map((item) => [item.id, item.name]),
  );
  for (const policy of policies.value) {
    const [kind, id] = policy.scopeKey.split(":");
    if ((kind === "app" || kind === "task") && id && !names.has(id)) names.set(id, id);
  }
  return [...names].sort((a, b) => a[1].localeCompare(b[1]));
});
const valid = computed(
  () =>
    key.value &&
    validLimit(usd.value) &&
    Number.isInteger(tokens.value) &&
    tokens.value >= 1 &&
    tokens.value <= 1000000 &&
    Number.isInteger(concurrent.value) &&
    concurrent.value >= 1 &&
    concurrent.value <= 128,
);

function selectPolicy(value: string) {
  const [kind, id, ...rest] = value.split(":");
  scope.value = kind as BudgetScope;
  app.value = kind === "app" || kind === "task" ? (id ?? "") : "";
  target.value = kind === "account" ? (id ?? "") : rest.join(":");
}

watch([key, existing], () => {
  usd.value = existing.value?.dailyLimitUsd ?? "";
  tokens.value = existing.value?.maxOutputTokens ?? 4096;
  concurrent.value = existing.value?.maxConcurrency ?? 4;
  deleting.value = false;
});

async function load() {
  error.value = "";
  loading.value = true;
  try {
    policies.value = await readBudgets(controller.signal);
    deleting.value = false;
  } catch {
    error.value = t(
      "读取限额失败，请检查管理员权限与内核版本。",
      "Unable to read limits. Check administrator access and kernel version.",
    );
  } finally {
    loading.value = false;
  }
}

async function submit() {
  if ((!deleting.value && !valid.value) || busy.value || loading.value || error.value) return;
  const policy = {
    scopeKey: key.value,
    dailyLimitUsd: usd.value,
    maxOutputTokens: tokens.value,
    maxConcurrency: concurrent.value,
    updatedAtMs: existing.value?.updatedAtMs ?? 0,
  };
  const remove = deleting.value;
  busy.value = true;
  try {
    if (!sudo.isElevated) {
      const reason =
        (remove ? t("删除限额", "Delete limit") : t("保存限额", "Save limit")) +
        " · " +
        policy.scopeKey;
      try {
        await sudo.requestElevation({ appName: title.value, reason, signal: controller.signal });
      } catch {
        return;
      }
    }
    if (remove) await removeBudget(policy, controller.signal);
    else await saveBudget(policy, controller.signal);
    emit("close");
    void feedback.tip({
      type: "success",
      content: remove ? t("限额已删除", "Limit removed") : t("限额已保存", "Limit saved"),
    });
  } catch (err) {
    if (controller.signal.aborted) return;
    if (err instanceof ApiError && err.status === 409) {
      error.value = t(
        "限额已被修改，请重新加载后确认。",
        "The limits changed. Reload before saving.",
      );
    } else {
      void feedback.tip({
        type: "error",
        content: t(
          "未能更新限额，请检查管理员权限。",
          "Cannot update limits. Check administrator access.",
        ),
      });
    }
  } finally {
    busy.value = false;
  }
}

onMounted(load);
onBeforeUnmount(() => controller.abort());
</script>

<template>
  <FormModal
    :open="true"
    :title="title"
    :busy="busy"
    :show-reset="false"
    :maximizable="false"
    :confirm-disabled="loading || !!error || (!deleting && !valid)"
    :confirm-text="deleting ? t('确认删除', 'Delete limit') : t('保存', 'Save')"
    @cancel="emit('close')"
    @confirm="submit"
  >
    <p v-if="loading" role="status">{{ t("正在读取限额…", "Loading limits…") }}</p>
    <div v-else-if="error" role="alert">
      <p>{{ error }}</p>
      <button type="button" class="button secondary" @click="load">
        {{ t("重新加载", "Reload") }}
      </button>
    </div>
    <div v-else-if="deleting" class="budget-fields">
      <strong>{{ key }}</strong>
      <p>
        {{
          t(
            "删除这条限额后，其他匹配的限额仍然生效。如果没有匹配的预算，计费调用可能被拒绝。",
            "Other matching limits still apply. Billable calls may be denied if no policy remains.",
          )
        }}
      </p>
    </div>
    <fieldset v-else class="budget-fields" :disabled="busy">
      <label v-if="policies.length" class="field">
        <span>{{ t("已设置的限额", "Existing limits") }}</span>
        <select
          :value="existing?.scopeKey ?? ''"
          @change="selectPolicy(($event.target as HTMLSelectElement).value)"
        >
          <option value="" disabled>{{ t("选择已有限额", "Select a limit") }}</option>
          <option v-for="item in policies" :key="item.scopeKey" :value="item.scopeKey">
            {{ item.scopeKey === "global" ? t("全局", "Global") : item.scopeKey }} ·
            {{ item.dailyLimitUsd }} USD
          </option>
        </select>
      </label>
      <label class="field">
        <span>{{ t("适用范围", "Scope") }}</span>
        <select v-model="scope" @change="target = ''">
          <option value="global">{{ t("全局", "Global") }}</option>
          <option value="app">{{ t("应用", "Application") }}</option>
          <option value="account">{{ t("账号", "Account") }}</option>
          <option value="task">{{ t("任务", "Task") }}</option>
        </select>
      </label>
      <label v-if="scope === 'app' || scope === 'task'" class="field">
        <span>{{ t("选择应用", "Application") }}</span>
        <select v-model="app" required>
          <option value="" disabled>{{ t("请选择应用", "Choose an application") }}</option>
          <option v-for="[id, name] in apps" :key="id" :value="id">{{ name }} · {{ id }}</option>
        </select>
      </label>
      <label v-if="scope === 'account' || scope === 'task'" class="field">
        <span>{{
          scope === "account" ? t("账号 ID", "Account ID") : t("任务 ID", "Task ID")
        }}</span>
        <input v-model="target" :inputmode="scope === 'account' ? 'numeric' : 'text'" required />
        <small v-if="target && !key && (scope === 'account' || app)">{{
          t("请检查 ID 格式和长度。", "Check the ID format and length.")
        }}</small>
      </label>
      <label class="field">
        <span>{{ t("每日预算（美元）", "Daily budget (USD)") }}</span>
        <input v-model.trim="usd" inputmode="decimal" required placeholder="0.00" />
        <small v-if="usd && !validLimit(usd)">{{
          t(
            "请输入非负十进制金额，最多 28 位有效数字。",
            "Enter a nonnegative decimal with up to 28 digits.",
          )
        }}</small>
        <small v-else-if="usd && Number(usd) === 0" class="zero-warning">{{
          t("预算为 0 将阻止该范围内的调用。", "Zero blocks calls in this scope.")
        }}</small>
      </label>
      <div class="budget-row">
        <label class="field">
          <span>{{ t("单次输出 Token 上限", "Max output tokens") }}</span>
          <input v-model.number="tokens" type="number" min="1" max="1000000" required />
        </label>
        <label class="field">
          <span>{{ t("最大并发数", "Max concurrency") }}</span>
          <input v-model.number="concurrent" type="number" min="1" max="128" required />
        </label>
      </div>
      <small>{{
        t(
          "每天 00:00 UTC 重置。多条限额同时匹配时，每条都必须满足。此设置不改变上游订阅额度。",
          "Resets at 00:00 UTC. All matching limits apply. Provider subscription quotas are unchanged.",
        )
      }}</small>
    </fieldset>
    <template #footer-actions>
      <button
        v-if="existing && !error && !loading"
        type="button"
        class="button secondary"
        :disabled="busy"
        @click="deleting = !deleting"
      >
        {{ deleting ? t("返回编辑", "Back") : t("删除限额", "Remove limit") }}
      </button>
    </template>
  </FormModal>
</template>

<style scoped>
.budget-fields {
  display: grid;
  gap: 14px;
  min-width: 0;
  border: 0;
  margin: 0;
  padding: 0;
  overflow-wrap: anywhere;
}
.budget-row {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
}
.field {
  min-width: 0;
  display: grid;
  gap: 6px;
}
.field input,
.field select {
  width: 100%;
  min-width: 0;
  min-height: 34px;
  padding: 6px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font: inherit;
}
.field input:focus-visible,
.field select:focus-visible {
  outline: none;
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.field option {
  background: var(--surface);
  color: var(--text);
}

@media (max-width: 420px) {
  .budget-row {
    grid-template-columns: minmax(0, 1fr);
  }
}
small {
  color: var(--text-muted);
  line-height: 1.55;
}
.zero-warning {
  color: var(--danger);
}
</style>
