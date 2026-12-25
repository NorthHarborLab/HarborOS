<script setup lang="ts">
import { t } from "../locale";
import {
  Activity,
  BookmarkPlus,
  ChevronDown,
  ChevronRight,
  Database,
  Eye,
  FileCode2,
  FileSpreadsheet,
  FolderKanban,
  HardDrive,
  Info,
  Pencil,
  Search,
  Table2,
  Trash2,
  X,
} from "lucide-vue-next";
import { computed, reactive, ref } from "vue";
import { ENGINE_META } from "../definitions/constants";
import type {
  ActiveDbTarget,
  AdhocSqliteEntry,
  DesktopDbConnection,
  DesktopDbConnectionTestResult,
  DesktopDbObjectItem,
  TargetObjectTreeState,
} from "../definitions/types";
import { formatByteSize } from "../helpers/intentAndPaths";

const props = defineProps<{
  connections: DesktopDbConnection[];
  adhocFiles: AdhocSqliteEntry[];
  activeTargetKey: string | null;
  objectTrees: Record<string, TargetObjectTreeState>;
  testResults: Record<string, DesktopDbConnectionTestResult>;
  testingIds: Record<string, boolean>;
  canManage: boolean;
  canQuery: boolean;
}>();

const emit = defineEmits<{
  "select-connection": [conn: DesktopDbConnection];
  "test-connection": [conn: DesktopDbConnection];
  "edit-connection": [conn: DesktopDbConnection];
  "delete-connection": [conn: DesktopDbConnection];
  "select-adhoc": [entry: AdhocSqliteEntry];
  "save-adhoc": [entry: AdhocSqliteEntry];
  "remove-adhoc": [key: string];
  "reload-objects": [target: ActiveDbTarget];
  "browse-table": [payload: { target: ActiveDbTarget; item: DesktopDbObjectItem }];
  "describe-table": [payload: { target: ActiveDbTarget; item: DesktopDbObjectItem }];
  "generate-select": [payload: { target: ActiveDbTarget; item: DesktopDbObjectItem }];
}>();

const filterText = ref("");
const expandedTargets = reactive<Record<string, boolean>>({});
const expandedSchemas = reactive<Record<string, boolean>>({});

function isTargetExpanded(key: string): boolean {
  if (expandedTargets[key] !== undefined) {
    return Boolean(expandedTargets[key]);
  }
  return props.activeTargetKey === key;
}

function toggleTargetExpand(key: string): void {
  expandedTargets[key] = !isTargetExpanded(key);
}

function setTargetExpanded(key: string, value: boolean): void {
  expandedTargets[key] = value;
}

defineExpose({ setTargetExpanded });

const normalizedFilter = computed(() => filterText.value.trim().toLowerCase());

function filterObjectItems(items: readonly DesktopDbObjectItem[]): DesktopDbObjectItem[] {
  const kw = normalizedFilter.value;
  if (!kw) return [...items];
  return items.filter(
    (obj) =>
      obj.name.toLowerCase().includes(kw) ||
      (obj.schema?.toLowerCase().includes(kw) ?? false) ||
      obj.kind.toLowerCase().includes(kw),
  );
}

const filteredConnections = computed(() => {
  const kw = normalizedFilter.value;
  if (!kw) return props.connections;
  return props.connections.filter((conn) => {
    const key = `conn:${conn.id}`;
    const tree = props.objectTrees[key];
    const hasMatchingObj = tree ? filterObjectItems(tree.items).length > 0 : false;
    return (
      conn.name.toLowerCase().includes(kw) ||
      conn.engine.toLowerCase().includes(kw) ||
      (conn.host?.toLowerCase().includes(kw) ?? false) ||
      (conn.database?.toLowerCase().includes(kw) ?? false) ||
      hasMatchingObj
    );
  });
});

const filteredAdhocFiles = computed(() => {
  const kw = normalizedFilter.value;
  if (!kw) return props.adhocFiles;
  return props.adhocFiles.filter((entry) => {
    const tree = props.objectTrees[entry.key];
    const items = tree?.loaded ? tree.items : entry.initialTables;
    return entry.fileName.toLowerCase().includes(kw) || filterObjectItems(items).length > 0;
  });
});

