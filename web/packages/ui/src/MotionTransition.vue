<script setup lang="ts">
import { useMotion, type MotionPreset } from "./useMotion";
const props = withDefaults(defineProps<{ preset?: MotionPreset; appear?: boolean }>(), {
  preset: "panel",
  appear: false,
});
const motion = useMotion();
const enter = (element: Element, done: () => void) => motion.enter(element, done, props.preset);
const leave = (element: Element, done: () => void) => motion.leave(element, done, props.preset);
</script>
<template>
  <Transition
    :css="false"
    :appear="appear"
    @enter="enter"
    @leave="leave"
    @enter-cancelled="motion.stop"
    @leave-cancelled="motion.stop"
  >
    <slot />
  </Transition>
</template>
