<script setup lang="ts">
import { computed } from "vue";
import { useExtensions } from "./center";
import { iconFor } from "./types";

const props = defineProps<{ path: string; folder?: boolean; expanded?: boolean; size?: number }>();
const center = useExtensions();
const url = computed(() => {
  const icons = center?.icons.value;
  if (!icons) return;
  const key = iconFor(icons, props.path, !!props.folder, !!props.expanded);
  if (!key || !Object.hasOwn(icons.images, key)) return;
  const source = icons.images[key];
  if (source) return "data:image/svg+xml;charset=utf-8," + encodeURIComponent(source);
  return undefined;
});
</script>
<template>
  <img v-if="url" :src="url" :width="size ?? 16" :height="size ?? 16" alt="" draggable="false" />
  <slot v-else />
</template>
<style scoped>
img {
  display: block;
  flex: none;
  object-fit: contain;
}
</style>
