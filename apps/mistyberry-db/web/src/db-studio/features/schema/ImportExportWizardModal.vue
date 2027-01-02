<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import {
  ArrowLeft,
  ArrowRight,
  Download,
  FileCode2,
  FolderOpen,
  Play,
  Sparkles,
  Upload,
} from "lucide-vue-next";
import { computed, reactive, ref, watch } from "vue";
import { ENGINE_META } from "../../definitions/constants";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import { t } from "../../locale";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import type { SchemaApi } from "./schemaApi";
import {
  EXPORT_FORMAT_META,
  toRelationalEngine,
  triggerExportResultDownload,
} from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  ExportFormat,
  ImportExecuteResult,
  ImportFieldMapping,
  ImportFormat,
  ImportMode,
  ImportPreviewResult,
  RelationalDbEngine,
  RunConfirmedWriteFn,
  SchemaTargetRef,
  SqlDumpMode,
  SqlFileExecuteResult,
  WizardInitialMode,
} from "./schemaTypes";
import { useSchemaWriteConfirm } from "./useSchemaWriteConfirm";

const props = withDefaults(
  defineProps<{
    open: boolean;
    engine: RelationalDbEngine;
    target: SchemaTargetRef;
    targetLabel: string;
    schemaApi: SchemaApi;
    initialMode?: WizardInitialMode;
    initialTable?: string | null;
    initialSqlDumpMode?: SqlDumpMode;
    initialFormat?: ExportFormat;
    availableTables?: string[];
    readOnly?: boolean;
    runConfirmedWrite?: RunConfirmedWriteFn;
  }>(),
  {
    initialMode: "export",
    initialTable: null,
    initialSqlDumpMode: "both",
    initialFormat: "csv",
    availableTables: () => [],
    readOnly: false,
    runConfirmedWrite: undefined,
  },
);

