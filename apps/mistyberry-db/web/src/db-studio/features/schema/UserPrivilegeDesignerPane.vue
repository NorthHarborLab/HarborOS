<script setup lang="ts">
import {
  AlertTriangle,
  Copy,
  FileCode2,
  Loader2,
  Plus,
  RefreshCw,
  Save,
  Search,
  Trash2,
  Users,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import SqlMonacoEditor from "../../components/SqlMonacoEditor.vue";
import { ENGINE_META } from "../../definitions/constants";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { t } from "../../locale";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import type { SchemaApi } from "./schemaApi";
import {
  createEmptyUserDesignDraft,
  createSchemaDraftId,
  getPrivilegeCatalog,
} from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  DatabaseUserDesignAst,
  DatabaseUserSummary,
  PrivilegeGrantEntry,
  PrivilegeScopeKind,
  RunConfirmedWriteFn,
  SchemaTargetRef,
} from "./schemaTypes";
import { useSchemaWriteConfirm } from "./useSchemaWriteConfirm";

const props = withDefaults(
  defineProps<{
    engine: "postgres" | "mysql";
    target: SchemaTargetRef;
    targetLabel: string;
    schemaApi: SchemaApi;
    initialUsername?: string | null;
    initialHost?: string | null;
    isNew?: boolean;
    readOnly?: boolean;
    runConfirmedWrite?: RunConfirmedWriteFn;
  }>(),
  {
    initialUsername: null,
    initialHost: null,
    isNew: false,
    readOnly: false,
    runConfirmedWrite: undefined,
  },
);

