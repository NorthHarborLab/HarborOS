<script setup lang="ts">
import { t } from "../locale";
import {
  AlertTriangle,
  ChevronRight,
  Database,
  FileCode2,
  FolderOpen,
  KeyRound,
  Lock,
  Plus,
  RefreshCw,
  ShieldAlert,
  Terminal,
  Unlock,
} from "lucide-vue-next";
import { computed } from "vue";
import { ENGINE_META, ENV_COLOR_OPTIONS } from "../definitions/constants";
import type { ActiveDbTarget, DbEnvColor, RedisWorkspaceTabMode } from "../definitions/types";
import { normalizeConnectionEnvColor } from "../helpers/connectionForm";

const props = withDefaults(
  defineProps<{
    activeTarget: ActiveDbTarget | null;
    activeDatabase?: string | null;
    activeSchema?: string | null;
    canQuery: boolean;
    canWrite: boolean;
    canManage: boolean;
    refreshBusy: boolean;
    redisTabMode: RedisWorkspaceTabMode;
  }>(),
  {
    activeDatabase: null,
    activeSchema: null,
  },
);

const emit = defineEmits<{
  "open-create-connection": [];
  "open-adhoc-sqlite": [];
  "new-sql-tab": [];
  "update:redis-tab-mode": [mode: RedisWorkspaceTabMode];
  refresh: [];
}>();

const engineLabel = computed(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].label : "",
);

const isRelationalActive = computed(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].isRelational : false,
);

const isTargetEffectivelyReadOnly = computed(() => {
  if (!props.activeTarget) return true;
  if (props.activeTarget.kind === "adhoc-sqlite") return true;
  return props.activeTarget.readOnly || !props.canWrite;
});

const activeEnvColor = computed<DbEnvColor>(() => {
  if (props.activeTarget?.kind !== "connection") return "none";
  return normalizeConnectionEnvColor(props.activeTarget.connection.envColor);
});

const activeEnvMeta = computed(() => {
  const found = ENV_COLOR_OPTIONS.find((item) => item.value === activeEnvColor.value);
  return found ?? ENV_COLOR_OPTIONS[0];
});

const activeEnvWarningTitle = computed(() => {
  if (activeEnvColor.value === "prod") {
    return t("生产环境连接：所有写入与 DDL 操作将影响线上数据，请谨慎核对");
  }
  if (activeEnvColor.value === "staging") {
    return t("预发环境连接：执行结构或数据变更前请确认影响范围");
  }
  return activeEnvMeta.value.badgeLabel;
});

const statusBadgeText = computed(() => {
  if (!props.activeTarget) return "";
  if (props.activeTarget.kind === "adhoc-sqlite") return t("临时只读");
  if (props.activeTarget.readOnly) return t("只读保护");
  if (!props.canWrite) return t("只读");
  return t("受控读写");
});

const activeDisplayName = computed(() => {
  if (!props.activeTarget) return t("未选择目标连接");
  return props.activeTarget.kind === "connection"
    ? props.activeTarget.name
    : props.activeTarget.fileName;
});

const breadcrumbSegments = computed<string[]>(() => {
  if (!props.activeTarget) return [];
  if (props.activeTarget.engine === "redis") {
    const dbIdx =
      props.activeTarget.kind === "connection"
        ? (props.activeTarget.connection.redisDatabase ?? 0)
        : 0;
    return [`db${dbIdx}`];
  }
  const segs: string[] = [];
  const db =
    props.activeDatabase ||
    (props.activeTarget.kind === "connection" ? props.activeTarget.connection.database : "main") ||
    null;
  if (db) {
    segs.push(db);
  }
  if (props.activeTarget.engine === "postgres" && props.activeSchema && props.activeSchema !== db) {
    segs.push(props.activeSchema);
  }
  return segs;
});
</script>

