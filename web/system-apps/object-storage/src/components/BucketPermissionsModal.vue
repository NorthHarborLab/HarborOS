<script setup lang="ts">
import type {
  DesktopBucketAccessLevel,
  DesktopStorageAccountOption,
  DesktopStorageAdmin,
  DesktopStorageBucket,
  DesktopStorageBucketDefaultAccess,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Plus, Trash2 } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { errorMessage } from "../format";

interface EditableRule {
  accountId: string;
  username: string;
  displayName: string;
  accessLevel: DesktopBucketAccessLevel;
  allowDelete: boolean;
}

const props = defineProps<{
  open: boolean;
  bucket: DesktopStorageBucket | null;
  api: DesktopStorageAdmin;
  canEdit: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  saved: [];
}>();

const loading = ref(false);
const saving = ref(false);
const error = ref("");
const version = ref("1");
const defaultAccess = ref<DesktopStorageBucketDefaultAccess>("private");
const rules = ref<EditableRule[]>([]);
const accounts = ref<DesktopStorageAccountOption[]>([]);
const pendingAccountId = ref("");

const availableAccounts = computed(() => {
  const used = new Set(rules.value.map((r) => r.accountId));
  return accounts.value.filter((a) => !used.has(a.accountId));
});

async function load() {
  if (!props.bucket) return;
  loading.value = true;
  error.value = "";
  try {
    const [acl, accountList] = await Promise.all([
      props.api.bucketPermissions(props.bucket.id),
      props.api.bucketAccountOptions(),
    ]);
    version.value = acl.version;
    defaultAccess.value = acl.defaultAccess;
    rules.value = acl.rules.map((item) => ({
      accountId: item.accountId,
      username: item.username,
      displayName: item.displayName,
      accessLevel: item.accessLevel,
      allowDelete: item.allowDelete,
    }));
    accounts.value = accountList;
    pendingAccountId.value = availableAccounts.value[0]?.accountId ?? "";
  } catch (reason) {
    error.value = errorMessage(reason, "加载逻辑桶权限失败");
  } finally {
    loading.value = false;
  }
}

watch(
  () => [props.open, props.bucket?.id],
  ([isOpen]) => {
    if (isOpen) void load();
  },
);

function addAccountRule() {
  const account = availableAccounts.value.find((a) => a.accountId === pendingAccountId.value);
  if (!account) return;
  rules.value = [
    ...rules.value,
    {
      accountId: account.accountId,
      username: account.username,
      displayName: account.displayName,
      accessLevel: "read",
      allowDelete: false,
    },
  ];
  pendingAccountId.value = availableAccounts.value[0]?.accountId ?? "";
}

function removeRule(accountId: string) {
  rules.value = rules.value.filter((r) => r.accountId !== accountId);
  if (!pendingAccountId.value) {
    pendingAccountId.value = availableAccounts.value[0]?.accountId ?? "";
  }
}

function onLevelChange(rule: EditableRule) {
  if (rule.accessLevel !== "read-write") {
    rule.allowDelete = false;
  }
}

async function submit() {
  if (!props.bucket || !props.canEdit || saving.value) return;
  saving.value = true;
  error.value = "";
  try {
    await props.api.updateBucketPermissions(props.bucket.id, {
      defaultAccess: defaultAccess.value,
      version: version.value,
      rules: rules.value.map((r) => ({
        accountId: r.accountId,
        accessLevel: r.accessLevel,
        allowDelete: r.accessLevel === "read-write" && r.allowDelete,
      })),
    });
    emit("saved");
  } catch (reason) {
    error.value = errorMessage(reason, "保存逻辑桶权限失败");
  } finally {
    saving.value = false;
  }
}
</script>

<template>
  <FormModal
    :open="open"
    :title="`用户权限 · ${bucket?.name ?? ''}`"
    :busy="loading || saving"
    :confirm-disabled="!canEdit || loading"
    confirm-text="保存权限"
    :show-reset="false"
    :draft-error="error"
    @cancel="emit('cancel')"
    @confirm="submit"
  >
    <div class="os-form-stack">
      <label class="os-field">
        <span>默认访问策略</span>
        <select
          v-model="defaultAccess"
          :disabled="!canEdit || loading || saving"
          data-testid="acl-default-access"
        >
          <option value="private">仅显式授权用户可访问（私有）</option>
          <option value="all-users-read">系统全体用户默认只读（显式规则优先覆盖）</option>
        </select>
      </label>

      <div v-if="canEdit" class="os-acl-toolbar">
        <select
          v-model="pendingAccountId"
          :disabled="loading || saving || !availableAccounts.length"
          aria-label="选择要授权的系统用户"
          data-testid="acl-account-select"
        >
          <option v-if="!availableAccounts.length" value="" disabled>
            所有活跃账号均已配置规则
          </option>
          <option v-for="acc in availableAccounts" :key="acc.accountId" :value="acc.accountId">
            {{ acc.displayName }} (@{{ acc.username }})
          </option>
        </select>
        <button
          type="button"
          class="button"
          :disabled="!pendingAccountId || loading || saving"
          data-testid="acl-add-rule"
          @click="addAccountRule"
        >
          <Plus :size="14" />添加用户
        </button>
      </div>

      <div v-if="rules.length" class="os-acl-list" data-testid="acl-rule-list">
        <div v-for="rule in rules" :key="rule.accountId" class="os-acl-row">
          <div class="os-acl-user">
            <strong>{{ rule.displayName }}</strong>
            <span>@{{ rule.username }}</span>
          </div>
          <select
            v-model="rule.accessLevel"
            :disabled="!canEdit || saving"
            aria-label="访问权限级别"
            @change="onLevelChange(rule)"
          >
            <option value="read">只读</option>
            <option value="write">仅上传（投递箱）</option>
            <option value="read-write">读写</option>
            <option value="none">显式拒绝</option>
          </select>
          <label class="os-check-row" style="font-size: 12px">
            <input
              v-model="rule.allowDelete"
              type="checkbox"
              :disabled="!canEdit || saving || rule.accessLevel !== 'read-write'"
            />
            <span>可删除</span>
          </label>
          <button
            v-if="canEdit"
            type="button"
            class="os-icon-danger"
            aria-label="移除该用户规则"
            :disabled="saving"
            @click="removeRule(rule.accountId)"
          >
            <Trash2 :size="14" />
          </button>
        </div>
      </div>
      <p v-else class="os-hint">
        暂无显式用户规则。添加系统账号后可分别指定「只读」「仅上传（投递箱）」「读写」及是否允许删除。
      </p>
    </div>
  </FormModal>
</template>
