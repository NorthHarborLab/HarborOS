<script setup lang="ts">
import { ArrowLeftRight, Copy, Download, GitCompareArrows, Play } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import SqlMonacoEditor from "../../components/SqlMonacoEditor.vue";
import { ENGINE_META } from "../../definitions/constants";
import type { AdhocSqliteEntry } from "../../definitions/types";
import { triggerTextFileDownload } from "../../helpers/exportAndGrid";
import { extractErrorMessage } from "../../helpers/writeConfirmation";
import SchemaLocalConfirmModal from "./SchemaLocalConfirmModal.vue";
import SqlMonacoDiffEditor from "./SqlMonacoDiffEditor.vue";
import type { SchemaApi } from "./schemaApi";
import { buildExportFileName, toRelationalEngine } from "./schemaHelpers";
import { st } from "./schemaLocale";
import type {
  RelationalDbEngine,
  RunConfirmedWriteFn,
  SchemaConnectionProfile,
  SchemaTargetRef,
  StructureDiffItem,
  StructureDiffStatus,
  StructureSyncCompareResult,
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

const options = reactive({
  includeTables: true,
  includeViews: true,
  includeRoutines: true,
  includeTriggers: true,
  includeDrops: false,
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
const compareResult = ref<StructureSyncCompareResult | null>(null);
const selectedIds = reactive<Record<string, boolean>>({});
const activeItemId = ref<string | null>(null);
const statusFilter = ref<"all" | StructureDiffStatus>("all");
const detailTab = ref<"diff" | "script">("diff");

const sourceOption = computed(
  () => targetOptions.value.find((o) => o.key === sourceSel.targetKey) ?? null,
);
const targetOption = computed(
  () => targetOptions.value.find((o) => o.key === targetSel.targetKey) ?? null,
);

const activeEngine = computed<RelationalDbEngine>(
  () => sourceOption.value?.engine ?? props.initialEngine ?? "postgres",
);
const monacoLang = computed(() => ENGINE_META[activeEngine.value].monacoLanguage);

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

function handleSourceTargetChange(): void {
  const opt = sourceOption.value;
  if (!opt) return;
  sourceSel.database = opt.defaultDb;
  sourceSel.schema = opt.engine === "postgres" ? "public" : "main";

  if (!targetOption.value || targetOption.value.engine !== opt.engine) {
    const sameEngineOther =
      targetOptions.value.find((o) => o.engine === opt.engine && o.key !== opt.key) ?? opt;
    targetSel.targetKey = sameEngineOther.key;
    targetSel.database = sameEngineOther.defaultDb;
    targetSel.schema = opt.engine === "postgres" ? "public" : "main";
  }
}

function swapEndpoints(): void {
  const tmpKey = sourceSel.targetKey;
  const tmpDb = sourceSel.database;
  const tmpSch = sourceSel.schema;
  sourceSel.targetKey = targetSel.targetKey;
  sourceSel.database = targetSel.database;
  sourceSel.schema = targetSel.schema;
  targetSel.targetKey = tmpKey;
  targetSel.database = tmpDb;
  targetSel.schema = tmpSch;
}

const filteredItems = computed<StructureDiffItem[]>(() => {
  const all = compareResult.value?.items ?? [];
  if (statusFilter.value === "all") return all;
  return all.filter((i) => i.status === statusFilter.value);
});

const activeDiffItem = computed<StructureDiffItem | null>(
  () =>
    filteredItems.value.find((i) => i.id === activeItemId.value) ?? filteredItems.value[0] ?? null,
);

const selectedMigrationStatements = computed<string[]>(() => {
  const res = compareResult.value;
  if (!res) return [];
  const checkedItems = res.items
    .filter((i) => i.status !== "identical" && selectedIds[i.id])
    .sort((a, b) => a.dependencyOrder - b.dependencyOrder);
  const perItemStmts = checkedItems.flatMap((i) => i.migrationSql);
  if (perItemStmts.length > 0) return perItemStmts;
  return checkedItems.length > 0 ? res.fullMigrationSql : [];
});

const migrationScriptText = computed(() =>
  selectedMigrationStatements.value
    .map((s) => (s.trim().endsWith(";") ? s.trim() : `${s.trim()};`))
    .join("\n\n"),
);

function selectAllDiffs(checked: boolean): void {
  for (const item of compareResult.value?.items ?? []) {
    if (item.status !== "identical") {
      selectedIds[item.id] = checked;
    }
  }
}

async function runCompare(): Promise<void> {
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
    const res = await props.schemaApi.compareStructureSync({
      source: buildEndpointRef(sourceSel, sourceOption.value),
      target: buildEndpointRef(targetSel, targetOption.value),
      ...options,
    });
    compareResult.value = res;
    for (const k of Object.keys(selectedIds)) delete selectedIds[k];
    for (const item of res.items) {
      selectedIds[item.id] = item.status === "create" || item.status === "alter";
    }
    activeItemId.value =
      res.items.find((i) => i.status !== "identical")?.id ?? res.items[0]?.id ?? null;
    emit("notify", st("结构比对完成"), "success");
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("结构比对失败")), "error");
  } finally {
    comparing.value = false;
  }
}