const emit = defineEmits<{
  saved: [username: string];
  "open-sql": [sql: string];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const { promptState, approvePrompt, cancelPrompt, runConfirmed } = useSchemaWriteConfirm(
  () => props.runConfirmedWrite,
);

type UserSubTab = "general" | "roles" | "privileges" | "sqlPreview";

const monacoLang = computed(() => ENGINE_META[props.engine].monacoLanguage);
const usersList = ref<DatabaseUserSummary[]>([]);
const filterKeyword = ref("");
const listLoading = ref(false);
const detailLoading = ref(false);
const loadError = ref<string | null>(null);
const lastSelectedTarget = ref<{ username: string; host?: string | null } | null>(null);
const saving = ref(false);

watch(
  () => listLoading.value || detailLoading.value || saving.value,
  (busy) => emit("loading-change", busy),
  { immediate: true },
);

const isNewMode = ref(Boolean(props.isNew || !props.initialUsername));
const activeSubTab = ref<UserSubTab>("general");
const originalAst = ref<DatabaseUserDesignAst | null>(null);
const draft = ref<DatabaseUserDesignAst>(createEmptyUserDesignDraft(props.engine));
const roleInput = ref("");
const previewStatements = ref<string[]>([]);

const filteredUsers = computed(() => {
  const kw = filterKeyword.value.trim().toLowerCase();
  if (!kw) return usersList.value;
  return usersList.value.filter((u) => u.displayKey.toLowerCase().includes(kw));
});

const previewSqlText = computed(() =>
  previewStatements.value.length > 0
    ? previewStatements.value
        .map((s) => (s.trim().endsWith(";") ? s.trim() : `${s.trim()};`))
        .join("\n\n")
    : draft.value.ddl || "",
);

const availableScopes = computed<{ value: PrivilegeScopeKind; label: string }[]>(() =>
  props.engine === "postgres"
    ? [
        { value: "database", label: st("数据库级") },
        { value: "schema", label: st("模式级") },
        { value: "table", label: st("表与视图级") },
        { value: "routine", label: st("函数与过程级") },
      ]
    : [
        { value: "global", label: st("全局级") },
        { value: "database", label: st("数据库级") },
        { value: "table", label: st("表与视图级") },
        { value: "routine", label: st("函数与过程级") },
      ],
);

async function loadUsersList(): Promise<void> {
  listLoading.value = true;
  loadError.value = null;
  try {
    usersList.value = await props.schemaApi.listDatabaseUsers(props.target);
  } catch (error) {
    const msg = extractErrorMessage(error, st("加载用户列表失败"));
    loadError.value = msg;
    emit("notify", msg, "error");
  } finally {
    listLoading.value = false;
  }
}

async function selectExistingUser(username: string, host?: string | null): Promise<void> {
  detailLoading.value = true;
  loadError.value = null;
  lastSelectedTarget.value = { username, host };
  isNewMode.value = false;
  try {
    const ast = await props.schemaApi.inspectDatabaseUser(
      {
        ...props.target,
        username,
        host: host ?? null,
      },
      props.engine,
    );
    originalAst.value = cloneUserAst(ast);
    draft.value = cloneUserAst(ast);
    if (activeSubTab.value === "sqlPreview") {
      await refreshSqlPreview();
    }
  } catch (error) {
    const msg = extractErrorMessage(error, st("加载用户详情失败"));
    loadError.value = msg;
    emit("notify", msg, "error");
  } finally {
    detailLoading.value = false;
  }
}

async function retryLoadUserPane(): Promise<void> {
  await loadUsersList();
  if (!loadError.value && lastSelectedTarget.value) {
    await selectExistingUser(lastSelectedTarget.value.username, lastSelectedTarget.value.host);
  }
}

function cloneUserAst(src: DatabaseUserDesignAst): DatabaseUserDesignAst {
  return {
    ...src,
    memberOfRoles: [...src.memberOfRoles],
    grants: src.grants.map((g) => ({ ...g, privileges: [...g.privileges] })),
  };
}

function startNewUser(): void {
  isNewMode.value = true;
  originalAst.value = null;
  draft.value = createEmptyUserDesignDraft(props.engine);
  previewStatements.value = [];
}

function addRoleMembership(): void {
  const name = roleInput.value.trim();
  if (!name) return;
  if (!draft.value.memberOfRoles.includes(name)) {
    draft.value.memberOfRoles.push(name);
  }
  roleInput.value = "";
}

function addGrantScope(): void {
  const defaultScope: PrivilegeScopeKind = props.engine === "mysql" ? "global" : "database";
  const grant: PrivilegeGrantEntry = {
    id: createSchemaDraftId("grt"),
    scope: defaultScope,
    database: props.target.database ?? (props.engine === "postgres" ? "postgres" : ""),
    schema: props.engine === "postgres" ? (props.target.schema ?? "public") : null,
    objectName: "*",
    privileges: ["SELECT"],
    withGrantOption: false,
  };
  draft.value.grants.push(grant);
}

function togglePrivilege(grantIdx: number, priv: string): void {
  const entry = draft.value.grants[grantIdx];
  if (!entry) return;
  if (entry.privileges.includes(priv)) {
    entry.privileges = entry.privileges.filter((p) => p !== priv);
  } else {
    entry.privileges.push(priv);
  }
}

function selectAllPrivileges(grantIdx: number): void {
  const entry = draft.value.grants[grantIdx];
  if (!entry) return;
  entry.privileges = [...getPrivilegeCatalog(props.engine, entry.scope)];
}

function clearAllPrivileges(grantIdx: number): void {
  const entry = draft.value.grants[grantIdx];
  if (!entry) return;
  entry.privileges = [];
}

async function refreshSqlPreview(): Promise<boolean> {
  if (!draft.value.username.trim()) {
    emit("notify", st("用户名不能为空"), "warning");
    return false;
  }
  try {
    const res = await props.schemaApi.saveDatabaseUser({
      ...props.target,
      isNewUser: isNewMode.value,
      original: isNewMode.value ? null : originalAst.value,
      draft: draft.value,
      previewOnly: true,
    });
    previewStatements.value = res.sqlStatements;
    return true;
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("保存用户与权限失败")), "error");
    return false;
  }
}

async function switchTab(tab: UserSubTab): Promise<void> {
  activeSubTab.value = tab;
  if (tab === "sqlPreview") {
    await refreshSqlPreview();
  }
}

