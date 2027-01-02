<script setup lang="ts">
import {
  Activity,
  ArrowLeftRight,
  Database,
  Download,
  FileCode2,
  GitCompareArrows,
  Network,
  PanelLeftClose,
  Table2,
  Upload,
  Users,
} from "lucide-vue-next";
import { computed, type Component } from "vue";
import { ENGINE_META } from "../definitions/constants";
import type { ActiveDbTarget } from "../definitions/types";
import { t } from "../locale";

const props = defineProps<{
  activeTarget: ActiveDbTarget | null;
  hasRelationalTarget: boolean;
  canWrite: boolean;
}>();

const emit = defineEmits<{
  "collapse-panel": [];
  "open-structure-sync": [];
  "open-data-sync": [];
  "open-import-wizard": [];
  "open-export-wizard": [];
  "open-run-sql-file": [];
  "new-table-tab": [];
  "open-er-diagram": [];
  "open-user-manager": [];
  "open-server-monitor": [];
}>();

const isRelationalActive = computed(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].isRelational : false,
);

const isTargetReadOnly = computed(() => {
  if (!props.activeTarget) return true;
  if (props.activeTarget.kind === "adhoc-sqlite") return true;
  return props.activeTarget.readOnly || !props.canWrite;
});

const supportsUsersAndSessions = computed(
  () =>
    props.activeTarget?.kind === "connection" &&
    (props.activeTarget.engine === "postgres" || props.activeTarget.engine === "mysql"),
);

const activeTargetSummary = computed(() => {
  if (!props.activeTarget) return t("请先在资源管理器选择关系型数据库连接");
  const name =
    props.activeTarget.kind === "connection"
      ? props.activeTarget.name
      : props.activeTarget.fileName;
  return `${name} · ${ENGINE_META[props.activeTarget.engine].label}`;
});

interface ToolEntry {
  id: string;
  title: string;
  description: string;
  icon: Component;
  disabled: boolean;
  hint: string;
  testId: string;
  run: () => void;
}

const migrationTools = computed<ToolEntry[]>(() => [
  {
    id: "structure-sync",
    title: t("结构同步"),
    description: t("跨连接 / 跨库 / 跨模式结构差异比对与迁移部署"),
    icon: GitCompareArrows,
    disabled: !props.hasRelationalTarget,
    hint: !props.hasRelationalTarget ? t("请先在资源管理器选择关系型数据库连接") : "",
    testId: "tool-structure-sync",
    run: () => emit("open-structure-sync"),
  },
  {
    id: "data-sync",
    title: t("数据同步"),
    description: t("基于主键游标的源表与目标表行级差异比对与同步"),
    icon: ArrowLeftRight,
    disabled: !props.hasRelationalTarget,
    hint: !props.hasRelationalTarget ? t("请先在资源管理器选择关系型数据库连接") : "",
    testId: "tool-data-sync",
    run: () => emit("open-data-sync"),
  },
  {
    id: "import-wizard",
    title: t("数据导入向导"),
    description: t("CSV / TSV / JSON / NDJSON 五步字段映射事务导入"),
    icon: Upload,
    disabled: !isRelationalActive.value || isTargetReadOnly.value,
    hint: !isRelationalActive.value
      ? t("请先在资源管理器选择关系型数据库连接")
      : isTargetReadOnly.value
        ? t("当前连接为只读模式")
        : "",
    testId: "tool-import-wizard",
    run: () => emit("open-import-wizard"),
  },
  {
    id: "export-wizard",
    title: t("数据导出 / SQL 转储"),
    description: t("7 种格式流式导出及结构 + 数据 SQL 脚本转储"),
    icon: Download,
    disabled: !isRelationalActive.value,
    hint: !isRelationalActive.value ? t("请先在资源管理器选择关系型数据库连接") : "",
    testId: "tool-export-wizard",
    run: () => emit("open-export-wizard"),
  },
  {
    id: "run-sql-file",
    title: t("运行 SQL 文件"),
    description: t("流式执行大型多语句 .sql 脚本文件"),
    icon: FileCode2,
    disabled: !isRelationalActive.value || isTargetReadOnly.value,
    hint: !isRelationalActive.value
      ? t("请先在资源管理器选择关系型数据库连接")
      : isTargetReadOnly.value
        ? t("当前连接为只读模式")
        : "",
    testId: "tool-run-sql-file",
    run: () => emit("open-run-sql-file"),
  },
]);