async function deploySelected(): Promise<void> {
  if (deploying.value || !targetOption.value) return;
  const stmts = selectedMigrationStatements.value;
  if (stmts.length === 0) {
    emit("notify", st("请至少勾选一项需要部署的结构变更"), "warning");
    return;
  }

  deploying.value = true;
  try {
    const targetRef = buildEndpointRef(targetSel, targetOption.value);
    const chosenIds = Object.entries(selectedIds)
      .filter(([, v]) => v)
      .map(([id]) => id);

    const outcome = await runConfirmed({
      title: st("确认部署结构同步脚本"),
      targetLabel: targetOption.value.label,
      engineLabel: ENGINE_META[activeEngine.value].label,
      operationKindLabel: "STRUCTURE SYNC DDL",
      previewText: migrationScriptText.value,
      attempt: (confirmWrite) =>
        props.schemaApi.deployStructureSync({
          source: buildEndpointRef(sourceSel, sourceOption.value),
          target: targetRef,
          selectedItemIds: chosenIds,
          sqlStatements: stmts,
          previewOnly: false,
          confirmWrite,
        }),
    });
    if (!outcome.confirmed) return;
    emit("notify", st("结构同步部署成功"), "success");
    emit("deployed");
    await runCompare();
  } catch (error) {
    emit("notify", extractErrorMessage(error, st("结构同步部署失败")), "error");
  } finally {
    deploying.value = false;
  }
}

function exportMigrationSql(): void {
  if (!migrationScriptText.value.trim()) {
    emit("notify", st("请至少勾选一项需要部署的结构变更"), "warning");
    return;
  }
  const fileName = buildExportFileName("structure_sync_migration", "sql");
  triggerTextFileDownload(migrationScriptText.value, fileName, "application/sql;charset=utf-8");
  emit("notify", st("已导出结构迁移脚本"), "success");
}

async function copyMigrationSql(): Promise<void> {
  try {
    await props.schemaApi.copyText(migrationScriptText.value);
    emit("notify", st("已复制SQL语句"), "success");
  } catch {
    emit("notify", st("复制SQL失败"), "error");
  }
}

function statusTone(status: StructureDiffStatus): "success" | "warning" | "danger" | "neutral" {
  switch (status) {
    case "create":
      return "success";
    case "alter":
      return "warning";
    case "drop":
      return "danger";
    default:
      return "neutral";
  }
}