async function handleSave(): Promise<void> {
  if (saving.value || props.readOnly) return;
  const ok = await refreshSqlPreview();
  if (!ok) return;

  saving.value = true;
  try {
    const label =
      props.engine === "mysql"
        ? `${draft.value.username}@${draft.value.host || "%"}`
        : draft.value.username;
    const outcome = await runConfirmed({
      title: st("确认保存用户与权限"),
      targetLabel: `${props.targetLabel} · ${label}`,
      engineLabel: ENGINE_META[props.engine].label,
      operationKindLabel: isNewMode.value ? "CREATE USER / GRANT" : "ALTER USER / GRANT",
      previewText: previewSqlText.value,
      attempt: (confirmWrite) =>
        props.schemaApi.saveDatabaseUser({
          ...props.target,
          isNewUser: isNewMode.value,
          original: isNewMode.value ? null : originalAst.value,
          draft: draft.value,
          previewOnly: false,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;

    isNewMode.value = false;
    draft.value.originalUsername = draft.value.username;
    draft.value.originalHost = draft.value.host || null;
    draft.value.password = "";
    originalAst.value = cloneUserAst(draft.value);
    emit("notify", st("用户与权限已保存"), "success");
    emit("saved", draft.value.username);
    await loadUsersList();
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("保存用户与权限失败")), "error");
  } finally {
    saving.value = false;
  }
}

async function handleDropUser(): Promise<void> {
  if (isNewMode.value || saving.value || props.readOnly) return;
  saving.value = true;
  try {
    const previewRes = await props.schemaApi.dropDatabaseUser({
      ...props.target,
      username: draft.value.originalUsername || draft.value.username,
      host: draft.value.originalHost ?? (props.engine === "mysql" ? draft.value.host : null),
      previewOnly: true,
    });
    const sqlText = previewRes.sqlStatements.join(";\n");
    const outcome = await runConfirmed({
      title: st("确认删除数据库用户"),
      targetLabel: `${props.targetLabel} · ${draft.value.username}`,
      engineLabel: ENGINE_META[props.engine].label,
      operationKindLabel: "DROP USER / ROLE",
      previewText: sqlText || `DROP USER ${draft.value.username}`,
      attempt: (confirmWrite) =>
        props.schemaApi.dropDatabaseUser({
          ...props.target,
          username: draft.value.originalUsername || draft.value.username,
          host: draft.value.originalHost ?? (props.engine === "mysql" ? draft.value.host : null),
          previewOnly: false,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    emit("notify", st("已删除数据库用户"), "success");
    await loadUsersList();
    startNewUser();
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("删除数据库用户失败")), "error");
  } finally {
    saving.value = false;
  }
}

async function copySql(): Promise<void> {
  try {
    await props.schemaApi.copyText(previewSqlText.value);
    emit("notify", st("已复制SQL语句"), "success");
  } catch {
    emit("notify", st("复制SQL失败"), "error");
  }
}

function handleKeydown(ev: KeyboardEvent): void {
  if ((ev.ctrlKey || ev.metaKey) && ev.key.toLowerCase() === "s") {
    ev.preventDefault();
    void handleSave();
  }
}

onMounted(async () => {
  window.addEventListener("keydown", handleKeydown);
  await loadUsersList();
  if (!isNewMode.value && props.initialUsername) {
    await selectExistingUser(props.initialUsername, props.initialHost);
  }
});

onBeforeUnmount(() => {
  window.removeEventListener("keydown", handleKeydown);
  emit("loading-change", false);
});
</script>

<template>
  <section class="ns-designer-pane" data-testid="user-privilege-designer-pane">
    <div class="db-pane-actionbar">
      <div class="db-actionbar-left">
        <button
          type="button"
          class="button primary db-toolbar-btn"
          :disabled="saving || detailLoading || readOnly"
          @click="handleSave"
        >
          <Save :size="14" />
          <span>{{ st("保存 (Ctrl+S)") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="readOnly"
          @click="startNewUser"
        >
          <Plus :size="14" />
          <span>{{ props.engine === "postgres" ? st("新建用户 / 角色") : st("新建用户") }}</span>
        </button>

        <button
          v-if="!isNewMode"
          type="button"
          class="button db-danger-btn db-toolbar-btn"
          :disabled="saving || readOnly"
          @click="handleDropUser"
        >
          <Trash2 :size="14" />
          <span>{{ st("删除用户") }}</span>
        </button>
      </div>

      <div class="db-actionbar-right">
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="listLoading"
          @click="loadUsersList"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': listLoading }" />
          <span>{{ t("刷新") }}</span>
        </button>
      </div>
    </div>

    <div class="ns-split-horizontal ns-relative-stage">
      <div
        v-if="listLoading || detailLoading"
        class="ns-loading-overlay"
        role="status"
        aria-busy="true"
        aria-live="polite"
      >
        <Loader2 :size="16" class="db-spin" />
        <span>{{ st("正在加载用户与权限…") }}</span>
      </div>

      <div v-else-if="loadError" class="ns-error-overlay" role="alert">
        <div class="ns-error-card">
          <AlertTriangle :size="16" class="ns-error-icon" />
          <strong>{{ st("加载用户列表失败") }}</strong>
          <p>{{ loadError }}</p>
          <button type="button" class="button primary" @click="retryLoadUserPane">
            <RefreshCw :size="14" />
            <span>{{ t("重试") }}</span>
          </button>
        </div>
      </div>

      <!-- 左侧账号目录列表 -->
      <div class="ns-left-rail">
        <div class="db-sidebar-search-wrap">
          <form role="search" class="db-composite-search" @submit.prevent>
            <Search :size="14" class="db-search-icon" />
            <input
              v-model="filterKeyword"
              type="search"
              class="db-composite-input"
              :placeholder="st('搜索用户或角色')"
              :aria-label="st('搜索用户或角色')"
            />
          </form>
        </div>

        <div class="db-tree-scroll">
          <div
            v-for="u in filteredUsers"
            :key="u.displayKey"
            class="ns-tree-row ns-indent-1"
            :class="{
              'is-selected':
                !isNewMode &&
                draft.originalUsername === u.username &&
                (draft.originalHost ?? '') === (u.host ?? ''),
            }"
            @click="selectExistingUser(u.username, u.host)"
          >
            <Users :size="14" class="db-node-icon" />
            <span class="ns-tree-label db-mono">{{ u.displayKey }}</span>
            <span v-if="u.isSuperuser" class="db-tag" data-tone="warning">SUPER</span>
          </div>
        </div>
      </div>

      <!-- 右侧属性、成员与多级权限矩阵 -->
      <div class="ns-right-detail">
        <div class="ns-subtab-bar" role="tablist" :aria-label="st('用户与权限管理')">
          <button
            type="button"
            role="tab"
            class="ns-subtab-btn"
            :class="{ 'is-active': activeSubTab === 'general' }"
            :aria-selected="activeSubTab === 'general'"
            @click="switchTab('general')"
          >
            {{ st("常规与限制") }}
          </button>
          <button
            type="button"
            role="tab"
            class="ns-subtab-btn"
            :class="{ 'is-active': activeSubTab === 'roles' }"
            :aria-selected="activeSubTab === 'roles'"
            @click="switchTab('roles')"
          >
            {{ st("角色成员关系") }} ({{ draft.memberOfRoles.length }})
          </button>
          <button
            type="button"
            role="tab"
            class="ns-subtab-btn"
            :class="{ 'is-active': activeSubTab === 'privileges' }"
            :aria-selected="activeSubTab === 'privileges'"
            @click="switchTab('privileges')"
          >
            {{ st("权限勾选矩阵") }} ({{ draft.grants.length }})
          </button>
          <button
            type="button"
            role="tab"
            class="ns-subtab-btn"
            :class="{ 'is-active': activeSubTab === 'sqlPreview' }"
            :aria-selected="activeSubTab === 'sqlPreview'"
            @click="switchTab('sqlPreview')"
          >
            {{ st("SQL 预览") }}
          </button>
        </div>

        <!-- 1. 常规属性与资源限制 -->
        <div v-if="activeSubTab === 'general'" class="ns-form-pad">
          <div class="ns-section-card">
            <div class="ns-form-grid">
              <label class="db-field">
                <span>{{ st("用户名或角色名") }}</span>
                <input v-model="draft.username" type="text" class="db-mono" :readonly="readOnly" />
              </label>

              <label v-if="props.engine === 'mysql'" class="db-field">
                <span>{{ st("主机限制 (Host)") }}</span>
                <input
                  v-model="draft.host"
                  type="text"
                  class="db-mono"
                  :readonly="readOnly"
                  placeholder="%"
                />
              </label>

              <label class="db-field">
                <span>{{ st("登录密码") }}</span>
                <input
                  v-model="draft.password"
                  type="password"
                  autocomplete="new-password"
                  :readonly="readOnly"
                  :placeholder="isNewMode ? st('输入新密码') : st('留空保持原密码不变')"
                />
              </label>

              <!-- PostgreSQL Role 属性开关 -->
              <template v-if="props.engine === 'postgres'">
                <label class="db-field">
                  <span>{{ st("并发连接数上限") }}</span>
                  <input
                    v-model.number="draft.connectionLimit"
                    type="number"
                    min="-1"
                    class="db-mono db-tabular"
                  />
                </label>

                <label class="db-field">
                  <span>{{ st("密码过期时间") }}</span>
                  <input
                    v-model="draft.validUntil"
                    type="text"
                    class="db-mono"
                    placeholder="2028-12-31 23:59:59"
                  />
                </label>

                <div class="db-field">
                  <span>{{ st("允许登录 (LOGIN)") }}</span>
                  <label class="square-switch-row">
                    <input v-model="draft.canLogin" type="checkbox" class="square-switch-input" />
                    <strong>{{ draft.canLogin ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div class="db-field">
                  <span>{{ st("超级用户 (SUPERUSER)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="draft.isSuperuser"
                      type="checkbox"
                      class="square-switch-input"
                    />
                    <strong>{{ draft.isSuperuser ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div class="db-field">
                  <span>{{ st("允许创建数据库 (CREATEDB)") }}</span>
                  <label class="square-switch-row">
                    <input v-model="draft.createDb" type="checkbox" class="square-switch-input" />
                    <strong>{{ draft.createDb ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div class="db-field">
                  <span>{{ st("允许创建角色 (CREATEROLE)") }}</span>
                  <label class="square-switch-row">
                    <input v-model="draft.createRole" type="checkbox" class="square-switch-input" />
                    <strong>{{ draft.createRole ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div class="db-field">
                  <span>{{ st("继承父角色权限 (INHERIT)") }}</span>
                  <label class="square-switch-row">
                    <input v-model="draft.inherit" type="checkbox" class="square-switch-input" />
                    <strong>{{ draft.inherit ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div class="db-field">
                  <span>{{ st("流复制权限 (REPLICATION)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="draft.replication"
                      type="checkbox"
                      class="square-switch-input"
                    />
                    <strong>{{ draft.replication ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div class="db-field">
                  <span>{{ st("绕过行级安全策略 (BYPASSRLS)") }}</span>
                  <label class="square-switch-row">
                    <input v-model="draft.bypassRls" type="checkbox" class="square-switch-input" />
                    <strong>{{ draft.bypassRls ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>
              </template>

              <!-- MySQL 资源与 SSL 限制 -->
              <template v-else>
                <label class="db-field">
                  <span>{{ st("SSL / TLS 强制策略") }}</span>
                  <select v-model="draft.sslType">
                    <option value="NONE">NONE</option>
                    <option value="ANY">REQUIRE SSL (ANY)</option>
                    <option value="X509">REQUIRE X509</option>
                    <option value="SPECIFIED">SPECIFIED</option>
                  </select>
                </label>

                <div class="db-field">
                  <span>{{ st("锁定账号禁止登录") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="draft.accountLocked"
                      type="checkbox"
                      class="square-switch-input"
                    />
                    <strong>{{ draft.accountLocked ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <label class="db-field">
                  <span>{{ st("每小时最大查询数") }}</span>
                  <input
                    v-model.number="draft.maxQueriesPerHour"
                    type="number"
                    min="0"
                    class="db-mono db-tabular"
                  />
                </label>

                <label class="db-field">
                  <span>{{ st("每小时最大更新数") }}</span>
                  <input
                    v-model.number="draft.maxUpdatesPerHour"
                    type="number"
                    min="0"
                    class="db-mono db-tabular"
                  />
                </label>

                <label class="db-field">
                  <span>{{ st("每小时最大连接数") }}</span>
                  <input
                    v-model.number="draft.maxConnectionsPerHour"
                    type="number"
                    min="0"
                    class="db-mono db-tabular"
                  />
                </label>

                <label class="db-field">
                  <span>{{ st("最大并发用户连接") }}</span>
                  <input
                    v-model.number="draft.maxUserConnections"
                    type="number"
                    min="0"
                    class="db-mono db-tabular"
                  />
                </label>
              </template>
            </div>
          </div>
        </div>

        <!-- 2. 角色组成员关系 -->
        <div v-else-if="activeSubTab === 'roles'" class="ns-form-pad">
          <div class="ns-section-card">
            <h3 class="ns-section-heading">{{ st("所属角色组") }}</h3>
            <div class="db-file-tools">
              <input
                v-model="roleInput"
                type="text"
                class="ns-cell-control is-mono"
                :placeholder="st('输入角色名添加成员关系')"
                @keydown.enter.prevent="addRoleMembership"
              />
              <button type="button" class="button db-toolbar-btn" @click="addRoleMembership">
                <Plus :size="14" />
                <span>{{ st("添加角色") }}</span>
              </button>
            </div>

            <div class="db-actionbar-left">
              <span
                v-for="(roleName, rIdx) in draft.memberOfRoles"
                :key="roleName"
                class="db-pill"
                data-tone="info"
              >
                <span class="db-mono">{{ roleName }}</span>
                <button
                  type="button"
                  class="table-row-action"
                  data-danger="true"
                  @click="draft.memberOfRoles.splice(rIdx, 1)"
                >
                  ×
                </button>
              </span>
            </div>
          </div>
        </div>

        <!-- 3. 多级权限勾选矩阵 -->
        <div v-else-if="activeSubTab === 'privileges'" class="ns-form-pad">
          <div class="db-compact-modal-stack">
            <div>
              <button
                type="button"
                class="button db-toolbar-btn"
                :disabled="readOnly"
                @click="addGrantScope"
              >
                <Plus :size="14" />
                <span>{{ st("新增权限作用域") }}</span>
              </button>
            </div>

            <div v-for="(grant, gIdx) in draft.grants" :key="grant.id" class="ns-section-card">
              <div class="db-redis-keys-controls">
                <div class="db-actionbar-left">
                  <button type="button" class="table-row-action" @click="selectAllPrivileges(gIdx)">
                    {{ st("全选权限") }}
                  </button>
                  <button type="button" class="table-row-action" @click="clearAllPrivileges(gIdx)">
                    {{ st("清空权限") }}
                  </button>
                </div>
                <button
                  type="button"
                  class="table-row-action"
                  data-danger="true"
                  @click="draft.grants.splice(gIdx, 1)"
                >
                  {{ st("移除") }}
                </button>
              </div>

              <div class="ns-form-grid">
                <label class="db-field">
                  <span>{{ st("作用域级别") }}</span>
                  <select v-model="grant.scope" @change="grant.privileges = []">
                    <option v-for="sc in availableScopes" :key="sc.value" :value="sc.value">
                      {{ sc.label }}
                    </option>
                  </select>
                </label>

                <label v-if="grant.scope !== 'global'" class="db-field">
                  <span>{{ st("数据库名称") }}</span>
                  <input
                    :value="grant.database ?? ''"
                    type="text"
                    class="db-mono"
                    @input="
                      grant.database = ($event.target as HTMLInputElement).value.trim() || null
                    "
                  />
                </label>

                <label
                  v-if="
                    props.engine === 'postgres' &&
                    (grant.scope === 'schema' ||
                      grant.scope === 'table' ||
                      grant.scope === 'routine')
                  "
                  class="db-field"
                >
                  <span>{{ st("模式名称") }}</span>
                  <input
                    :value="grant.schema ?? ''"
                    type="text"
                    class="db-mono"
                    @input="grant.schema = ($event.target as HTMLInputElement).value.trim() || null"
                  />
                </label>

                <label v-if="grant.scope === 'table' || grant.scope === 'routine'" class="db-field">
                  <span>{{ st("对象名") }}</span>
                  <input
                    :value="grant.objectName ?? ''"
                    type="text"
                    class="db-mono"
                    placeholder="*"
                    @input="
                      grant.objectName = ($event.target as HTMLInputElement).value.trim() || null
                    "
                  />
                </label>

                <div class="db-field">
                  <span>{{ st("允许转授权限 (WITH GRANT OPTION)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="grant.withGrantOption"
                      type="checkbox"
                      class="square-switch-input"
                    />
                    <strong>{{ grant.withGrantOption ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>
              </div>

              <div class="ns-priv-matrix">
                <label
                  v-for="priv in getPrivilegeCatalog(props.engine, grant.scope)"
                  :key="priv"
                  class="ns-priv-check"
                >
                  <input
                    type="checkbox"
                    :checked="grant.privileges.includes(priv)"
                    @change="togglePrivilege(gIdx, priv)"
                  />
                  <span>{{ priv }}</span>
                </label>
              </div>
            </div>
          </div>
        </div>

        <!-- 4. SQL 预览 -->
        <div v-else class="ns-split-vertical">
          <div class="db-ddl-toolbar">
            <button type="button" class="button db-toolbar-btn" @click="refreshSqlPreview">
              <RefreshCw :size="14" />
              <span>{{ st("生成SQL预览") }}</span>
            </button>
            <div class="db-export-group">
              <button type="button" class="button db-toolbar-btn" @click="copySql">
                <Copy :size="14" />
                <span>{{ st("复制SQL") }}</span>
              </button>
              <button
                type="button"
                class="button db-toolbar-btn"
                @click="emit('open-sql', previewSqlText)"
              >
                <FileCode2 :size="14" />
                <span>{{ t("在 SQL 标签打开") }}</span>
              </button>
            </div>
          </div>
          <div style="flex: 1; min-height: 0">
            <SqlMonacoEditor
              :model-value="previewSqlText"
              :language="monacoLang"
              :read-only="true"
            />
          </div>
        </div>
      </div>
    </div>

    <SchemaLocalConfirmModal
      :state="promptState"
      :busy="saving"
      @approve="approvePrompt"
      @cancel="cancelPrompt"
    />
  </section>
</template>
