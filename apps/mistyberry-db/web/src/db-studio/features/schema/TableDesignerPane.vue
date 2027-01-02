<script setup lang="ts">
import {
  AlertTriangle,
  ArrowDown,
  ArrowUp,
  Copy,
  FileCode2,
  FileSpreadsheet,
  KeyRound,
  Loader2,
  Plus,
  RefreshCw,
  Save,
  Trash2,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import SqlMonacoEditor from "../../components/SqlMonacoEditor.vue";
import { ENGINE_META } from "../../definitions/constants";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { t } from "../../locale";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import type { SchemaApi } from "./schemaApi";
import {
  cloneTableDesignAst,
  createEmptyColumnDraft,
  createEmptyTableDesignDraft,
  createSchemaDraftId,
  detectClientSqliteRebuildNeeded,
  FK_ACTION_RULES,
  getEngineDataTypeCatalog,
  getIndexMethodsForEngine,
  getTableDesignerTabs,
  moveDraftItem,
  MYSQL_CHARSETS,
  MYSQL_COLLATIONS_BY_CHARSET,
  MYSQL_STORAGE_ENGINES,
  toggleColumnPrimaryKey,
  toRelationalEngine,
  validateTableDesignDraft,
} from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  RelationalDbEngine,
  RunConfirmedWriteFn,
  SchemaTargetRef,
  TableColumnAst,
  TableDesignAst,
  TableDesignerSubTab,
  TriggerEventKind,
} from "./schemaTypes";
import { useSchemaWriteConfirm } from "./useSchemaWriteConfirm";

const props = withDefaults(
  defineProps<{
    engine: RelationalDbEngine;
    target: SchemaTargetRef;
    targetLabel: string;
    schemaApi: SchemaApi;
    tableName?: string | null;
    isNew?: boolean;
    initialSubTab?: TableDesignerSubTab;
    readOnly?: boolean;
    runConfirmedWrite?: RunConfirmedWriteFn;
  }>(),
  {
    tableName: null,
    isNew: false,
    initialSubTab: "columns",
    readOnly: false,
    runConfirmedWrite: undefined,
  },
);