const emit = defineEmits<{
  close: [];
  completed: [];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const { promptState, approvePrompt, cancelPrompt, runConfirmed } = useSchemaWriteConfirm(
  () => props.runConfirmedWrite,
);

const relEngine = computed(() => toRelationalEngine(props.engine));
const activeMode = ref<WizardInitialMode>(props.initialMode);
const busy = ref(false);

/* ---------------- 1. 流式导出草稿 ---------------- */
const exportDraft = reactive<{
  format: ExportFormat;
  sourceKind: "single" | "multiple" | "sql";
  table: string;
  selectedTables: string[];
  sql: string;
  sqlDumpMode: SqlDumpMode;
  includeHeaders: boolean;
  includeDropTable: boolean;
  maxRows: number;
}>({
  format: props.initialFormat,
  sourceKind: "single",
  table: props.initialTable ?? "",
  selectedTables: [],
  sql: "SELECT * FROM ",
  sqlDumpMode: props.initialSqlDumpMode,
  includeHeaders: true,
  includeDropTable: false,
  maxRows: 50000,
});

/* ---------------- 2. 五步数据导入向导草稿 ---------------- */
const importStep = ref<1 | 2 | 3 | 4 | 5>(1);
const importDraft = reactive<{
  format: ImportFormat;
  grantToken: string;
  fileName: string;
  rawContent: string;
  delimiter: string;
  hasHeader: boolean;
  createTableIfMissing: boolean;
  targetTable: string;
  mode: ImportMode;
  singleTransaction: boolean;
  continueOnError: boolean;
  mappings: ImportFieldMapping[];
}>({
  format: "csv",
  grantToken: "",
  fileName: "",
  rawContent: "",
  delimiter: ",",
  hasHeader: true,
  createTableIfMissing: false,
  targetTable: "",
  mode: "insert",
  singleTransaction: true,
  continueOnError: false,
  mappings: [],
});
const importPreview = ref<ImportPreviewResult | null>(null);
const importReport = ref<ImportExecuteResult | null>(null);

/* ---------------- 3. 大型 .sql 文件流式执行器草稿 ---------------- */
const sqlRunner = reactive<{
  grantToken: string;
  fileName: string;
  rawSql: string;
  singleTransaction: boolean;
  continueOnError: boolean;
  report: SqlFileExecuteResult | null;
}>({
  grantToken: "",
  fileName: "",
  rawSql: "",
  singleTransaction: true,
  continueOnError: false,
  report: null,
});

watch(
  () => props.open,
  (isOpen) => {
    if (!isOpen) return;
    activeMode.value = props.initialMode;
    exportDraft.format = props.initialFormat;
    exportDraft.sqlDumpMode = props.initialSqlDumpMode;
    exportDraft.table = props.initialTable ?? props.availableTables[0] ?? "";
    exportDraft.selectedTables = props.initialTable
      ? [props.initialTable]
      : [...props.availableTables];
    importStep.value = 1;
    importDraft.targetTable = props.initialTable ?? props.availableTables[0] ?? "imported_data";
    importPreview.value = null;
    importReport.value = null;
    sqlRunner.report = null;
  },
  { immediate: true },
);

function toggleExportTable(tbl: string): void {
  if (exportDraft.selectedTables.includes(tbl)) {
    exportDraft.selectedTables = exportDraft.selectedTables.filter((tName) => tName !== tbl);
  } else {
    exportDraft.selectedTables.push(tbl);
  }
}

async function runStreamingExport(): Promise<void> {
  if (busy.value) return;
  busy.value = true;
  try {
    const res = await props.schemaApi.exportData({
      ...props.target,
      format: exportDraft.format,
      table: exportDraft.sourceKind === "single" ? exportDraft.table.trim() || null : null,
      tables: exportDraft.sourceKind === "multiple" ? exportDraft.selectedTables : undefined,
      sql: exportDraft.sourceKind === "sql" ? exportDraft.sql.trim() : null,
      sqlDumpMode: exportDraft.format === "sql" ? exportDraft.sqlDumpMode : undefined,
      includeHeaders: exportDraft.includeHeaders,
      includeDropTable: exportDraft.includeDropTable,
      maxRows: exportDraft.maxRows,
    });
    const savedName = triggerExportResultDownload(res);
    emit("notify", `${st("导出成功并已触发下载")}: ${savedName}`, "success");
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("数据导出失败")), "error");
  } finally {
    busy.value = false;
  }
}

/* ---------------- 五步导入向导交互 ---------------- */
async function chooseImportFile(): Promise<void> {
  try {
    const picked = await props.schemaApi.pickDataFile();
    if (!picked?.grantToken) return;
    importDraft.grantToken = picked.grantToken;
    importDraft.fileName = picked.name;
    const lower = picked.name.toLowerCase();
    if (lower.endsWith(".tsv")) {
      importDraft.format = "tsv";
      importDraft.delimiter = "\t";
    } else if (lower.endsWith(".ndjson") || lower.endsWith(".jsonl")) {
      importDraft.format = "ndjson";
    } else if (lower.endsWith(".json")) {
      importDraft.format = "json";
    } else {
      importDraft.format = "csv";
      importDraft.delimiter = ",";
    }
    const stem = picked.name.replace(/\.[a-z0-9]+$/i, "").replace(/[^A-Za-z0-9_]+/g, "_");
    if (stem && !props.initialTable) {
      importDraft.targetTable = stem;
    }
  } catch (error) {
    emit("notify", extractErrorMessage(error, t("无法访问系统文件选择器")), "error");
  }
}