<template>
  <header
    class="db-toolbar"
    role="toolbar"
    :data-env="activeEnvColor"
    :aria-label="t('Harbor DB 顶部工具栏')"
  >
    <div class="db-toolbar-group db-min-w-0">
      <div class="db-active-indicator" data-testid="active-target-indicator">
        <Database :size="14" class="db-muted-icon" />
        <strong class="db-active-name">{{ activeDisplayName }}</strong>

        <template v-for="(seg, idx) in breadcrumbSegments" :key="`${idx}:${seg}`">
          <ChevronRight :size="14" class="db-breadcrumb-sep" aria-hidden="true" />
          <span class="db-breadcrumb-seg db-mono">{{ seg }}</span>
        </template>

        <span
          v-if="activeTarget && activeEnvColor !== 'none'"
          class="db-pill"
          :data-tone="activeEnvMeta.tone"
          :title="activeEnvWarningTitle"
          data-testid="active-env-badge"
        >
          <ShieldAlert v-if="activeEnvColor === 'prod'" :size="14" />
          <AlertTriangle v-else-if="activeEnvColor === 'staging'" :size="14" />
          <span>{{ activeEnvMeta.badgeLabel }}</span>
        </span>
        <span
          v-if="activeTarget"
          class="db-pill"
          :data-engine="activeTarget.engine"
          data-tone="info"
        >
          {{ engineLabel }}
        </span>
        <span
          v-if="activeTarget"
          class="db-pill"
          :data-tone="isTargetEffectivelyReadOnly ? 'warning' : 'success'"
        >
          <Lock v-if="isTargetEffectivelyReadOnly" :size="14" />
          <Unlock v-else :size="14" />
          <span>{{ statusBadgeText }}</span>
        </span>
      </div>
    </div>

    <div class="db-toolbar-group">
      <div
        v-if="activeTarget?.engine === 'redis'"
        class="db-segmented"
        role="tablist"
        :aria-label="t('Redis 视图切换')"
      >
        <button
          type="button"
          role="tab"
          class="db-segment-btn"
          :class="{ 'is-active': redisTabMode === 'keys' }"
          :aria-selected="redisTabMode === 'keys'"
          @click="emit('update:redis-tab-mode', 'keys')"
        >
          <KeyRound :size="14" />
          <span>{{ t("键值浏览") }}</span>
        </button>
        <button
          type="button"
          role="tab"
          class="db-segment-btn"
          :class="{ 'is-active': redisTabMode === 'console' }"
          :aria-selected="redisTabMode === 'console'"
          @click="emit('update:redis-tab-mode', 'console')"
        >
          <Terminal :size="14" />
          <span>{{ t("Redis 控制台") }}</span>
        </button>
      </div>

      <button
        type="button"
        class="button db-toolbar-btn primary"
        :disabled="!canManage"
        :aria-description="canManage ? t('新建数据库连接档案') : t('无法管理连接档案')"
        data-testid="btn-new-connection"
        @click="emit('open-create-connection')"
      >
        <Plus :size="14" />
        <span>{{ t("新建连接") }}</span>
      </button>

      <button
        type="button"
        class="button db-toolbar-btn"
        :aria-description="t('使用系统文件选择器授权并只读打开 SQLite 文件')"
        data-testid="btn-open-sqlite"
        @click="emit('open-adhoc-sqlite')"
      >
        <FolderOpen :size="14" />
        <span>{{ t("打开 SQLite") }}</span>
      </button>

      <button
        type="button"
        class="button db-toolbar-btn"
        :disabled="!isRelationalActive || (!canQuery && !canWrite)"
        :title="
          !isRelationalActive
            ? t('请先在左侧选择关系型连接或打开 SQLite 文件')
            : t('为当前连接新建 SQL 查询工作标签')
        "
        data-testid="btn-new-sql-tab"
        @click="emit('new-sql-tab')"
      >
        <FileCode2 :size="14" />
        <span>{{ t("新建查询") }}</span>
      </button>

      <button
        type="button"
        class="button db-toolbar-btn"
        :disabled="refreshBusy"
        :aria-description="t('刷新连接列表与当前连接对象/键空间')"
        data-testid="btn-refresh-all"
        @click="emit('refresh')"
      >
        <RefreshCw :size="14" :class="{ 'db-spin': refreshBusy }" />
        <span>{{ t("刷新") }}</span>
      </button>
    </div>
  </header>
</template>
