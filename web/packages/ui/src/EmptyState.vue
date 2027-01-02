<script setup lang="ts">
import { computed } from "vue";
import AppIcon from "./AppIcon.vue";
import { createTranslator } from "./locale";

const props = withDefaults(
  defineProps<{
    title?: string;
    description?: string;
    icon?: string;
    compact?: boolean;
  }>(),
  {
    icon: "lucide:inbox",
    compact: false,
  },
);

const t = createTranslator({
  emptyTitle: {
    "zh-CN": "暂无数据",
    "en-US": "No data",
  },
});

const displayTitle = computed(() => (props.title?.trim() ? props.title : t("emptyTitle")));
const iconSize = computed(() => (props.compact ? 24 : 32));
</script>

<template>
  <div class="mistyberry-empty-state" :class="{ 'is-compact': compact }">
    <div class="mistyberry-empty-state__badge" aria-hidden="true">
      <slot name="icon">
        <AppIcon :name="icon" :size="iconSize" />
      </slot>
    </div>
    <p class="mistyberry-empty-state__title">{{ displayTitle }}</p>
    <p v-if="description" class="mistyberry-empty-state__description">{{ description }}</p>
    <div v-if="$slots.action || $slots.default" class="mistyberry-empty-state__actions">
      <slot name="action">
        <slot />
      </slot>
    </div>
  </div>
</template>

<style scoped>
.mistyberry-empty-state {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 8px;
  padding: 32px 20px;
  text-align: center;
}

.mistyberry-empty-state.is-compact {
  gap: 6px;
  padding: 20px 12px;
}

.mistyberry-empty-state__badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex: none;
  width: 56px;
  height: 56px;
  margin-bottom: 4px;
  color: var(--text-subtle);
  background-color: var(--surface-subtle);
  border: 1px solid var(--border);
  border-radius: 12px;
}

.mistyberry-empty-state.is-compact .mistyberry-empty-state__badge {
  width: 44px;
  height: 44px;
  border-radius: 8px;
}

.mistyberry-empty-state__title {
  margin: 0;
  font-size: 15px;
  font-weight: 600;
  line-height: 22px;
  color: var(--text-strong);
}

.mistyberry-empty-state.is-compact .mistyberry-empty-state__title {
  font-size: 14px;
  line-height: 20px;
}

.mistyberry-empty-state__description {
  max-width: 420px;
  margin: 0;
  font-size: 13px;
  line-height: 20px;
  color: var(--text-muted);
}

.mistyberry-empty-state__actions {
  display: inline-flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: center;
  gap: 8px;
  margin-top: 8px;
}
</style>