async function parseImportPreview(): Promise<boolean> {
  if (!importDraft.grantToken && !importDraft.rawContent.trim()) {
    emit("notify", st("请先选择授权文件或输入数据文本并完成预览"), "warning");
    return false;
  }
  busy.value = true;
  try {
    const res = await props.schemaApi.previewImport({
      ...props.target,
      format: importDraft.format,
      grantToken: importDraft.grantToken || null,
      rawContent: importDraft.rawContent.trim() || null,
      delimiter: importDraft.delimiter || ",",
      hasHeader: importDraft.hasHeader,
    });
    importPreview.value = res;
    importDraft.mappings = res.columns.map((col, idx) => ({
      enabled: true,
      sourceField: col.sourceField,
      targetColumn: col.suggestedName || col.sourceField,
      targetType: col.inferredType,
      isPrimaryKey: idx === 0 && /^(id|.*_id|key|code)$/i.test(col.suggestedName),
      defaultValue: "",
    }));
    return true;
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("源数据预览解析失败")), "error");
    return false;
  } finally {
    busy.value = false;
  }
}

async function advanceImportStep(): Promise<void> {
  if (importStep.value === 1) {
    if (!importPreview.value) {
      const ok = await parseImportPreview();
      if (!ok) return;
    }
    importStep.value = 2;
    return;
  }
  if (importStep.value === 2) {
    if (!importDraft.targetTable.trim()) {
      emit("notify", st("请输入导入目标表名"), "warning");
      return;
    }
    importStep.value = 3;
    return;
  }
  if (importStep.value === 3) {
    if (!importDraft.mappings.some((m) => m.enabled && m.targetColumn.trim())) {
      emit("notify", st("请至少勾选一个字段映射"), "warning");
      return;
    }
    importStep.value = 4;
    return;
  }
  if (importStep.value === 4) {
    await executeImportNow();
  }
}

