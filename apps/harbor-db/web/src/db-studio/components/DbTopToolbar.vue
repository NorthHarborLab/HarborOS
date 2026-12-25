<script setup lang="ts">
import { t } from "../locale";
import {
  BookmarkPlus,
  Database,
  FileCode2,
  FolderOpen,
  KeyRound,
  Lock,
  PanelLeftClose,
  PanelLeftOpen,
  Plus,
  RefreshCw,
  Terminal,
  Unlock,
} from "lucide-vue-next";
import { computed } from "vue";
import { ENGINE_META } from "../definitions/constants";
import type { ActiveDbTarget, RedisWorkspaceTabMode } from "../definitions/types";

const props = defineProps<{
  sidebarCollapsed: boolean;
  activeTarget: ActiveDbTarget | null;
  canQuery: boolean;
  canWrite: boolean;
  canManage: boolean;
  refreshBusy: boolean;
  redisTabMode: RedisWorkspaceTabMode;
}>();

const emit = defineEmits<{
  "toggle-sidebar": [];
  "open-create-connection": [];
  "open-adhoc-sqlite": [];
  "save-adhoc-as-connection": [];
  "new-sql-tab": [];
  "update:redis-tab-mode": [mode: RedisWorkspaceTabMode];
  refresh: [];
}>();

const engineLabel = computed(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].label : "",
);

const isTargetEffectivelyReadOnly = computed(() => {
  if (!props.activeTarget) return true;
  if (props.activeTarget.kind === "adhoc-sqlite") return true;
  return props.activeTarget.readOnly || !props.canWrite;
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
  <header class="db-toolbar" role="toolbar" :aria-label="t('Harbor DB 顶部工具栏')">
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
          <Lock v-if="isTargetEffectivelyReadOnly" :size="12" />
          <Unlock v-else :size="12" />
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

      <button
        v-else
        type="button"
        class="button db-toolbar-btn"
        :disabled="!activeTarget || (!canQuery && !canWrite)"
        :aria-description="
          !activeTarget
            ? t('请先在左侧选择关系型连接或打开 SQLite 文件')
            : t('为当前连接新建 SQL 查询工作标签')
        "
        data-testid="btn-new-sql-tab"
        @click="emit('new-sql-tab')"
      >
        <FileCode2 :size="14" />
        <span>{{ t("新建 SQL 查询") }}</span>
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
