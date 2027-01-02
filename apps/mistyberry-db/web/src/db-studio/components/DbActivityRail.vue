<script setup lang="ts">
import { FileCode2, FolderTree, Layers, Wrench } from "lucide-vue-next";
import { computed, onBeforeUnmount, type Component } from "vue";
import type { DbSidebarActivityId } from "../definitions/types";
import { t } from "../locale";

const props = withDefaults(
  defineProps<{
    activeActivity: DbSidebarActivityId;
    sidebarCollapsed: boolean;
    openTabsCount?: number;
    dirtyTabsCount?: number;
  }>(),
  {
    openTabsCount: 0,
    dirtyTabsCount: 0,
  },
);

const emit = defineEmits<{
  toggle: [activity: DbSidebarActivityId];
}>();

interface ActivityRailItem {
  id: DbSidebarActivityId;
  label: string;
  icon: Component;
  badge: number;
  hasDirtyDot: boolean;
  testId: string;
}

const items = computed<ActivityRailItem[]>(() => [
  {
    id: "explorer",
    label: t("资源管理器"),
    icon: FolderTree,
    badge: 0,
    hasDirtyDot: false,
    testId: "rail-activity-explorer",
  },
  {
    id: "queries",
    label: t("查询与历史"),
    icon: FileCode2,
    badge: 0,
    hasDirtyDot: false,
    testId: "rail-activity-queries",
  },
  {
    id: "tools",
    label: t("同步与工具箱"),
    icon: Wrench,
    badge: 0,
    hasDirtyDot: false,
    testId: "rail-activity-tools",
  },
  {
    id: "tabs",
    label: t("已打开标签"),
    icon: Layers,
    badge: props.openTabsCount,
    hasDirtyDot: props.dirtyTabsCount > 0,
    testId: "rail-activity-tabs",
  },
]);

const buttonRefs = new Map<DbSidebarActivityId, HTMLButtonElement>();

function setButtonRef(id: DbSidebarActivityId, el: unknown): void {
  if (typeof HTMLButtonElement !== "undefined" && el instanceof HTMLButtonElement) {
    buttonRefs.set(id, el);
  } else if (el && typeof (el as { focus?: unknown }).focus === "function") {
    buttonRefs.set(id, el as HTMLButtonElement);
  } else {
    buttonRefs.delete(id);
  }
}

onBeforeUnmount(() => {
  buttonRefs.clear();
});

function isActive(id: DbSidebarActivityId): boolean {
  return !props.sidebarCollapsed && props.activeActivity === id;
}

function handleKeydown(event: KeyboardEvent, index: number): void {
  const list = items.value;
  if (list.length === 0) return;

  let nextIdx = -1;
  if (event.key === "ArrowDown") {
    nextIdx = (index + 1) % list.length;
  } else if (event.key === "ArrowUp") {
    nextIdx = (index - 1 + list.length) % list.length;
  } else if (event.key === "Home") {
    nextIdx = 0;
  } else if (event.key === "End") {
    nextIdx = list.length - 1;
  }

  if (nextIdx < 0) return;
  event.preventDefault();
  const next = list[nextIdx];
  if (next) {
    buttonRefs.get(next.id)?.focus();
  }
}
</script>

<template>
  <nav class="db-activity-rail" data-testid="db-activity-rail" :aria-label="t('活动栏导航')">
    <div class="db-activity-tools">
      <button
        v-for="(item, index) in items"
        :key="item.id"
        :ref="(el) => setButtonRef(item.id, el)"
        type="button"
        class="db-activity-icon"
        :data-view="item.id"
        :data-testid="item.testId"
        :aria-label="item.label"
        :aria-pressed="isActive(item.id)"
        :title="item.label"
        @click="emit('toggle', item.id)"
        @keydown="handleKeydown($event, index)"
      >
        <component :is="item.icon" :size="16" :stroke-width="1.75" />
        <span
          v-if="item.badge > 0"
          class="db-activity-badge db-tabular"
          :data-dirty="item.hasDirtyDot ? 'true' : 'false'"
        >
          {{ item.badge > 99 ? "99+" : item.badge }}
        </span>
        <span v-else-if="item.hasDirtyDot" class="db-activity-dirty-dot" aria-hidden="true" />
      </button>
    </div>
  </nav>
</template>
