<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import {
  AlertTriangle,
  ArrowDown,
  ArrowUp,
  Copy,
  FileCode2,
  Loader2,
  Play,
  Plus,
  RefreshCw,
  Save,
  Trash2,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import SqlMonacoEditor from "../../components/SqlMonacoEditor.vue";
import { ENGINE_META } from "../../definitions/constants";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { t } from "../../locale";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import type { SchemaApi } from "./schemaApi";
import {
  createEmptyRoutineDesignDraft,
  createSchemaDraftId,
  moveDraftItem,
  toRelationalEngine,
} from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  RelationalDbEngine,
  RoutineDesignAst,
  RoutineExecuteParamValue,
  RoutineExecuteResult,
  RoutineKind,
  RoutineParamMode,
  RunConfirmedWriteFn,
  SchemaTargetRef,
} from "./schemaTypes";
import { useSchemaWriteConfirm } from "./useSchemaWriteConfirm";

const props = withDefaults(
  defineProps<{
    engine: RelationalDbEngine;
    target: SchemaTargetRef;
    targetLabel: string;
    schemaApi: SchemaApi;
    routineName?: string | null;
    routineKind?: RoutineKind;
    isNew?: boolean;
    readOnly?: boolean;
    runConfirmedWrite?: RunConfirmedWriteFn;
  }>(),
  {
    routineName: null,
    routineKind: "function",
    isNew: false,
    readOnly: false,
    runConfirmedWrite: undefined,
  },
);

const emit = defineEmits<{
  saved: [name: string];
  "open-sql": [sql: string];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const { promptState, approvePrompt, cancelPrompt, runConfirmed } = useSchemaWriteConfirm(
  () => props.runConfirmedWrite,
);

type RoutineSubTab = "signature" | "body" | "comment" | "sqlPreview";

const relEngine = computed(() => toRelationalEngine(props.engine));
const monacoLang = computed(() => ENGINE_META[relEngine.value].monacoLanguage);

const isNewMode = ref(Boolean(props.isNew || !props.routineName));
const activeSubTab = ref<RoutineSubTab>(props.routineKind === "event" ? "signature" : "body");
const loading = ref(false);
const loadError = ref<string | null>(null);
const saving = ref(false);

watch(
  () => loading.value || saving.value,
  (busy) => emit("loading-change", busy),
  { immediate: true },
);

const originalAst = ref<RoutineDesignAst | null>(null);
const draft = ref<RoutineDesignAst>(
  createEmptyRoutineDesignDraft(
    relEngine.value,
    props.routineKind,
    props.target.schema,
    props.target.database,
  ),
);

const previewStatements = ref<string[]>([]);
const previewSqlText = computed(() =>
  previewStatements.value.length > 0
    ? previewStatements.value
        .map((s) => (s.trim().endsWith(";") ? s.trim() : `${s.trim()};`))
        .join("\n\n")
    : draft.value.ddl || "",
);

async function loadRoutineAst(): Promise<void> {
  loadError.value = null;
  if (isNewMode.value || !props.routineName) {
    originalAst.value = null;
    draft.value = createEmptyRoutineDesignDraft(
      relEngine.value,
      props.routineKind,
      props.target.schema,
      props.target.database,
    );
    return;
  }
  loading.value = true;
  try {
    const ast = await props.schemaApi.inspectRoutineDesign(
      {
        ...props.target,
        name: props.routineName,
        kind: props.routineKind,
      },
      relEngine.value,
    );
    originalAst.value = { ...ast, parameters: ast.parameters.map((p) => ({ ...p })) };
    draft.value = { ...ast, parameters: ast.parameters.map((p) => ({ ...p })) };
  } catch (error) {
    const msg = extractErrorMessage(error, st("加载程序定义失败"));
    loadError.value = msg;
    emit("notify", msg, "error");
  } finally {
    loading.value = false;
  }
}

function addParameter(): void {
  draft.value.parameters.push({
    id: createSchemaDraftId("prm"),
    mode: "IN",
    name: `p_${draft.value.parameters.length + 1}`,
    dataType: relEngine.value === "postgres" ? "varchar" : "VARCHAR(255)",
    defaultValue: "",
  });
}

function moveParam(idx: number, dir: -1 | 1): void {
  draft.value.parameters = moveDraftItem(draft.value.parameters, idx, dir);
}

async function refreshSqlPreview(): Promise<boolean> {
  if (!draft.value.name.trim()) {
    emit("notify", st("名称不能为空"), "warning");
    return false;
  }
  try {
    const res = await props.schemaApi.saveRoutineDesign({
      ...props.target,
      isNewRoutine: isNewMode.value,
      original: isNewMode.value ? null : originalAst.value,
      draft: draft.value,
      previewOnly: true,
    });
    previewStatements.value = res.sqlStatements;
    return true;
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("保存程序定义失败")), "error");
    return false;
  }
}

