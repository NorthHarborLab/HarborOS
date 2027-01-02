<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { ArrowLeftRight, Eye, GitCompareArrows, Play } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { ENGINE_META } from "../../definitions/constants";
import type { AdhocSqliteEntry } from "../../definitions/types";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import type { SchemaApi } from "./schemaApi";
import { toRelationalEngine } from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  DataSyncCompareResult,
  DataSyncTableDeploySelection,
  DataSyncTableSummary,
  RelationalDbEngine,
  RunConfirmedWriteFn,
  SchemaConnectionProfile,
  SchemaTargetRef,
} from "./schemaTypes";
import { useSchemaWriteConfirm } from "./useSchemaWriteConfirm";

const props = withDefaults(
  defineProps<{
    connections: SchemaConnectionProfile[];
    adhocFiles?: AdhocSqliteEntry[];
    initialSource?: SchemaTargetRef;
    initialEngine?: RelationalDbEngine;
    schemaApi: SchemaApi;
    runConfirmedWrite?: RunConfirmedWriteFn;
  }>(),
  {
    adhocFiles: () => [],
    initialSource: undefined,
    initialEngine: "postgres",
    runConfirmedWrite: undefined,
  },
);

const emit = defineEmits<{
  deployed: [];
  "loading-change": [busy: boolean];
  notify: [message: string, kind?: "success" | "error" | "warning" | "info"];
}>();

const { promptState, approvePrompt, cancelPrompt, runConfirmed } = useSchemaWriteConfirm(
  () => props.runConfirmedWrite,
);

interface EndpointSelection {
  targetKey: string;
  database: string;
  schema: string;
}

interface SelectableTargetOption {
  key: string;
  label: string;
  engine: RelationalDbEngine;
  readOnly: boolean;
  connectionId?: string;
  sqliteFilePath?: string;
  defaultDb: string;
}

const targetOptions = computed<SelectableTargetOption[]>(() => {
  const relConns = props.connections
    .filter((c) => ENGINE_META[c.engine].isRelational)
    .map((c) => ({
      key: `conn:${c.id}`,
      label: `${c.name} (${ENGINE_META[c.engine].shortLabel})`,
      engine: toRelationalEngine(c.engine),
      readOnly: c.readOnly,
      connectionId: c.id,
      defaultDb: c.database ?? (c.engine === "sqlite" ? "main" : ""),
    }));
  const adhocs = props.adhocFiles.map((a) => ({
    key: a.key,
    label: `${a.fileName} (SQLite)`,
    engine: "sqlite" as const,
    readOnly: true,
    sqliteFilePath: a.filePath,
    defaultDb: "main",
  }));
  return [...relConns, ...adhocs];
});

const sourceSel = reactive<EndpointSelection>({
  targetKey: "",
  database: "",
  schema: "public",
});

const targetSel = reactive<EndpointSelection>({
  targetKey: "",
  database: "",
  schema: "public",
});

const comparing = ref(false);
const deploying = ref(false);

watch(
  () => comparing.value || deploying.value,
  (busy) => emit("loading-change", busy),
  { immediate: true },
);

onBeforeUnmount(() => {
  emit("loading-change", false);
});
const compareResult = ref<DataSyncCompareResult | null>(null);
const selectedTableName = ref<string | null>(null);
const tableOps = reactive<Record<string, DataSyncTableDeploySelection>>({});

const previewModal = reactive({
  open: false,
  sqlText: "",
});

const sourceOption = computed(
  () => targetOptions.value.find((o) => o.key === sourceSel.targetKey) ?? null,
);
const targetOption = computed(
  () => targetOptions.value.find((o) => o.key === targetSel.targetKey) ?? null,
);

const activeEngine = computed<RelationalDbEngine>(
  () => sourceOption.value?.engine ?? props.initialEngine ?? "postgres",
);

function buildEndpointRef(
  sel: EndpointSelection,
  opt: SelectableTargetOption | null,
): SchemaTargetRef {
  if (!opt) return {};
  return {
    connectionId: opt.connectionId ?? null,
    sqliteFilePath: opt.sqliteFilePath ?? null,
    database: sel.database.trim() || opt.defaultDb || null,
    schema:
      opt.engine === "postgres"
        ? sel.schema.trim() || "public"
        : opt.engine === "sqlite"
          ? "main"
          : sel.database.trim() || opt.defaultDb || null,
  };
}

function handleSourceChange(): void {
  const opt = sourceOption.value;
  if (!opt) return;
  sourceSel.database = opt.defaultDb;
  sourceSel.schema = opt.engine === "postgres" ? "public" : "main";
  if (!targetOption.value || targetOption.value.engine !== opt.engine) {
    const peer =
      targetOptions.value.find((o) => o.engine === opt.engine && o.key !== opt.key) ?? opt;
    targetSel.targetKey = peer.key;
    targetSel.database = peer.defaultDb;
    targetSel.schema = opt.engine === "postgres" ? "public" : "main";
  }
}