function toConnectionTarget(conn: DesktopDbConnection): ActiveDbTarget {
  return {
    kind: "connection",
    key: `conn:${conn.id}`,
    connectionId: conn.id,
    name: conn.name,
    engine: conn.engine,
    readOnly: conn.readOnly,
    connection: conn,
  };
}

function toAdhocTarget(entry: AdhocSqliteEntry): ActiveDbTarget {
  return {
    kind: "adhoc-sqlite",
    key: entry.key,
    filePath: entry.filePath,
    fileName: entry.fileName,
    sizeBytes: entry.sizeBytes,
    writableByProcess: entry.writableByProcess,
    existingConnectionId: entry.existingConnectionId,
    engine: "sqlite",
    readOnly: true,
  };
}

function handleConnectionClick(conn: DesktopDbConnection): void {
  const key = `conn:${conn.id}`;
  if (props.activeTargetKey === key && ENGINE_META[conn.engine].isRelational) {
    toggleTargetExpand(key);
  } else {
    expandedTargets[key] = true;
  }
  emit("select-connection", conn);
}

function handleAdhocClick(entry: AdhocSqliteEntry): void {
  if (props.activeTargetKey === entry.key) {
    toggleTargetExpand(entry.key);
  } else {
    expandedTargets[entry.key] = true;
  }
  emit("select-adhoc", entry);
}

interface GroupedSchema {
  schemaName: string;
  schemaKey: string;
  items: DesktopDbObjectItem[];
}

function groupObjectsBySchema(
  targetKey: string,
  rawItems: readonly DesktopDbObjectItem[],
): GroupedSchema[] {
  const filtered = filterObjectItems(rawItems);
  const map = new Map<string, DesktopDbObjectItem[]>();
  for (const item of filtered) {
    const schemaName = item.schema?.trim() || "default";
    const list = map.get(schemaName);
    if (list) list.push(item);
    else map.set(schemaName, [item]);
  }
  return Array.from(map.entries()).map(([schemaName, items]) => ({
    schemaName,
    schemaKey: `${targetKey}::schema::${schemaName}`,
    items,
  }));
}

function isSchemaExpanded(schemaKey: string): boolean {
  if (expandedSchemas[schemaKey] !== undefined) {
    return Boolean(expandedSchemas[schemaKey]);
  }
  return true;
}

function toggleSchema(schemaKey: string): void {
  expandedSchemas[schemaKey] = !isSchemaExpanded(schemaKey);
}

function isBrowsableRelation(kind: string): boolean {
  const lower = kind.toLowerCase();
  return lower === "table" || lower === "view";
}

function objectKindLabel(kind: string): string {
  switch (kind.toLowerCase()) {
    case "table":
      return t("表");
    case "view":
      return t("视图");
    case "index":
      return t("索引");
    case "function":
      return t("函数");
    case "trigger":
      return t("触发器");
    default:
      return kind;
  }
}

function handlePrimaryObjectClick(target: ActiveDbTarget, item: DesktopDbObjectItem): void {
  if (isBrowsableRelation(item.kind)) {
    emit("browse-table", { target, item });
  } else {
    emit("generate-select", { target, item });
  }
}

function formatConnectionEndpoint(conn: DesktopDbConnection): string {
  if (conn.engine === "sqlite") {
    return t("SQLite 文件");
  }
  const hostPort = conn.port ? `${conn.host ?? "127.0.0.1"}:${conn.port}` : (conn.host ?? "");
  if (conn.engine === "redis") {
    return `${hostPort} / db${conn.redisDatabase ?? 0}`;
  }
  return conn.database ? `${hostPort} / ${conn.database}` : hostPort;
}
</script>