const modelingTools = computed<ToolEntry[]>(() => [
  {
    id: "new-table",
    title: t("新建表设计"),
    description: t("可视化设计表字段、主键、索引、外键、分区与 DDL"),
    icon: Table2,
    disabled: !isRelationalActive.value || isTargetReadOnly.value,
    hint: !isRelationalActive.value
      ? t("请先在资源管理器选择关系型数据库连接")
      : isTargetReadOnly.value
        ? t("当前连接为只读模式")
        : "",
    testId: "tool-new-table",
    run: () => emit("new-table-tab"),
  },
  {
    id: "er-diagram",
    title: t("逆向 ER 关系图"),
    description: t("自动推导当前库或模式的表结构与外键拓扑图"),
    icon: Network,
    disabled: !isRelationalActive.value,
    hint: !isRelationalActive.value ? t("请先在资源管理器选择关系型数据库连接") : "",
    testId: "tool-er-diagram",
    run: () => emit("open-er-diagram"),
  },
  {
    id: "user-manager",
    title: t("数据库用户与权限"),
    description: t("管理 PostgreSQL 角色或 MySQL 用户账号与权限矩阵"),
    icon: Users,
    disabled: !supportsUsersAndSessions.value,
    hint: !supportsUsersAndSessions.value ? t("仅支持 PostgreSQL 与 MySQL") : "",
    testId: "tool-user-manager",
    run: () => emit("open-user-manager"),
  },
  {
    id: "server-monitor",
    title: t("服务器会话监控"),
    description: t("监控活跃会话、慢查询与锁阻塞并支持终止会话"),
    icon: Activity,
    disabled: !supportsUsersAndSessions.value,
    hint: !supportsUsersAndSessions.value ? t("仅支持 PostgreSQL 与 MySQL") : "",
    testId: "tool-server-monitor",
    run: () => emit("open-server-monitor"),
  },
]);
</script>

<template>
  <aside
    class="db-sidebar db-tools-pane"
    data-testid="db-tools-sidebar-pane"
    :aria-label="t('同步与工具箱')"
  >
    <header class="db-sidebar-pane-head">
      <strong>{{ t("同步与工具箱") }}</strong>
      <div class="db-sidebar-pane-actions">
        <button
          type="button"
          class="db-mini-icon-btn"
          :aria-label="t('折叠侧栏面板')"
          :title="t('折叠侧栏面板')"
          @click="emit('collapse-panel')"
        >
          <PanelLeftClose :size="14" />
        </button>
      </div>
    </header>

    <div class="db-tools-context-strip">
      <Database :size="14" class="db-muted-icon" />
      <span class="db-tools-context-label">{{ activeTargetSummary }}</span>
    </div>

    <div class="db-tree-scroll db-tools-scroll">
      <section class="db-tools-group">
        <h3 class="db-tools-group-title">{{ t("结构与数据迁移") }}</h3>
        <div class="db-tools-card-list">
          <button
            v-for="tool in migrationTools"
            :key="tool.id"
            type="button"
            class="db-tool-card"
            :disabled="tool.disabled"
            :title="tool.hint || tool.description"
            :data-testid="tool.testId"
            @click="tool.run()"
          >
            <span class="db-tool-card-icon">
              <component :is="tool.icon" :size="16" />
            </span>
            <span class="db-tool-card-body">
              <strong>{{ tool.title }}</strong>
              <small>{{ tool.description }}</small>
            </span>
          </button>
        </div>
      </section>

      <section class="db-tools-group">
        <h3 class="db-tools-group-title">{{ t("建模与运维") }}</h3>
        <div class="db-tools-card-list">
          <button
            v-for="tool in modelingTools"
            :key="tool.id"
            type="button"
            class="db-tool-card"
            :disabled="tool.disabled"
            :title="tool.hint || tool.description"
            :data-testid="tool.testId"
            @click="tool.run()"
          >
            <span class="db-tool-card-icon">
              <component :is="tool.icon" :size="16" />
            </span>
            <span class="db-tool-card-body">
              <strong>{{ tool.title }}</strong>
              <small>{{ tool.description }}</small>
            </span>
          </button>
        </div>
      </section>
    </div>
  </aside>
</template>