function swapEndpoints(): void {
  const tmp = { ...sourceSel };
  sourceSel.targetKey = targetSel.targetKey;
  sourceSel.database = targetSel.database;
  sourceSel.schema = targetSel.schema;
  targetSel.targetKey = tmp.targetKey;
  targetSel.database = tmp.database;
  targetSel.schema = tmp.schema;
}

const activeTableSummary = computed<DataSyncTableSummary | null>(
  () =>
    (compareResult.value?.tables ?? []).find((t) => t.tableName === selectedTableName.value) ??
    compareResult.value?.tables[0] ??
    null,
);

const activeSelections = computed<DataSyncTableDeploySelection[]>(() =>
  Object.values(tableOps).filter((s) => s.applyInserts || s.applyUpdates || s.applyDeletes),
);

async function runDataCompare(): Promise<void> {
  if (!sourceOption.value || !targetOption.value) {
    emit("notify", st("请选择同引擎的源与目标进行结构比对"), "warning");
    return;
  }
  if (sourceOption.value.engine !== targetOption.value.engine) {
    emit("notify", st("源与目标数据库引擎必须一致"), "warning");
    return;
  }
  comparing.value = true;
  try {
    const res = await props.schemaApi.compareDataSync({
      source: buildEndpointRef(sourceSel, sourceOption.value),
      target: buildEndpointRef(targetSel, targetOption.value),
      maxSampleDiffs: 50,
    });
    compareResult.value = res;
    for (const k of Object.keys(tableOps)) delete tableOps[k];
    for (const tbl of res.tables) {
      tableOps[tbl.tableName] = {
        tableName: tbl.tableName,
        sourceSchema: tbl.sourceSchema ?? null,
        targetSchema: tbl.targetSchema ?? null,
        applyInserts: tbl.hasPrimaryKey && tbl.insertCount > 0,
        applyUpdates: tbl.hasPrimaryKey && tbl.updateCount > 0,
        applyDeletes: false,
      };
    }
    selectedTableName.value =
      res.tables.find((t) => t.insertCount + t.updateCount + t.deleteCount > 0)?.tableName ??
      res.tables[0]?.tableName ??
      null;
    emit("notify", st("数据比对完成"), "success");
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("数据比对失败")), "error");
  } finally {
    comparing.value = false;
  }
}

async function previewDeploySql(): Promise<string | null> {
  if (activeSelections.value.length === 0) {
    emit("notify", st("请至少勾选一项表数据同步动作"), "warning");
    return null;
  }
  try {
    const res = await props.schemaApi.deployDataSync({
      source: buildEndpointRef(sourceSel, sourceOption.value),
      target: buildEndpointRef(targetSel, targetOption.value),
      selections: activeSelections.value,
      previewOnly: true,
    });
    const text = res.sqlStatements.join(";\n");
    previewModal.sqlText = text;
    return text;
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("数据同步执行失败")), "error");
    return null;
  }
}

async function openPreviewDialog(): Promise<void> {
  const sql = await previewDeploySql();
  if (sql !== null) {
    previewModal.open = true;
  }
}