async function switchTab(tab: RoutineSubTab): Promise<void> {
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
    const outcome = await runConfirmed({
      title: st("确认保存程序定义"),
      targetLabel: `${props.targetLabel} · ${draft.value.name}`,
      engineLabel: ENGINE_META[relEngine.value].label,
      operationKindLabel: draft.value.kind.toUpperCase(),
      previewText: previewSqlText.value,
      attempt: (confirmWrite) =>
        props.schemaApi.saveRoutineDesign({
          ...props.target,
          isNewRoutine: isNewMode.value,
          original: isNewMode.value ? null : originalAst.value,
          draft: draft.value,
          previewOnly: false,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    isNewMode.value = false;
    draft.value.originalName = draft.value.name;
    originalAst.value = {
      ...draft.value,
      parameters: draft.value.parameters.map((p) => ({ ...p })),
    };
    emit("notify", st("程序定义已保存"), "success");
    emit("saved", draft.value.name);
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("保存程序定义失败")), "error");
  } finally {
    saving.value = false;
  }
}

/* ---------------- 一键参数化运行弹窗与结果展示 ---------------- */
const runModal = reactive<{
  open: boolean;
  busy: boolean;
  args: RoutineExecuteParamValue[];
  result: RoutineExecuteResult | null;
}>({
  open: false,
  busy: false,
  args: [],
  result: null,
});

function openRunModal(): void {
  runModal.args = draft.value.parameters
    .filter((p) => p.mode !== "OUT")
    .map((p) => ({
      name: p.name,
      mode: p.mode,
      dataType: p.dataType,
      value: p.defaultValue ?? "",
      isNull: false,
    }));
  runModal.result = null;
  runModal.open = true;
}

async function executeRoutineNow(): Promise<void> {
  if (runModal.busy) return;
  runModal.busy = true;
  try {
    const outcome = await runConfirmed({
      title: st("确认运行数据库程序"),
      targetLabel: `${props.targetLabel} · ${draft.value.name}`,
      engineLabel: ENGINE_META[relEngine.value].label,
      operationKindLabel: `EXECUTE ${draft.value.kind.toUpperCase()}`,
      previewText: `${draft.value.kind === "procedure" ? "CALL" : "SELECT"} ${draft.value.name}(${runModal.args.map((a) => (a.isNull ? "NULL" : a.value)).join(", ")})`,
      attempt: (confirmWrite) =>
        props.schemaApi.executeRoutine({
          ...props.target,
          name: draft.value.name,
          kind: draft.value.kind,
          parameters: runModal.args,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    runModal.result = outcome.value;
    emit("notify", st("程序执行完成"), "success");
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("程序执行失败")), "error");
  } finally {
    runModal.busy = false;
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

onMounted(() => {
  window.addEventListener("keydown", handleKeydown);
  void loadRoutineAst();
});

onBeforeUnmount(() => {
  window.removeEventListener("keydown", handleKeydown);
  emit("loading-change", false);
});
</script>

<template>
  <section class="ns-designer-pane" data-testid="routine-designer-pane">
    <div class="db-pane-actionbar">
      <div class="db-actionbar-left">
        <button
          type="button"
          class="button primary db-toolbar-btn"
          :disabled="saving || loading || readOnly"
          @click="handleSave"
        >
          <Save :size="14" />
          <span>{{ st("保存 (Ctrl+S)") }}</span>
        </button>

        <label class="db-inline-control">
          <span>{{ st("对象类别") }}</span>
          <select v-model="draft.kind" class="db-compact-select" :disabled="!isNewMode || readOnly">
            <option value="function">{{ st("函数") }}</option>
            <option value="procedure">{{ st("存储过程") }}</option>
            <option v-if="relEngine === 'mysql'" value="event">{{ st("事件") }}</option>
          </select>
        </label>

        <label class="db-inline-control">
          <span>{{ st("对象名称") }}</span>
          <input
            v-model="draft.name"
            type="text"
            class="db-compact-input db-mono"
            :readonly="readOnly"
          />
        </label>

        <button
          v-if="draft.kind !== 'event'"
          type="button"
          class="button db-toolbar-btn"
          :disabled="isNewMode"
          @click="openRunModal"
        >
          <Play :size="14" />
          <span>{{ st("运行") }}</span>
        </button>
      </div>

      <div class="db-actionbar-right">
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="loading"
          @click="loadRoutineAst"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loading }" />
          <span>{{ st("重新加载") }}</span>
        </button>
      </div>
    </div>

    <div class="ns-subtab-bar" role="tablist" :aria-label="st('程序与事件设计器')">
      <button
        type="button"
        role="tab"
        class="ns-subtab-btn"
        :class="{ 'is-active': activeSubTab === 'signature' }"
        :aria-selected="activeSubTab === 'signature'"
        @click="switchTab('signature')"
      >
        {{ draft.kind === "event" ? st("调度计划") : st("参数与签名") }}
      </button>
      <button
        type="button"
        role="tab"
        class="ns-subtab-btn"
        :class="{ 'is-active': activeSubTab === 'body' }"
        :aria-selected="activeSubTab === 'body'"
        @click="switchTab('body')"
      >
        {{ st("函数体与定义") }}
      </button>
      <button
        type="button"
        role="tab"
        class="ns-subtab-btn"
        :class="{ 'is-active': activeSubTab === 'comment' }"
        :aria-selected="activeSubTab === 'comment'"
        @click="switchTab('comment')"
      >
        {{ st("注释") }}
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

    <div class="ns-designer-body">
      <div
        v-if="loading"
        class="ns-loading-overlay"
        role="status"
        aria-busy="true"
        aria-live="polite"
      >
        <Loader2 :size="16" class="db-spin" />
        <span>{{ st("正在加载程序定义…") }}</span>
      </div>

      <div v-else-if="loadError" class="ns-error-overlay" role="alert">
        <div class="ns-error-card">
          <AlertTriangle :size="16" class="ns-error-icon" />
          <strong>{{ st("加载程序定义失败") }}</strong>
          <p>{{ loadError }}</p>
          <button type="button" class="button primary" @click="loadRoutineAst">
            <RefreshCw :size="14" />
            <span>{{ t("重试") }}</span>
          </button>
        </div>
      </div>

      <!-- 参数签名 或 MySQL 定时事件调度配置 -->
      <template v-if="!loadError">
        <div v-if="activeSubTab === 'signature'" class="ns-form-pad">
          <div v-if="draft.kind === 'event'" class="ns-section-card">
            <div class="ns-form-grid">
              <label class="db-field">
                <span>{{ st("调度方式") }}</span>
                <select v-model="draft.scheduleKind" :disabled="readOnly">
                  <option value="EVERY">{{ st("周期循环 (EVERY)") }}</option>
                  <option value="AT">{{ st("单次定时 (AT)") }}</option>
                </select>
              </label>

              <template v-if="draft.scheduleKind === 'EVERY'">
                <label class="db-field">
                  <span>{{ st("间隔数值") }}</span>
                  <input v-model="draft.intervalValue" type="text" class="db-mono db-tabular" />
                </label>

                <label class="db-field">
                  <span>{{ st("间隔单位") }}</span>
                  <select v-model="draft.intervalUnit" class="db-mono">
                    <option value="SECOND">SECOND</option>
                    <option value="MINUTE">MINUTE</option>
                    <option value="HOUR">HOUR</option>
                    <option value="DAY">DAY</option>
                    <option value="WEEK">WEEK</option>
                    <option value="MONTH">MONTH</option>
                  </select>
                </label>

                <label class="db-field">
                  <span>{{ st("开始时间") }}</span>
                  <input
                    v-model="draft.startsAt"
                    type="text"
                    class="db-mono"
                    placeholder="2026-01-01 00:00:00"
                  />
                </label>

                <label class="db-field">
                  <span>{{ st("结束时间") }}</span>
                  <input
                    v-model="draft.endsAt"
                    type="text"
                    class="db-mono"
                    placeholder="2027-01-01 00:00:00"
                  />
                </label>
              </template>

              <label v-else class="db-field">
                <span>{{ st("执行时间点") }}</span>
                <input
                  v-model="draft.executeAt"
                  type="text"
                  class="db-mono"
                  placeholder="2026-12-31 23:59:00"
                />
              </label>

              <div class="db-field">
                <span>{{ st("执行完保留事件 (ON COMPLETION PRESERVE)") }}</span>
                <label class="square-switch-row">
                  <input
                    v-model="draft.onCompletionPreserve"
                    type="checkbox"
                    class="square-switch-input"
                  />
                  <strong>{{ draft.onCompletionPreserve ? t("已开启") : t("已关闭") }}</strong>
                </label>
              </div>

              <div class="db-field">
                <span>{{ st("启用该定时事件") }}</span>
                <label class="square-switch-row">
                  <input v-model="draft.eventEnabled" type="checkbox" class="square-switch-input" />
                  <strong>{{ draft.eventEnabled ? t("已开启") : t("已关闭") }}</strong>
                </label>
              </div>
            </div>
          </div>

          <div v-else class="db-compact-modal-stack">
            <div class="ns-section-card">
              <div class="db-redis-keys-controls">
                <h3 class="ns-section-heading">{{ st("参数与签名") }}</h3>
                <button
                  type="button"
                  class="button db-toolbar-btn"
                  :disabled="readOnly"
                  @click="addParameter"
                >
                  <Plus :size="14" />
                  <span>{{ st("添加参数") }}</span>
                </button>
              </div>

              <table class="ns-data-table">
                <thead>
                  <tr>
                    <th style="width: 112px">{{ st("模式方向") }}</th>
                    <th>{{ st("参数名") }}</th>
                    <th>{{ st("参数类型") }}</th>
                    <th>{{ st("默认值") }}</th>
                    <th style="width: 120px">{{ t("操作") }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(prm, idx) in draft.parameters" :key="prm.id">
                    <td>
                      <select v-model="prm.mode" class="ns-cell-control is-mono">
                        <option
                          v-for="md in (relEngine === 'postgres'
                            ? ['IN', 'OUT', 'INOUT', 'VARIADIC']
                            : ['IN', 'OUT', 'INOUT']) as RoutineParamMode[]"
                          :key="md"
                          :value="md"
                        >
                          {{ md }}
                        </option>
                      </select>
                    </td>
                    <td>
                      <input v-model="prm.name" type="text" class="ns-cell-control is-mono" />
                    </td>
                    <td>
                      <input v-model="prm.dataType" type="text" class="ns-cell-control is-mono" />
                    </td>
                    <td>
                      <input
                        v-model="prm.defaultValue"
                        type="text"
                        class="ns-cell-control is-mono"
                      />
                    </td>
                    <td>
                      <div class="db-actionbar-left">
                        <button
                          type="button"
                          class="db-mini-icon-btn"
                          :aria-label="t('上移')"
                          :disabled="idx === 0"
                          @click="moveParam(idx, -1)"
                        >
                          <ArrowUp :size="14" />
                        </button>
                        <button
                          type="button"
                          class="db-mini-icon-btn"
                          :aria-label="t('下移')"
                          :disabled="idx === draft.parameters.length - 1"
                          @click="moveParam(idx, 1)"
                        >
                          <ArrowDown :size="14" />
                        </button>
                        <button
                          type="button"
                          class="db-mini-icon-btn is-danger"
                          :aria-label="st('删除参数')"
                          @click="draft.parameters.splice(idx, 1)"
                        >
                          <Trash2 :size="14" />
                        </button>
                      </div>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>

            <div class="ns-section-card">
              <div class="ns-form-grid">
                <label v-if="draft.kind === 'function'" class="db-field">
                  <span>{{ st("返回类型") }}</span>
                  <input v-model="draft.returnType" type="text" class="db-mono" />
                </label>

                <div v-if="draft.kind === 'function' && relEngine === 'postgres'" class="db-field">
                  <span>{{ st("返回集合 (SETOF)") }}</span>
                  <label class="square-switch-row">
                    <input v-model="draft.returnsSet" type="checkbox" class="square-switch-input" />
                    <strong>{{ draft.returnsSet ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <label class="db-field">
                  <span>{{ st("语言") }}</span>
                  <select v-model="draft.language" class="db-mono">
                    <template v-if="relEngine === 'postgres'">
                      <option value="plpgsql">plpgsql</option>
                      <option value="sql">sql</option>
                    </template>
                    <option v-else value="SQL">SQL</option>
                  </select>
                </label>

                <label v-if="relEngine === 'postgres'" class="db-field">
                  <span>{{ st("波动性级别") }}</span>
                  <select v-model="draft.volatility" class="db-mono">
                    <option value="VOLATILE">VOLATILE</option>
                    <option value="STABLE">STABLE</option>
                    <option value="IMMUTABLE">IMMUTABLE</option>
                  </select>
                </label>

                <div class="db-field">
                  <span>{{ st("定义者权限执行 (SECURITY DEFINER)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="draft.securityDefiner"
                      type="checkbox"
                      class="square-switch-input"
                    />
                    <strong>{{ draft.securityDefiner ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div v-if="relEngine === 'postgres'" class="db-field">
                  <span>{{ st("空参短路返回 NULL (STRICT)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="draft.strictNulls"
                      type="checkbox"
                      class="square-switch-input"
                    />
                    <strong>{{ draft.strictNulls ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <template v-if="relEngine === 'mysql'">
                  <div class="db-field">
                    <span>{{ st("确定性函数 (DETERMINISTIC)") }}</span>
                    <label class="square-switch-row">
                      <input
                        v-model="draft.deterministic"
                        type="checkbox"
                        class="square-switch-input"
                      />
                      <strong>{{ draft.deterministic ? t("已开启") : t("已关闭") }}</strong>
                    </label>
                  </div>

                  <label class="db-field">
                    <span>{{ st("SQL 数据访问特征") }}</span>
                    <select v-model="draft.sqlDataAccess" class="db-mono">
                      <option value="CONTAINS SQL">CONTAINS SQL</option>
                      <option value="NO SQL">NO SQL</option>
                      <option value="READS SQL DATA">READS SQL DATA</option>
                      <option value="MODIFIES SQL DATA">MODIFIES SQL DATA</option>
                    </select>
                  </label>
                </template>
              </div>
            </div>
          </div>
        </div>

        <!-- 函数体 Monaco 编辑器 -->
        <div v-else-if="activeSubTab === 'body'" class="ns-split-vertical">
          <div style="flex: 1; min-height: 0">
            <SqlMonacoEditor v-model="draft.bodySql" :language="monacoLang" :read-only="readOnly" />
          </div>
        </div>

        <!-- 注释 -->
        <div v-else-if="activeSubTab === 'comment'" class="ns-form-pad">
          <div class="ns-section-card">
            <label class="db-field">
              <span>{{ st("注释") }}</span>
              <textarea v-model="draft.comment" rows="5" :readonly="readOnly" />
            </label>
          </div>
        </div>

        <!-- SQL 预览 -->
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
      </template>
    </div>

    <!-- 参数化运行弹窗 -->
    <FormModal
      :open="runModal.open"
      :busy="runModal.busy"
      :show-reset="false"
      :title="`${st('输入参数并运行')} · ${draft.name}`"
      :confirm-text="st('立即执行')"
      @cancel="runModal.open = false"
      @confirm="executeRoutineNow"
    >
      <div class="db-compact-modal-stack">
        <div v-if="runModal.args.length === 0" class="db-muted-text">
          {{ st("该程序没有输入参数") }}
        </div>

        <table v-else class="ns-data-table">
          <thead>
            <tr>
              <th>{{ st("参数名") }}</th>
              <th>{{ st("参数类型") }}</th>
              <th>{{ st("参数值") }}</th>
              <th style="width: 72px">{{ st("设为NULL") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="arg in runModal.args" :key="arg.name">
              <td class="db-mono">{{ arg.name }}</td>
              <td class="db-mono db-muted-text">{{ arg.dataType }}</td>
              <td>
                <input
                  v-model="arg.value"
                  type="text"
                  class="ns-cell-control is-mono"
                  :disabled="arg.isNull"
                />
              </td>
              <td>
                <input v-model="arg.isNull" type="checkbox" class="square-switch-input" />
              </td>
            </tr>
          </tbody>
        </table>

        <template v-if="runModal.result">
          <div class="db-field">
            <span>{{ st("执行SQL") }} ({{ runModal.result.durationMs }} ms)</span>
            <pre class="db-confirm-preview db-mono">{{ runModal.result.executedSql }}</pre>
          </div>

          <div v-if="Object.keys(runModal.result.outParameters).length > 0" class="db-field">
            <span>{{ st("输出参数") }}</span>
            <pre class="db-confirm-preview db-mono">{{
              JSON.stringify(runModal.result.outParameters, null, 2)
            }}</pre>
          </div>

          <div v-if="runModal.result.messages.length > 0" class="db-field">
            <span>{{ st("通知与消息") }}</span>
            <pre class="db-confirm-preview db-mono">{{ runModal.result.messages.join("\n") }}</pre>
          </div>

          <div v-for="(rs, rsIdx) in runModal.result.resultSets" :key="rsIdx" class="db-field">
            <span>{{ st("结果集") }} #{{ rsIdx + 1 }} ({{ rs.rows.length }})</span>
            <div class="ns-grid-scroll" style="max-height: 200px">
              <table class="ns-data-table">
                <thead>
                  <tr>
                    <th v-for="col in rs.columns" :key="col.name" class="db-mono">
                      {{ col.name }}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(row, rIdx) in rs.rows" :key="rIdx">
                    <td v-for="(cell, cIdx) in row" :key="cIdx" class="db-mono">
                      <span v-if="cell === null" class="db-null-badge">NULL</span>
                      <span v-else>{{ cell }}</span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </template>
      </div>
    </FormModal>

    <SchemaLocalConfirmModal
      :state="promptState"
      :busy="saving"
      @approve="approvePrompt"
      @cancel="cancelPrompt"
    />
  </section>
</template>