function statusLabel(status: StructureDiffStatus): string {
  switch (status) {
    case "create":
      return st("待新建");
    case "alter":
      return st("待修改");
    case "drop":
      return st("待删除");
    default:
      return st("完全一致");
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
  <section class="ns-designer-pane" data-testid="structure-sync-pane">
    <!-- 源 ↔ 目标选择器与操作顶栏 -->
    <div class="ns-sync-header">
      <div class="ns-endpoint-pair">
        <div class="ns-endpoint-box">
          <span class="ns-endpoint-tag">{{ st("源端") }}</span>
          <select
            v-model="sourceSel.targetKey"
            class="db-compact-select"
            :aria-label="st('源端')"
            @change="handleSourceTargetChange"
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
          @click="runCompare"
        >
          <GitCompareArrows :size="14" />
          <span>{{ st("开始结构比对") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="
            deploying || Boolean(targetOption?.readOnly) || selectedMigrationStatements.length === 0
          "
          @click="deploySelected"
        >
          <Play :size="14" />
          <span>{{ st("部署选中变更") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="selectedMigrationStatements.length === 0"
          @click="exportMigrationSql"
        >
          <Download :size="14" />
          <span>{{ st("导出迁移SQL") }}</span>
        </button>
      </div>
    </div>

    <!-- 比对过滤开关与差异分类汇总 -->
    <div class="db-pane-actionbar">
      <div class="db-actionbar-left">
        <label class="ns-priv-check">
          <input v-model="options.includeTables" type="checkbox" />
          <span>{{ st("包含表与约束") }}</span>
        </label>
        <label class="ns-priv-check">
          <input v-model="options.includeViews" type="checkbox" />
          <span>{{ st("包含视图") }}</span>
        </label>
        <label class="ns-priv-check">
          <input v-model="options.includeRoutines" type="checkbox" />
          <span>{{ st("包含函数与过程") }}</span>
        </label>
        <label class="ns-priv-check">
          <input v-model="options.includeTriggers" type="checkbox" />
          <span>{{ st("包含触发器") }}</span>
        </label>
        <label class="ns-priv-check">
          <input v-model="options.includeDrops" type="checkbox" />
          <span>{{ st("包含目标端多余对象删除 (DROP)") }}</span>
        </label>
      </div>

      <div v-if="compareResult" class="db-segmented">
        <button
          type="button"
          class="db-segment-btn db-tabular"
          :class="{ 'is-active': statusFilter === 'all' }"
          @click="statusFilter = 'all'"
        >
          {{ st("全部差异") }} ({{ compareResult.items.length }})
        </button>
        <button
          type="button"
          class="db-segment-btn db-tabular"
          :class="{ 'is-active': statusFilter === 'create' }"
          @click="statusFilter = 'create'"
        >
          + {{ st("待新建") }} ({{ compareResult.summary.createCount }})
        </button>
        <button
          type="button"
          class="db-segment-btn db-tabular"
          :class="{ 'is-active': statusFilter === 'alter' }"
          @click="statusFilter = 'alter'"
        >
          ~ {{ st("待修改") }} ({{ compareResult.summary.alterCount }})
        </button>
        <button
          type="button"
          class="db-segment-btn db-tabular"
          :class="{ 'is-active': statusFilter === 'drop' }"
          @click="statusFilter = 'drop'"
        >
          - {{ st("待删除") }} ({{ compareResult.summary.dropCount }})
        </button>
        <button
          type="button"
          class="db-segment-btn db-tabular"
          :class="{ 'is-active': statusFilter === 'identical' }"
          @click="statusFilter = 'identical'"
        >
          = {{ st("完全一致") }} ({{ compareResult.summary.identicalCount }})
        </button>
      </div>
    </div>

    <div v-if="!compareResult" class="db-pane-placeholder">
      {{ st("请选择同引擎的源与目标进行结构比对") }}
    </div>

    <div v-else class="ns-split-horizontal">
      <!-- 左侧差异对象清单 -->
      <div class="ns-left-rail" style="width: 310px">
        <div class="db-redis-collection-bar">
          <button type="button" class="table-row-action" @click="selectAllDiffs(true)">
            {{ st("全选变更项") }}
          </button>
          <button type="button" class="table-row-action" @click="selectAllDiffs(false)">
            {{ st("取消全选") }}
          </button>
        </div>

        <div class="db-tree-scroll">
          <div
            v-for="item in filteredItems"
            :key="item.id"
            class="ns-tree-row ns-indent-1"
            :class="{ 'is-selected': activeDiffItem?.id === item.id }"
            @click="activeItemId = item.id"
          >
            <input
              v-if="item.status !== 'identical'"
              v-model="selectedIds[item.id]"
              type="checkbox"
              @click.stop
            />
            <span class="db-pill" :data-tone="statusTone(item.status)">
              {{ statusLabel(item.status) }}
            </span>
            <span class="ns-tree-label db-mono">
              {{ item.schema ? `${item.schema}.` : "" }}{{ item.objectName }}
            </span>
            <span class="ns-tree-meta">{{ item.objectKind }}</span>
          </div>
        </div>
      </div>

      <!-- 右侧 Monaco DiffEditor 并排 DDL 差异 & 拓扑排序迁移脚本 -->
      <div class="ns-right-detail">
        <div class="ns-subtab-bar">
          <button
            type="button"
            class="ns-subtab-btn"
            :class="{ 'is-active': detailTab === 'diff' }"
            @click="detailTab = 'diff'"
          >
            {{ st("并排DDL差异对比") }}
          </button>
          <button
            type="button"
            class="ns-subtab-btn db-tabular"
            :class="{ 'is-active': detailTab === 'script' }"
            @click="detailTab = 'script'"
          >
            {{ st("拓扑排序迁移脚本") }} ({{ selectedMigrationStatements.length }})
          </button>
        </div>

        <div v-if="detailTab === 'diff'" class="ns-split-vertical">
          <div class="db-ddl-toolbar">
            <span class="db-mono">{{ st("目标端DDL") }} (Original)</span>
            <span class="db-mono">{{ st("源端DDL") }} (Modified)</span>
          </div>
          <div style="flex: 1; min-height: 0">
            <SqlMonacoDiffEditor
              :original-value="activeDiffItem?.targetDdl ?? ''"
              :modified-value="activeDiffItem?.sourceDdl ?? ''"
              :language="monacoLang"
              :side-by-side="true"
            />
          </div>
        </div>

        <div v-else class="ns-split-vertical">
          <div class="db-ddl-toolbar">
            <span class="db-muted-text">{{ st("拓扑排序迁移脚本") }}</span>
            <button type="button" class="button db-toolbar-btn" @click="copyMigrationSql">
              <Copy :size="14" />
              <span>{{ st("复制SQL") }}</span>
            </button>
          </div>
          <div style="flex: 1; min-height: 0">
            <SqlMonacoEditor
              :model-value="migrationScriptText"
              :language="monacoLang"
              :read-only="true"
            />
          </div>
        </div>
      </div>
    </div>

    <SchemaLocalConfirmModal
      :state="promptState"
      :busy="deploying"
      @approve="approvePrompt"
      @cancel="cancelPrompt"
    />
  </section>
</template>