async function executeDeploy(): Promise<void> {
  if (deploying.value || !targetOption.value) return;
  if (activeSelections.value.length === 0) {
    emit("notify", st("请至少勾选一项表数据同步动作"), "warning");
    return;
  }

  deploying.value = true;
  try {
    const preview = (await previewDeploySql()) || "BEGIN TRANSACTION; -- DATA SYNC; COMMIT;";
    const outcome = await runConfirmed({
      title: st("确认执行事务化数据同步"),
      targetLabel: targetOption.value.label,
      engineLabel: ENGINE_META[activeEngine.value].label,
      operationKindLabel: "DATA SYNC DML",
      previewText: preview,
      attempt: (confirmWrite) =>
        props.schemaApi.deployDataSync({
          source: buildEndpointRef(sourceSel, sourceOption.value),
          target: buildEndpointRef(targetSel, targetOption.value),
          selections: activeSelections.value,
          previewOnly: false,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    emit("notify", st("数据同步执行完成"), "success");
    emit("deployed");
    await runDataCompare();
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("数据同步执行失败")), "error");
  } finally {
    deploying.value = false;
  }
}

onMounted(() => {
  const initConnId = props.initialSource?.connectionId;
  const initOpt =
    (initConnId ? targetOptions.value.find((o) => o.connectionId === initConnId) : undefined) ??
    targetOptions.value[0];
  if (initOpt) {
    sourceSel.targetKey = initOpt.key;
    sourceSel.database = props.initialSource?.database ?? initOpt.defaultDb;
    sourceSel.schema = props.initialSource?.schema ?? "public";
    const peer =
      targetOptions.value.find((o) => o.engine === initOpt.engine && o.key !== initOpt.key) ??
      initOpt;
    targetSel.targetKey = peer.key;
    targetSel.database = peer.defaultDb;
    targetSel.schema = initOpt.engine === "postgres" ? "public" : "main";
  }
});
</script>

<template>
  <section class="ns-designer-pane" data-testid="data-sync-pane">
    <div class="ns-sync-header">
      <div class="ns-endpoint-pair">
        <div class="ns-endpoint-box">
          <span class="ns-endpoint-tag">{{ st("源端") }}</span>
          <select
            v-model="sourceSel.targetKey"
            class="db-compact-select"
            :aria-label="st('源端')"
            @change="handleSourceChange"
          >
            <option v-for="opt in targetOptions" :key="opt.key" :value="opt.key">
              {{ opt.label }}
            </option>
          </select>
          <input
            v-if="sourceOption?.engine !== 'sqlite'"
            v-model="sourceSel.database"
            type="text"
            class="db-compact-input db-mono"
            style="width: 112px"
            :placeholder="st('数据库名称')"
          />
          <input
            v-if="sourceOption?.engine === 'postgres'"
            v-model="sourceSel.schema"
            type="text"
            class="db-compact-input db-mono"
            style="width: 96px"
            :placeholder="st('模式名称')"
          />
        </div>

        <button
          type="button"
          class="db-icon-btn"
          :aria-label="st('交换源与目标')"
          @click="swapEndpoints"
        >
          <ArrowLeftRight :size="14" />
        </button>

        <div class="ns-endpoint-box">
          <span class="ns-endpoint-tag">{{ st("目标端") }}</span>
          <select
            v-model="targetSel.targetKey"
            class="db-compact-select"
            :aria-label="st('目标端')"
          >
            <option
              v-for="opt in targetOptions.filter(
                (o) => !sourceOption || o.engine === sourceOption.engine,
              )"
              :key="opt.key"
              :value="opt.key"
            >
              {{ opt.label }}
            </option>
          </select>
          <input
            v-if="targetOption?.engine !== 'sqlite'"
            v-model="targetSel.database"
            type="text"
            class="db-compact-input db-mono"
            style="width: 112px"
            :placeholder="st('数据库名称')"
          />
          <input
            v-if="targetOption?.engine === 'postgres'"
            v-model="targetSel.schema"
            type="text"
            class="db-compact-input db-mono"
            style="width: 96px"
            :placeholder="st('模式名称')"
          />
        </div>
      </div>

      <div class="db-actionbar-right">
        <button
          type="button"
          class="button primary db-toolbar-btn"
          :disabled="comparing"
          @click="runDataCompare"
        >
          <GitCompareArrows :size="14" />
          <span>{{ st("开始数据比对") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="activeSelections.length === 0"
          @click="openPreviewDialog"
        >
          <Eye :size="14" />
          <span>{{ st("预览部署SQL") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="deploying || Boolean(targetOption?.readOnly) || activeSelections.length === 0"
          @click="executeDeploy"
        >
          <Play :size="14" />
          <span>{{ st("执行数据同步") }}</span>
        </button>
      </div>
    </div>

    <div v-if="!compareResult" class="db-pane-placeholder">
      {{ st("请选择左表查看单元格级数据差异") }}
    </div>

    <div v-else class="ns-split-horizontal">
      <!-- 左侧每张表相同/待插入/待更新/待删除统计与操作勾选 -->
      <div class="ns-grid-scroll" style="flex: 1 1 52%; border-right: 1px solid var(--border)">
        <table class="ns-data-table">
          <thead>
            <tr>
              <th>{{ st("表名与主键") }}</th>
              <th class="db-tabular">{{ st("相同行数") }}</th>
              <th class="db-tabular">{{ st("待插入") }}</th>
              <th class="db-tabular">{{ st("待更新") }}</th>
              <th class="db-tabular">{{ st("待删除行") }}</th>
              <th>{{ st("同步动作勾选") }}</th>
            </tr>
          </thead>
          <tbody>
            <tr
              v-for="tbl in compareResult.tables"
              :key="tbl.tableName"
              :class="{ 'is-selected': activeTableSummary?.tableName === tbl.tableName }"
              @click="selectedTableName = tbl.tableName"
            >
              <td>
                <div>
                  <strong class="db-mono">{{ tbl.tableName }}</strong>
                </div>
                <small v-if="tbl.hasPrimaryKey" class="db-muted-text db-mono">
                  PK: {{ tbl.primaryKeys.join(", ") }}
                </small>
                <small v-else class="db-muted-text">
                  {{ st("该表缺少主键无法安全按行比对") }}
                </small>
              </td>
              <td class="db-tabular">{{ tbl.sameCount }}</td>
              <td class="db-tabular">
                <span :class="{ 'ns-cell-diff-new': tbl.insertCount > 0 }">
                  +{{ tbl.insertCount }}
                </span>
              </td>
              <td class="db-tabular">
                <span v-if="tbl.updateCount > 0" class="db-pill" data-tone="warning">
                  ~{{ tbl.updateCount }}
                </span>
                <span v-else>0</span>
              </td>
              <td class="db-tabular">
                <span :class="{ 'ns-cell-diff-old': tbl.deleteCount > 0 }">
                  -{{ tbl.deleteCount }}
                </span>
              </td>
              <td @click.stop>
                <div v-if="tbl.hasPrimaryKey && tableOps[tbl.tableName]" class="db-actionbar-left">
                  <label class="ns-priv-check">
                    <input
                      v-model="tableOps[tbl.tableName]!.applyInserts"
                      type="checkbox"
                      :disabled="tbl.insertCount === 0"
                    />
                    <span>{{ st("插入新行") }}</span>
                  </label>
                  <label class="ns-priv-check">
                    <input
                      v-model="tableOps[tbl.tableName]!.applyUpdates"
                      type="checkbox"
                      :disabled="tbl.updateCount === 0"
                    />
                    <span>{{ st("更新差异行") }}</span>
                  </label>
                  <label class="ns-priv-check">
                    <input
                      v-model="tableOps[tbl.tableName]!.applyDeletes"
                      type="checkbox"
                      :disabled="tbl.deleteCount === 0"
                    />
                    <span>{{ st("删除多余行") }}</span>
                  </label>
                </div>
              </td>
            </tr>
          </tbody>
        </table>
      </div>

      <!-- 右侧单元格级新旧值高亮对比 -->
      <div class="ns-right-detail" style="flex: 1 1 48%">
        <div class="db-resultset-bar">
          <strong>
            {{ st("单元格级样本差异预览") }}
            <code v-if="activeTableSummary" class="db-mono">
              · {{ activeTableSummary.tableName }}
            </code>
          </strong>
        </div>

        <div
          v-if="!activeTableSummary || activeTableSummary.sampleDiffs.length === 0"
          class="db-pane-placeholder"
        >
          {{ st("当前表源与目标数据完全一致") }}
        </div>

        <div v-else class="ns-grid-scroll">
          <table class="ns-data-table">
            <thead>
              <tr>
                <th style="width: 92px">{{ st("操作类型") }}</th>
                <th style="width: 120px">{{ st("主键值") }}</th>
                <th>{{ st("字段新旧值对比") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="(diff, idx) in activeTableSummary.sampleDiffs"
                :key="`${diff.primaryKeyText}:${idx}`"
              >
                <td>
                  <span
                    class="db-pill"
                    :data-tone="
                      diff.op === 'insert' ? 'success' : diff.op === 'delete' ? 'danger' : 'warning'
                    "
                  >
                    {{ diff.op.toUpperCase() }}
                  </span>
                </td>
                <td class="db-mono">{{ diff.primaryKeyText }}</td>
                <td>
                  <div class="db-actionbar-left">
                    <template v-for="cell in diff.cells" :key="cell.column">
                      <span
                        v-if="cell.changed || diff.op !== 'update'"
                        class="db-stat-chip db-mono"
                      >
                        <strong>{{ cell.column }}:</strong>&nbsp;
                        <template v-if="diff.op === 'insert'">
                          <span class="ns-cell-diff-new">{{ cell.sourceValue ?? "NULL" }}</span>
                        </template>
                        <template v-else-if="diff.op === 'delete'">
                          <span class="ns-cell-diff-old">{{ cell.targetValue ?? "NULL" }}</span>
                        </template>
                        <template v-else>
                          <span class="ns-cell-diff-old">{{ cell.targetValue ?? "NULL" }}</span>
                          &nbsp;→&nbsp;
                          <span class="ns-cell-diff-new">{{ cell.sourceValue ?? "NULL" }}</span>
                        </template>
                      </span>
                    </template>
                  </div>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
    </div>

    <FormModal
      :open="previewModal.open"
      :maximizable="true"
      :show-reset="false"
      :title="st('预览部署SQL')"
      :confirm-text="st('关闭')"
      @cancel="previewModal.open = false"
      @confirm="previewModal.open = false"
    >
      <pre class="db-confirm-preview db-mono" style="max-height: 420px">{{
        previewModal.sqlText
      }}</pre>
    </FormModal>

    <SchemaLocalConfirmModal
      :state="promptState"
      :busy="deploying"
      @approve="approvePrompt"
      @cancel="cancelPrompt"
    />
  </section>
</template>