const emit = defineEmits<{
  saved: [tableName: string];
  "browse-table": [tableName: string];
  "open-sql": [sql: string];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const { promptState, approvePrompt, cancelPrompt, runConfirmed } = useSchemaWriteConfirm(
  () => props.runConfirmedWrite,
);

const relEngine = computed(() => toRelationalEngine(props.engine));
const monacoLang = computed(() => ENGINE_META[relEngine.value].monacoLanguage);
const visibleTabs = computed(() => getTableDesignerTabs(relEngine.value));
const typeGroups = computed(() => getEngineDataTypeCatalog(relEngine.value));
const allKnownTypes = computed(() => new Set(typeGroups.value.flatMap((g) => g.types)));
const indexMethods = computed(() => getIndexMethodsForEngine(relEngine.value));

const isNewMode = ref(Boolean(props.isNew || !props.tableName));
const activeSubTab = ref<TableDesignerSubTab>(props.initialSubTab ?? "columns");
const loading = ref(false);
const loadError = ref<string | null>(null);
const saving = ref(false);
const previewBusy = ref(false);

watch(
  () => loading.value || saving.value,
  (busy) => emit("loading-change", busy),
  { immediate: true },
);

const originalAst = ref<TableDesignAst | null>(null);
const draft = ref<TableDesignAst>(
  createEmptyTableDesignDraft(relEngine.value, props.target.schema, props.target.database),
);
const selectedColumnId = ref<string | null>(draft.value.columns[0]?.id ?? null);

const previewStatements = ref<string[]>([]);
const previewWarnings = ref<string[]>([]);
const serverSqliteRebuild = ref(false);

const requiresSqliteRebuild = computed(
  () =>
    relEngine.value === "sqlite" &&
    !isNewMode.value &&
    (serverSqliteRebuild.value || detectClientSqliteRebuildNeeded(originalAst.value, draft.value)),
);

const previewSqlText = computed(() =>
  previewStatements.value.length > 0
    ? previewStatements.value
        .map((s) => (s.trim().endsWith(";") ? s.trim() : `${s.trim()};`))
        .join("\n\n")
    : `-- ${st("无结构差异需要提交")}`,
);

const selectedColumnIndex = computed(() =>
  draft.value.columns.findIndex((c) => c.id === selectedColumnId.value),
);

const selectedColumn = computed<TableColumnAst | null>(() => {
  const idx = selectedColumnIndex.value;
  return idx >= 0 ? (draft.value.columns[idx] ?? null) : (draft.value.columns[0] ?? null);
});

const columnNames = computed(() => draft.value.columns.map((c) => c.name).filter(Boolean));

watch(
  () => props.initialSubTab,
  (nextTab) => {
    if (nextTab && visibleTabs.value.includes(nextTab)) {
      activeSubTab.value = nextTab;
      if (nextTab === "sqlPreview") {
        void loadSqlPreview();
      }
    }
  },
);

function subTabLabel(tab: TableDesignerSubTab): string {
  switch (tab) {
    case "columns":
      return `${st("字段")} (${draft.value.columns.length})`;
    case "indexes":
      return `${st("索引")} (${draft.value.indexes.length})`;
    case "foreignKeys":
      return `${st("外键")} (${draft.value.foreignKeys.length})`;
    case "uniqueKeys":
      return `${st("唯一键")} (${draft.value.uniqueKeys.length})`;
    case "checks":
      return `${st("检查")} (${draft.value.checks.length})`;
    case "excludes":
      return `${st("排除")} (${draft.value.excludes.length})`;
    case "rules":
      return `${st("规则")} (${draft.value.rules.length})`;
    case "triggers":
      return `${st("触发器")} (${draft.value.triggers.length})`;
    case "partitions":
      return `${st("分区")} (${draft.value.partitions.items.length})`;
    case "options":
      return st("选项");
    case "comment":
      return st("注释");
    case "sqlPreview":
      return st("SQL 预览");
  }
}

async function loadTableAst(): Promise<void> {
  loadError.value = null;
  if (isNewMode.value || !props.tableName) {
    const fresh = createEmptyTableDesignDraft(
      relEngine.value,
      props.target.schema,
      props.target.database,
    );
    originalAst.value = null;
    draft.value = fresh;
    selectedColumnId.value = fresh.columns[0]?.id ?? null;
    return;
  }

  loading.value = true;
  try {
    const ast = await props.schemaApi.inspectTableSubfeatures(
      {
        ...props.target,
        table: props.tableName,
      },
      relEngine.value,
    );
    originalAst.value = cloneTableDesignAst(ast);
    draft.value = cloneTableDesignAst(ast);
    selectedColumnId.value = draft.value.columns[0]?.id ?? null;
    if (activeSubTab.value === "sqlPreview") {
      await loadSqlPreview();
    }
  } catch (error) {
    const msg = extractErrorMessage(error, st("加载表设计器失败"));
    loadError.value = msg;
    emit("notify", msg, "error");
  } finally {
    loading.value = false;
  }
}

async function switchSubTab(tab: TableDesignerSubTab): Promise<void> {
  activeSubTab.value = tab;
  if (tab === "sqlPreview") {
    await loadSqlPreview();
  }
}

/* ---------------- 字段工具栏动作 ---------------- */
function addColumn(): void {
  const col = createEmptyColumnDraft(relEngine.value, draft.value.columns.length + 1, false);
  draft.value.columns.push(col);
  selectedColumnId.value = col.id;
}

function insertColumnAtSelection(): void {
  const col = createEmptyColumnDraft(relEngine.value, draft.value.columns.length + 1, false);
  const idx = selectedColumnIndex.value;
  if (idx >= 0) {
    draft.value.columns.splice(idx, 0, col);
  } else {
    draft.value.columns.push(col);
  }
  selectedColumnId.value = col.id;
}

function removeSelectedColumn(): void {
  const idx = selectedColumnIndex.value;
  if (idx < 0) return;
  draft.value.columns.splice(idx, 1);
  const next = draft.value.columns[idx] ?? draft.value.columns[idx - 1] ?? null;
  selectedColumnId.value = next?.id ?? null;
}

function moveSelectedColumn(dir: -1 | 1): void {
  const idx = selectedColumnIndex.value;
  if (idx < 0) return;
  draft.value.columns = moveDraftItem(draft.value.columns, idx, dir);
}

function togglePkForColumn(colId?: string | null): void {
  const targetId = colId ?? selectedColumn.value?.id;
  if (!targetId) return;
  draft.value.columns = toggleColumnPrimaryKey(draft.value.columns, targetId);
}

/* ---------------- 索引 / 外键 / 唯一键 / 检查 / 排除 / 规则 / 触发器 / 分区 增删辅助 ---------------- */
function addIndex(): void {
  const firstCol = columnNames.value[0] ?? "id";
  draft.value.indexes.push({
    id: createSchemaDraftId("idx"),
    originalName: null,
    name: `idx_${draft.value.tableName}_${draft.value.indexes.length + 1}`,
    unique: false,
    method: indexMethods.value[0] ?? "BTREE",
    columns: [{ columnName: firstCol, sortOrder: "ASC", length: null }],
    whereClause: "",
    comment: "",
  });
}

function formatIndexColumns(idxIndex: number): string {
  const item = draft.value.indexes[idxIndex];
  if (!item) return "";
  return item.columns
    .map((c) => (c.sortOrder === "DESC" ? `${c.columnName} DESC` : c.columnName))
    .join(", ");
}

function updateIndexColumns(idxIndex: number, raw: string): void {
  const item = draft.value.indexes[idxIndex];
  if (!item) return;
  item.columns = raw
    .split(",")
    .map((part) => part.trim())
    .filter(Boolean)
    .map((part) => {
      const tokens = part.split(/\s+/);
      const colName = tokens[0] ?? "";
      const dir = tokens[1]?.toUpperCase() === "DESC" ? ("DESC" as const) : ("ASC" as const);
      return { columnName: colName, sortOrder: dir, length: null };
    });
}

function appendColumnToIndex(idxIndex: number, colName: string): void {
  if (!colName) return;
  const item = draft.value.indexes[idxIndex];
  if (!item) return;
  if (!item.columns.some((c) => c.columnName === colName)) {
    item.columns.push({ columnName: colName, sortOrder: "ASC", length: null });
  }
}

function addForeignKey(): void {
  const firstCol = columnNames.value[0] ?? "id";
  draft.value.foreignKeys.push({
    id: createSchemaDraftId("fk"),
    originalName: null,
    name: `fk_${draft.value.tableName}_${draft.value.foreignKeys.length + 1}`,
    columns: [firstCol],
    referencedSchema: draft.value.schema ?? null,
    referencedTable: "",
    referencedColumns: ["id"],
    onDelete: "NO ACTION",
    onUpdate: "NO ACTION",
    deferrable: false,
  });
}

function addUniqueKey(): void {
  const firstCol = columnNames.value[0] ?? "id";
  draft.value.uniqueKeys.push({
    id: createSchemaDraftId("uk"),
    originalName: null,
    name: `uk_${draft.value.tableName}_${draft.value.uniqueKeys.length + 1}`,
    columns: [firstCol],
    comment: "",
  });
}

function addCheckConstraint(): void {
  draft.value.checks.push({
    id: createSchemaDraftId("chk"),
    originalName: null,
    name: `chk_${draft.value.tableName}_${draft.value.checks.length + 1}`,
    expression: "",
    noInherit: false,
    notValid: false,
    enforced: true,
  });
}

function addExcludeConstraint(): void {
  const firstCol = columnNames.value[0] ?? "id";
  draft.value.excludes.push({
    id: createSchemaDraftId("excl"),
    originalName: null,
    name: `excl_${draft.value.tableName}_${draft.value.excludes.length + 1}`,
    indexMethod: "GIST",
    elements: [{ expression: firstCol, operator: "=" }],
    whereClause: "",
  });
}

function formatExcludeElements(idx: number): string {
  const item = draft.value.excludes[idx];
  if (!item) return "";
  return item.elements.map((e) => `${e.expression} WITH ${e.operator}`).join(", ");
}

function updateExcludeElements(idx: number, raw: string): void {
  const item = draft.value.excludes[idx];
  if (!item) return;
  item.elements = raw
    .split(",")
    .map((s) => s.trim())
    .filter(Boolean)
    .map((segment) => {
      const match = /^(.+?)\s+WITH\s+(.+)$/i.exec(segment);
      if (match?.[1] && match[2]) {
        return { expression: match[1].trim(), operator: match[2].trim() };
      }
      return { expression: segment, operator: "=" };
    });
}

function addRule(): void {
  draft.value.rules.push({
    id: createSchemaDraftId("rule"),
    originalName: null,
    name: `rule_${draft.value.tableName}_${draft.value.rules.length + 1}`,
    event: "INSERT",
    doInstead: true,
    whereClause: "",
    commandsSql: "NOTHING",
  });
}

function addTrigger(): void {
  draft.value.triggers.push({
    id: createSchemaDraftId("trg"),
    originalName: null,
    name: `trg_${draft.value.tableName}_${draft.value.triggers.length + 1}`,
    timing: "BEFORE",
    events: ["INSERT"],
    level: "ROW",
    whenCondition: "",
    bodySql:
      relEngine.value === "postgres"
        ? "EXECUTE FUNCTION fn_audit();"
        : "BEGIN\n  -- trigger statements\nEND",
    enabled: true,
  });
}

function toggleTriggerEvent(trgIdx: number, evt: TriggerEventKind): void {
  const trg = draft.value.triggers[trgIdx];
  if (!trg) return;
  if (trg.events.includes(evt)) {
    if (trg.events.length > 1) {
      trg.events = trg.events.filter((e) => e !== evt);
    }
  } else {
    trg.events.push(evt);
  }
}

function addPartitionItem(): void {
  if (!draft.value.partitions.strategy) {
    draft.value.partitions.strategy = "RANGE";
  }
  draft.value.partitions.items.push({
    id: createSchemaDraftId("part"),
    name: `${draft.value.tableName}_p${draft.value.partitions.items.length + 1}`,
    boundExpression:
      relEngine.value === "postgres"
        ? "FOR VALUES FROM ('2026-01-01') TO ('2027-01-01')"
        : "VALUES LESS THAN (2027)",
    tablespace: "",
  });
}

/* ---------------- SQL 预览与保存提交 ---------------- */
async function loadSqlPreview(): Promise<boolean> {
  const check = validateTableDesignDraft(draft.value);
  if (!check.ok) {
    emit("notify", check.error, "warning");
    return false;
  }
  previewBusy.value = true;
  try {
    const res = await props.schemaApi.saveTableDesign(
      {
        ...props.target,
        isNewTable: isNewMode.value,
        original: isNewMode.value ? null : originalAst.value,
        draft: draft.value,
        previewOnly: true,
      },
      relEngine.value,
    );
    previewStatements.value = res.sqlStatements;
    previewWarnings.value = res.warnings;
    serverSqliteRebuild.value = res.requiresSqliteRebuild;
    return true;
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("生成表变更预览失败")), "error");
    return false;
  } finally {
    previewBusy.value = false;
  }
}