async function executeImportNow(): Promise<void> {
  if (
    (importDraft.mode === "update" || importDraft.mode === "upsert") &&
    !importDraft.mappings.some((m) => m.enabled && m.isPrimaryKey)
  ) {
    emit("notify", st("更新或Upsert模式必须至少指定一个主键匹配列"), "warning");
    return;
  }
  busy.value = true;
  try {
    const activeCols = importDraft.mappings.filter((m) => m.enabled).map((m) => m.targetColumn);
    const outcome = await runConfirmed({
      title: st("确认执行数据导入"),
      targetLabel: `${props.targetLabel} · ${importDraft.targetTable}`,
      engineLabel: ENGINE_META[relEngine.value].label,
      operationKindLabel: `IMPORT (${importDraft.mode.toUpperCase()})`,
      previewText: `-- ${importDraft.mode.toUpperCase()} INTO ${importDraft.targetTable} (${activeCols.join(", ")})`,
      attempt: (confirmWrite) =>
        props.schemaApi.executeImport({
          ...props.target,
          format: importDraft.format,
          grantToken: importDraft.grantToken || null,
          rawContent: importDraft.rawContent.trim() || null,
          delimiter: importDraft.delimiter || ",",
          hasHeader: importDraft.hasHeader,
          targetTable: importDraft.targetTable.trim(),
          createTableIfMissing: importDraft.createTableIfMissing,
          mode: importDraft.mode,
          singleTransaction: importDraft.singleTransaction,
          continueOnError: importDraft.continueOnError,
          mappings: importDraft.mappings,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    importReport.value = outcome.value;
    importStep.value = 5;
    emit("notify", st("数据导入完成"), "success");
    emit("completed");
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("数据导入失败")), "error");
  } finally {
    busy.value = false;
  }
}

/* ---------------- 大型 .sql 文件流式运行器 ---------------- */
async function chooseSqlScriptFile(): Promise<void> {
  try {
    const picked = await props.schemaApi.pickSqlFile();
    if (!picked?.grantToken) return;
    sqlRunner.grantToken = picked.grantToken;
    sqlRunner.fileName = picked.name;
  } catch (error) {
    emit("notify", extractErrorMessage(error, t("无法访问系统文件选择器")), "error");
  }
}

async function runSqlFileStream(): Promise<void> {
  if (!sqlRunner.grantToken && !sqlRunner.rawSql.trim()) {
    emit("notify", st("请先选择SQL文件或输入脚本内容"), "warning");
    return;
  }
  busy.value = true;
  try {
    const preview =
      sqlRunner.rawSql.trim().slice(0, 400) || `-- Execute SQL file: ${sqlRunner.fileName}`;
    const outcome = await runConfirmed({
      title: st("确认流式执行SQL文件"),
      targetLabel: props.targetLabel,
      engineLabel: ENGINE_META[relEngine.value].label,
      operationKindLabel: "STREAM SQL FILE",
      previewText: preview,
      attempt: (confirmWrite) =>
        props.schemaApi.executeSqlFile({
          ...props.target,
          grantToken: sqlRunner.grantToken || null,
          rawSql: sqlRunner.rawSql.trim() || null,
          singleTransaction: sqlRunner.singleTransaction,
          continueOnError: sqlRunner.continueOnError,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    sqlRunner.report = outcome.value;
    emit("notify", st("SQL脚本执行完毕"), "success");
    emit("completed");
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("SQL脚本执行失败")), "error");
  } finally {
    busy.value = false;
  }
}

function handleModalConfirm(): void {
  if (activeMode.value === "export") {
    void runStreamingExport();
  } else if (activeMode.value === "import") {
    if (importStep.value < 5) {
      void advanceImportStep();
    } else {
      emit("close");
    }
  } else {
    void runSqlFileStream();
  }
}

const modalConfirmText = computed(() => {
  if (activeMode.value === "export") return st("立即流式导出并下载");
  if (activeMode.value === "import") {
    if (importStep.value === 4) return st("开始导入");
    if (importStep.value === 5) return st("关闭");
    return st("下一步");
  }
  return st("开始流式执行SQL脚本");
});
</script>

<template>
  <FormModal
    class="ns-wizard-modal"
    :open="open"
    :busy="busy"
    :show-reset="false"
    :title="`${st('数据导入 / 导出与 SQL 脚本向导')} · ${targetLabel}`"
    :confirm-text="modalConfirmText"
    :cancel-text="st('关闭')"
    @cancel="emit('close')"
    @confirm="handleModalConfirm"
  >
    <div class="db-compact-modal-stack" data-testid="import-export-wizard-modal">
      <!-- 顶部三模式切换 -->
      <div class="db-segmented" role="tablist">
        <button
          type="button"
          role="tab"
          class="db-segment-btn"
          :class="{ 'is-active': activeMode === 'export' }"
          :aria-selected="activeMode === 'export'"
          @click="activeMode = 'export'"
        >
          <Download :size="14" />
          <span>{{ st("流式数据导出") }}</span>
        </button>
        <button
          type="button"
          role="tab"
          class="db-segment-btn"
          :class="{ 'is-active': activeMode === 'import' }"
          :aria-selected="activeMode === 'import'"
          :disabled="readOnly"
          @click="activeMode = 'import'"
        >
          <Upload :size="14" />
          <span>{{ st("五步数据导入向导") }}</span>
        </button>
        <button
          type="button"
          role="tab"
          class="db-segment-btn"
          :class="{ 'is-active': activeMode === 'sqlFile' }"
          :aria-selected="activeMode === 'sqlFile'"
          :disabled="readOnly"
          @click="activeMode = 'sqlFile'"
        >
          <FileCode2 :size="14" />
          <span>{{ st("大型 .sql 文件流式执行") }}</span>
        </button>
      </div>

      <!-- ==================== 模式 1：流式数据导出 ==================== -->
      <template v-if="activeMode === 'export'">
        <div class="ns-form-grid">
          <label class="db-field">
            <span>{{ st("导出格式") }}</span>
            <select v-model="exportDraft.format">
              <option v-for="(meta, fmt) in EXPORT_FORMAT_META" :key="fmt" :value="fmt">
                {{ meta.label }}
              </option>
            </select>
          </label>

          <label class="db-field">
            <span>{{ st("数据来源") }}</span>
            <select v-model="exportDraft.sourceKind">
              <option value="single">{{ st("单表或视图") }}</option>
              <option value="multiple">{{ st("多表批量导出") }}</option>
              <option value="sql">{{ st("自定义SQL结果") }}</option>
            </select>
          </label>

          <label v-if="exportDraft.format === 'sql'" class="db-field">
            <span>{{ st("SQL 转储模式") }}</span>
            <select v-model="exportDraft.sqlDumpMode">
              <option value="both">{{ st("结构 + 数据 (CREATE + INSERT)") }}</option>
              <option value="structure">{{ st("仅表结构 (CREATE DDL)") }}</option>
              <option value="data">{{ st("仅数据行 (INSERT)") }}</option>
            </select>
          </label>

          <label class="db-field">
            <span>{{ st("最大导出行数") }}</span>
            <input
              v-model.number="exportDraft.maxRows"
              type="number"
              min="1"
              max="500000"
              class="db-mono db-tabular"
            />
          </label>
        </div>

        <label v-if="exportDraft.sourceKind === 'single'" class="db-field">
          <span>{{ st("目标表名称") }}</span>
          <input
            v-model="exportDraft.table"
            type="text"
            class="db-mono"
            list="mistyberry-db-export-tables"
          />
          <datalist id="mistyberry-db-export-tables">
            <option v-for="tbl in availableTables" :key="tbl" :value="tbl" />
          </datalist>
        </label>

        <div v-else-if="exportDraft.sourceKind === 'multiple'" class="db-field">
          <span>{{ st("多表批量导出") }}</span>
          <div class="ns-priv-matrix">
            <label v-for="tbl in availableTables" :key="tbl" class="ns-priv-check">
              <input
                type="checkbox"
                :checked="exportDraft.selectedTables.includes(tbl)"
                @change="toggleExportTable(tbl)"
              />
              <span>{{ tbl }}</span>
            </label>
          </div>
        </div>

        <label v-else class="db-field">
          <span>{{ st("自定义SQL结果") }}</span>
          <textarea v-model="exportDraft.sql" rows="4" class="db-mono" />
        </label>

        <div class="db-actionbar-left">
          <label
            v-if="exportDraft.format === 'csv' || exportDraft.format === 'tsv'"
            class="square-switch-row"
          >
            <input
              v-model="exportDraft.includeHeaders"
              type="checkbox"
              class="square-switch-input"
            />
            <strong>{{ exportDraft.includeHeaders ? t("已开启") : t("已关闭") }}</strong>
            <span>{{ st("包含列头行") }}</span>
          </label>

          <label v-if="exportDraft.format === 'sql'" class="square-switch-row">
            <input
              v-model="exportDraft.includeDropTable"
              type="checkbox"
              class="square-switch-input"
            />
            <strong>{{ exportDraft.includeDropTable ? t("已开启") : t("已关闭") }}</strong>
            <span>{{ st("包含 DROP TABLE IF EXISTS") }}</span>
          </label>
        </div>
      </template>

      <!-- ==================== 模式 2：五步数据导入向导 ==================== -->
      <template v-else-if="activeMode === 'import'">
        <div class="ns-stepper">
          <span
            class="ns-step-pill"
            :class="{ 'is-active': importStep === 1, 'is-done': importStep > 1 }"
          >
            {{ st("1. 数据源与预览") }}
          </span>
          <span
            class="ns-step-pill"
            :class="{ 'is-active': importStep === 2, 'is-done': importStep > 2 }"
          >
            {{ st("2. 目标表设置") }}
          </span>
          <span
            class="ns-step-pill"
            :class="{ 'is-active': importStep === 3, 'is-done': importStep > 3 }"
          >
            {{ st("3. 字段映射") }}
          </span>
          <span
            class="ns-step-pill"
            :class="{ 'is-active': importStep === 4, 'is-done': importStep > 4 }"
          >
            {{ st("4. 导入模式") }}
          </span>
          <span class="ns-step-pill" :class="{ 'is-active': importStep === 5 }">
            {{ st("5. 执行报告") }}
          </span>
        </div>

        <div v-if="importStep > 1 && importStep < 5" class="db-actionbar-left">
          <button
            type="button"
            class="button db-toolbar-btn"
            @click="importStep = (importStep - 1) as 1 | 2 | 3 | 4"
          >
            <ArrowLeft :size="14" />
            <span>{{ st("上一步") }}</span>
          </button>
          <button type="button" class="button db-toolbar-btn" @click="advanceImportStep">
            <span>{{ importStep === 4 ? st("开始导入") : st("下一步") }}</span>
            <ArrowRight :size="14" />
          </button>
        </div>

        <!-- Step 1: 文件/文本选择与预览 -->
        <div v-if="importStep === 1" class="db-compact-modal-stack">
          <div class="ns-form-grid">
            <label class="db-field">
              <span>{{ st("文件格式") }}</span>
              <select v-model="importDraft.format">
                <option value="csv">CSV</option>
                <option value="tsv">TSV</option>
                <option value="json">JSON Array</option>
                <option value="ndjson">NDJSON (JSON Lines)</option>
              </select>
            </label>

            <label
              v-if="importDraft.format === 'csv' || importDraft.format === 'tsv'"
              class="db-field"
            >
              <span>{{ st("分隔符") }}</span>
              <input v-model="importDraft.delimiter" type="text" class="db-mono" maxlength="4" />
            </label>

            <div
              v-if="importDraft.format === 'csv' || importDraft.format === 'tsv'"
              class="db-field"
            >
              <span>{{ st("首行为列标题") }}</span>
              <label class="square-switch-row">
                <input
                  v-model="importDraft.hasHeader"
                  type="checkbox"
                  class="square-switch-input"
                />
                <strong>{{ importDraft.hasHeader ? t("已开启") : t("已关闭") }}</strong>
              </label>
            </div>
          </div>

          <div class="db-field">
            <span>{{ st("选择授权数据文件") }}</span>
            <div class="db-file-tools">
              <input :value="importDraft.fileName" type="text" class="db-mono" readonly />
              <button type="button" class="button" @click="chooseImportFile">
                <FolderOpen :size="14" />
                <span>{{ st("选择本地文件…") }}</span>
              </button>
              <button type="button" class="button" :disabled="busy" @click="parseImportPreview">
                <Sparkles :size="14" />
                <span>{{ st("解析并预览源数据") }}</span>
              </button>
            </div>
          </div>

          <label class="db-field">
            <span>{{ st("或直接粘贴样本数据内容") }}</span>
            <textarea v-model="importDraft.rawContent" rows="4" class="db-mono" />
          </label>

          <div v-if="importPreview" class="ns-section-card">
            <div class="db-redis-keys-controls">
              <strong class="db-tabular">
                {{ st("检测到列数") }}: {{ importPreview.columns.length }} · {{ st("预览样本行") }}:
                {{ importPreview.sampleRows.length }}
              </strong>
            </div>
            <div class="ns-grid-scroll" style="max-height: 180px">
              <table class="ns-data-table">
                <thead>
                  <tr>
                    <th v-for="col in importPreview.columns" :key="col.sourceField" class="db-mono">
                      {{ col.sourceField }} ({{ col.inferredType }})
                    </th>
                  </tr>
                </thead>
                <tbody>
                  <tr v-for="(row, rIdx) in importPreview.sampleRows.slice(0, 8)" :key="rIdx">
                    <td v-for="col in importPreview.columns" :key="col.sourceField" class="db-mono">
                      {{ row[col.sourceField] ?? "NULL" }}
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </div>
        </div>

        <!-- Step 2: 目标表或自动建表 -->
        <div v-else-if="importStep === 2" class="ns-section-card">
          <div class="db-actionbar-left">
            <label class="ns-priv-check">
              <input v-model="importDraft.createTableIfMissing" type="radio" :value="false" />
              <span>{{ st("写入已有目标表") }}</span>
            </label>
            <label class="ns-priv-check">
              <input v-model="importDraft.createTableIfMissing" type="radio" :value="true" />
              <span>{{ st("自动创建新表并导入") }}</span>
            </label>
          </div>

          <label class="db-field">
            <span>{{ st("导入目标表名") }}</span>
            <input
              v-model="importDraft.targetTable"
              type="text"
              class="db-mono"
              list="mistyberry-db-import-tables"
            />
            <datalist id="mistyberry-db-import-tables">
              <option v-for="tbl in availableTables" :key="tbl" :value="tbl" />
            </datalist>
          </label>
        </div>

        <!-- Step 3: 字段映射 -->
        <div v-else-if="importStep === 3" class="ns-grid-scroll" style="max-height: 340px">
          <table class="ns-data-table">
            <thead>
              <tr>
                <th style="width: 72px">{{ st("启用导入") }}</th>
                <th>{{ st("源数据列") }}</th>
                <th>{{ st("目标表列") }}</th>
                <th>{{ st("目标类型") }}</th>
                <th style="width: 112px">{{ st("作为主键匹配列") }}</th>
                <th>{{ st("缺省填充值") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="mp in importDraft.mappings" :key="mp.sourceField">
                <td>
                  <input v-model="mp.enabled" type="checkbox" class="square-switch-input" />
                </td>
                <td class="db-mono">{{ mp.sourceField }}</td>
                <td>
                  <input v-model="mp.targetColumn" type="text" class="ns-cell-control is-mono" />
                </td>
                <td>
                  <input v-model="mp.targetType" type="text" class="ns-cell-control is-mono" />
                </td>
                <td>
                  <input v-model="mp.isPrimaryKey" type="checkbox" class="square-switch-input" />
                </td>
                <td>
                  <input v-model="mp.defaultValue" type="text" class="ns-cell-control is-mono" />
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <!-- Step 4: 追加 / 更新 / Upsert / 覆盖模式与事务策略 -->
        <div v-else-if="importStep === 4" class="ns-section-card">
          <label class="db-field">
            <span>{{ st("写入策略") }}</span>
            <select v-model="importDraft.mode">
              <option value="insert">{{ st("追加插入 (INSERT)") }}</option>
              <option value="update">{{ st("仅按主键更新 (UPDATE)") }}</option>
              <option value="upsert">{{ st("存在则更新否则插入 (UPSERT)") }}</option>
              <option value="replace">{{ st("覆盖替换整行 (REPLACE)") }}</option>
            </select>
          </label>

          <label class="square-switch-row">
            <input
              v-model="importDraft.singleTransaction"
              type="checkbox"
              class="square-switch-input"
            />
            <strong>{{ importDraft.singleTransaction ? t("已开启") : t("已关闭") }}</strong>
            <span>{{ st("在单个数据库事务内原子导入") }}</span>
          </label>

          <label class="square-switch-row">
            <input
              v-model="importDraft.continueOnError"
              type="checkbox"
              class="square-switch-input"
            />
            <strong>{{ importDraft.continueOnError ? t("已开启") : t("已关闭") }}</strong>
            <span>{{ st("遇到单行错误继续导入其余行") }}</span>
          </label>
        </div>

        <!-- Step 5: 执行报告 -->
        <div v-else-if="importStep === 5 && importReport" class="db-compact-modal-stack">
          <div class="ns-metric-grid">
            <div class="ns-metric-card">
              <span>{{ st("总处理行数") }}</span>
              <strong>{{ importReport.totalRows }}</strong>
            </div>
            <div class="ns-metric-card">
              <span>{{ st("成功插入") }}</span>
              <strong>{{ importReport.insertedRows }}</strong>
            </div>
            <div class="ns-metric-card">
              <span>{{ st("成功更新") }}</span>
              <strong>{{ importReport.updatedRows }}</strong>
            </div>
            <div class="ns-metric-card">
              <span>{{ st("跳过行数") }}</span>
              <strong>{{ importReport.skippedRows }}</strong>
            </div>
            <div class="ns-metric-card">
              <span>{{ st("失败行数") }}</span>
              <strong>{{ importReport.failedRows }}</strong>
            </div>
          </div>

          <div v-if="importReport.createdTableSql" class="db-field">
            <span>{{ st("自动建表语句") }}</span>
            <pre class="db-confirm-preview db-mono">{{ importReport.createdTableSql }}</pre>
          </div>

          <div v-if="importReport.errors.length > 0" class="db-field">
            <span>{{ st("错误明细") }}</span>
            <pre class="db-confirm-preview db-mono">{{ importReport.errors.join("\n") }}</pre>
          </div>
        </div>
      </template>

      <!-- ==================== 模式 3：大型 .sql 文件流式执行器 ==================== -->
      <template v-else>
        <div class="db-field">
          <span>{{ st("选择大型 .sql 脚本文件") }}</span>
          <div class="db-file-tools">
            <input :value="sqlRunner.fileName" type="text" class="db-mono" readonly />
            <button type="button" class="button" @click="chooseSqlScriptFile">
              <FolderOpen :size="14" />
              <span>{{ st("选择 .sql 文件…") }}</span>
            </button>
            <button type="button" class="button" :disabled="busy" @click="runSqlFileStream">
              <Play :size="14" />
              <span>{{ st("开始流式执行SQL脚本") }}</span>
            </button>
          </div>
        </div>

        <label class="db-field">
          <span>{{ st("或粘贴多语句SQL脚本") }}</span>
          <textarea v-model="sqlRunner.rawSql" rows="5" class="db-mono" />
        </label>

        <div class="db-actionbar-left">
          <label class="square-switch-row">
            <input
              v-model="sqlRunner.singleTransaction"
              type="checkbox"
              class="square-switch-input"
            />
            <strong>{{ sqlRunner.singleTransaction ? t("已开启") : t("已关闭") }}</strong>
            <span>{{ st("单事务包裹执行（失败整体回滚）") }}</span>
          </label>

          <label class="square-switch-row">
            <input
              v-model="sqlRunner.continueOnError"
              type="checkbox"
              class="square-switch-input"
            />
            <strong>{{ sqlRunner.continueOnError ? t("已开启") : t("已关闭") }}</strong>
            <span>{{ st("遇错继续执行后续语句") }}</span>
          </label>
        </div>

        <div v-if="sqlRunner.report" class="db-compact-modal-stack">
          <div class="ns-metric-grid">
            <div class="ns-metric-card">
              <span>{{ st("总语句数") }}</span>
              <strong>{{ sqlRunner.report.totalStatements }}</strong>
            </div>
            <div class="ns-metric-card">
              <span>{{ st("成功语句") }}</span>
              <strong>{{ sqlRunner.report.succeededStatements }}</strong>
            </div>
            <div class="ns-metric-card">
              <span>{{ st("失败语句") }}</span>
              <strong>{{ sqlRunner.report.failedStatements }}</strong>
            </div>
            <div class="ns-metric-card">
              <span>{{ st("累计影响行") }}</span>
              <strong>{{ sqlRunner.report.totalAffectedRows }}</strong>
            </div>
          </div>

          <div v-if="sqlRunner.report.errors.length > 0" class="db-field">
            <span>{{ st("错误明细") }}</span>
            <pre class="db-confirm-preview db-mono">{{ sqlRunner.report.errors.join("\n") }}</pre>
          </div>
        </div>
      </template>
    </div>

    <SchemaLocalConfirmModal
      :state="promptState"
      :busy="busy"
      @approve="approvePrompt"
      @cancel="cancelPrompt"
    />
  </FormModal>
</template>
