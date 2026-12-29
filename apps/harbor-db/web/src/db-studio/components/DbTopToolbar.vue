<script setup lang="ts">
import { t } from "../locale";
import {
  Activity,
  AlertTriangle,
  ArrowLeftRight,
  BookmarkPlus,
  Database,
  FileCode2,
  FolderOpen,
  GitCompareArrows,
  KeyRound,
  Lock,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  RefreshCw,
  ShieldAlert,
  Table2,
  Terminal,
  Unlock,
  Upload,
  Users,
} from "lucide-vue-next";
import { computed } from "vue";
import { ENGINE_META, ENV_COLOR_OPTIONS } from "../definitions/constants";
import type { ActiveDbTarget, DbEnvColor, RedisWorkspaceTabMode } from "../definitions/types";
import { normalizeConnectionEnvColor } from "../helpers/connectionForm";

const props = defineProps<{
  sidebarCollapsed: boolean;
  activeTarget: ActiveDbTarget | null;
  canQuery: boolean;
  canWrite: boolean;
  canManage: boolean;
  refreshBusy: boolean;
  redisTabMode: RedisWorkspaceTabMode;
  hasRelationalTarget: boolean;
}>();

const emit = defineEmits<{
  "toggle-sidebar": [];
  "open-create-connection": [];
  "open-adhoc-sqlite": [];
  "save-adhoc-as-connection": [];
  "new-sql-tab": [];
  "new-table-tab": [];
  "open-import-export": [];
  "open-structure-sync": [];
  "open-data-sync": [];
  "open-user-manager": [];
  "open-server-monitor": [];
  "update:redis-tab-mode": [mode: RedisWorkspaceTabMode];
  refresh: [];
}>();

const engineLabel = computed(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].label : "",
);

const isRelationalActive = computed(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].isRelational : false,
);

const supportsUsersAndSessions = computed(
  () =>
    props.activeTarget?.kind === "connection" &&
    (props.activeTarget.engine === "postgres" || props.activeTarget.engine === "mysql"),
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

const canSaveAdhocProfile = computed(
  () =>
    props.canManage &&
    props.activeTarget?.kind === "adhoc-sqlite" &&
    !props.activeTarget.existingConnectionId,
);
</script>

<template>
  <header
    class="db-toolbar"
    role="toolbar"
    :data-env="activeEnvColor"
    :aria-label="t('Harbor DB 顶部工具栏')"
  >
    <div class="db-toolbar-group">
      <button
        type="button"
        class="db-icon-btn"
        :aria-label="sidebarCollapsed ? t('展开连接与对象树侧栏') : t('折叠连接与对象树侧栏')"
        @click="emit('toggle-sidebar')"
      >
        <PanelLeftOpen v-if="sidebarCollapsed" :size="16" />
        <PanelLeftClose v-else :size="16" />
      </button>

      <div class="db-active-indicator" data-testid="active-target-indicator">
        <Database :size="14" class="db-muted-icon" />
        <strong class="db-active-name">{{ activeDisplayName }}</strong>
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
        <span>{{ t("打开 SQLite 文件") }}</span>
      </button>

      <button
        v-if="canSaveAdhocProfile"
        type="button"
        class="button db-toolbar-btn"
        :aria-description="t('将当前临时打开的 SQLite 文件一键保存为连接档案')"
        data-testid="btn-save-adhoc-profile"
        @click="emit('save-adhoc-as-connection')"
      >
        <BookmarkPlus :size="14" />
        <span>{{ t("保存为档案") }}</span>
      </button>

      <span class="db-toolbar-divider" aria-hidden="true" />

      <template v-if="activeTarget?.engine === 'redis'">
        <div class="db-segmented" role="tablist" :aria-label="t('Redis 视图切换')">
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
      </template>

      <template v-else>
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
          :disabled="!isRelationalActive || isTargetEffectivelyReadOnly"
          :title="
            !isRelationalActive || isTargetEffectivelyReadOnly
              ? t('只读连接或未选择关系型连接，无法新建表')
              : t('在当前连接创建可视化新表设计标签')
          "
          data-testid="btn-new-table-tab"
          @click="emit('new-table-tab')"
        >
          <Table2 :size="14" />
          <span>{{ t("新建表") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="!isRelationalActive"
          :title="t('打开流式数据导出、五步导入向导或运行 SQL 脚本')"
          data-testid="btn-open-import-export"
          @click="emit('open-import-export')"
        >
          <Upload :size="14" />
          <span>{{ t("导入 / 导出") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="!hasRelationalTarget"
          :title="t('同引擎跨连接 / 跨库 / 跨模式结构比对与 DDL 迁移部署')"
          data-testid="btn-open-structure-sync"
          @click="emit('open-structure-sync')"
        >
          <GitCompareArrows :size="14" />
          <span>{{ t("结构同步") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="!hasRelationalTarget"
          :title="t('同引擎源与目标表基于主键游标的数据差异比对与同步')"
          data-testid="btn-open-data-sync"
          @click="emit('open-data-sync')"
        >
          <ArrowLeftRight :size="14" />
          <span>{{ t("数据同步") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="!supportsUsersAndSessions"
          :title="
            supportsUsersAndSessions
              ? t('管理 PostgreSQL 角色或 MySQL 用户账号与权限矩阵')
              : t('仅 PostgreSQL 与 MySQL 连接支持数据库用户与权限管理')
          "
          data-testid="btn-open-user-manager"
          @click="emit('open-user-manager')"
        >
          <Users :size="14" />
          <span>{{ t("用户管理") }}</span>
        </button>

        <button
          type="button"
          class="button db-toolbar-btn"
          :disabled="!supportsUsersAndSessions"
          :title="
            supportsUsersAndSessions
              ? t('监控服务器活跃会话、慢查询与锁阻塞并支持终止会话')
              : t('仅 PostgreSQL 与 MySQL 连接支持服务器会话监控')
          "
          data-testid="btn-open-server-monitor"
          @click="emit('open-server-monitor')"
        >
          <Activity :size="14" />
          <span>{{ t("会话监控") }}</span>
        </button>
      </template>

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
