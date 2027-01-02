<script setup lang="ts">
import AppIcon from "@mistyberry/desktop-sdk/ui/AppIcon.vue";
import { computed, onBeforeUnmount } from "vue";
import { ENGINE_META, ENV_COLOR_OPTIONS } from "../definitions/constants";
import type {
  AdhocSqliteEntry,
  DbEnvColor,
  DesktopDbConnection,
  DesktopDbEngine,
} from "../definitions/types";
import { normalizeConnectionEnvColor } from "../helpers/connectionForm";
import { t } from "../locale";

const props = defineProps<{
  connections: DesktopDbConnection[];
  adhocFiles: AdhocSqliteEntry[];
  activeTargetKey: string | null;
  canManage: boolean;
}>();

const emit = defineEmits<{
  "expand-sidebar": [];
  "open-create-connection": [];
  "open-adhoc-sqlite": [];
  "select-connection": [conn: DesktopDbConnection];
  "select-adhoc": [entry: AdhocSqliteEntry];
}>();

interface RailTargetItem {
  key: string;
  label: string;
  icon: string;
  envColor: DbEnvColor;
  onSelect: () => void;
}

function engineIconName(engine: DesktopDbEngine): string {
  if (engine === "redis") return "lucide:server";
  if (engine === "sqlite") return "lucide:hard-drive";
  return "lucide:database";
}

function envBadgeText(envColor: DbEnvColor): string {
  const found = ENV_COLOR_OPTIONS.find((item) => item.value === envColor);
  return found?.badgeLabel ?? "";
}

const railTargets = computed<RailTargetItem[]>(() => {
  const adhocItems: RailTargetItem[] = props.adhocFiles.map((entry) => ({
    key: entry.key,
    label: `${entry.fileName} (SQLite · ${t("只读")})`,
    icon: "lucide:hard-drive",
    envColor: "none",
    onSelect: () => emit("select-adhoc", entry),
  }));
  const connItems: RailTargetItem[] = props.connections.map((conn) => {
    const envColor = normalizeConnectionEnvColor(conn.envColor);
    const envText = envBadgeText(envColor);
    const groupPrefix = conn.groupName ? `[${conn.groupName}] ` : "";
    return {
      key: `conn:${conn.id}`,
      label: `${groupPrefix}${conn.name} (${ENGINE_META[conn.engine].label}${envText ? ` · ${envText}` : ""}${conn.readOnly ? ` · ${t("只读")}` : ""})`,
      icon: engineIconName(conn.engine),
      envColor,
      onSelect: () => emit("select-connection", conn),
    };
  });
  return [...adhocItems, ...connItems];
});

const buttonRefs = new Map<string, HTMLButtonElement>();

function setButtonRef(key: string, el: unknown): void {
  if (typeof HTMLButtonElement !== "undefined" && el instanceof HTMLButtonElement) {
    buttonRefs.set(key, el);
  } else if (el && typeof (el as { focus?: unknown }).focus === "function") {
    buttonRefs.set(key, el as HTMLButtonElement);
  } else {
    buttonRefs.delete(key);
  }
}

onBeforeUnmount(() => {
  buttonRefs.clear();
});

function isFocusableIndex(index: number): boolean {
  return index >= 0 && index < railTargets.value.length;
}

function handleTabKeydown(event: KeyboardEvent, currentIndex: number): void {
  const total = railTargets.value.length;
  if (total === 0) return;

  let nextIndex = -1;
  if (event.key === "ArrowDown") {
    nextIndex = (currentIndex + 1) % total;
  } else if (event.key === "ArrowUp") {
    nextIndex = (currentIndex - 1 + total) % total;
  } else if (event.key === "Home") {
    nextIndex = 0;
  } else if (event.key === "End") {
    nextIndex = total - 1;
  }

  if (!isFocusableIndex(nextIndex)) return;
  event.preventDefault();
  const target = railTargets.value[nextIndex];
  if (target) {
    buttonRefs.get(target.key)?.focus({ preventScroll: false });
  }
}
</script>

<template>
  <aside
    class="db-collapsed-rail"
    data-testid="db-collapsed-rail"
    :aria-label="t('数据库连接快捷栏')"
  >
    <div class="db-rail-actions">
      <button
        type="button"
        class="db-rail-btn"
        :aria-expanded="false"
        :aria-label="t('展开连接与对象树侧栏')"
        :title="t('展开连接与对象树侧栏')"
        data-testid="btn-rail-expand-sidebar"
        @click="emit('expand-sidebar')"
      >
        <AppIcon name="lucide:panel-left-open" :size="16" />
      </button>

      <button
        type="button"
        class="db-rail-btn"
        :disabled="!canManage"
        :aria-label="t('新建数据库连接档案')"
        :title="t('新建数据库连接档案')"
        data-testid="btn-rail-new-connection"
        @click="emit('open-create-connection')"
      >
        <AppIcon name="lucide:plus" :size="16" />
      </button>

      <button
        type="button"
        class="db-rail-btn"
        :aria-label="t('打开 SQLite 文件')"
        :title="t('打开 SQLite 文件')"
        data-testid="btn-rail-open-sqlite"
        @click="emit('open-adhoc-sqlite')"
      >
        <AppIcon name="lucide:folder-open" :size="16" />
      </button>
    </div>

    <div v-if="railTargets.length > 0" class="db-rail-divider" role="separator" />

    <nav
      v-if="railTargets.length > 0"
      class="db-rail-nav"
      role="tablist"
      aria-orientation="vertical"
      :aria-label="t('已配置连接快捷切换')"
    >
      <button
        v-for="(item, index) in railTargets"
        :key="item.key"
        :ref="(el) => setButtonRef(item.key, el)"
        type="button"
        role="tab"
        class="db-rail-item"
        :class="{ 'is-active': activeTargetKey === item.key }"
        :aria-selected="activeTargetKey === item.key"
        :aria-label="item.label"
        :title="item.label"
        :tabindex="activeTargetKey === item.key || (!activeTargetKey && index === 0) ? 0 : -1"
        data-testid="rail-connection-item"
        @click="item.onSelect()"
        @keydown="handleTabKeydown($event, index)"
      >
        <span class="db-rail-indicator" aria-hidden="true" />
        <AppIcon :name="item.icon" :size="16" />
        <span
          v-if="item.envColor !== 'none'"
          class="db-rail-env-dot"
          :data-env="item.envColor"
          aria-hidden="true"
        />
      </button>
    </nav>
  </aside>
</template>