<template>
  <aside class="db-sidebar" :aria-label="t('数据库连接与对象树')">
    <div class="db-sidebar-search-wrap">
      <form role="search" class="db-composite-search" @submit.prevent>
        <Search :size="14" class="db-search-icon" />
        <input
          v-model="filterText"
          type="search"
          class="db-composite-input"
          :placeholder="t('搜索连接、Schema、表或视图…')"
          :aria-label="t('搜索连接或数据库对象')"
        />
        <button
          v-if="filterText"
          type="button"
          class="db-mini-icon-btn"
          :aria-label="t('清除过滤')"
          @click="filterText = ''"
        >
          <X :size="14" />
        </button>
      </form>
    </div>

    <div class="db-tree-scroll">
      <!-- 临时打开的 SQLite 文件区 -->
      <section
        v-if="filteredAdhocFiles.length > 0"
        class="db-tree-section"
        :aria-label="t('临时打开的 SQLite 文件')"
      >
        <header class="db-tree-section-header">
          <span>{{ t("临时 SQLite 文件") }}</span>
          <span class="db-count-pill db-tabular">{{ filteredAdhocFiles.length }}</span>
        </header>

        <div
          v-for="entry in filteredAdhocFiles"
          :key="entry.key"
          class="db-conn-block"
          data-testid="adhoc-sqlite-node"
        >
          <div
            class="db-conn-row"
            :class="{ 'is-active': activeTargetKey === entry.key }"
            @click="handleAdhocClick(entry)"
          >
            <span class="db-chevron">
              <ChevronDown v-if="isTargetExpanded(entry.key)" :size="14" />
              <ChevronRight v-else :size="14" />
            </span>
            <HardDrive :size="14" class="db-node-icon" />
            <div class="db-conn-meta">
              <div class="db-conn-title-line">
                <strong class="db-conn-title">{{ entry.fileName }}</strong>
                <span class="db-tag" data-tone="info">SQLite</span>
                <span class="db-tag" data-tone="warning">{{ t("只读") }}</span>
              </div>
              <small class="db-conn-sub db-mono db-tabular">
                {{ formatByteSize(entry.sizeBytes) }}
              </small>
            </div>
            <div class="db-node-actions" @click.stop>
              <button
                v-if="canManage && !entry.existingConnectionId"
                type="button"
                class="db-mini-icon-btn"
                :aria-label="t('保存为连接档案')"
                @click="emit('save-adhoc', entry)"
              >
                <BookmarkPlus :size="14" />
              </button>
              <button
                type="button"
                class="db-mini-icon-btn is-danger"
                :aria-label="t('从列表移除临时文件')"
                @click="emit('remove-adhoc', entry.key)"
              >
                <X :size="14" />
              </button>
            </div>
          </div>

          <!-- 临时 SQLite 展开对象列表 -->
          <div v-if="isTargetExpanded(entry.key)" class="db-objects-container">
            <template
              v-for="group in groupObjectsBySchema(
                entry.key,
                objectTrees[entry.key]?.loaded
                  ? (objectTrees[entry.key]?.items ?? [])
                  : entry.initialTables,
              )"
              :key="group.schemaKey"
            >
              <div class="db-schema-row" @click="toggleSchema(group.schemaKey)">
                <span class="db-chevron">
                  <ChevronDown v-if="isSchemaExpanded(group.schemaKey)" :size="14" />
                  <ChevronRight v-else :size="14" />
                </span>
                <FolderKanban :size="14" class="db-node-icon" />
                <span class="db-schema-name">{{ group.schemaName }}</span>
                <span class="db-count-pill db-tabular">{{ group.items.length }}</span>
              </div>

              <div v-if="isSchemaExpanded(group.schemaKey)" class="db-object-list">
                <div
                  v-for="item in group.items"
                  :key="`${item.kind}:${item.schema ?? ''}:${item.name}`"
                  class="db-object-row"
                  @click="handlePrimaryObjectClick(toAdhocTarget(entry), item)"
                >
                  <Eye v-if="item.kind === 'view'" :size="14" class="db-node-icon" />
                  <Table2 v-else :size="14" class="db-node-icon" />
                  <span class="db-object-name">
                    {{ item.name }}
                  </span>
                  <span class="db-kind-tag">{{ objectKindLabel(item.kind) }}</span>
                  <span v-if="item.estimatedRows !== null" class="db-est-rows db-tabular">
                    {{ item.estimatedRows }}
                  </span>
                  <div class="db-node-actions" @click.stop>
                    <button
                      v-if="isBrowsableRelation(item.kind)"
                      type="button"
                      class="db-mini-icon-btn"
                      :aria-label="t('浏览表数据')"
                      @click="emit('browse-table', { target: toAdhocTarget(entry), item })"
                    >
                      <FileSpreadsheet :size="14" />
                    </button>
                    <button
                      v-if="isBrowsableRelation(item.kind)"
                      type="button"
                      class="db-mini-icon-btn"
                      :aria-label="t('查看列、主键、索引与建表 DDL')"
                      @click="emit('describe-table', { target: toAdhocTarget(entry), item })"
                    >
                      <Info :size="14" />
                    </button>
                    <button
                      type="button"
                      class="db-mini-icon-btn"
                      :disabled="!canQuery"
                      :aria-label="t('生成 SELECT 查询语句')"
                      @click="emit('generate-select', { target: toAdhocTarget(entry), item })"
                    >
                      <FileCode2 :size="14" />
                    </button>
                  </div>
                </div>
              </div>
            </template>

            <div
              v-if="
                (objectTrees[entry.key]?.loaded
                  ? (objectTrees[entry.key]?.items.length ?? 0)
                  : entry.initialTables.length) === 0
              "
              class="db-tree-empty-hint"
            >
              {{ t("该 SQLite 文件暂无用户表或视图") }}
            </div>
          </div>
        </div>
      </section>

      <!-- 已保存连接档案区 -->
      <section class="db-tree-section" :aria-label="t('已保存连接档案')">
        <header class="db-tree-section-header">
          <span>{{ t("已保存连接") }}</span>
          <span class="db-count-pill db-tabular">{{ filteredConnections.length }}</span>
        </header>

        <div v-if="filteredConnections.length === 0" class="db-sidebar-empty">
          <p v-if="connections.length === 0">
            {{ t("尚未配置数据库连接档案。可点击顶部“新建连接”或“打开 SQLite 文件”。") }}
          </p>
          <p v-else>{{ t("没有匹配搜索条件的连接或表对象。") }}</p>
        </div>

        <div
          v-for="conn in filteredConnections"
          :key="conn.id"
          class="db-conn-block"
          data-testid="saved-connection-node"
        >
          <div
            class="db-conn-row"
            :class="{ 'is-active': activeTargetKey === `conn:${conn.id}` }"
            @click="handleConnectionClick(conn)"
          >
            <span v-if="ENGINE_META[conn.engine].isRelational" class="db-chevron">
              <ChevronDown v-if="isTargetExpanded(`conn:${conn.id}`)" :size="14" />
              <ChevronRight v-else :size="14" />
            </span>
            <span v-else class="db-chevron" />

            <Database :size="14" class="db-node-icon" />
            <div class="db-conn-meta">
              <div class="db-conn-title-line">
                <strong class="db-conn-title">{{ conn.name }}</strong>
                <span class="db-tag" data-tone="info">
                  {{ ENGINE_META[conn.engine].shortLabel }}
                </span>
                <span v-if="conn.readOnly" class="db-tag" data-tone="warning">{{ t("只读") }}</span>
              </div>
              <small class="db-conn-sub db-mono db-tabular">
                {{ formatConnectionEndpoint(conn) }}
              </small>
              <small
                v-if="testResults[conn.id]"
                class="db-test-status db-tabular"
                :data-ok="testResults[conn.id]?.reachable ? 'true' : 'false'"
              >
                {{
                  testResults[conn.id]?.reachable
                    ? t(
                        `连通 (${testResults[conn.id]?.latencyMs ?? 1} ms${testResults[conn.id]?.serverVersion ? ` · ${testResults[conn.id]?.serverVersion}` : ""})`,
                        `Connected (${testResults[conn.id]?.latencyMs ?? 1} ms${testResults[conn.id]?.serverVersion ? ` · ${testResults[conn.id]?.serverVersion}` : ""})`,
                      )
                    : t(
                        `不可达 ${testResults[conn.id]?.message || "连接失败"}`,
                        `Unreachable ${testResults[conn.id]?.message || "Connection failed"}`,
                      )
                }}
              </small>
            </div>

            <div class="db-node-actions" @click.stop>
              <button
                type="button"
                class="db-mini-icon-btn"
                :disabled="Boolean(testingIds[conn.id])"
                :aria-label="t('测试连接连通性与延迟')"
                @click="emit('test-connection', conn)"
              >
                <Activity :size="14" />
              </button>
              <button
                v-if="canManage"
                type="button"
                class="db-mini-icon-btn"
                :aria-label="t('编辑连接档案')"
                @click="emit('edit-connection', conn)"
              >
                <Pencil :size="14" />
              </button>
              <button
                v-if="canManage"
                type="button"
                class="db-mini-icon-btn is-danger"
                :aria-label="t('删除连接档案')"
                @click="emit('delete-connection', conn)"
              >
                <Trash2 :size="14" />
              </button>
            </div>
          </div>

          <!-- 关系型连接展开 Schema 与对象树 -->
          <div
            v-if="ENGINE_META[conn.engine].isRelational && isTargetExpanded(`conn:${conn.id}`)"
            class="db-objects-container"
          >
            <div v-if="objectTrees[`conn:${conn.id}`]?.loading" class="db-tree-empty-hint">
              {{ t("正在读取 Schema 与对象树…") }}
            </div>
            <div
              v-else-if="objectTrees[`conn:${conn.id}`]?.error"
              class="db-tree-error-box"
              role="alert"
            >
              <span>{{ objectTrees[`conn:${conn.id}`]?.error }}</span>
              <button
                type="button"
                class="table-row-action"
                @click="emit('reload-objects', toConnectionTarget(conn))"
              >
                {{ t("重试") }}
              </button>
            </div>
            <template v-else-if="objectTrees[`conn:${conn.id}`]?.loaded">
              <template
                v-for="group in groupObjectsBySchema(
                  `conn:${conn.id}`,
                  objectTrees[`conn:${conn.id}`]?.items ?? [],
                )"
                :key="group.schemaKey"
              >
                <div class="db-schema-row" @click="toggleSchema(group.schemaKey)">
                  <span class="db-chevron">
                    <ChevronDown v-if="isSchemaExpanded(group.schemaKey)" :size="14" />
                    <ChevronRight v-else :size="14" />
                  </span>
                  <FolderKanban :size="14" class="db-node-icon" />
                  <span class="db-schema-name">{{ group.schemaName }}</span>
                  <span class="db-count-pill db-tabular">{{ group.items.length }}</span>
                </div>

                <div v-if="isSchemaExpanded(group.schemaKey)" class="db-object-list">
                  <div
                    v-for="item in group.items"
                    :key="`${item.kind}:${item.schema ?? ''}:${item.name}`"
                    class="db-object-row"
                    @click="handlePrimaryObjectClick(toConnectionTarget(conn), item)"
                  >
                    <Eye v-if="item.kind === 'view'" :size="14" class="db-node-icon" />
                    <Table2 v-else :size="14" class="db-node-icon" />
                    <span class="db-object-name">
                      {{ item.name }}
                    </span>
                    <span class="db-kind-tag">{{ objectKindLabel(item.kind) }}</span>
                    <span v-if="item.estimatedRows !== null" class="db-est-rows db-tabular">
                      {{ item.estimatedRows }}
                    </span>

                    <div class="db-node-actions" @click.stop>
                      <button
                        v-if="isBrowsableRelation(item.kind)"
                        type="button"
                        class="db-mini-icon-btn"
                        :aria-label="t('浏览表数据')"
                        @click="emit('browse-table', { target: toConnectionTarget(conn), item })"
                      >
                        <FileSpreadsheet :size="14" />
                      </button>
                      <button
                        v-if="isBrowsableRelation(item.kind)"
                        type="button"
                        class="db-mini-icon-btn"
                        :aria-label="t('查看表结构（列/主键/索引/DDL）')"
                        @click="emit('describe-table', { target: toConnectionTarget(conn), item })"
                      >
                        <Info :size="14" />
                      </button>
                      <button
                        type="button"
                        class="db-mini-icon-btn"
                        :disabled="!canQuery"
                        :aria-label="t('生成 SELECT 语句')"
                        @click="emit('generate-select', { target: toConnectionTarget(conn), item })"
                      >
                        <FileCode2 :size="14" />
                      </button>
                    </div>
                  </div>
                </div>
              </template>

              <div
                v-if="(objectTrees[`conn:${conn.id}`]?.items.length ?? 0) === 0"
                class="db-tree-empty-hint"
              >
                {{ t("当前数据库暂无表、视图或可列举对象") }}
              </div>
            </template>
          </div>
        </div>
      </section>
    </div>
  </aside>
</template>
