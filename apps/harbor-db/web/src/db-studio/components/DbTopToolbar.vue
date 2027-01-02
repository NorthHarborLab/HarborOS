<script setup lang="ts">
import {
  Check,
  ChevronDown,
  Database,
  FileCode2,
  FolderOpen,
  KeyRound,
  Lock,
  Plus,
  RefreshCw,
  Terminal,
} from "lucide-vue-next";
import { computed, nextTick, onBeforeUnmount, onMounted, ref } from "vue";
import { ENGINE_META } from "../definitions/constants";
import type {
  ActiveDbTarget,
  AdhocSqliteEntry,
  DbEnvColor,
  DesktopDbConnection,
  RedisWorkspaceTabMode,
} from "../definitions/types";
import { normalizeConnectionEnvColor } from "../helpers/connectionForm";
import { t } from "../locale";

const props = withDefaults(
  defineProps<{
    activeTarget: ActiveDbTarget | null;
    connections?: readonly DesktopDbConnection[];
    adhocFiles?: readonly AdhocSqliteEntry[];
    activeDatabase?: string | null;
    activeSchema?: string | null;
    canQuery: boolean;
    canWrite: boolean;
    canManage: boolean;
    refreshBusy: boolean;
    redisTabMode: RedisWorkspaceTabMode;
    initialSwitcherOpen?: boolean;
  }>(),
  {
    connections: () => [],
    adhocFiles: () => [],
    activeDatabase: null,
    activeSchema: null,
    initialSwitcherOpen: false,
  },
);

const emit = defineEmits<{
  "select-connection": [connection: DesktopDbConnection];
  "select-adhoc": [entry: AdhocSqliteEntry];
  "open-create-connection": [];
  "open-adhoc-sqlite": [];
  "new-sql-tab": [];
  "update:redis-tab-mode": [mode: RedisWorkspaceTabMode];
  refresh: [];
}>();

const switcherOpen = ref(props.initialSwitcherOpen);
const switcherRootRef = ref<HTMLElement>();
const switcherTriggerRef = ref<HTMLButtonElement>();
const switcherMenuRef = ref<HTMLElement>();

const hasAnyConnection = computed(
  () => Boolean(props.activeTarget) || props.connections.length > 0 || props.adhocFiles.length > 0,
);

const engineShortLabel = computed(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].shortLabel : "",
);

const isRelationalActive = computed(() =>
  props.activeTarget ? ENGINE_META[props.activeTarget.engine].isRelational : false,
);

const isTargetEffectivelyReadOnly = computed(() => {
  if (!props.activeTarget) return false;
  if (props.activeTarget.kind === "adhoc-sqlite") return true;
  return props.activeTarget.readOnly || !props.canWrite;
});

const readOnlyBadgeTitle = computed(() => {
  if (!props.activeTarget) return "";
  if (props.activeTarget.kind === "adhoc-sqlite") {
    return t("临时打开的 SQLite 文件（只读）");
  }
  return t("当前连接处于只读保护模式");
});

const activeEnvColor = computed<DbEnvColor>(() => {
  if (props.activeTarget?.kind !== "connection") return "none";
  return normalizeConnectionEnvColor(props.activeTarget.connection.envColor);
});

const envMicroLabel = computed(() => {
  if (activeEnvColor.value === "prod") return t("生产");
  if (activeEnvColor.value === "staging") return t("预发");
  return "";
});