async function handleSave(): Promise<void> {
  if (saving.value || props.readOnly) return;
  const check = validateTableDesignDraft(draft.value);
  if (!check.ok) {
    emit("notify", check.error, "warning");
    return;
  }

  saving.value = true;
  try {
    const ok = await loadSqlPreview();
    if (!ok) return;
    if (previewStatements.value.length === 0) {
      emit("notify", st("无结构差异需要提交"), "info");
      return;
    }

    const preview = previewSqlText.value;
    const outcome = await runConfirmed({
      title: st("确认保存表结构设计"),
      targetLabel: `${props.targetLabel} · ${draft.value.tableName}`,
      engineLabel: ENGINE_META[relEngine.value].label,
      operationKindLabel: isNewMode.value ? "CREATE TABLE" : "ALTER TABLE",
      previewText: preview,
      attempt: (confirmWrite) =>
        props.schemaApi.saveTableDesign(
          {
            ...props.target,
            isNewTable: isNewMode.value,
            original: isNewMode.value ? null : originalAst.value,
            draft: draft.value,
            previewOnly: false,
            confirmWrite,
          },
          relEngine.value,
        ),
    });

    if (!outcome.confirmed) return;

    isNewMode.value = false;
    if (outcome.value.table) {
      originalAst.value = cloneTableDesignAst(outcome.value.table);
      draft.value = cloneTableDesignAst(outcome.value.table);
    } else {
      draft.value.originalTableName = draft.value.tableName;
      draft.value.columns.forEach((c) => {
        c.originalName = c.name;
      });
      originalAst.value = cloneTableDesignAst(draft.value);
    }
    emit("notify", st("表结构已保存"), "success");
    emit("saved", draft.value.tableName);
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("保存表结构失败")), "error");
  } finally {
    saving.value = false;
  }
}

async function copySqlPreview(): Promise<void> {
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
  void loadTableAst();
});

onBeforeUnmount(() => {
  window.removeEventListener("keydown", handleKeydown);
  emit("loading-change", false);
});
</script>

