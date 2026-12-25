<script setup lang="ts">
import { t } from "../locale";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { KeyRound, Plus } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type { DesktopApiEnvironment, DesktopApiEnvironmentVariable } from "../definitions/types";
import { validateAndSanitizeEnvironmentVariables } from "../helpers";

const props = defineProps<{
  open: boolean;
  environments: DesktopApiEnvironment[];
  secretReferences: string[];
  pickSecret: () => Promise<string | undefined>;
  activeEnvironmentId: string | null;
  busy: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  save: [
    payload: {
      id: string | null;
      version: number | null;
      name: string;
      variables: DesktopApiEnvironmentVariable[];
    },
  ];
  "request-delete": [environment: DesktopApiEnvironment];
}>();

interface EditableEnvVarRow {
  uid: number;
  enabled: boolean;
  key: string;
  sourceKind: "plain" | "secret";
  value: string;
  secretReference: string;
}

interface EnvEditorSnapshot {
  selectedId: string | null;
  version: number | null;
  name: string;
  rows: EditableEnvVarRow[];
}

let rowUidSeq = 0;

const selectedId = ref<string | null>(null);
const currentVersion = ref<number | null>(null);
const envName = ref("");
const rows = ref<EditableEnvVarRow[]>([]);
const snapshot = ref<EnvEditorSnapshot>({
  selectedId: null,
  version: null,
  name: "",
  rows: [],
});
const validationError = ref<string | null>(null);

function toEditableRows(variables: readonly DesktopApiEnvironmentVariable[]): EditableEnvVarRow[] {
  if (variables.length === 0) {
    return [
      {
        uid: ++rowUidSeq,
        enabled: true,
        key: "",
        sourceKind: "plain",
        value: "",
        secretReference: props.secretReferences[0] ?? "",
      },
    ];
  }
  return variables.map((item) => ({
    uid: ++rowUidSeq,
    enabled: item.enabled,
    key: item.key,
    sourceKind: item.secretReference ? "secret" : "plain",
    value: item.value ?? "",
    secretReference: item.secretReference ?? props.secretReferences[0] ?? "",
  }));
}

function cloneSnapshot(source: EnvEditorSnapshot): EnvEditorSnapshot {
  return {
    selectedId: source.selectedId,
    version: source.version,
    name: source.name,
    rows: source.rows.map((row) => ({ ...row })),
  };
}

function loadEnvironmentIntoEditor(target: DesktopApiEnvironment | null): void {
  if (!target) {
    selectedId.value = null;
    currentVersion.value = null;
    envName.value = "";
    rows.value = toEditableRows([]);
  } else {
    selectedId.value = target.id;
    currentVersion.value = target.version;
    envName.value = target.name;
    rows.value = toEditableRows(target.variables);
  }
  snapshot.value = cloneSnapshot({
    selectedId: selectedId.value,
    version: currentVersion.value,
    name: envName.value,
    rows: rows.value,
  });
  validationError.value = null;
}

watch(
  () => [props.open, props.environments] as const,
  ([isOpen, envs]) => {
    if (!isOpen) return;
    const preferred =
      (selectedId.value && envs.find((item) => item.id === selectedId.value)) ||
      (props.activeEnvironmentId && envs.find((item) => item.id === props.activeEnvironmentId)) ||
      envs[0] ||
      null;
    loadEnvironmentIntoEditor(preferred);
  },
  { immediate: true },
);

const selectedEnvironment = computed(
  () => props.environments.find((item) => item.id === selectedId.value) ?? null,
);

function startCreateNewEnvironment(): void {
  loadEnvironmentIntoEditor(null);
}

function selectExistingEnvironment(id: string): void {
  const found = props.environments.find((item) => item.id === id) ?? null;
  loadEnvironmentIntoEditor(found);
}

function addVariableRow(): void {
  rows.value.push({
    uid: ++rowUidSeq,
    enabled: true,
    key: "",
    sourceKind: "plain",
    value: "",
    secretReference: props.secretReferences[0] ?? "",
  });
}

function removeVariableRow(uid: number): void {
  rows.value = rows.value.filter((item) => item.uid !== uid);
  if (rows.value.length === 0) {
    addVariableRow();
  }
}

function handleReset(): void {
  const restored = cloneSnapshot(snapshot.value);
  selectedId.value = restored.selectedId;
  currentVersion.value = restored.version;
  envName.value = restored.name;
  rows.value = restored.rows;
  validationError.value = null;
}

function handleConfirm(): void {
  const cleanName = envName.value.trim();
  if (!cleanName) {
    validationError.value = t("环境名称不能为空");
    return;
  }
  const rawVars: DesktopApiEnvironmentVariable[] = rows.value.map((row) => ({
    key: row.key,
    value: row.sourceKind === "plain" ? row.value : "",
    secretReference: row.sourceKind === "secret" ? row.secretReference.trim() || null : null,
    enabled: row.enabled,
  }));

  for (const row of rows.value) {
    if (row.key.trim() && row.sourceKind === "secret" && !row.secretReference.trim()) {
      validationError.value = t('变量 "{0}" 选择了密钥库引用，请指定密钥记录路径', row.key.trim());
      return;
    }
  }

  const check = validateAndSanitizeEnvironmentVariables(rawVars);
  if (!check.ok) {
    validationError.value = check.error;
    return;
  }

  validationError.value = null;
  emit("save", {
    id: selectedId.value,
    version: currentVersion.value,
    name: cleanName,
    variables: check.variables,
  });
}
async function chooseSecret(row: { secretReference: string }): Promise<void> {
  const key = await props.pickSecret();
  if (key) row.secretReference = key;
}
</script>