const activeEnvWarningTitle = computed(() => {
  if (activeEnvColor.value === "prod") {
    return t("生产环境连接：所有写入与 DDL 操作将影响线上数据，请谨慎核对");
  }
  if (activeEnvColor.value === "staging") {
    return t("预发环境连接：执行结构或数据变更前请确认影响范围");
  }
  return "";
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

function getMenuItems(): HTMLButtonElement[] {
  if (!switcherMenuRef.value) return [];
  return Array.from(
    switcherMenuRef.value.querySelectorAll<HTMLButtonElement>(
      'button[role="menuitem"]:not(:disabled)',
    ),
  );
}

function closeSwitcher(restoreFocus = false): void {
  if (!switcherOpen.value) return;
  switcherOpen.value = false;
  if (restoreFocus) {
    void nextTick(() => {
      switcherTriggerRef.value?.focus();
    });
  }
}

function toggleSwitcher(): void {
  switcherOpen.value = !switcherOpen.value;
}

function openAndFocusItem(targetIndex = 0): void {
  switcherOpen.value = true;
  void nextTick(() => {
    const items = getMenuItems();
    if (items.length === 0) return;
    const activeIdx = items.findIndex((el) => el.classList.contains("is-active"));
    const idx =
      targetIndex === -1
        ? items.length - 1
        : activeIdx >= 0 && targetIndex === 0
          ? activeIdx
          : Math.min(Math.max(0, targetIndex), items.length - 1);
    items[idx]?.focus();
  });
}

function handleTriggerKeydown(event: KeyboardEvent): void {
  if (event.key === "Escape" && switcherOpen.value) {
    event.preventDefault();
    event.stopPropagation();
    closeSwitcher(true);
  } else if (event.key === "ArrowDown") {
    event.preventDefault();
    openAndFocusItem(0);
  } else if (event.key === "ArrowUp") {
    event.preventDefault();
    openAndFocusItem(-1);
  }
}

function handleMenuKeydown(event: KeyboardEvent): void {
  if (event.key === "Escape") {
    event.preventDefault();
    event.stopPropagation();
    closeSwitcher(true);
    return;
  }
  const items = getMenuItems();
  if (items.length === 0) return;
  const activeEl =
    typeof document !== "undefined" ? (document.activeElement as HTMLButtonElement | null) : null;
  const currentIdx = activeEl ? items.indexOf(activeEl) : -1;
  if (event.key === "ArrowDown") {
    event.preventDefault();
    const nextIdx = currentIdx < 0 ? 0 : (currentIdx + 1) % items.length;
    items[nextIdx]?.focus();
  } else if (event.key === "ArrowUp") {
    event.preventDefault();
    const prevIdx = currentIdx <= 0 ? items.length - 1 : currentIdx - 1;
    items[prevIdx]?.focus();
  } else if (event.key === "Home") {
    event.preventDefault();
    items[0]?.focus();
  } else if (event.key === "End") {
    event.preventDefault();
    items[items.length - 1]?.focus();
  }
}

function isConnectionSelected(conn: DesktopDbConnection): boolean {
  return props.activeTarget?.kind === "connection" && props.activeTarget.connectionId === conn.id;
}

function isAdhocSelected(entry: AdhocSqliteEntry): boolean {
  return props.activeTarget?.kind === "adhoc-sqlite" && props.activeTarget.key === entry.key;
}

function connectionEnv(conn: DesktopDbConnection): DbEnvColor {
  return normalizeConnectionEnvColor(conn.envColor);
}

function handlePickConnection(conn: DesktopDbConnection): void {
  closeSwitcher(false);
  emit("select-connection", conn);
}

function handlePickAdhoc(entry: AdhocSqliteEntry): void {
  closeSwitcher(false);
  emit("select-adhoc", entry);
}

function handleEmptyCreateConnection(): void {
  closeSwitcher(false);
  emit("open-create-connection");
}

function handleEmptyOpenSqlite(): void {
  closeSwitcher(false);
  emit("open-adhoc-sqlite");
}

function handleDocumentPointerDown(event: MouseEvent | PointerEvent): void {
  if (!switcherOpen.value) return;
  const target = event.target as Node | null;
  if (target && switcherRootRef.value?.contains(target)) return;
  closeSwitcher(false);
}

function handleDocumentKeydown(event: KeyboardEvent): void {
  if (!switcherOpen.value) return;
  if (event.key === "Escape") {
    event.preventDefault();
    event.stopPropagation();
    closeSwitcher(true);
  }
}

onMounted(() => {
  document.addEventListener("pointerdown", handleDocumentPointerDown, true);
  document.addEventListener("keydown", handleDocumentKeydown, true);
});

onBeforeUnmount(() => {
  document.removeEventListener("pointerdown", handleDocumentPointerDown, true);
  document.removeEventListener("keydown", handleDocumentKeydown, true);
});
</script>

<template>
  <header class="db-toolbar" role="toolbar" :aria-label="t('MistyBerry DB 顶部工具栏')">
    <div class="db-toolbar-left">
      <div class="db-active-indicator" data-testid="active-target-indicator">
        <div ref="switcherRootRef" class="db-conn-switcher">
          <button
            ref="switcherTriggerRef"
            type="button"
            class="db-conn-trigger"
            :class="{ 'is-open': switcherOpen }"
            aria-haspopup="menu"
            :aria-expanded="switcherOpen"
            :aria-label="t('切换数据库连接')"
            :title="t('切换数据库连接')"
            data-testid="conn-switcher-trigger"
            @click="toggleSwitcher"
            @keydown="handleTriggerKeydown"
          >
            <span
              v-if="activeTarget && activeEnvColor !== 'none'"
              class="db-conn-env-dot"
              :data-env="activeEnvColor"
              aria-hidden="true"
            />
            <Database v-else :size="14" class="db-muted-icon" />

            <span class="db-conn-name" :class="{ 'is-placeholder': !activeTarget }">
              {{ activeDisplayName }}
            </span>

            <span v-if="activeTarget" class="db-conn-engine" data-testid="active-engine-label">
              {{ engineShortLabel }}
            </span>

            <ChevronDown :size="12" class="db-conn-chevron" aria-hidden="true" />
          </button>

          <div
            v-if="switcherOpen"
            ref="switcherMenuRef"
            class="db-conn-dropdown"
            role="menu"
            :aria-label="t('已配置连接快捷切换')"
            data-testid="conn-switcher-menu"
            @keydown="handleMenuKeydown"
          >
            <template v-if="connections.length > 0">
              <div class="db-conn-section-label">{{ t("已保存连接") }}</div>
              <button
                v-for="conn in connections"
                :key="conn.id"
                type="button"
                role="menuitem"
                class="db-conn-menu-item"
                :class="{ 'is-active': isConnectionSelected(conn) }"
                :data-testid="`conn-option-${conn.id}`"
                @click="handlePickConnection(conn)"
              >
                <span class="db-conn-menu-item-main">
                  <span
                    v-if="connectionEnv(conn) !== 'none'"
                    class="db-conn-env-dot"
                    :data-env="connectionEnv(conn)"
                    aria-hidden="true"
                  />
                  <Database v-else :size="14" class="db-muted-icon" />
                  <span class="db-conn-menu-item-name">{{ conn.name }}</span>
                </span>

                <span class="db-conn-menu-item-meta">
                  <Lock v-if="conn.readOnly" :size="12" :aria-label="t('只读')" />
                  <span class="db-conn-engine">{{ ENGINE_META[conn.engine].shortLabel }}</span>
                  <Check
                    v-if="isConnectionSelected(conn)"
                    :size="14"
                    class="db-conn-menu-check"
                    aria-hidden="true"
                  />
                </span>
              </button>
            </template>

            <div
              v-if="connections.length > 0 && adhocFiles.length > 0"
              class="db-conn-menu-sep"
              role="separator"
            />

            <template v-if="adhocFiles.length > 0">
              <div class="db-conn-section-label">{{ t("临时 SQLite 文件") }}</div>
              <button
                v-for="entry in adhocFiles"
                :key="entry.key"
                type="button"
                role="menuitem"
                class="db-conn-menu-item"
                :class="{ 'is-active': isAdhocSelected(entry) }"
                :data-testid="`adhoc-option-${entry.key}`"
                @click="handlePickAdhoc(entry)"
              >
                <span class="db-conn-menu-item-main">
                  <Database :size="14" class="db-muted-icon" />
                  <span class="db-conn-menu-item-name">{{ entry.fileName }}</span>
                </span>

                <span class="db-conn-menu-item-meta">
                  <Lock :size="12" :aria-label="t('只读')" />
                  <span class="db-conn-engine">{{ ENGINE_META.sqlite.shortLabel }}</span>
                  <Check
                    v-if="isAdhocSelected(entry)"
                    :size="14"
                    class="db-conn-menu-check"
                    aria-hidden="true"
                  />
                </span>
              </button>
            </template>

            <template v-if="connections.length === 0 && adhocFiles.length === 0">
              <div class="db-conn-empty-hint">{{ t("暂无已保存连接") }}</div>
              <button
                type="button"
                role="menuitem"
                class="db-conn-menu-item"
                :disabled="!canManage"
                @click="handleEmptyCreateConnection"
              >
                <span class="db-conn-menu-item-main">
                  <Plus :size="14" class="db-muted-icon" />
                  <span class="db-conn-menu-item-name">{{ t("新建连接") }}</span>
                </span>
              </button>
              <button
                type="button"
                role="menuitem"
                class="db-conn-menu-item"
                @click="handleEmptyOpenSqlite"
              >
                <span class="db-conn-menu-item-main">
                  <FolderOpen :size="14" class="db-muted-icon" />
                  <span class="db-conn-menu-item-name">{{ t("打开 SQLite") }}</span>
                </span>
              </button>
            </template>
          </div>
        </div>

        <nav
          v-if="breadcrumbSegments.length > 0"
          class="db-breadcrumbs"
          :aria-label="t('当前数据库路径')"
          data-testid="active-target-breadcrumbs"
        >
          <template v-for="(seg, idx) in breadcrumbSegments" :key="`${idx}:${seg}`">
            <span class="db-breadcrumb-sep" aria-hidden="true">/</span>
            <span class="db-breadcrumb-seg" :title="seg">{{ seg }}</span>
          </template>
        </nav>

        <span
          v-if="activeTarget && isTargetEffectivelyReadOnly"
          class="db-readonly-micro"
          :title="readOnlyBadgeTitle"
          data-testid="active-readonly-badge"
        >
          <Lock :size="12" />
          <span>{{ t("只读") }}</span>
        </span>

        <span
          v-if="activeTarget && envMicroLabel"
          class="db-env-micro"
          :data-env="activeEnvColor"
          :title="activeEnvWarningTitle"
          data-testid="active-env-badge"
        >
          {{ envMicroLabel }}
        </span>
      </div>
    </div>

    <div class="db-toolbar-right">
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
        <span class="db-top-divider" role="separator" aria-orientation="vertical" />
      </template>

      <button
        type="button"
        class="button db-top-btn"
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

      <span class="db-top-divider" role="separator" aria-orientation="vertical" />

      <button
        type="button"
        class="button db-top-btn"
        :class="hasAnyConnection ? 'is-ghost' : 'primary'"
        :disabled="!canManage"
        :title="canManage ? t('新建数据库连接档案') : t('无法管理连接档案')"
        data-testid="btn-new-connection"
        @click="emit('open-create-connection')"
      >
        <Plus :size="14" />
        <span>{{ t("新建连接") }}</span>
      </button>

      <button
        type="button"
        class="button db-top-btn is-ghost"
        :title="t('使用系统文件选择器授权并只读打开 SQLite 文件')"
        data-testid="btn-open-sqlite"
        @click="emit('open-adhoc-sqlite')"
      >
        <FolderOpen :size="14" />
        <span>{{ t("打开 SQLite") }}</span>
      </button>

      <button
        type="button"
        class="db-top-icon-btn"
        :disabled="refreshBusy"
        :title="t('刷新')"
        :aria-label="t('刷新')"
        :aria-description="t('刷新连接列表与当前连接对象/键空间')"
        data-testid="btn-refresh-all"
        @click="emit('refresh')"
      >
        <RefreshCw :size="14" :class="{ 'db-spin': refreshBusy }" />
      </button>
    </div>
  </header>
</template>