<template>
  <section class="ns-designer-pane" data-testid="table-designer-pane">
    <!-- 顶部紧凑工具栏 -->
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
          <span>{{ st("表名") }}</span>
          <input
            v-model="draft.tableName"
            type="text"
            class="db-compact-input db-mono"
            :readonly="readOnly"
            :placeholder="st('输入表名')"
          />
        </label>

        <template v-if="activeSubTab === 'columns'">
          <span class="db-toolbar-divider" />
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="readOnly"
            @click="addColumn"
          >
            <Plus :size="14" />
            <span>{{ st("添加字段") }}</span>
          </button>
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="readOnly"
            @click="insertColumnAtSelection"
          >
            <Plus :size="14" />
            <span>{{ st("插入字段") }}</span>
          </button>
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="readOnly || !selectedColumn"
            @click="removeSelectedColumn"
          >
            <Trash2 :size="14" />
            <span>{{ st("删除字段") }}</span>
          </button>
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="readOnly || selectedColumnIndex <= 0"
            @click="moveSelectedColumn(-1)"
          >
            <ArrowUp :size="14" />
            <span>{{ t("上移") }}</span>
          </button>
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="
              readOnly || selectedColumnIndex < 0 || selectedColumnIndex >= draft.columns.length - 1
            "
            @click="moveSelectedColumn(1)"
          >
            <ArrowDown :size="14" />
            <span>{{ t("下移") }}</span>
          </button>
          <button
            type="button"
            class="button db-toolbar-btn"
            :disabled="readOnly || !selectedColumn"
            @click="togglePkForColumn(selectedColumn?.id)"
          >
            <KeyRound :size="14" />
            <span>{{ st("主键") }}</span>
          </button>
        </template>
      </div>

      <div class="db-actionbar-right">
        <button
          v-if="!isNewMode"
          type="button"
          class="button db-toolbar-btn"
          @click="emit('browse-table', draft.originalTableName || draft.tableName)"
        >
          <FileSpreadsheet :size="14" />
          <span>{{ st("浏览数据") }}</span>
        </button>
        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="loading"
          @click="loadTableAst"
        >
          <RefreshCw :size="14" :class="{ 'db-spin': loading }" />
          <span>{{ st("重新加载") }}</span>
        </button>
      </div>
    </div>

    <!-- 按数据库引擎自适应的子标签栏 -->
    <div class="ns-subtab-bar" role="tablist" :aria-label="st('表设计器')">
      <button
        v-for="tab in visibleTabs"
        :key="tab"
        type="button"
        role="tab"
        class="ns-subtab-btn db-tabular"
        :class="{ 'is-active': activeSubTab === tab }"
        :aria-selected="activeSubTab === tab"
        @click="switchSubTab(tab)"
      >
        <span>{{ subTabLabel(tab) }}</span>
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
        <span>{{ st("正在加载表结构…") }}</span>
      </div>

      <div v-else-if="loadError" class="ns-error-overlay" role="alert">
        <div class="ns-error-card">
          <AlertTriangle :size="16" class="ns-error-icon" />
          <strong>{{ st("加载表设计器失败") }}</strong>
          <p>{{ loadError }}</p>
          <button type="button" class="button primary" @click="loadTableAst">
            <RefreshCw :size="14" />
            <span>{{ t("重试") }}</span>
          </button>
        </div>
      </div>

      <!-- 1. 字段主编辑网格 + 底部选中字段高级属性区 -->
      <template v-if="!loadError">
        <div v-if="activeSubTab === 'columns'" class="ns-split-vertical">
          <div class="ns-grid-scroll">
            <table class="ns-data-table">
              <thead>
                <tr>
                  <th style="width: 42px">#</th>
                  <th style="min-width: 150px">{{ st("字段名") }}</th>
                  <th style="min-width: 156px">{{ st("类型") }}</th>
                  <th style="width: 92px">{{ st("长度") }}</th>
                  <th style="width: 82px">{{ st("小数点") }}</th>
                  <th style="width: 78px">{{ st("不是null") }}</th>
                  <th style="width: 74px">{{ st("虚拟") }}</th>
                  <th style="width: 76px">{{ st("键") }}</th>
                  <th style="min-width: 180px">{{ st("字段注释") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr
                  v-for="(col, idx) in draft.columns"
                  :key="col.id"
                  :class="{ 'is-selected': selectedColumn?.id === col.id }"
                  @click="selectedColumnId = col.id"
                >
                  <td class="db-tabular db-muted-text">{{ idx + 1 }}</td>
                  <td>
                    <input
                      v-model="col.name"
                      type="text"
                      class="ns-cell-control is-mono"
                      :readonly="readOnly"
                      :aria-label="st('字段名')"
                    />
                  </td>
                  <td>
                    <select
                      v-model="col.dataType"
                      class="ns-cell-control is-mono"
                      :disabled="readOnly"
                      :aria-label="st('类型')"
                    >
                      <option
                        v-if="col.dataType && !allKnownTypes.has(col.dataType)"
                        :value="col.dataType"
                      >
                        {{ col.dataType }}
                      </option>
                      <optgroup
                        v-for="grp in typeGroups"
                        :key="grp.groupLabel"
                        :label="st(grp.groupLabel)"
                      >
                        <option v-for="tp in grp.types" :key="tp" :value="tp">
                          {{ tp }}
                        </option>
                      </optgroup>
                    </select>
                  </td>
                  <td>
                    <input
                      v-model="col.length"
                      type="text"
                      class="ns-cell-control is-mono db-tabular"
                      :readonly="readOnly"
                      :aria-label="st('长度')"
                    />
                  </td>
                  <td>
                    <input
                      :value="col.scale ?? ''"
                      type="number"
                      min="0"
                      max="38"
                      class="ns-cell-control is-mono db-tabular"
                      :readonly="readOnly"
                      :aria-label="st('小数点')"
                      @input="
                        col.scale =
                          ($event.target as HTMLInputElement).value === ''
                            ? null
                            : Number(($event.target as HTMLInputElement).value)
                      "
                    />
                  </td>
                  <td>
                    <input
                      v-model="col.notNull"
                      type="checkbox"
                      class="square-switch-input"
                      :disabled="readOnly || col.primaryKeyOrder !== null"
                      :aria-label="st('不是null')"
                    />
                  </td>
                  <td>
                    <span v-if="col.generatedKind" class="db-tag" data-tone="info">
                      {{ col.generatedKind }}
                    </span>
                    <span v-else class="db-muted-text">—</span>
                  </td>
                  <td>
                    <button
                      type="button"
                      class="ns-pk-chip"
                      :class="{ 'is-empty': col.primaryKeyOrder === null }"
                      :disabled="readOnly"
                      :aria-label="st('切换主键')"
                      @click.stop="togglePkForColumn(col.id)"
                    >
                      <KeyRound :size="14" />
                      <span v-if="col.primaryKeyOrder !== null">{{ col.primaryKeyOrder }}</span>
                    </button>
                  </td>
                  <td>
                    <input
                      v-model="col.comment"
                      type="text"
                      class="ns-cell-control"
                      :readonly="readOnly"
                      :aria-label="st('字段注释')"
                    />
                  </td>
                </tr>
              </tbody>
            </table>
          </div>

          <!-- 底部选中字段高级属性区 -->
          <div class="ns-props-dock">
            <div class="ns-props-title">
              <span>
                {{ st("选中字段高级属性") }}
                <code v-if="selectedColumn" class="db-mono">· {{ selectedColumn.name }}</code>
              </span>
            </div>

            <div v-if="!selectedColumn" class="db-muted-text">
              {{ st("请先在上方表格选择一列以配置高级属性") }}
            </div>

            <div v-else class="ns-form-grid">
              <label class="db-field">
                <span>{{ st("默认值表达式") }}</span>
                <input
                  v-model="selectedColumn.defaultValue"
                  type="text"
                  class="db-mono"
                  :readonly="readOnly"
                  :placeholder="st(`例如：0、''、CURRENT_TIMESTAMP`)"
                />
              </label>

              <div class="db-field">
                <span>{{ st("自增 / Identity") }}</span>
                <label class="square-switch-row">
                  <input
                    v-model="selectedColumn.autoIncrement"
                    type="checkbox"
                    class="square-switch-input"
                    :disabled="readOnly"
                  />
                  <strong>{{ selectedColumn.autoIncrement ? t("已开启") : t("已关闭") }}</strong>
                </label>
              </div>

              <label v-if="relEngine === 'postgres'" class="db-field">
                <span>{{ st("PG Identity 模式") }}</span>
                <select v-model="selectedColumn.identityMode" :disabled="readOnly">
                  <option value="">{{ st("不启用") }}</option>
                  <option value="BY DEFAULT">GENERATED BY DEFAULT AS IDENTITY</option>
                  <option value="ALWAYS">GENERATED ALWAYS AS IDENTITY</option>
                </select>
              </label>

              <label v-if="relEngine === 'postgres'" class="db-field">
                <span>{{ st("PG 数组维度") }}</span>
                <select v-model.number="selectedColumn.arrayDimensions" :disabled="readOnly">
                  <option :value="0">{{ st("标量列") }}</option>
                  <option :value="1">{{ st("一维数组 []") }}</option>
                  <option :value="2">{{ st("二维数组 [][]") }}</option>
                </select>
              </label>

              <label class="db-field">
                <span>{{ st("生成列类型") }}</span>
                <select v-model="selectedColumn.generatedKind" :disabled="readOnly">
                  <option value="">{{ st("普通物理列") }}</option>
                  <option v-if="relEngine !== 'postgres'" value="VIRTUAL">
                    {{ st("VIRTUAL（读取时计算）") }}
                  </option>
                  <option value="STORED">{{ st("STORED（物理存储）") }}</option>
                </select>
              </label>

              <label v-if="selectedColumn.generatedKind" class="db-field">
                <span>{{ st("生成列计算表达式") }}</span>
                <input
                  v-model="selectedColumn.generatedExpression"
                  type="text"
                  class="db-mono"
                  :readonly="readOnly"
                  :placeholder="st('例如：price * quantity')"
                />
              </label>

              <template v-if="relEngine === 'mysql'">
                <div class="db-field">
                  <span>{{ st("无符号 (UNSIGNED)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="selectedColumn.isUnsigned"
                      type="checkbox"
                      class="square-switch-input"
                      :disabled="readOnly"
                    />
                    <strong>{{ selectedColumn.isUnsigned ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div class="db-field">
                  <span>{{ st("零填充 (ZEROFILL)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="selectedColumn.isZerofill"
                      type="checkbox"
                      class="square-switch-input"
                      :disabled="readOnly"
                    />
                    <strong>{{ selectedColumn.isZerofill ? t("已开启") : t("已关闭") }}</strong>
                  </label>
                </div>

                <div class="db-field">
                  <span>{{ st("更新时自动刷新时间戳 (ON UPDATE CURRENT_TIMESTAMP)") }}</span>
                  <label class="square-switch-row">
                    <input
                      v-model="selectedColumn.onUpdateCurrentTimestamp"
                      type="checkbox"
                      class="square-switch-input"
                      :disabled="readOnly"
                    />
                    <strong>
                      {{ selectedColumn.onUpdateCurrentTimestamp ? t("已开启") : t("已关闭") }}
                    </strong>
                  </label>
                </div>

                <label class="db-field">
                  <span>{{ st("字符集") }}</span>
                  <select v-model="selectedColumn.charset" :disabled="readOnly">
                    <option value="">—</option>
                    <option v-for="cs in MYSQL_CHARSETS" :key="cs" :value="cs">{{ cs }}</option>
                  </select>
                </label>

                <label class="db-field">
                  <span>{{ st("排序规则") }}</span>
                  <select v-model="selectedColumn.collation" :disabled="readOnly">
                    <option value="">—</option>
                    <option
                      v-for="co in MYSQL_COLLATIONS_BY_CHARSET[
                        selectedColumn.charset || 'utf8mb4'
                      ] ?? []"
                      :key="co"
                      :value="co"
                    >
                      {{ co }}
                    </option>
                  </select>
                </label>
              </template>
            </div>
          </div>
        </div>

        <!-- 2. 索引 -->
        <div v-else-if="activeSubTab === 'indexes'" class="ns-split-vertical">
          <div class="db-redis-collection-bar">
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="readOnly"
              @click="addIndex"
            >
              <Plus :size="14" />
              <span>{{ st("添加索引") }}</span>
            </button>
          </div>
          <div class="ns-grid-scroll">
            <table class="ns-data-table">
              <thead>
                <tr>
                  <th style="min-width: 150px">{{ st("索引名称") }}</th>
                  <th style="min-width: 210px">{{ st("索引字段（逗号分隔或点击追加）") }}</th>
                  <th style="width: 112px">{{ st("索引方法") }}</th>
                  <th style="width: 78px">{{ st("唯一索引") }}</th>
                  <th v-if="relEngine !== 'mysql'" style="min-width: 160px">
                    {{ st("部分索引条件 (WHERE)") }}
                  </th>
                  <th style="min-width: 140px">{{ st("注释") }}</th>
                  <th style="width: 78px">{{ t("操作") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="(idxItem, i) in draft.indexes" :key="idxItem.id">
                  <td>
                    <input v-model="idxItem.name" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <div class="db-file-tools">
                      <input
                        :value="formatIndexColumns(i)"
                        type="text"
                        class="ns-cell-control is-mono"
                        @change="updateIndexColumns(i, ($event.target as HTMLInputElement).value)"
                      />
                      <select
                        class="ns-cell-control"
                        style="width: 96px"
                        :aria-label="st('追加字段到列表')"
                        value=""
                        @change="
                          appendColumnToIndex(i, ($event.target as HTMLSelectElement).value);
                          ($event.target as HTMLSelectElement).value = '';
                        "
                      >
                        <option value="">+</option>
                        <option v-for="cn in columnNames" :key="cn" :value="cn">{{ cn }}</option>
                      </select>
                    </div>
                  </td>
                  <td>
                    <select v-model="idxItem.method" class="ns-cell-control is-mono">
                      <option v-for="m in indexMethods" :key="m" :value="m">{{ m }}</option>
                    </select>
                  </td>
                  <td>
                    <input v-model="idxItem.unique" type="checkbox" class="square-switch-input" />
                  </td>
                  <td v-if="relEngine !== 'mysql'">
                    <input
                      v-model="idxItem.whereClause"
                      type="text"
                      class="ns-cell-control is-mono"
                    />
                  </td>
                  <td>
                    <input v-model="idxItem.comment" type="text" class="ns-cell-control" />
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        data-danger="true"
                        :disabled="readOnly"
                        @click="draft.indexes.splice(i, 1)"
                      >
                        {{ t("删除") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- 3. 外键 -->
        <div v-else-if="activeSubTab === 'foreignKeys'" class="ns-split-vertical">
          <div class="db-redis-collection-bar">
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="readOnly"
              @click="addForeignKey"
            >
              <Plus :size="14" />
              <span>{{ st("添加外键") }}</span>
            </button>
          </div>
          <div class="ns-grid-scroll">
            <table class="ns-data-table">
              <thead>
                <tr>
                  <th>{{ st("外键名称") }}</th>
                  <th>{{ st("源字段") }}</th>
                  <th v-if="relEngine === 'postgres'">{{ st("引用模式") }}</th>
                  <th>{{ st("引用表") }}</th>
                  <th>{{ st("引用字段") }}</th>
                  <th>{{ st("删除时规则") }}</th>
                  <th>{{ st("更新时规则") }}</th>
                  <th v-if="relEngine === 'postgres'">{{ st("可延迟约束") }}</th>
                  <th>{{ t("操作") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="(fk, i) in draft.foreignKeys" :key="fk.id">
                  <td>
                    <input v-model="fk.name" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <input
                      :value="fk.columns.join(', ')"
                      type="text"
                      class="ns-cell-control is-mono"
                      @change="
                        fk.columns = ($event.target as HTMLInputElement).value
                          .split(',')
                          .map((s) => s.trim())
                          .filter(Boolean)
                      "
                    />
                  </td>
                  <td v-if="relEngine === 'postgres'">
                    <input
                      :value="fk.referencedSchema ?? ''"
                      type="text"
                      class="ns-cell-control is-mono"
                      @input="
                        fk.referencedSchema =
                          ($event.target as HTMLInputElement).value.trim() || null
                      "
                    />
                  </td>
                  <td>
                    <input
                      v-model="fk.referencedTable"
                      type="text"
                      class="ns-cell-control is-mono"
                    />
                  </td>
                  <td>
                    <input
                      :value="fk.referencedColumns.join(', ')"
                      type="text"
                      class="ns-cell-control is-mono"
                      @change="
                        fk.referencedColumns = ($event.target as HTMLInputElement).value
                          .split(',')
                          .map((s) => s.trim())
                          .filter(Boolean)
                      "
                    />
                  </td>
                  <td>
                    <select v-model="fk.onDelete" class="ns-cell-control is-mono">
                      <option v-for="r in FK_ACTION_RULES" :key="r" :value="r">{{ r }}</option>
                    </select>
                  </td>
                  <td>
                    <select v-model="fk.onUpdate" class="ns-cell-control is-mono">
                      <option v-for="r in FK_ACTION_RULES" :key="r" :value="r">{{ r }}</option>
                    </select>
                  </td>
                  <td v-if="relEngine === 'postgres'">
                    <input v-model="fk.deferrable" type="checkbox" class="square-switch-input" />
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        data-danger="true"
                        :disabled="readOnly"
                        @click="draft.foreignKeys.splice(i, 1)"
                      >
                        {{ t("删除") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- 4. 唯一键 -->
        <div v-else-if="activeSubTab === 'uniqueKeys'" class="ns-split-vertical">
          <div class="db-redis-collection-bar">
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="readOnly"
              @click="addUniqueKey"
            >
              <Plus :size="14" />
              <span>{{ st("添加唯一键") }}</span>
            </button>
          </div>
          <div class="ns-grid-scroll">
            <table class="ns-data-table">
              <thead>
                <tr>
                  <th>{{ st("约束名称") }}</th>
                  <th>{{ st("包含字段") }}</th>
                  <th>{{ st("注释") }}</th>
                  <th style="width: 84px">{{ t("操作") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="(uk, i) in draft.uniqueKeys" :key="uk.id">
                  <td>
                    <input v-model="uk.name" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <input
                      :value="uk.columns.join(', ')"
                      type="text"
                      class="ns-cell-control is-mono"
                      @change="
                        uk.columns = ($event.target as HTMLInputElement).value
                          .split(',')
                          .map((s) => s.trim())
                          .filter(Boolean)
                      "
                    />
                  </td>
                  <td>
                    <input v-model="uk.comment" type="text" class="ns-cell-control" />
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        data-danger="true"
                        :disabled="readOnly"
                        @click="draft.uniqueKeys.splice(i, 1)"
                      >
                        {{ t("删除") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- 5. 检查约束 -->
        <div v-else-if="activeSubTab === 'checks'" class="ns-split-vertical">
          <div class="db-redis-collection-bar">
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="readOnly"
              @click="addCheckConstraint"
            >
              <Plus :size="14" />
              <span>{{ st("添加检查约束") }}</span>
            </button>
          </div>
          <div class="ns-grid-scroll">
            <table class="ns-data-table">
              <thead>
                <tr>
                  <th style="width: 200px">{{ st("约束名称") }}</th>
                  <th>{{ st("检查表达式 (CHECK)") }}</th>
                  <th v-if="relEngine === 'postgres'" style="width: 96px">{{ st("不继承") }}</th>
                  <th v-if="relEngine === 'postgres'" style="width: 120px">
                    {{ st("暂不校验历史行") }}
                  </th>
                  <th style="width: 84px">{{ t("操作") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="(ck, i) in draft.checks" :key="ck.id">
                  <td>
                    <input v-model="ck.name" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <input v-model="ck.expression" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td v-if="relEngine === 'postgres'">
                    <input v-model="ck.noInherit" type="checkbox" class="square-switch-input" />
                  </td>
                  <td v-if="relEngine === 'postgres'">
                    <input v-model="ck.notValid" type="checkbox" class="square-switch-input" />
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        data-danger="true"
                        :disabled="readOnly"
                        @click="draft.checks.splice(i, 1)"
                      >
                        {{ t("删除") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- 6. PostgreSQL 排除约束 (EXCLUDE) -->
        <div v-else-if="activeSubTab === 'excludes'" class="ns-split-vertical">
          <div class="db-redis-collection-bar">
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="readOnly"
              @click="addExcludeConstraint"
            >
              <Plus :size="14" />
              <span>{{ st("添加排除约束") }}</span>
            </button>
          </div>
          <div class="ns-grid-scroll">
            <table class="ns-data-table">
              <thead>
                <tr>
                  <th style="width: 180px">{{ st("约束名称") }}</th>
                  <th style="width: 112px">{{ st("索引方法") }}</th>
                  <th>{{ st("排除元素（如 room_id WITH =, period WITH &&）") }}</th>
                  <th style="width: 180px">{{ st("过滤条件") }}</th>
                  <th style="width: 84px">{{ t("操作") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="(ex, i) in draft.excludes" :key="ex.id">
                  <td>
                    <input v-model="ex.name" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <select v-model="ex.indexMethod" class="ns-cell-control is-mono">
                      <option value="GIST">GIST</option>
                      <option value="SPGIST">SPGIST</option>
                      <option value="BTREE">BTREE</option>
                      <option value="HASH">HASH</option>
                    </select>
                  </td>
                  <td>
                    <input
                      :value="formatExcludeElements(i)"
                      type="text"
                      class="ns-cell-control is-mono"
                      @change="updateExcludeElements(i, ($event.target as HTMLInputElement).value)"
                    />
                  </td>
                  <td>
                    <input v-model="ex.whereClause" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        data-danger="true"
                        :disabled="readOnly"
                        @click="draft.excludes.splice(i, 1)"
                      >
                        {{ t("删除") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- 7. PostgreSQL 规则 (RULE) -->
        <div v-else-if="activeSubTab === 'rules'" class="ns-split-vertical">
          <div class="db-redis-collection-bar">
            <button
              type="button"
              class="button db-toolbar-btn"
              :disabled="readOnly"
              @click="addRule"
            >
              <Plus :size="14" />
              <span>{{ st("添加规则") }}</span>
            </button>
          </div>
          <div class="ns-grid-scroll">
            <table class="ns-data-table">
              <thead>
                <tr>
                  <th style="width: 170px">{{ st("规则名称") }}</th>
                  <th style="width: 112px">{{ st("触发事件") }}</th>
                  <th style="width: 132px">{{ st("替代原操作 (DO INSTEAD)") }}</th>
                  <th style="width: 180px">{{ st("规则条件") }}</th>
                  <th>{{ st("规则执行语句") }}</th>
                  <th style="width: 84px">{{ t("操作") }}</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="(rl, i) in draft.rules" :key="rl.id">
                  <td>
                    <input v-model="rl.name" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <select v-model="rl.event" class="ns-cell-control is-mono">
                      <option value="SELECT">SELECT</option>
                      <option value="INSERT">INSERT</option>
                      <option value="UPDATE">UPDATE</option>
                      <option value="DELETE">DELETE</option>
                    </select>
                  </td>
                  <td>
                    <input v-model="rl.doInstead" type="checkbox" class="square-switch-input" />
                  </td>
                  <td>
                    <input v-model="rl.whereClause" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <input v-model="rl.commandsSql" type="text" class="ns-cell-control is-mono" />
                  </td>
                  <td>
                    <div class="table-row-actions">
                      <button
                        type="button"
                        class="table-row-action"
                        data-danger="true"
                        :disabled="readOnly"
                        @click="draft.rules.splice(i, 1)"
                      >
                        {{ t("删除") }}
                      </button>
                    </div>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </div>

        <!-- 8. 触发器 -->
        <div v-else-if="activeSubTab === 'triggers'" class="ns-form-pad">
          <div class="db-compact-modal-stack">
            <div>
              <button
                type="button"
                class="button db-toolbar-btn"
                :disabled="readOnly"
                @click="addTrigger"
              >
                <Plus :size="14" />
                <span>{{ st("添加触发器") }}</span>
              </button>
            </div>

            <div v-for="(trg, i) in draft.triggers" :key="trg.id" class="ns-section-card">
              <div class="db-redis-keys-controls">
                <strong class="db-mono">{{ trg.name }}</strong>
                <button
                  type="button"
                  class="table-row-action"
                  data-danger="true"
                  :disabled="readOnly"
                  @click="draft.triggers.splice(i, 1)"
                >
                  {{ st("删除触发器") }}
                </button>
              </div>

              <div class="ns-form-grid">
                <label class="db-field">
                  <span>{{ st("触发器名称") }}</span>
                  <input v-model="trg.name" type="text" class="db-mono" />
                </label>

                <label class="db-field">
                  <span>{{ st("触发时机") }}</span>
                  <select v-model="trg.timing" class="db-mono">
                    <option value="BEFORE">BEFORE</option>
                    <option value="AFTER">AFTER</option>
                    <option v-if="relEngine !== 'mysql'" value="INSTEAD OF">INSTEAD OF</option>
                  </select>
                </label>

                <label v-if="relEngine === 'postgres'" class="db-field">
                  <span>{{ st("触发级别") }}</span>
                  <select v-model="trg.level" class="db-mono">
                    <option value="ROW">FOR EACH ROW</option>
                    <option value="STATEMENT">FOR EACH STATEMENT</option>
                  </select>
                </label>

                <div class="db-field">
                  <span>{{ st("触发事件") }}</span>
                  <div class="db-actionbar-left">
                    <label
                      v-for="ev in ['INSERT', 'UPDATE', 'DELETE'] as TriggerEventKind[]"
                      :key="ev"
                      class="ns-priv-check"
                    >
                      <input
                        type="checkbox"
                        :checked="trg.events.includes(ev)"
                        @change="toggleTriggerEvent(i, ev)"
                      />
                      <span>{{ ev }}</span>
                    </label>
                  </div>
                </div>

                <label v-if="relEngine !== 'mysql'" class="db-field">
                  <span>{{ st("触发条件 (WHEN)") }}</span>
                  <input v-model="trg.whenCondition" type="text" class="db-mono" />
                </label>
              </div>

              <label class="db-field">
                <span>{{ st("触发器主体SQL") }}</span>
                <textarea v-model="trg.bodySql" rows="3" class="db-mono" />
              </label>
            </div>
          </div>
        </div>

        <!-- 9. 分区 (PG / MySQL) -->
        <div v-else-if="activeSubTab === 'partitions'" class="ns-form-pad">
          <div class="ns-section-card">
            <div class="ns-form-grid">
              <label class="db-field">
                <span>{{ st("分区策略") }}</span>
                <select v-model="draft.partitions.strategy" :disabled="readOnly">
                  <option value="">{{ st("不分区") }}</option>
                  <option value="RANGE">RANGE</option>
                  <option value="LIST">LIST</option>
                  <option value="HASH">HASH</option>
                </select>
              </label>

              <label v-if="draft.partitions.strategy" class="db-field">
                <span>{{ st("分区键表达式") }}</span>
                <input v-model="draft.partitions.expression" type="text" class="db-mono" />
              </label>
            </div>

            <template v-if="draft.partitions.strategy">
              <div>
                <button
                  type="button"
                  class="button db-toolbar-btn"
                  :disabled="readOnly"
                  @click="addPartitionItem"
                >
                  <Plus :size="14" />
                  <span>{{ st("添加分区项") }}</span>
                </button>
              </div>

              <table class="ns-data-table">
                <thead>
                  <tr>
                    <th style="width: 190px">{{ st("分区名称") }}</th>
                    <th>{{ st("分区边界表达式") }}</th>
                    <th v-if="relEngine === 'postgres'" style="width: 150px">{{ st("表空间") }}</th>
                    <th style="width: 84px">{{ t("操作") }}</th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(pt, i) in draft.partitions.items" :key="pt.id">
                    <td>
                      <input v-model="pt.name" type="text" class="ns-cell-control is-mono" />
                    </td>
                    <td>
                      <input
                        v-model="pt.boundExpression"
                        type="text"
                        class="ns-cell-control is-mono"
                      />
                    </td>
                    <td v-if="relEngine === 'postgres'">
                      <input
                        :value="pt.tablespace ?? ''"
                        type="text"
                        class="ns-cell-control is-mono"
                        @input="
                          pt.tablespace = ($event.target as HTMLInputElement).value.trim() || null
                        "
                      />
                    </td>
                    <td>
                      <div class="table-row-actions">
                        <button
                          type="button"
                          class="table-row-action"
                          data-danger="true"
                          @click="draft.partitions.items.splice(i, 1)"
                        >
                          {{ t("删除") }}
                        </button>
                      </div>
                    </td>
                  </tr>
                </tbody>
              </table>
            </template>
          </div>
        </div>

        <!-- 10. 引擎专属表选项 -->
        <div v-else-if="activeSubTab === 'options'" class="ns-form-pad">
          <div class="ns-section-card">
            <h3 class="ns-section-heading">
              {{ ENGINE_META[relEngine].label }} · {{ st("选项") }}
            </h3>

            <div v-if="relEngine === 'mysql'" class="ns-form-grid">
              <label class="db-field">
                <span>{{ st("存储引擎") }}</span>
                <select v-model="draft.options.mysqlEngine" :disabled="readOnly">
                  <option v-for="eng in MYSQL_STORAGE_ENGINES" :key="eng" :value="eng">
                    {{ eng }}
                  </option>
                </select>
              </label>

              <label class="db-field">
                <span>{{ st("字符集") }}</span>
                <select v-model="draft.options.charset" :disabled="readOnly">
                  <option v-for="cs in MYSQL_CHARSETS" :key="cs" :value="cs">{{ cs }}</option>
                </select>
              </label>

              <label class="db-field">
                <span>{{ st("排序规则") }}</span>
                <select v-model="draft.options.collation" :disabled="readOnly">
                  <option
                    v-for="co in MYSQL_COLLATIONS_BY_CHARSET[draft.options.charset || 'utf8mb4'] ??
                    []"
                    :key="co"
                    :value="co"
                  >
                    {{ co }}
                  </option>
                </select>
              </label>

              <label class="db-field">
                <span>{{ st("自增起始值") }}</span>
                <input
                  :value="draft.options.autoIncrementStart ?? ''"
                  type="number"
                  min="1"
                  class="db-mono db-tabular"
                  :readonly="readOnly"
                  @input="
                    draft.options.autoIncrementStart =
                      ($event.target as HTMLInputElement).value === ''
                        ? null
                        : Number(($event.target as HTMLInputElement).value)
                  "
                />
              </label>

              <label class="db-field">
                <span>{{ st("行格式") }}</span>
                <select v-model="draft.options.rowFormat" :disabled="readOnly">
                  <option :value="null">DEFAULT</option>
                  <option value="DYNAMIC">DYNAMIC</option>
                  <option value="COMPACT">COMPACT</option>
                  <option value="COMPRESSED">COMPRESSED</option>
                  <option value="REDUNDANT">REDUNDANT</option>
                </select>
              </label>
            </div>

            <div v-else-if="relEngine === 'postgres'" class="ns-form-grid">
              <label class="db-field">
                <span>{{ st("表空间") }}</span>
                <input
                  :value="draft.options.tablespace ?? ''"
                  type="text"
                  class="db-mono"
                  :readonly="readOnly"
                  placeholder="pg_default"
                  @input="
                    draft.options.tablespace =
                      ($event.target as HTMLInputElement).value.trim() || null
                  "
                />
              </label>

              <label class="db-field">
                <span>{{ st("填充因子 (Fillfactor)") }}</span>
                <input
                  :value="draft.options.fillfactor ?? ''"
                  type="number"
                  min="10"
                  max="100"
                  class="db-mono db-tabular"
                  :readonly="readOnly"
                  @input="
                    draft.options.fillfactor =
                      ($event.target as HTMLInputElement).value === ''
                        ? null
                        : Number(($event.target as HTMLInputElement).value)
                  "
                />
              </label>

              <div class="db-field">
                <span>{{ st("非日志表 (UNLOGGED)") }}</span>
                <label class="square-switch-row">
                  <input
                    v-model="draft.options.unlogged"
                    type="checkbox"
                    class="square-switch-input"
                    :disabled="readOnly"
                  />
                  <strong>{{ draft.options.unlogged ? t("已开启") : t("已关闭") }}</strong>
                </label>
              </div>
            </div>

            <div v-else class="ns-form-grid">
              <div class="db-field">
                <span>{{ st("SQLite 无 ROWID 表 (WITHOUT ROWID)") }}</span>
                <label class="square-switch-row">
                  <input
                    v-model="draft.options.withoutRowId"
                    type="checkbox"
                    class="square-switch-input"
                    :disabled="readOnly"
                  />
                  <strong>{{ draft.options.withoutRowId ? t("已开启") : t("已关闭") }}</strong>
                </label>
              </div>

              <div class="db-field">
                <span>{{ st("SQLite 严格类型检查 (STRICT)") }}</span>
                <label class="square-switch-row">
                  <input
                    v-model="draft.options.strict"
                    type="checkbox"
                    class="square-switch-input"
                    :disabled="readOnly"
                  />
                  <strong>{{ draft.options.strict ? t("已开启") : t("已关闭") }}</strong>
                </label>
              </div>
            </div>
          </div>
        </div>

        <!-- 11. 表注释 -->
        <div v-else-if="activeSubTab === 'comment'" class="ns-form-pad">
          <div class="ns-section-card">
            <label class="db-field">
              <span>{{ st("表注释说明") }}</span>
              <textarea
                v-model="draft.comment"
                rows="6"
                :readonly="readOnly"
                :placeholder="st('输入表业务含义或维护说明')"
              />
            </label>
          </div>
        </div>

        <!-- 12. 精确差量 SQL 预览 -->
        <div v-else class="ns-split-vertical">
          <div class="db-ddl-toolbar">
            <div class="db-actionbar-left">
              <button
                type="button"
                class="button db-toolbar-btn"
                :disabled="previewBusy"
                @click="loadSqlPreview"
              >
                <RefreshCw :size="14" :class="{ 'db-spin': previewBusy }" />
                <span>{{ st("生成SQL预览") }}</span>
              </button>
            </div>
            <div class="db-export-group">
              <button type="button" class="button db-toolbar-btn" @click="copySqlPreview">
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

          <div v-if="requiresSqliteRebuild" style="padding: 8px 12px 0">
            <div class="ns-notice-card" data-tone="warning">
              <div>
                <strong>{{ st("SQLite 表重建迁移提示") }}</strong>
                <div>
                  {{
                    st(
                      "当前结构变更超出 SQLite 原生 ALTER TABLE 能力，后端将在事务内通过临时表拷贝并重建索引与触发器安全迁移。",
                    )
                  }}
                </div>
              </div>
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
