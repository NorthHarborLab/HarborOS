<script setup lang="ts">
import {
  createPageTransitionController,
  type AppPageTransitionProps,
} from "./pageTransition";

const props = withDefaults(defineProps<AppPageTransitionProps>(), {
  direction: "vertical",
  disabled: false,
});

const controller = createPageTransitionController({
  direction: () => props.direction,
  disabled: () => props.disabled,
});
</script>

<template>
  <div class="mistyberry-page-transition">
    <Transition
      :css="false"
      @enter="controller.enter"
      @leave="controller.leave"
      @enter-cancelled="controller.stop"
      @leave-cancelled="controller.stop"
    >
      <div :key="pageKey" class="mistyberry-page-transition__pane">
        <slot />
      </div>
    </Transition>
  </div>
</template>

<style scoped>
.mistyberry-page-transition {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  grid-template-rows: minmax(0, 1fr);
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
}

.mistyberry-page-transition__pane {
  grid-area: 1 / 1;
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
}
</style>
