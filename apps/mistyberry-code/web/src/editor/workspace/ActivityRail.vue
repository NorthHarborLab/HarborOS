<script setup lang="ts">
import { computed } from "vue";
import { labels, type Edge, type WorkspaceState } from "./layout";
import PanelControls from "./PanelControls.vue";

const props = defineProps<{
  edge: Edge;
  state: WorkspaceState;
  dragging: string;
  before?: string;
  badges?: Record<string, number>;
}>();
const emit = defineEmits<{
  drag: [event: PointerEvent, id: string];
  toggle: [event: MouseEvent, id: string];
}>();
const { rails, active } = props.state;
const bottomPanel = computed(() =>
  props.edge === "bottom"
    ? rails.value.bottom.find((view) => view.id === active.value.bottom)
    : undefined,
);
function shift(event: KeyboardEvent, id: string) {
  if (!event.altKey) return;
  const horizontal = props.edge === "bottom";
  const previous = horizontal ? "ArrowLeft" : "ArrowUp";
  const next = horizontal ? "ArrowRight" : "ArrowDown";
  if (event.key !== previous && event.key !== next) return;
  event.preventDefault();
  props.state.reorder(id, event.key === previous ? -1 : 1);
}
</script>
<template>
  <nav
    class="hw-rail"
    :data-edge="edge"
    :aria-label="labels[edge] + '活动栏'"
    :class="{
      'hw-drop-ready': dragging,
      'hw-over': dragging && before !== undefined,
      'hw-empty': !rails[edge].length,
    }"
  >
    <div class="hw-tools">
      <button
        v-for="(view, index) in rails[edge]"
        :key="view.id"
        type="button"
        class="hw-icon"
        :data-view="view.id"
        :class="{
          'hw-before': dragging && before === view.id,
          'hw-after': dragging && before === '' && index === rails[edge].length - 1,
          'hw-dragging': dragging === view.id,
        }"
        :aria-label="view.label"
        :aria-pressed="active[edge] === view.id"
        :title="
          view.label +
          ' · ' +
          labels[edge] +
          '（拖动移位，Alt + ' +
          (edge === 'bottom' ? '←/→' : '↑/↓') +
          ' 排序）'
        "
        :data-testid="view.testId || 'view-' + view.id"
        @pointerdown="emit('drag', $event, view.id)"
        @keydown="shift($event, view.id)"
        @click="emit('toggle', $event, view.id)"
      >
        <component :is="view.icon" :size="edge === 'bottom' ? 16 : 20" :stroke-width="1.65" />
        <span v-if="edge === 'bottom'">{{ view.label }}</span>
        <span v-if="badges?.[view.id]" class="hw-badge">{{ badges[view.id] }}</span>
      </button>
    </div>
    <PanelControls v-if="bottomPanel" :view="bottomPanel" @hide="state.hide" />
  </nav>
</template>