<template>
  <FormModal
    :open="open"
    :title="t('管理 Harbor ApiMan 环境变量与密钥绑定')"
    :busy="busy"
    :confirm-text="selectedId ? t('保存环境变更') : t('创建新环境')"
    @cancel="emit('cancel')"
    @reset="handleReset"
    @confirm="handleConfirm"
  >
    <div class="ac-modal-stack">
      <div class="ac-env-switcher-bar">
        <div class="ac-env-pills">
          <button
            v-for="env in environments"
            :key="env.id"
            type="button"
            class="ac-seg-btn"
            :class="{ active: selectedId === env.id }"
            :disabled="busy"
            @click="selectExistingEnvironment(env.id)"
          >
            <span>{{ env.name }}</span>
            <small class="ac-num">({{ env.variables.length }})</small>
          </button>
          <button type="button" class="button" :disabled="busy" @click="startCreateNewEnvironment">
            <Plus :size="14" />
            <span>{{ t("新建环境") }}</span>
          </button>
        </div>

        <button
          v-if="selectedEnvironment"
          type="button"
          class="table-row-action"
          data-danger="true"
          :disabled="busy"
          @click="emit('request-delete', selectedEnvironment)"
        >
          {{ t("删除当前环境") }}
        </button>
      </div>

      <p v-if="validationError" class="ac-form-error" role="alert">{{ validationError }}</p>

      <div class="desktop-form-grid">
        <label class="field">
          <span class="ac-field-label">{{ t("环境名称 *") }}</span>
          <input
            v-model="envName"
            type="text"
            maxlength="128"
            :placeholder="t('例如：本机开发环境 / 预发内网联调')"
            :disabled="busy"
          />
        </label>

        <div class="field">
          <span class="ac-field-label">{{ t("密钥库引用说明") }}</span>
          <div class="ac-hint-card">
            <KeyRound :size="14" />
            <span
              >{{
                t(
                  "绑定 `secrets/...` 后由服务端代发时在内存中即时解封，响应、历史与 cURL 自动掩码为",
                )
              }}<code class="ac-inline-code">••••</code>。
            </span>
          </div>
        </div>
      </div>

      <div class="ac-kv-section">
        <div class="ac-kv-header">
          <strong class="ac-section-subtitle"
            >{{ t("变量列表（请求中通过")
            }}<code class="ac-inline-code" v-text="t('{{变量名}}')"></code>{{ t("引用）") }}</strong
          >
          <button type="button" class="button" :disabled="busy" @click="addVariableRow">
            <Plus :size="14" />
            <span>{{ t("添加变量") }}</span>
          </button>
        </div>

        <div class="ac-kv-table-wrap">
          <table class="ac-kv-table">
            <thead>
              <tr>
                <th class="ac-col-enable">{{ t("启用") }}</th>
                <th>{{ t("变量名 (Key)") }}</th>
                <th class="ac-col-source">{{ t("取值方式") }}</th>
                <th>{{ t("明文值 / 密钥库引用路径") }}</th>
                <th class="ac-col-action">{{ t("操作") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="row in rows" :key="row.uid">
                <td class="ac-col-enable">
                  <input
                    v-model="row.enabled"
                    type="checkbox"
                    class="square-switch-input"
                    :aria-label="t('启用该环境变量')"
                    :disabled="busy"
                  />
                </td>
                <td>
                  <input
                    v-model="row.key"
                    type="text"
                    class="ac-mono"
                    :placeholder="t('baseUrl 或 apiToken')"
                    :disabled="busy"
                  />
                </td>
                <td class="ac-col-source">
                  <select v-model="row.sourceKind" :disabled="busy">
                    <option value="plain">{{ t("普通值") }}</option>
                    <option value="secret">{{ t("密钥引用") }}</option>
                  </select>
                </td>
                <td>
                  <input
                    v-if="row.sourceKind === 'plain'"
                    v-model="row.value"
                    type="text"
                    class="ac-mono"
                    :placeholder="t('例如 https://api.example.com')"
                    :disabled="busy"
                  />
                  <div v-else class="ac-secret-bind-cell">
                    <input
                      v-model="row.secretReference"
                      class="ac-mono"
                      type="text"
                      placeholder="secrets/dev/api-token"
                      :disabled="busy"
                    />
                    <button
                      type="button"
                      class="button"
                      :disabled="busy"
                      @click="chooseSecret(row)"
                    >
                      {{ t("选择密钥") }}
                    </button>
                  </div>
                </td>
                <td class="ac-col-action">
                  <div class="table-row-actions">
                    <button
                      type="button"
                      class="table-row-action"
                      data-danger="true"
                      :disabled="busy"
                      @click="removeVariableRow(row.uid)"
                    >
                      {{ t("移除") }}
                    </button>
                  </div>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>
  </FormModal>
</template>
