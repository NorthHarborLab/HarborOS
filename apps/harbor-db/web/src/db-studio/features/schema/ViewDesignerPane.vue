<script setup lang="ts">
import type { DesktopDbResultSet } from "@mistyberry/desktop-sdk";
import { AlertTriangle, Copy, FileCode2, Loader2, Play, RefreshCw, Save } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import SqlMonacoEditor from "../../components/SqlMonacoEditor.vue";
import { ENGINE_META } from "../../definitions/constants";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { t } from "../../locale";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import type { SchemaApi } from "./schemaApi";
import { createEmptyViewDesignDraft, toRelationalEngine } from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  RelationalDbEngine,
  RunConfirmedWriteFn,
  SchemaTargetRef,
  ViewDesignAst,
} from "./schemaTypes";
import { useSchemaWriteConfirm } from "./useSchemaWriteConfirm";

const props = withDefaults(
  defineProps<{
    engine: RelationalDbEngine;
    target: SchemaTargetRef;
    targetLabel: string;
    schemaApi: SchemaApi;
    viewName?: string | null;
    isMaterialized?: boolean;
    isNew?: boolean;
    readOnly?: boolean;
    runConfirmedWrite?: RunConfirmedWriteFn;
  }>(),
  {
    viewName: null,
    isMaterialized: false,
    isNew: false,
    readOnly: false,
    runConfirmedWrite: undefined,
  },
);

const emit = defineEmits<{
  saved: [viewName: string];
  "open-sql": [sql: string];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const { promptState, approvePrompt, cancelPrompt, runConfirmed } = useSchemaWriteConfirm(
  () => props.runConfirmedWrite,
);

type ViewSubTab = "definition" | "options" | "comment" | "sqlPreview";

const relEngine = computed(() => toRelationalEngine(props.engine));
const monacoLang = computed(() => ENGINE_META[relEngine.value].monacoLanguage);

const isNewMode = ref(Boolean(props.isNew || !props.viewName));
const activeSubTab = ref<ViewSubTab>("definition");
const loading = ref(false);
const loadError = ref<string | null>(null);
const saving = ref(false);
const previewRunning = ref(false);

watch(
  () => loading.value || saving.value || previewRunning.value,
  (busy) => emit("loading-change", busy),
  { immediate: true },
);

const originalAst = ref<ViewDesignAst | null>(null);
const draft = ref<ViewDesignAst>(
  createEmptyViewDesignDraft(
    relEngine.value,
    props.isMaterialized,
    props.target.schema,
    props.target.database,
  ),
);

const previewStatements = ref<string[]>([]);
const trialResultSet = ref<DesktopDbResultSet | null>(null);

const previewSqlText = computed(() =>
  previewStatements.value.length > 0
    ? previewStatements.value
        .map((s) => (s.trim().endsWith(";") ? s.trim() : `${s.trim()};`))
        .join("\n\n")
    : draft.value.ddl || "",
);

async function loadViewAst(): Promise<void> {
  loadError.value = null;
  if (isNewMode.value || !props.viewName) {
    originalAst.value = null;
    draft.value = createEmptyViewDesignDraft(
      relEngine.value,
      props.isMaterialized,
      props.target.schema,
      props.target.database,
    );
    return;
  }
  loading.value = true;
  try {
    const ast = await props.schemaApi.inspectViewDesign(
      {
        ...props.target,
        viewName: props.viewName,
        isMaterialized: props.isMaterialized,
      },
      relEngine.value,
    );
    originalAst.value = { ...ast };
    draft.value = { ...ast };
  } catch (error) {
    const msg = extractErrorMessage(error, st("加载视图定义失败"));
    loadError.value = msg;
    emit("notify", msg, "error");
  } finally {
    loading.value = false;
  }
}

async function runTrialPreview(): Promise<void> {
  const sql = draft.value.selectSql.trim();
  if (!sql) {
    emit("notify", st("视图SELECT定义不能为空"), "warning");
    return;
  }
  previewRunning.value = true;
  try {
    const res = await props.schemaApi.previewSelectSql({
      ...props.target,
      sql,
      maxRows: 50,
    });
    trialResultSet.value = res.resultSets[0] ?? null;
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("试运行视图查询失败")), "error");
  } finally {
    previewRunning.value = false;
  }
}

async function refreshSqlPreview(): Promise<boolean> {
  if (!draft.value.viewName.trim()) {
    emit("notify", st("视图名称不能为空"), "warning");
    return false;
  }
  if (!draft.value.selectSql.trim()) {
    emit("notify", st("视图SELECT定义不能为空"), "warning");
    return false;
  }
  try {
    const res = await props.schemaApi.saveViewDesign({
      ...props.target,
      isNewView: isNewMode.value,
      original: isNewMode.value ? null : originalAst.value,
      draft: draft.value,
      previewOnly: true,
    });
    previewStatements.value = res.sqlStatements;
    return true;
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("保存视图失败")), "error");
    return false;
  }
}

async function switchTab(next: ViewSubTab): Promise<void> {
  activeSubTab.value = next;
  if (next === "sqlPreview") {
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
      title: st("确认保存视图定义"),
      targetLabel: `${props.targetLabel} · ${draft.value.viewName}`,
      engineLabel: ENGINE_META[relEngine.value].label,
      operationKindLabel: draft.value.isMaterialized ? "MATERIALIZED VIEW" : "VIEW",
      previewText: previewSqlText.value,
      attempt: (confirmWrite) =>
        props.schemaApi.saveViewDesign({
          ...props.target,
          isNewView: isNewMode.value,
          original: isNewMode.value ? null : originalAst.value,
          draft: draft.value,
          previewOnly: false,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    isNewMode.value = false;
    draft.value.originalViewName = draft.value.viewName;
    originalAst.value = { ...draft.value };
    emit("notify", st("视图已保存"), "success");
    emit("saved", draft.value.viewName);
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("保存视图失败")), "error");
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

onMounted(() => {
  window.addEventListener("keydown", handleKeydown);
  void loadViewAst();
});

onBeforeUnmount(() => {
  window.removeEventListener("keydown", handleKeydown);
  emit("loading-change", false);
});
</script>

<template>
  <section class="ns-designer-pane" data-testid="view-designer-pane">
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
          <span>{{ st("视图名称") }}</span>
          <input
            v-model="draft.viewName"
            type="text"
            class="db-compact-input db-mono"
            :readonly="readOnly"
            :placeholder="st('输入视图名称')"
          />
        </label>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="previewRunning"
          @click="runTrialPreview"
        >
          <Play :size="14" />
          <span>{{ st("试运行数据预览") }}</span>
        </button>
      </div>

      <div class="db-actionbar-right">
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="loading"
          @click="loadViewAst"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loading }" />
          <span>{{ st("重新加载") }}</span>
        </button>
      </div>
    </div>

    <div class="ns-subtab-bar" role="tablist" :aria-label="st('视图设计器')">
      <button
        type="button"
        role="tab"
        class="ns-subtab-btn"
        :class="{ 'is-active': activeSubTab === 'definition' }"
        :aria-selected="activeSubTab === 'definition'"
        @click="switchTab('definition')"
      >
        {{ st("定义") }}
      </button>
      <button
        type="button"
        role="tab"
        class="ns-subtab-btn"
        :class="{ 'is-active': activeSubTab === 'options' }"
        :aria-selected="activeSubTab === 'options'"
        @click="switchTab('options')"
      >
        {{ st("高级选项") }}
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
        <span>{{ st("正在加载视图结构…") }}</span>
      </div>

      <div v-else-if="loadError" class="ns-error-overlay" role="alert">
        <div class="ns-error-card">
          <AlertTriangle :size="16" class="ns-error-icon" />
          <strong>{{ st("加载视图定义失败") }}</strong>
          <p>{{ loadError }}</p>
          <button type="button" class="button primary" @click="loadViewAst">
            <RefreshCw :size="14" />
            <span>{{ t("重试") }}</span>
          </button>
        </div>
      </div>

      <template v-if="!loadError">
        <div v-if="activeSubTab === 'definition'" class="ns-split-vertical">
          <div style="padding: 6px 12px; border-bottom: 1px solid var(--border)">
            <span class="db-muted-text">
              {{ st("在此编写视图的 SELECT 查询定义（不含 CREATE VIEW 头部）") }}
            </span>
          </div>

          <div :style="{ flex: trialResultSet ? '1 1 55%' : '1 1 auto', minHeight: '180px' }">
            <SqlMonacoEditor
              v-model="draft.selectSql"
              :language="monacoLang"
              :read-only="readOnly"
              @execute-shortcut="runTrialPreview"
            />
          </div>

          <div
            v-if="trialResultSet"
            style="flex: 1 1 45%; min-height: 150px; border-top: 1px solid var(--border)"
            class="ns-split-vertical"
          >
            <div class="db-resultset-bar">
              <strong class="db-tabular">
                {{ st("试运行结果预览") }} ({{ trialResultSet.rows.length }})
              </strong>
              <button type="button" class="table-row-action" @click="trialResultSet = null">
                {{ st("关闭") }}
              </button>
            </div>
            <div class="ns-grid-scroll">
              <table class="ns-data-table">
                <thead>
                  <tr>
                    <th v-for="col in trialResultSet.columns" :key="col.name" class="db-mono">
                      {{ col.name }}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(row, rIdx) in trialResultSet.rows" :key="rIdx">
                    <td v-for="(cell, cIdx) in row" :key="cIdx" class="db-mono">
                      <span v-if="cell === null" class="db-null-badge">NULL</span>
                      <span v-else>{{ cell }}</span>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <div v-else-if="activeSubTab === 'options'" class="ns-form-pad">
          <div class="ns-section-card">
            <div class="ns-form-grid">
              <label v-if="relEngine === 'postgres'" class="db-field">
                <span>{{ st("视图类型") }}</span>
                <select v-model="draft.isMaterialized" :disabled="readOnly || !isNewMode">
                  <option :value="false">{{ st("普通视图") }}</option>
                  <option :value="true">{{ st("PostgreSQL 物化视图") }}</option>
                </select>
              </label>

              <label v-if="!draft.isMaterialized && relEngine !== 'sqlite'" class="db-field">
                <span>{{ st("检查选项 (WITH CHECK OPTION)") }}</span>
                <select v-model="draft.checkOption" :disabled="readOnly">
                  <option value="NONE">NONE</option>
                  <option value="LOCAL">LOCAL</option>
                  <option value="CASCADED">CASCADED</option>
                </select>
              </label>

              <template v-if="relEngine === 'postgres' && draft.isMaterialized">
                <label class="db-field">
                  <span>{{ st("表空间") }}</span>
                  <input v-model="draft.tablespace" type="text" class="db-mono" />
                </label>

                <div class="db-field">
                  <span>{{ st("创建时填充数据 (WITH DATA)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="draft.withData"
                      type="checkbox"
                      class="square-switch-input"
                      :disabled="readOnly"
                    />
                    <strong>{{ draft.withData ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>
              </template>

              <template v-if="relEngine === 'mysql'">
                <label class="db-field">
                  <span>{{ st("MySQL 视图算法") }}</span>
                  <select v-model="draft.algorithm" :disabled="readOnly">
                    <option value="UNDEFINED">UNDEFINED</option>
                    <option value="MERGE">MERGE</option>
                    <option value="TEMPTABLE">TEMPTABLE</option>
                  </select>
                </label>

                <label class="db-field">
                  <span>{{ st("SQL 安全上下文") }}</span>
                  <select v-model="draft.sqlSecurity" :disabled="readOnly">
                    <option value="DEFINER">DEFINER</option>
                    <option value="INVOKER">INVOKER</option>
                  </select>
                </label>

                <label class="db-field">
                  <span>{{ st("定义者") }}</span>
                  <input
                    v-model="draft.definer"
                    type="text"
                    class="db-mono"
                    placeholder="CURRENT_USER"
                  />
                </label>
              </template>
            </div>
          </div>
        </div>

        <div v-else-if="activeSubTab === 'comment'" class="ns-form-pad">
          <div class="ns-section-card">
            <label class="db-field">
              <span>{{ st("视图注释") }}</span>
              <textarea v-model="draft.comment" rows="5" :readonly="readOnly" />
            </label>
          </div>
        </div>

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

    <SchemaLocalConfirmModal
      :state="promptState"
      :busy="saving"
      @approve="approvePrompt"
      @cancel="cancelPrompt"
    />
  </section>
</template>
